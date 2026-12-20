using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Services;
using Warhammer.Tests.TestInfrastructure;
using CampaignEntity = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Campaign;

public class ExpeditionServiceTests : SqliteTestBase
{
    private ExpeditionService CreateService(CampaignChangeNotifier? notifier = null)
    {
        var factory = CreateFactory();
        var campaigns = new CampaignManagerService(factory, NullLogger<CampaignManagerService>.Instance, notifier);
        return new ExpeditionService(factory, campaigns, notifier);
    }

    private async Task<int> SeedAsync(params (string id, bool gm)[] armies)
    {
        await using var ctx = CreateContext();
        var c = new CampaignEntity
        {
            CampaignName = "Seeded",
            MapNodes =
            {
                new Territory { Id = "pub", Name = "Visible", IsPublic = true },
                new Territory { Id = "hid", Name = "Hidden", IsPublic = false, ControllingPlayerId = "p1", ControllingOrderId = "o1" },
                new CampaignEvent { Id = "evt", Name = "Event" }
            }
        };
        ctx.Campaigns.Add(c);
        await ctx.SaveChangesAsync();
        foreach (var (id, gm) in armies)
            ctx.OrdersOfBattle.Add(new OrderOfBattle { Id = id, CampaignId = c.Id, IsGmArmy = gm, PlayerId = gm ? "" : "p1" });
        await ctx.SaveChangesAsync();
        return c.Id;
    }

    private async Task<Expedition> ReloadAsync()
    {
        await using var ctx = CreateContext();
        return await ctx.Expeditions.AsNoTracking().SingleAsync();
    }

    private async Task<Territory> TerritoryAsync(string id)
    {
        await using var ctx = CreateContext();
        return await ctx.Nodes.OfType<Territory>().AsNoTracking().SingleAsync(t => t.Id == id);
    }

    [Fact]
    public async Task Get_creates_the_row_with_the_only_player_army_as_party()
    {
        var id = await SeedAsync(("a1", false), ("g1", true));
        var e = await CreateService().GetAsync();
        e.CampaignId.Should().Be(id);
        e.PartyOrderId.Should().Be("a1");
        (await ReloadAsync()).PartyOrderId.Should().Be("a1");
        (await CreateService().GetPartyArmyAsync())!.Id.Should().Be("a1");
    }

