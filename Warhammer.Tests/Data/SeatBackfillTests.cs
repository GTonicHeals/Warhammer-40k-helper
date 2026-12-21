using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Warhammer.Data;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Tests.TestInfrastructure;
using CampaignEntity = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Data;

public class SeatBackfillTests : SqliteTestBase
{
    private async Task<int> SeedAsync(params OrderOfBattle[] armies)
    {
        await using var ctx = CreateContext();
        var c = new CampaignEntity
        {
            CampaignName = "Legacy",
            Players = { new CampaignPlayer { Id = "p1", Name = "Player 1" }, new CampaignPlayer { Id = "p2", Name = "Player 2" } },
        };
        ctx.Campaigns.Add(c);
        await ctx.SaveChangesAsync();
        foreach (var a in armies) a.CampaignId = c.Id;
        ctx.OrdersOfBattle.AddRange(armies);
        await ctx.SaveChangesAsync();
        return c.Id;
    }

    private async Task<int> RunAsync()
    {
        await using var ctx = CreateContext();
        return await SeatBackfill.RunAsync(ctx);
    }

    private async Task<string?> SeatOf(string id)
    {
        await using var ctx = CreateContext();
        return (await ctx.OrdersOfBattle.SingleAsync(o => o.Id == id)).SeatId;
    }

    [Fact]
    public async Task Seats_the_player_army_whose_sheet_matches_a_seat()
    {
        await SeedAsync(new OrderOfBattle { Id = "A", PlayerId = "p1" }, new OrderOfBattle { Id = "B", PlayerId = "p2" });

        (await RunAsync()).Should().Be(2);

        (await SeatOf("A")).Should().Be("p1");
        (await SeatOf("B")).Should().Be("p2");
    }

    [Fact]
    public async Task Two_player_armies_on_one_sheet_only_the_oldest_is_seated()
    {
        await SeedAsync(
            new OrderOfBattle { Id = "A2", PlayerId = "p1", CreatedUtc = new DateTime(2026, 2, 1) },
            new OrderOfBattle { Id = "A", PlayerId = "p1", CreatedUtc = new DateTime(2026, 1, 1) });

        await RunAsync();

        (await SeatOf("A")).Should().Be("p1");
        (await SeatOf("A2")).Should().BeNull();
    }

    [Fact]
    public async Task Gm_army_is_never_seated()
    {
        await SeedAsync(new OrderOfBattle { Id = "G", PlayerId = "p2", IsGmArmy = true });

        (await RunAsync()).Should().Be(0);

        (await SeatOf("G")).Should().BeNull();
    }

    [Fact]
    public async Task Second_run_changes_nothing()
    {
        await SeedAsync(new OrderOfBattle { Id = "A", PlayerId = "p1" }, new OrderOfBattle { Id = "A2", PlayerId = "p1" });
        await RunAsync();

        (await RunAsync()).Should().Be(0);
    }

    [Fact]
    public void SideKey_falls_back_to_sheet()
    {
        new OrderOfBattle { PlayerId = "p3" }.SideKey.Should().Be("p3");
        new OrderOfBattle { PlayerId = "p3", SeatId = "s1" }.SideKey.Should().Be("s1");
    }
}
