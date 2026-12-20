using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Models.Campaign;
using Warhammer.Services;
using Warhammer.Tests.TestInfrastructure;
using CampaignEntity = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Campaign;

public class RevealOwnerTests : SqliteTestBase
{
    private CampaignManagerService CreateService(CampaignChangeNotifier? notifier = null) =>
        new(CreateFactory(), NullLogger<CampaignManagerService>.Instance, notifier);

    private async Task<int> SeedAsync()
    {
        await using var ctx = CreateContext();
        var c = new CampaignEntity
        {
            CampaignName = "Seeded",
            Players = { new CampaignPlayer { Id = "p1", Name = "P1" }, new CampaignPlayer { Id = "p2", Name = "P2" } },
            MapNodes =
            {
                new Territory
                {
                    Id = "t1", Name = "Hab", ControllingPlayerId = "p2", ControllingOrderId = "o1", OwnerKnown = false
                }
            }
        };
        ctx.Campaigns.Add(c);
        await ctx.SaveChangesAsync();
        return c.Id;
    }

    private async Task<Territory> ReloadAsync()
    {
        await using var ctx = CreateContext();
        return await ctx.Nodes.OfType<Territory>().AsNoTracking().SingleAsync(t => t.Id == "t1");
    }

    [Fact]
    public async Task RevealOwner_copies_the_live_holder_into_the_snapshot()
    {
        await SeedAsync();

        (await CreateService().RevealOwnerAsync("t1")).Should().BeTrue();

        var t = await ReloadAsync();
        t.OwnerKnown.Should().BeTrue();
        t.KnownControllingPlayerId.Should().Be("p2");
        t.KnownControllingOrderId.Should().Be("o1");
    }

    [Fact]
    public async Task RevealOwner_returns_false_for_unknown_id()
    {
        await SeedAsync();
        (await CreateService().RevealOwnerAsync("nope")).Should().BeFalse();
    }

    [Fact]
    public async Task Saving_a_stale_copy_keeps_the_revealed_owner()
    {
        await SeedAsync();
        var svc = CreateService();
        var copyA = await svc.LoadCampaignAsync();

        await svc.RevealOwnerAsync("t1");

        copyA.MapNodes.OfType<Territory>().Single().Name = "Renamed";
        await svc.SaveCampaignAsync(copyA);

        var t = await ReloadAsync();
        t.Name.Should().Be("Renamed");
        t.OwnerKnown.Should().BeTrue();
        t.KnownControllingPlayerId.Should().Be("p2");
        t.KnownControllingOrderId.Should().Be("o1");
    }

    [Fact]
    public async Task Saving_does_not_write_snapshot_fields_from_the_caller()
    {
        await SeedAsync();
        var svc = CreateService();
        var copy = await svc.LoadCampaignAsync();

        var t = copy.MapNodes.OfType<Territory>().Single();
        t.OwnerKnown = true;
        t.KnownControllingPlayerId = "p1";
        await svc.SaveCampaignAsync(copy);

        var stored = await ReloadAsync();
        stored.OwnerKnown.Should().BeFalse();
        stored.KnownControllingPlayerId.Should().BeNull();
    }

    [Fact]
    public async Task Writes_notify_with_the_campaign_id()
    {
        var id = await SeedAsync();
        var notifier = new CampaignChangeNotifier();
        var seen = new List<int>();
        notifier.Changed += seen.Add;
        var svc = CreateService(notifier);

        var copy = await svc.LoadCampaignAsync();
        await svc.SaveCampaignAsync(copy);
        seen.Should().Equal(id);

        await svc.RevealOwnerAsync("t1");
        seen.Should().Equal(id, id);
    }
}