    [Fact]
    public async Task Get_leaves_party_unset_when_there_are_several_player_armies()
    {
        await SeedAsync(("a1", false), ("a2", false));
        var svc = CreateService();
        (await svc.GetAsync()).PartyOrderId.Should().BeNull();
        (await svc.GetPartyArmyAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Get_leaves_party_unset_when_there_is_no_player_army()
    {
        await SeedAsync(("g1", true));
        (await CreateService().GetAsync()).PartyOrderId.Should().BeNull();
    }

    [Fact]
    public async Task SetPartyArmy_rejects_a_gm_army()
    {
        await SeedAsync(("a1", false), ("a2", false), ("g1", true));
        var svc = CreateService();
        await svc.Invoking(s => s.SetPartyArmyAsync("g1")).Should().ThrowAsync<InvalidOperationException>();
        await svc.Invoking(s => s.SetPartyArmyAsync("nope")).Should().ThrowAsync<InvalidOperationException>();
        await svc.SetPartyArmyAsync("a2");
        (await ReloadAsync()).PartyOrderId.Should().Be("a2");
        await svc.SetPartyArmyAsync(null);
        (await ReloadAsync()).PartyOrderId.Should().BeNull();
    }

    [Fact]
    public async Task MoveParty_to_a_visible_territory_moves_it()
    {
        await SeedAsync(("a1", false));
        (await CreateService().MovePartyAsync("pub")).Should().BeTrue();
        (await ReloadAsync()).PartyTerritoryId.Should().Be("pub");
    }

    [Fact]
    public async Task MoveParty_to_a_hidden_territory_without_reveal_changes_nothing()
    {
        await SeedAsync(("a1", false));
        var svc = CreateService();
        await svc.MovePartyAsync("pub");
        (await svc.MovePartyAsync("hid")).Should().BeFalse();
        (await ReloadAsync()).PartyTerritoryId.Should().Be("pub");
        (await TerritoryAsync("hid")).IsPublic.Should().BeFalse();
    }

    [Fact]
    public async Task MoveParty_with_reveal_reveals_then_moves()
    {
        await SeedAsync(("a1", false));
        (await CreateService().MovePartyAsync("hid", revealIfHidden: true)).Should().BeTrue();
        (await ReloadAsync()).PartyTerritoryId.Should().Be("hid");
        var t = await TerritoryAsync("hid");
        t.IsPublic.Should().BeTrue();
        t.OwnerKnown.Should().BeFalse();
    }

    [Fact]
    public async Task MoveParty_rejects_an_event_node()
    {
        await SeedAsync(("a1", false));
        var svc = CreateService();
        await svc.Invoking(s => s.MovePartyAsync("evt")).Should().ThrowAsync<InvalidOperationException>();
        await svc.Invoking(s => s.MovePartyAsync("nope")).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task SetTokenImage_rejects_non_images_and_oversized_data()
    {
        await SeedAsync(("a1", false));
        var svc = CreateService();
        await svc.SetTokenImageAsync("data:image/jpeg;base64,AAA");
        await svc.Invoking(s => s.SetTokenImageAsync("data:text/plain;base64,AAA")).Should().ThrowAsync<InvalidOperationException>();
        await svc.Invoking(s => s.SetTokenImageAsync("data:image/jpeg;base64," + new string('A', 200_001)))
            .Should().ThrowAsync<InvalidOperationException>();
        (await ReloadAsync()).TokenImage.Should().Be("data:image/jpeg;base64,AAA");
    }

    [Theory]
    [InlineData("data:image/svg+xml;base64,PHN2Zz48L3N2Zz4=")]
    [InlineData("data:image/svg+xml,<svg onload=alert(1)></svg>")]
    [InlineData("data:image/jpeg,AAAA")]
    [InlineData("data:image/jpeg;base64,AAAA\")")]
    [InlineData("data:image/jpeg;base64,AA'AA")]
    [InlineData("data:image/jpeg;base64,AAAA);background:url(x")]
    [InlineData("data:image/jpeg;base64,")]
    public async Task SetTokenImage_accepts_only_a_base64_jpeg_data_url(string bad)
    {
        await SeedAsync(("a1", false));
        var svc = CreateService();
        const string good = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQ+/==";
        await svc.SetTokenImageAsync(good);
        (await ReloadAsync()).TokenImage.Should().Be(good);

        await svc.Invoking(s => s.SetTokenImageAsync(bad)).Should().ThrowAsync<InvalidOperationException>();
        (await ReloadAsync()).TokenImage.Should().Be(good, "a refused value keeps the one already there");
    }

    [Fact]
    public async Task SetTokenPreset_clears_an_uploaded_image()
    {
        await SeedAsync(("a1", false));
        var svc = CreateService();
        await svc.SetTokenImageAsync("data:image/jpeg;base64,AAA");
        await svc.Invoking(s => s.SetTokenPresetAsync("bogus")).Should().ThrowAsync<InvalidOperationException>();
        await svc.SetTokenPresetAsync("commander");
        var e = await ReloadAsync();
        e.TokenPresetId.Should().Be("commander");
        e.TokenImage.Should().BeNull();
    }

    [Fact]
    public async Task Writes_notify_with_the_campaign_id()
    {
        var id = await SeedAsync(("a1", false), ("a2", false));
        var notifier = new CampaignChangeNotifier();
        var seen = new List<int>();
        notifier.Changed += seen.Add;
        var svc = CreateService(notifier);

        await svc.SetPartyArmyAsync("a1");
        await svc.MovePartyAsync("pub");
        await svc.SetTokenPresetAsync("stealth");
        await svc.SetTokenImageAsync("data:image/jpeg;base64,AAA");
        seen.Should().Equal(id, id, id, id);
    }

    [Fact]
    public void TokenUrl_prefers_the_upload_then_the_preset()
    {
        ExpeditionService.TokenUrl(new Expedition { TokenImage = "data:image/png;base64,AA", TokenPresetId = "commander" })
            .Should().Be("data:image/png;base64,AA");
        ExpeditionService.TokenUrl(new Expedition { TokenPresetId = "commander" }).Should().Be("img/tokens/commander.jpg");
        ExpeditionService.TokenUrl(new Expedition { TokenPresetId = "gone" }).Should().Be("img/tokens/crisis.jpg");
    }

    [Fact]
    public async Task Concurrent_first_loads_all_succeed_and_leave_one_row()
    {
        await SeedAsync(("a1", false));
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CreateService().GetAsync()));
        results.Should().OnlyContain(e => e.PartyOrderId == "a1");
        await using var ctx = CreateContext();
        (await ctx.Expeditions.CountAsync()).Should().Be(1);
    }
}
