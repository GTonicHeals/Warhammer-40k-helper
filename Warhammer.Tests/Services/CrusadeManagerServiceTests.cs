using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Models.Crusade;
using Warhammer.Services.Crusade;
using Warhammer.Tests.TestInfrastructure;

namespace Warhammer.Tests.Services;

public class CrusadeManagerServiceTests : SqliteTestBase
{
    private CrusadeManagerService Svc() => new(CreateFactory(),
        new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance),
        NullLogger<CrusadeManagerService>.Instance);

    [Fact]
    public async Task Save_inserts_and_assigns_campaign_id()
    {
        var svc = Svc();
        var o = new OrderOfBattle { ArmyName = "A", PlayerId = "p1" };
        await svc.SaveCrusadeAsync(o);
        o.CampaignId.Should().BePositive();
        (await svc.LoadAllCrusadesAsync()).Should().ContainSingle(x => x.Id == o.Id);
    }

    [Fact]
    public async Task Load_returns_only_current_campaigns_orders()
    {
        var campaigns = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        var svc = new CrusadeManagerService(CreateFactory(), campaigns, NullLogger<CrusadeManagerService>.Instance);
        var first = await campaigns.LoadCampaignAsync();
        await svc.SaveCrusadeAsync(new OrderOfBattle { Id = "one", ArmyName = "First", PlayerId = "p1" });

        await campaigns.CreateCampaignAsync("Two");
        await svc.SaveCrusadeAsync(new OrderOfBattle { Id = "two", ArmyName = "Second", PlayerId = "p1" });

        (await svc.LoadAllCrusadesAsync()).Select(o => o.Id).Should().Equal("two");

        await campaigns.SwitchToAsync(first.Id);
        (await svc.LoadAllCrusadesAsync()).Select(o => o.Id).Should().Equal("one");
    }

    [Fact]
    public async Task Exists_sees_orders_in_other_campaigns()
    {
        var campaigns = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        var svc = new CrusadeManagerService(CreateFactory(), campaigns, NullLogger<CrusadeManagerService>.Instance);
        await svc.SaveCrusadeAsync(new OrderOfBattle { Id = "old", PlayerId = "p1" });
        await campaigns.CreateCampaignAsync("Two");

        (await svc.ExistsAsync("old")).Should().BeTrue();
        (await svc.ExistsAsync("nope")).Should().BeFalse();
    }

    [Fact]
    public async Task New_order_after_switch_joins_new_campaign()
    {
        var campaigns = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        var svc = new CrusadeManagerService(CreateFactory(), campaigns, NullLogger<CrusadeManagerService>.Instance);
        var first = await campaigns.LoadCampaignAsync();

        // Another service instance (another tab) switches; this one still holds the old campaign.
        var other = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        var second = await other.CreateCampaignAsync("Two");
        campaigns.Campaign!.Id.Should().Be(first.Id);

        var o = new OrderOfBattle { ArmyName = "A", PlayerId = "p1" };
        await svc.SaveCrusadeAsync(o);

        o.CampaignId.Should().Be(second.Id);
    }

    [Fact]
    public async Task Save_updates_scalars_and_reconciles_cards()
    {
        var svc = Svc();
        var o = new OrderOfBattle
        {
            ArmyName = "A", PlayerId = "p1",
            Units = { new CrusadeUnitCard { UnitName = "U1" }, new CrusadeUnitCard { UnitName = "U2" } }
        };
        await svc.SaveCrusadeAsync(o);
        o.ArmyName = "B";
        o.Units.RemoveAt(1);
        o.Units[0].Xp = 9;
        o.Units.Add(new CrusadeUnitCard { UnitName = "U3" });
        await svc.SaveCrusadeAsync(o);

        var loaded = (await Svc().LoadAllCrusadesAsync()).Single();
        loaded.ArmyName.Should().Be("B");
        loaded.Units.Select(u => u.UnitName).Should().BeEquivalentTo(new[] { "U1", "U3" });
        loaded.Units.Single(u => u.UnitName == "U1").Xp.Should().Be(9);
    }

    [Fact]
    public async Task Delete_removes_order_and_its_cards_only()
    {
        var svc = Svc();
        var a = new OrderOfBattle { ArmyName = "A", PlayerId = "p1", Units = { new CrusadeUnitCard { UnitName = "U" } } };
        var b = new OrderOfBattle { ArmyName = "B", PlayerId = "p2", Units = { new CrusadeUnitCard { UnitName = "V" } } };
        await svc.SaveCrusadeAsync(a);
        await svc.SaveCrusadeAsync(b);
        await svc.DeleteCrusadeAsync(a.Id);

        await using var ctx = CreateContext();
        (await ctx.OrdersOfBattle.CountAsync()).Should().Be(1);
        (await ctx.CrusadeUnitCards.CountAsync()).Should().Be(1);
        svc.Crusades.Should().ContainSingle(o => o.Id == b.Id);
    }

    [Fact]
    public async Task Save_raises_changed_event()
    {
        var svc = Svc();
        var raised = 0;
        svc.OnCrusadesChanged += () => raised++;
        await svc.SaveCrusadeAsync(new OrderOfBattle { ArmyName = "A" });
        raised.Should().Be(1);
    }

    [Fact]
    public async Task GetCrusade_reads_from_loaded_snapshot()
    {
        var o = new OrderOfBattle { ArmyName = "A" };
        await Svc().SaveCrusadeAsync(o);
        var svc = Svc();
        await svc.LoadAllCrusadesAsync();
        svc.GetCrusade(o.Id)!.ArmyName.Should().Be("A");
    }

    [Fact]
    public async Task Grants_and_source_roster_round_trip()
    {
        var o = new OrderOfBattle
        {
            ArmyName = "A", PlayerId = "p1",
            AvailableUnits = { new GrantedUnit { RosterId = "p3", DatasheetName = "Intercessor Squad", Points = 80, Note = "Came over with Vey" } },
            Units = { new CrusadeUnitCard { UnitName = "Intercessor Squad", SourceRosterId = "p3" } },
        };
        await Svc().SaveCrusadeAsync(o);

        var loaded = (await Svc().LoadAllCrusadesAsync()).Single(x => x.Id == o.Id);
        loaded.AvailableUnits.Should().ContainSingle();
        loaded.AvailableUnits[0].Should().BeEquivalentTo(o.AvailableUnits[0]);
        loaded.Units.Single().SourceRosterId.Should().Be("p3");
    }

    // The GM grants from another session while the player's page holds an older copy.
    private async Task GrantDirectlyAsync(string orderId, GrantedUnit grant)
    {
        await using var ctx = CreateContext();
        var row = await ctx.OrdersOfBattle.SingleAsync(o => o.Id == orderId);
        row.AvailableUnits = [.. row.AvailableUnits, grant];
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Saving_a_stale_copy_keeps_grants_made_elsewhere()
    {
        var player = Svc();
        await player.SaveCrusadeAsync(new OrderOfBattle { Id = "A", ArmyName = "Sept", PlayerId = "p1" });
        await player.LoadAllCrusadesAsync();
        var stale = player.GetCrusade("A")!;
        await GrantDirectlyAsync("A", new GrantedUnit { Id = "g1", RosterId = "p3", DatasheetName = "Intercessor Squad", Points = 80 });

        stale.ArmyName = "Sept of Kethra";
        await player.SaveCrusadeAsync(stale);

        var reloaded = (await Svc().LoadAllCrusadesAsync()).Single();
        reloaded.ArmyName.Should().Be("Sept of Kethra");
        reloaded.AvailableUnits.Should().ContainSingle(g => g.Id == "g1");
        stale.AvailableUnits.Should().ContainSingle(g => g.Id == "g1", "the page's copy picks up the stored grants");
    }

    [Fact]
    public async Task Changing_grants_works_on_the_stored_order_not_the_stale_copy()
    {
        var player = Svc();
        await player.SaveCrusadeAsync(new OrderOfBattle { Id = "A", ArmyName = "Sept", PlayerId = "p1",
            AvailableUnits = { new GrantedUnit { Id = "g1", RosterId = "p3", DatasheetName = "Intercessor Squad", Points = 80 } } });
        await player.LoadAllCrusadesAsync();
        var page = player.GetCrusade("A")!;
        await using (var ctx = CreateContext())
        {
            var row = await ctx.OrdersOfBattle.SingleAsync(o => o.Id == "A");
            row.AvailableUnits = [new GrantedUnit { Id = "g2", RosterId = "p3", DatasheetName = "Captain", Points = 80 }];
            await ctx.SaveChangesAsync();
        }

        var removed = await player.UpdateGrantsAsync("A", o => GrantRules.Remove(o, "g1"));

        removed.Should().BeFalse("g1 was already gone from the stored order");
        page.AvailableUnits.Select(g => g.Id).Should().Equal("g2");
        (await Svc().LoadAllCrusadesAsync()).Single().AvailableUnits.Select(g => g.Id).Should().Equal("g2");
    }

    [Fact]
    public async Task Buying_through_UpdateGrants_saves_the_card_and_shows_it_on_the_page()
    {
        var player = Svc();
        await player.SaveCrusadeAsync(new OrderOfBattle { Id = "A", ArmyName = "Sept", PlayerId = "p1",
            AvailableUnits = { new GrantedUnit { Id = "g1", RosterId = "p3", DatasheetName = "Intercessor Squad", Points = 80 } } });
        await player.LoadAllCrusadesAsync();
        var page = player.GetCrusade("A")!;

        var (outcome, card) = await player.UpdateGrantsAsync("A", o => GrantRules.Buy(o, "g1", new Warhammer.Models.Selection { Name = "Intercessor Squad" }));

        outcome.Should().Be(BuyOutcome.Bought);
        page.Units.Should().ContainSingle(u => u.Id == card!.Id);
        page.AvailableUnits.Should().BeEmpty();
        var stored = (await Svc().LoadAllCrusadesAsync()).Single();
        stored.Units.Should().ContainSingle(u => u.SourceRosterId == "p3");
        stored.AvailableUnits.Should().BeEmpty();
    }
}

