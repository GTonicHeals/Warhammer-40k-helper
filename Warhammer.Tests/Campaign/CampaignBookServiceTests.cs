using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Services;
using Warhammer.Tests.TestInfrastructure;
using CampaignEntity = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Campaign;

public class CampaignBookServiceTests : SqliteTestBase
{
    private CampaignManagerService Mgr() => new(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
    private CampaignBookService Book() => new(CreateFactory(), Mgr(), NullLogger<CampaignBookService>.Instance);

    // A campaign that has been played: stats, captures, reveals, a battle, a levelled-up unit.
    internal static async Task<int> SeedPlayedAsync(Func<Warhammer.Data.AppDbContext> h, string extraLink = "")
    {
        await using var ctx = h();
        var t1 = new Territory { Id = "t1", Name = "Gallow's Ford", ControllingPlayerId = "p1", ConnectedNodeIds = { "t2" } };
        var t2 = new Territory { Id = "t2", Name = "Hydro-Dam", ControllingPlayerId = "p2", ConnectedNodeIds = { "t1" } };
        if (extraLink != "") t2.ConnectedNodeIds.Add(extraLink);
        var c = new CampaignEntity
        {
            CampaignName = "Phil", RequisitionsSeeded = true,
            Requisitions = { new Requisition { Id = "r1", Name = "Repair", Cost = 1 } },
            Players =
            {
                new CampaignPlayer { Id = "p1", Name = "Will", Wins = 2, Losses = 1, VictoryPoints = 9, CampaignPoints = 3 },
                new CampaignPlayer { Id = "p2", Name = "Phil", Wins = 1, Losses = 2, VictoryPoints = 4, CampaignPoints = 1 },
            },
            MapNodes =
            {
                t1, t2,
                new CampaignEvent { Id = "e1", Name = "Ambush", SecretEventText = "Orks in the reeds",
                                    IsEventRevealed = true, AttachedToNodeId = "t1" },
            },
            GmNotebook = { new GmNote { Id = "n1", Title = "Arc", Content = "Ten against the storm",
                                        IsPublic = true, RevealedAt = DateTime.UtcNow, NodeId = "t2" } },
            BattleHistory = { new BattleRecord { MissionName = "Take and Hold", WinnerPlayerId = "p1" } },
        };
        ctx.Campaigns.Add(c);
        await ctx.SaveChangesAsync();
        ctx.OrdersOfBattle.AddRange(
            new OrderOfBattle
            {
                Id = "gm", CampaignId = c.Id, ArmyName = "Ironstorm", Faction = "Ultramarines", PlayerId = "p2",
                IsGmArmy = true, RequisitionPoints = 8,
                RequisitionLog = { new RequisitionPurchase { Name = "Repair", Cost = 1, DateUtc = DateTime.UtcNow } },
                Units =
                {
                    new CrusadeUnitCard
                    {
                        Id = "u1", UnitName = "Captain", Xp = 12, BattlesPlayed = 3, BattlesSurvived = 2, UnitsDestroyed = 4,
                        ModelsLost = 1, WoundsLost = 2, LegendaryVeteransUsed = true,
                        BattleHonours = { new AppliedTrait { Name = "Hero" } },
                        BattleScars = { new AppliedTrait { Name = "Limp" } },
                    },
                },
            },
            new OrderOfBattle { Id = "pl", CampaignId = c.Id, ArmyName = "Phil's army", Faction = "T'au", PlayerId = "p1" });
        await ctx.SaveChangesAsync();
        return c.Id;
    }


    private Task<int> SeedAsync(string extraLink = "") => SeedPlayedAsync(CreateContext, extraLink);

    private async Task<BookEntry> ShelveAndLoadAsync(int src, string[]? kept = null, bool clear = false)
    {
        var id = await Book().ShelveAsync(src, "Arc I", "Ten against the storm", kept ?? ["gm"], clear);
        return (await Book().LoadAsync(id))!;
    }

    [Fact]
    public async Task Shelve_copies_setup_and_cleans_play_state()
    {
        var entry = await ShelveAndLoadAsync(await SeedAsync());
        var c = entry.Campaign;

        c.IsBookEntry.Should().BeTrue();
        c.CampaignName.Should().Be("Arc I");
        c.BookBlurb.Should().Be("Ten against the storm");
        c.LastOpenedUtc.Should().BeNull();

        var t = c.MapNodes.OfType<Territory>().ToDictionary(n => n.Name);
        t.Should().HaveCount(2);
        var ev = c.MapNodes.OfType<CampaignEvent>().Single();
        c.MapNodes.Select(n => n.Id).Should().NotIntersectWith(["t1", "t2", "e1"]);
        t["Gallow's Ford"].ConnectedNodeIds.Should().Equal(t["Hydro-Dam"].Id);
        t["Hydro-Dam"].ConnectedNodeIds.Should().Equal(t["Gallow's Ford"].Id);
        ev.AttachedToNodeId.Should().Be(t["Gallow's Ford"].Id);
        ev.IsEventRevealed.Should().BeFalse();
        ev.SecretEventText.Should().Be("Orks in the reeds");

        var note = c.GmNotebook.Single();
        note.IsPublic.Should().BeFalse();
        note.RevealedAt.Should().BeNull();
        note.NodeId.Should().Be(t["Hydro-Dam"].Id);
        note.Id.Should().NotBe("n1");

        c.Players.OrderBy(p => p.Id).Select(p => (p.Id, p.Name, p.Wins, p.Losses, p.VictoryPoints, p.CampaignPoints))
            .Should().Equal(("p1", "Player 1", 0, 0, 0, 0), ("p2", "Player 2", 0, 0, 0, 0));
        c.BattleHistory.Should().BeEmpty();
        c.Requisitions.Select(r => (r.Id, r.Name, r.Cost)).Should().Equal(("r1", "Repair", 1));
        c.RequisitionsSeeded.Should().BeTrue();

        var army = entry.Armies.Should().ContainSingle().Subject;
        army.Id.Should().NotBe("gm");
        army.ArmyName.Should().Be("Ironstorm");
        army.RequisitionLog.Should().BeEmpty();
        army.RequisitionPoints.Should().Be(8);
        var u = army.Units.Should().ContainSingle().Subject;
        u.Id.Should().NotBe("u1");
        (u.Xp, u.BattlesPlayed, u.BattlesSurvived, u.UnitsDestroyed, u.ModelsLost, u.WoundsLost)
            .Should().Be((0, 0, 0, 0, 0, 0));
        u.LegendaryVeteransUsed.Should().BeFalse();
        u.BattleHonours.Should().BeEmpty();
        u.BattleScars.Should().BeEmpty();

        t["Gallow's Ford"].ControllingPlayerId.Should().Be("p1");
        t["Hydro-Dam"].ControllingPlayerId.Should().Be("p2");
    }

    [Fact]
    public async Task Shelve_can_clear_territory_control()
    {
        var entry = await ShelveAndLoadAsync(await SeedAsync(), clear: true);

        entry.Campaign.MapNodes.OfType<Territory>().Should().OnlyContain(t => t.ControllingPlayerId == null);
    }

    private async Task SetHoldersAsync(int src)
    {
        await using var ctx = CreateContext();
        var t1 = (Territory)await ctx.Set<Node>().SingleAsync(n => n.CampaignId == src && n.Id == "t1");
        var t2 = (Territory)await ctx.Set<Node>().SingleAsync(n => n.CampaignId == src && n.Id == "t2");
        t1.ControllingOrderId = "gm"; t1.ControllingPlayerId = "p2";
        t2.ControllingOrderId = "pl"; t2.ControllingPlayerId = "p1";
        foreach (var t in new[] { t1, t2 })
        {
            t.OwnerKnown = true; t.KnownControllingPlayerId = "p1"; t.KnownControllingOrderId = "pl";
        }
        ctx.Expeditions.Add(new Expedition { CampaignId = src, PartyOrderId = "pl", PartyTerritoryId = "t1" });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Copy_remaps_the_holder_to_the_kept_army()
    {
        var src = await SeedAsync();
        await SetHoldersAsync(src);
        var entry = await ShelveAndLoadAsync(src);

        var t = entry.Campaign.MapNodes.OfType<Territory>().Single(x => x.Name == "Gallow's Ford");
        t.ControllingOrderId.Should().Be(entry.Armies.Single().Id).And.NotBe("gm");
        t.ControllingPlayerId.Should().Be("p2");
    }

    [Fact]
    public async Task Copy_clears_a_holder_whose_army_is_not_kept()
    {
        var src = await SeedAsync();
        await SetHoldersAsync(src);
        var entry = await ShelveAndLoadAsync(src);

        var t = entry.Campaign.MapNodes.OfType<Territory>().Single(x => x.Name == "Hydro-Dam");
        t.ControllingOrderId.Should().BeNull();
        t.ControllingPlayerId.Should().BeNull();
    }

    [Fact]
    public async Task Copy_resets_revealed_owners_and_has_no_expedition()
    {
        var src = await SeedAsync();
        await SetHoldersAsync(src);
        var entry = await ShelveAndLoadAsync(src);

        entry.Campaign.MapNodes.OfType<Territory>().Should().OnlyContain(t =>
            !t.OwnerKnown && t.KnownControllingPlayerId == null && t.KnownControllingOrderId == null);
        await using var ctx = CreateContext();
        (await ctx.Expeditions.AnyAsync(e => e.CampaignId == entry.Campaign.Id)).Should().BeFalse();
        (await ctx.Expeditions.AnyAsync(e => e.CampaignId == src)).Should().BeTrue();
    }

    [Fact]
    public async Task Clearing_territory_control_also_clears_the_holder_army()
    {
        var src = await SeedAsync();
        await SetHoldersAsync(src);
        var entry = await ShelveAndLoadAsync(src, clear: true);

        entry.Campaign.MapNodes.OfType<Territory>().Should()
            .OnlyContain(t => t.ControllingPlayerId == null && t.ControllingOrderId == null);
    }

    [Fact]
    public async Task Shelving_leaves_the_source_untouched()
    {
        var src = await SeedAsync();
        await ShelveAndLoadAsync(src, clear: true);

        await using var ctx = CreateContext();
        var c = await ctx.Campaigns.Include(x => x.Players).Include(x => x.MapNodes).Include(x => x.GmNotebook)
            .Include(x => x.BattleHistory).SingleAsync(x => x.Id == src);
        c.IsBookEntry.Should().BeFalse();
        c.Players.Single(p => p.Id == "p1").Should().Match<CampaignPlayer>(p => p.Name == "Will" && p.Wins == 2);
        c.MapNodes.OfType<Territory>().Single(t => t.Id == "t1").ControllingPlayerId.Should().Be("p1");
        c.MapNodes.OfType<CampaignEvent>().Single().IsEventRevealed.Should().BeTrue();
        c.GmNotebook.Single().IsPublic.Should().BeTrue();
        c.BattleHistory.Should().HaveCount(1);
        (await ctx.OrdersOfBattle.CountAsync(o => o.CampaignId == src)).Should().Be(2);
        (await ctx.CrusadeUnitCards.SingleAsync(u => u.Id == "u1")).Xp.Should().Be(12);
    }

    [Fact]
    public async Task Shelving_the_current_campaign_keeps_it_current()
    {
        var src = await SeedAsync();
        await Mgr().SwitchToAsync(src);

        await ShelveAndLoadAsync(src);

        (await Mgr().GetCurrentCampaignIdAsync()).Should().Be(src);
    }

    [Fact]
    public async Task Dangling_links_are_copied_unchanged()
    {
        var entry = await ShelveAndLoadAsync(await SeedAsync(extraLink: "ghost"));

        entry.Campaign.MapNodes.Single(n => n.Name == "Hydro-Dam").ConnectedNodeIds.Should().Contain("ghost");
    }

    [Fact]
    public async Task Shelving_with_no_armies_kept_copies_none()
    {
        var entry = await ShelveAndLoadAsync(await SeedAsync(), kept: []);

        entry.Armies.Should().BeEmpty();
        entry.Campaign.MapNodes.Should().HaveCount(3);
    }

    [Fact]
    public async Task Blank_shelf_name_uses_the_source_name()
    {
        var id = await Book().ShelveAsync(await SeedAsync(), "  ", "", ["gm"], false);

        (await Book().LoadAsync(id))!.Campaign.CampaignName.Should().Be("Phil");
    }

    [Fact]
    public async Task List_summarises_entries()
    {
        var src = await SeedAsync();
        await Book().ShelveAsync(src, "Arc I", "\n  Ten against the storm\nmore", ["gm"], false);

        var list = await Book().ListAsync();

        list.Should().ContainSingle().Which.Should().Match<BookEntrySummary>(s =>
            s.Name == "Arc I" && s.BlurbFirstLine == "Ten against the storm" && s.TerritoryCount == 2 && s.ArmyCount == 1);
    }

    [Fact]
    public async Task Load_returns_null_for_live_campaign()
    {
        var src = await SeedAsync();

        (await Book().LoadAsync(src)).Should().BeNull();
        (await Book().LoadAsync(99999)).Should().BeNull();
    }

    [Fact]
    public async Task SetBlurb_updates_entry()
    {
        var id = await Book().ShelveAsync(await SeedAsync(), "Arc I", "", ["gm"], false);

        await Book().SetBlurbAsync(id, "  Back cover  ");

        (await Book().LoadAsync(id))!.Campaign.BookBlurb.Should().Be("Back cover");
    }

    [Fact]
    public async Task StartRun_creates_current_live_copy()
    {
        var id = await Book().ShelveAsync(await SeedAsync(), "Arc I", "Blurb", ["gm"], false);
        var entryNodes = (await Book().LoadAsync(id))!.Campaign.MapNodes.Select(n => n.Id).ToList();

        var run = await Book().StartRunAsync(id, "Run 2");

        run.IsBookEntry.Should().BeFalse();
        run.CampaignName.Should().Be("Run 2");
        run.BookBlurb.Should().BeEmpty();
        (await Mgr().GetCurrentCampaignIdAsync()).Should().Be(run.Id);
        run.MapNodes.Select(n => n.Id).Should().NotIntersectWith(entryNodes);
        await using var ctx = CreateContext();
        (await ctx.OrdersOfBattle.CountAsync(o => o.CampaignId == run.Id)).Should().Be(1);
    }

    [Fact]
    public async Task StartRun_with_blank_name_uses_entry_name()
    {
        var id = await Book().ShelveAsync(await SeedAsync(), "Arc I", "", ["gm"], false);

        (await Book().StartRunAsync(id, "")).CampaignName.Should().Be("Arc I");
    }

    [Fact]
    public async Task StartRun_rejects_live_campaign_id()
    {
        var src = await SeedAsync();

        await Book().Invoking(b => b.StartRunAsync(src, "x")).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Runs_are_independent_of_the_entry_and_each_other()
    {
        var id = await Book().ShelveAsync(await SeedAsync(), "Arc I", "", ["gm"], false);
        var run1 = await Book().StartRunAsync(id, "R1");
        var run2 = await Book().StartRunAsync(id, "R2");

        await using (var ctx = CreateContext())
        {
            var t = await ctx.Nodes.OfType<Territory>().SingleAsync(n => n.CampaignId == run1.Id && n.Name == "Hydro-Dam");
            t.ControllingPlayerId = "p1";
            await ctx.SaveChangesAsync();
        }

        (await Book().LoadAsync(id))!.Campaign.MapNodes.OfType<Territory>().Single(n => n.Name == "Hydro-Dam")
            .ControllingPlayerId.Should().Be("p2");
        await using var check = CreateContext();
        (await check.Nodes.OfType<Territory>().SingleAsync(n => n.CampaignId == run2.Id && n.Name == "Hydro-Dam"))
            .ControllingPlayerId.Should().Be("p2");
    }

    [Fact]
    public async Task Starting_a_run_keeps_grants_and_source_rosters()
    {
        var src = await SeedAsync();
        await using (var ctx = CreateContext())
        {
            var gm = await ctx.OrdersOfBattle.Include(o => o.Units).SingleAsync(o => o.Id == "gm");
            gm.AvailableUnits = [new GrantedUnit { RosterId = "p3", DatasheetName = "Intercessor Squad", Points = 80, Note = "Vey" }];
            gm.Units.Single().SourceRosterId = "p3";
            await ctx.SaveChangesAsync();
        }
        var id = await Book().ShelveAsync(src, "Arc I", "", ["gm"], false);

        var run = await Book().StartRunAsync(id, "Run");

        await using var check = CreateContext();
        var army = await check.OrdersOfBattle.Include(o => o.Units).SingleAsync(o => o.CampaignId == run.Id);
        army.AvailableUnits.Should().ContainSingle(g => g.RosterId == "p3" && g.DatasheetName == "Intercessor Squad" && g.Points == 80 && g.Note == "Vey");
        army.Units.Single().SourceRosterId.Should().Be("p3");
    }
}
