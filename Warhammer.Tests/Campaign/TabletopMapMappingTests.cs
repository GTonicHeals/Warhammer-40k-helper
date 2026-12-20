using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Warhammer.Data;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Tests.TestInfrastructure;

namespace Warhammer.Tests.Campaign;

public class TabletopMapMappingTests : SqliteTestBase
{
    private async Task<int> NewCampaignAsync()
    {
        await using var ctx = CreateContext();
        var c = new Warhammer.Models.Campaign.Campaign();
        ctx.Campaigns.Add(c);
        await ctx.SaveChangesAsync();
        return c.Id;
    }

    private async Task RunBackfillAsync()
    {
        await using var ctx = CreateContext();
        foreach (var sql in TabletopMapBackfill.Sql)
            await ctx.Database.ExecuteSqlRawAsync(sql);
    }

    private static OrderOfBattle Army(int campaignId, string id, string playerId, bool gm) =>
        new() { Id = id, CampaignId = campaignId, PlayerId = playerId, IsGmArmy = gm };

    [Fact]
    public async Task Territory_holder_and_snapshot_round_trip()
    {
        var cid = await NewCampaignAsync();
        await using (var ctx = CreateContext())
        {
            ctx.Nodes.Add(new Territory
            {
                Id = "t1", CampaignId = cid, ControllingOrderId = "o1", OwnerKnown = true,
                KnownControllingPlayerId = "p2", KnownControllingOrderId = "o1"
            });
            await ctx.SaveChangesAsync();
        }
        await using var read = CreateContext();
        var t = (Territory)await read.Nodes.SingleAsync(n => n.Id == "t1");
        t.ControllingOrderId.Should().Be("o1");
        t.OwnerKnown.Should().BeTrue();
        t.KnownControllingPlayerId.Should().Be("p2");
        t.KnownControllingOrderId.Should().Be("o1");
    }

    [Fact]
    public async Task Expedition_round_trips_and_defaults_to_crisis()
    {
        var cid = await NewCampaignAsync();
        await using (var ctx = CreateContext())
        {
            ctx.Expeditions.Add(new Expedition { CampaignId = cid });
            await ctx.SaveChangesAsync();
        }
        await using var read = CreateContext();
        var e = await read.Expeditions.SingleAsync();
        e.TokenPresetId.Should().Be("crisis");
        e.PartyOrderId.Should().BeNull();
        e.PartyTerritoryId.Should().BeNull();
        e.TokenImage.Should().BeNull();
    }

    [Fact]
    public async Task Deleting_a_campaign_deletes_its_expedition()
    {
        var cid = await NewCampaignAsync();
        await using (var ctx = CreateContext())
        {
            ctx.Expeditions.Add(new Expedition { CampaignId = cid });
            await ctx.SaveChangesAsync();
        }
        await using (var ctx = CreateContext())
        {
            ctx.Campaigns.Remove(await ctx.Campaigns.SingleAsync(c => c.Id == cid));
            await ctx.SaveChangesAsync();
        }
        await using var read = CreateContext();
        (await read.Expeditions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Backfill_gives_gm_seat_territories_the_only_gm_army()
    {
        var a = await NewCampaignAsync();
        var b = await NewCampaignAsync();
        await using (var ctx = CreateContext())
        {
            ctx.OrdersOfBattle.AddRange(
                Army(a, "a-gm", "p2", true), Army(a, "a-p1", "p1", false),
                Army(b, "b-gm1", "p2", true), Army(b, "b-gm2", "p2", true));
            ctx.Nodes.AddRange(
                new Territory { Id = "ta", CampaignId = a, ControllingPlayerId = "p2" },
                new Territory { Id = "ta-p1", CampaignId = a, ControllingPlayerId = "p1" },
                new Territory { Id = "tb", CampaignId = b, ControllingPlayerId = "p2" });
            await ctx.SaveChangesAsync();
        }

        await RunBackfillAsync();

        await using var read = CreateContext();
        var ts = (await read.Nodes.OfType<Territory>().ToListAsync()).ToDictionary(t => t.Id);
        ts["ta"].ControllingOrderId.Should().Be("a-gm");
        ts["ta-p1"].ControllingOrderId.Should().BeNull();
        ts["tb"].ControllingOrderId.Should().BeNull();
    }

    [Fact]
    public async Task Backfill_lets_the_player_keep_what_they_have_seen()
    {
        var a = await NewCampaignAsync();
        await using (var ctx = CreateContext())
        {
            ctx.OrdersOfBattle.Add(Army(a, "a-gm", "p2", true));
            ctx.Nodes.AddRange(
                new Territory { Id = "pub", CampaignId = a, ControllingPlayerId = "p2", IsPublic = true },
                new Territory { Id = "hid", CampaignId = a, ControllingPlayerId = "p2", IsPublic = false });
            await ctx.SaveChangesAsync();
        }

        await RunBackfillAsync();

        await using var read = CreateContext();
        var ts = (await read.Nodes.OfType<Territory>().ToListAsync()).ToDictionary(t => t.Id);
        ts["pub"].OwnerKnown.Should().BeTrue();
        ts["pub"].KnownControllingPlayerId.Should().Be("p2");
        ts["pub"].KnownControllingOrderId.Should().Be("a-gm");
        ts["hid"].OwnerKnown.Should().BeFalse();
        ts["hid"].KnownControllingPlayerId.Should().BeNull();
        ts["hid"].KnownControllingOrderId.Should().BeNull();
    }

    [Fact]
    public async Task Backfill_turns_a_null_OwnerKnown_into_false_so_old_rows_load()
    {
        var a = await NewCampaignAsync();
        await using (var ctx = CreateContext())
        {
            ctx.Nodes.AddRange(
                new Territory { Id = "pub", CampaignId = a, IsPublic = true },
                new Territory { Id = "hid", CampaignId = a, IsPublic = false });
            await ctx.SaveChangesAsync();
            await ctx.Database.ExecuteSqlRawAsync("UPDATE Nodes SET OwnerKnown = NULL");
        }

        await RunBackfillAsync();

        await using var read = CreateContext();
        var ts = (await read.Nodes.OfType<Territory>().ToListAsync()).ToDictionary(t => t.Id);
        ts["hid"].OwnerKnown.Should().BeFalse();
        ts["pub"].OwnerKnown.Should().BeTrue();
    }
}
