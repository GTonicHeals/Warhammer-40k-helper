using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Services;
using Warhammer.Services.Crusade;
using Warhammer.Tests.TestInfrastructure;

namespace Warhammer.Tests.Crusade;

public class PostBattleServiceTests : SqliteTestBase
{
    private static AppliedTrait Trait(string name, string type = CrusadeTraitTypes.BattleTrait) => new() { Name = name, Type = type };

    private CampaignManagerService Campaigns() => new(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
    private CrusadeManagerService Crusades() => new(CreateFactory(), Campaigns(), NullLogger<CrusadeManagerService>.Instance);
    private PostBattleService Svc() => new(Campaigns(), Crusades(), NullLogger<PostBattleService>.Instance);
    private ExpeditionService Expedition() => new(CreateFactory(), Campaigns());
    private PostBattleService SvcWithParty() => new(Campaigns(), Crusades(), NullLogger<PostBattleService>.Instance, Expedition());

    // Seeds the scenario from the plan and returns the battle id. `tweak` edits the battle before saving.
    private async Task<string> SeedAsync(Action<BattleRecord, OrderOfBattle>? tweak = null)
    {
        var campaign = await Campaigns().LoadCampaignAsync();
        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Hab" });

        var a = new OrderOfBattle
        {
            Id = "A", ArmyName = "A", PlayerId = "p1",
            Units =
            {
                new CrusadeUnitCard { Id = "a1", UnitName = "A1", Xp = 14, BattleHonours = { Trait("Old") } },
                new CrusadeUnitCard { Id = "a2", UnitName = "A2", XpEligible = false }
            }
        };
        var b = new OrderOfBattle
        {
            Id = "B", ArmyName = "B", PlayerId = "p2",
            Units = { new CrusadeUnitCard { Id = "b1", UnitName = "B1",
                BattleScars = { Trait("s1", CrusadeTraitTypes.BattleScar), Trait("s2", CrusadeTraitTypes.BattleScar), Trait("s3", CrusadeTraitTypes.BattleScar) } } }
        };
        var crusades = Crusades();
        await crusades.SaveCrusadeAsync(a);
        await crusades.SaveCrusadeAsync(b);

        var battle = new BattleRecord
        {
            Status = BattleStatus.Mustered, PointsLimit = 1000, MissionName = "Take and Hold",
            Player1OrderId = "A", Player2OrderId = "B",
            WinnerPlayerId = "p1", CapturedTerritoryId = "t1",
            UnitResults =
            {
                new BattleUnitResult { CardId = "a1", PlayerId = "p1", EnemyUnitsDestroyed = 3, MarkedForGreatness = true, HonoursGained = { Trait("New") } },
                new BattleUnitResult { CardId = "a2", PlayerId = "p1", Destroyed = true, OutOfActionPassed = false,
                    Penalty = OutOfActionPenalty.BattleScar, ScarTaken = Trait("Scar", CrusadeTraitTypes.BattleScar) },
                new BattleUnitResult { CardId = "b1", PlayerId = "p2", Destroyed = true, OutOfActionPassed = false,
                    Penalty = OutOfActionPenalty.DevastatingBlow, RemovedFromOrder = true }
            }
        };
        tweak?.Invoke(battle, a);
        if (tweak is not null) await crusades.SaveCrusadeAsync(a);
        campaign.BattleHistory.Add(battle);
        await Campaigns().SaveCampaignAsync(campaign);
        return battle.Id;
    }

    [Fact]
    public async Task Complete_applies_xp_tallies_scars_removal_rp_and_map()
    {
        var battleId = await SeedAsync();

        await Svc().CompleteAsync(battleId);

        var orders = await Crusades().LoadAllCrusadesAsync();
        var a = orders.Single(o => o.PlayerId == "p1");
        var a1 = a.Units.Single(u => u.Id == "a1");
        a1.Xp.Should().Be(19);
        a1.BattlesPlayed.Should().Be(1);
        a1.BattlesSurvived.Should().Be(1);
        a1.UnitsDestroyed.Should().Be(3);
        a1.BattleHonours.Should().HaveCount(2);
        var a2 = a.Units.Single(u => u.Id == "a2");
        a2.Xp.Should().Be(0);
        a2.BattlesPlayed.Should().Be(1);
        a2.BattlesSurvived.Should().Be(0);
        a2.BattleScars.Should().ContainSingle();
        a.RequisitionPoints.Should().Be(6);

        var b = orders.Single(o => o.PlayerId == "p2");
        b.Units.Should().BeEmpty();
        b.RequisitionPoints.Should().Be(6);

        var campaign = await Campaigns().LoadCampaignAsync();
        var battle = campaign.BattleHistory.Single();
        battle.Status.Should().Be(BattleStatus.Completed);
        battle.UnitResults.Single(r => r.CardId == "a1").XpGained.Should().Be(5);
        campaign.Players.Single(p => p.Id == "p1").Wins.Should().Be(1);
        campaign.Players.Single(p => p.Id == "p2").Losses.Should().Be(1);
        ((Territory)campaign.MapNodes.Single()).ControllingPlayerId.Should().Be("p1");
    }

    // Links t1 to a hidden t2 and adds an unlinked hidden t3; t1 itself is hidden too.
    private async Task AddHiddenNeighboursAsync()
    {
        var campaign = await Campaigns().LoadCampaignAsync();
        campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t1").ConnectedNodeIds.Add("t2");
        campaign.MapNodes.Add(new Territory { Id = "t2", Name = "Ridge", ConnectedNodeIds = { "t1" } });
        campaign.MapNodes.Add(new Territory { Id = "t3", Name = "Far" });
        await Campaigns().SaveCampaignAsync(campaign);
    }

    private async Task<Dictionary<string, bool>> RevealedAsync() =>
        (await Campaigns().LoadCampaignAsync()).MapNodes.OfType<Territory>().ToDictionary(t => t.Id, t => t.IsPublic);

    [Fact]
    public async Task Complete_reveals_the_captured_territory_and_its_hidden_neighbours()
    {
        var battleId = await SeedAsync();
        await AddHiddenNeighboursAsync();

        await Svc().CompleteAsync(battleId);

        (await RevealedAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { ["t1"] = true, ["t2"] = true, ["t3"] = false });
    }

    [Fact]
    public async Task A_draw_reveals_nothing()
    {
        var battleId = await SeedAsync((battle, _) => battle.WinnerPlayerId = "");
        await AddHiddenNeighboursAsync();

        await Svc().CompleteAsync(battleId);

        (await RevealedAsync()).Values.Should().AllBeEquivalentTo(false);
    }

    [Fact]
    public async Task Complete_twice_throws()
    {
        var battleId = await SeedAsync();
        await Svc().CompleteAsync(battleId);

        await Svc().Invoking(s => s.CompleteAsync(battleId)).Should().ThrowAsync<InvalidOperationException>();

        (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1").Units.Single(u => u.Id == "a1").Xp.Should().Be(19);
    }

    [Fact]
    public async Task Complete_rejects_wrong_honour_count_and_saves_nothing()
    {
        var battleId = await SeedAsync((battle, _) => battle.UnitResults[0].HonoursGained.Clear());

        await Svc().Invoking(s => s.CompleteAsync(battleId)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*A1*");

        (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1").Units.Single(u => u.Id == "a1").Xp.Should().Be(14);
        (await Campaigns().LoadCampaignAsync()).BattleHistory.Single().Status.Should().Be(BattleStatus.Mustered);
    }

    [Fact]
    public async Task Complete_rejects_two_marked_for_greatness_on_one_side()
    {
        var battleId = await SeedAsync((battle, _) => battle.UnitResults[1].MarkedForGreatness = true);

        await Svc().Invoking(s => s.CompleteAsync(battleId)).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Complete_rejects_scar_when_three_scars_force_devastating_blow()
    {
        var battleId = await SeedAsync((battle, _) =>
        {
            battle.UnitResults[2].Penalty = OutOfActionPenalty.BattleScar;
            battle.UnitResults[2].RemovedFromOrder = false;
            battle.UnitResults[2].ScarTaken = Trait("Fourth", CrusadeTraitTypes.BattleScar);
        });

        await Svc().Invoking(s => s.CompleteAsync(battleId)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*B1*");
    }

    [Fact]
    public async Task Rp_caps_at_ten()
    {
        var battleId = await SeedAsync((_, a) => a.RequisitionPoints = 10);

        await Svc().CompleteAsync(battleId);

        (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1").RequisitionPoints.Should().Be(10);
    }

    [Fact]
    public async Task Devastating_blow_removes_the_named_honour()
    {
        var battleId = await SeedAsync((battle, _) =>
        {
            var r = battle.UnitResults[0];
            r.Destroyed = true; r.OutOfActionPassed = false;
            r.Penalty = OutOfActionPenalty.DevastatingBlow; r.HonourLost = "Old";
        });

        await Svc().CompleteAsync(battleId);

        var a1 = (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1").Units.Single(u => u.Id == "a1");
        a1.BattleHonours.Select(h => h.Name).Should().BeEquivalentTo(new[] { "New" });
        a1.BattlesSurvived.Should().Be(0);
    }

    private async Task<CrusadeUnitCard> A1Async() =>
        (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1").Units.Single(u => u.Id == "a1");

    [Fact]
    public async Task Complete_writes_entered_damage_to_the_card()
    {
        var battleId = await SeedAsync((battle, a) =>
        {
            a.Units[0].ModelCount = 10; a.Units[0].WoundsPerModel = 2;
            battle.UnitResults[0].ModelsLostAfter = 3; battle.UnitResults[0].WoundsLostAfter = 1;
        });

        await Svc().CompleteAsync(battleId);

        var a1 = await A1Async();
        (a1.ModelsLost, a1.WoundsLost).Should().Be((3, 1));
    }

    [Fact]
    public async Task Complete_leaves_damage_alone_when_none_was_entered()
    {
        var battleId = await SeedAsync((_, a) => a.Units[0].ModelsLost = 2);

        await Svc().CompleteAsync(battleId);

        (await A1Async()).ModelsLost.Should().Be(2);
    }

    [Fact]
    public async Task Complete_can_lower_damage()
    {
        var battleId = await SeedAsync((battle, a) =>
        {
            a.Units[0].ModelsLost = 4; a.Units[0].WoundsLost = 1;
            battle.UnitResults[0].ModelsLostAfter = 0; battle.UnitResults[0].WoundsLostAfter = 0;
        });

        await Svc().CompleteAsync(battleId);

        var a1 = await A1Async();
        (a1.ModelsLost, a1.WoundsLost).Should().Be((0, 0));
    }

    [Fact]
    public async Task Complete_rejects_damage_outside_the_limits_and_saves_nothing()
    {
        var battleId = await SeedAsync((battle, a) =>
        {
            a.Units[0].ModelCount = 5;
            battle.UnitResults[0].ModelsLostAfter = 5;
        });

        await Svc().Invoking(s => s.CompleteAsync(battleId)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*A1*");

        var a = (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1");
        a.Units.Single(u => u.Id == "a1").ModelsLost.Should().Be(0);
        a.RequisitionPoints.Should().Be(5);
        (await Campaigns().LoadCampaignAsync()).BattleHistory.Single().Status.Should().Be(BattleStatus.Mustered);
    }

    [Fact]
    public async Task Complete_accepts_damage_on_a_unit_struck_from_the_order()
    {
        var battleId = await SeedAsync((battle, _) =>
        {
            battle.UnitResults[2].ModelsLostAfter = 1; battle.UnitResults[2].WoundsLostAfter = 0;
        });

        await Svc().CompleteAsync(battleId);

        (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p2").Units.Should().BeEmpty();
    }

    private async Task<int> PointsAsync(string playerId) =>
        (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == playerId).RequisitionPoints;

    [Fact]
    public async Task Complete_awards_the_requisition_points_entered()
    {
        var battleId = await SeedAsync((battle, _) => { battle.Player1RpAwarded = 3; battle.Player2RpAwarded = 0; });

        await Svc().CompleteAsync(battleId);

        (await PointsAsync("p1")).Should().Be(8);
        (await PointsAsync("p2")).Should().Be(5);
    }

    [Fact]
    public async Task Complete_caps_the_award_at_ten()
    {
        var battleId = await SeedAsync((battle, a) => { a.RequisitionPoints = 9; battle.Player1RpAwarded = 3; });

        await Svc().CompleteAsync(battleId);

        (await PointsAsync("p1")).Should().Be(10);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public async Task Complete_rejects_an_award_outside_zero_to_ten(int award)
    {
        var battleId = await SeedAsync((battle, _) => battle.Player2RpAwarded = award);

        await Svc().Invoking(s => s.CompleteAsync(battleId)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Requisition Points*");

        (await PointsAsync("p1")).Should().Be(5);
        (await PointsAsync("p2")).Should().Be(5);
        (await Campaigns().LoadCampaignAsync()).BattleHistory.Single().Status.Should().Be(BattleStatus.Mustered);
    }

    [Fact]
    public void A_new_battle_awards_one_requisition_point_per_side_by_default()
    {
        var battle = new BattleRecord();
        (battle.Player1RpAwarded, battle.Player2RpAwarded).Should().Be((1, 1));
    }

    [Fact]
    public async Task Damage_entered_before_a_reinforce_is_applied_as_a_change_not_an_absolute()
    {
        // Drafted when the card had lost 3: one more model lost this Battle. The card was then reinforced to 0.
        var battleId = await SeedAsync((battle, a) =>
        {
            a.Units[0].ModelCount = 10; a.Units[0].ModelsLost = 0;
            battle.UnitResults[0].ModelsLostBefore = 3; battle.UnitResults[0].ModelsLostAfter = 4;
        });

        await Svc().CompleteAsync(battleId);

        (await A1Async()).ModelsLost.Should().Be(1);
    }

    [Fact]
    public async Task A_change_never_takes_damage_below_zero()
    {
        // Drafted as "one wound healed" from 2; the card was then repaired to 0.
        var battleId = await SeedAsync((battle, a) =>
        {
            a.Units[0].WoundsPerModel = 3; a.Units[0].WoundsLost = 0;
            battle.UnitResults[0].WoundsLostBefore = 2; battle.UnitResults[0].WoundsLostAfter = 1;
        });

        await Svc().CompleteAsync(battleId);

        (await A1Async()).WoundsLost.Should().Be(0);
    }

    // ── Amending a Completed Battle ────────────────────────────────────

    private static BattleAmendment Amend(string? territory, params UnitDamageAmendment[] damage) => new(territory, damage);

    private async Task<string?> ControllerAsync(string territoryId) =>
        (await Campaigns().LoadCampaignAsync()).MapNodes.OfType<Territory>().Single(t => t.Id == territoryId).ControllingPlayerId;

    private async Task<BattleRecord> BattleAsync() => (await Campaigns().LoadCampaignAsync()).BattleHistory.Single();

    private async Task<string> SeedCompletedAsync(Action<BattleRecord, OrderOfBattle>? tweak = null)
    {
        var id = await SeedAsync(tweak);
        await Svc().CompleteAsync(id);
        return id;
    }

    private async Task AddTerritoryAsync(string id, string name)
    {
        var campaign = await Campaigns().LoadCampaignAsync();
        campaign.MapNodes.Add(new Territory { Id = id, Name = name });
        await Campaigns().SaveCampaignAsync(campaign);
    }

    // A Repair bought after the Battle: the card is back to full strength.
    private async Task RepairA1Async()
    {
        var order = (await Crusades().LoadAllCrusadesAsync()).Single(o => o.PlayerId == "p1");
        order.Units.Single(u => u.Id == "a1").ModelsLost = 0;
        await Crusades().SaveCrusadeAsync(order);
    }

    [Fact]
    public async Task Amend_sets_a_forgotten_territory_and_reveals_neighbours()
    {
        var id = await SeedAsync((b, _) => b.CapturedTerritoryId = null);
        await AddHiddenNeighboursAsync();
        await Svc().CompleteAsync(id);

        await Svc().AmendAsync(id, Amend("t1"));

        (await ControllerAsync("t1")).Should().Be("p1");
        (await BattleAsync()).CapturedTerritoryId.Should().Be("t1");
        (await RevealedAsync()).Should().BeEquivalentTo(new Dictionary<string, bool> { ["t1"] = true, ["t2"] = true, ["t3"] = false });
    }

    [Fact]
    public async Task Amend_changing_the_territory_leaves_the_old_one_as_it_is()
    {
        var id = await SeedCompletedAsync();
        await AddTerritoryAsync("t4", "Spire");

        await Svc().AmendAsync(id, Amend("t4"));

        (await ControllerAsync("t4")).Should().Be("p1");
        (await ControllerAsync("t1")).Should().Be("p1");
        (await BattleAsync()).CapturedTerritoryId.Should().Be("t4");
    }

    [Fact]
    public async Task Amend_clearing_the_territory_only_changes_the_record()
    {
        var id = await SeedCompletedAsync();

        await Svc().AmendAsync(id, Amend(null));

        (await BattleAsync()).CapturedTerritoryId.Should().BeNull();
        (await ControllerAsync("t1")).Should().Be("p1");
    }

    [Fact]
    public async Task Amend_rejects_a_territory_on_a_draw()
    {
        var id = await SeedCompletedAsync((b, _) => { b.WinnerPlayerId = ""; b.CapturedTerritoryId = null; });

        var act = () => Svc().AmendAsync(id, Amend("t1"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("A Draw captures no territory.");
        (await ControllerAsync("t1")).Should().BeNull();
    }

    [Fact]
    public async Task Amend_rejects_a_mustered_battle()
    {
        var id = await SeedAsync();

        var act = () => Svc().AmendAsync(id, Amend("t1"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Only a completed Battle can be amended.");
    }

    [Fact]
    public async Task Amend_damage_applies_only_the_difference()
    {
        var id = await SeedCompletedAsync((b, a) =>
        {
            a.Units[0].ModelCount = 5;
            b.UnitResults[0].ModelsLostBefore = 0; b.UnitResults[0].ModelsLostAfter = 2;
        });
        await RepairA1Async();

        await Svc().AmendAsync(id, Amend("t1", new UnitDamageAmendment("a1", 3, 0)));

        (await A1Async()).ModelsLost.Should().Be(1);
        (await BattleAsync()).UnitResults.Single(r => r.CardId == "a1").ModelsLostAfter.Should().Be(3);
    }

    [Fact]
    public async Task Amend_damage_clamps_the_card()
    {
        var id = await SeedCompletedAsync((b, a) =>
        {
            a.Units[0].ModelCount = 5;
            b.UnitResults[0].ModelsLostBefore = 0; b.UnitResults[0].ModelsLostAfter = 2;
        });
        await RepairA1Async();

        await Svc().AmendAsync(id, Amend("t1", new UnitDamageAmendment("a1", 0, 0)));

        (await A1Async()).ModelsLost.Should().Be(0);
    }

    [Fact]
    public async Task Amend_rejects_damage_out_of_range()
    {
        var id = await SeedCompletedAsync((_, a) => a.Units[0].ModelCount = 5);

        var act = () => Svc().AmendAsync(id, Amend("t1", new UnitDamageAmendment("a1", 5, 0)));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("A1: the damage entered is more than the unit can take.");
        (await A1Async()).ModelsLost.Should().Be(0);
    }

    [Fact]
    public async Task Amend_rejects_damage_for_a_removed_unit()
    {
        var id = await SeedCompletedAsync((b, _) => b.UnitResults[2].UnitName = "B1");

        var act = () => Svc().AmendAsync(id, Amend("t1", new UnitDamageAmendment("b1", 1, 0)));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("B1 is no longer in its Order of Battle.");
    }

    [Fact]
    public async Task Amend_with_no_changes_changes_nothing()
    {
        var id = await SeedAsync((b, _) => b.CapturedTerritoryId = null);
        await AddHiddenNeighboursAsync();
        await Svc().CompleteAsync(id);

        await Svc().AmendAsync(id, Amend(null, new UnitDamageAmendment("a1", 0, 0)));

        (await RevealedAsync()).Values.Should().AllBeEquivalentTo(false);
        var a1 = await A1Async();
        (a1.ModelsLost, a1.WoundsLost).Should().Be((0, 0));
    }

    // ── Captures set the holder and move the party ─────────────────────

    private async Task MakeBAGmArmyAsync()
    {
        var b = (await Crusades().LoadAllCrusadesAsync()).Single(o => o.Id == "B");
        b.IsGmArmy = true;
        await Crusades().SaveCrusadeAsync(b);
    }

    private async Task<Territory> T1Async() =>
        (await Campaigns().LoadCampaignAsync()).MapNodes.OfType<Territory>().Single(t => t.Id == "t1");

    [Fact]
    public async Task Gm_capture_sets_the_gm_army_as_holder_and_reveals_it()
    {
        var id = await SeedAsync((b, _) => b.WinnerPlayerId = "p2");
        await MakeBAGmArmyAsync();
        await Expedition().SetPartyArmyAsync("A");

        await SvcWithParty().CompleteAsync(id);

        var t = await T1Async();
        t.ControllingPlayerId.Should().Be("p2");
        t.ControllingOrderId.Should().Be("B");
        t.OwnerKnown.Should().BeTrue();
        t.KnownControllingOrderId.Should().Be("B");
        (await Expedition().GetAsync()).PartyTerritoryId.Should().BeNull();
    }

    [Fact]
    public async Task Party_capture_clears_the_army_and_moves_the_party_there()
    {
        var id = await SeedAsync();
        await Expedition().SetPartyArmyAsync("A");
        var campaign = await Campaigns().LoadCampaignAsync();
        campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t1").ControllingOrderId = "B";
        await Campaigns().SaveCampaignAsync(campaign);

        await SvcWithParty().CompleteAsync(id);

        var t = await T1Async();
        t.ControllingPlayerId.Should().Be("p1");
        t.ControllingOrderId.Should().BeNull();
        (await Expedition().GetAsync()).PartyTerritoryId.Should().Be("t1");
    }

    [Fact]
    public async Task Non_party_player_capture_does_not_move_the_party()
    {
        var id = await SeedAsync((b, _) => b.WinnerPlayerId = "p2");
        await Expedition().SetPartyArmyAsync("A");

        await SvcWithParty().CompleteAsync(id);

        (await T1Async()).ControllingPlayerId.Should().Be("p2");
        (await Expedition().GetAsync()).PartyTerritoryId.Should().BeNull();
    }

    [Fact]
    public async Task Amending_the_territory_to_a_gm_capture_reveals_it_but_does_not_move_the_party()
    {
        var id = await SeedAsync((b, _) => { b.WinnerPlayerId = "p2"; b.CapturedTerritoryId = null; });
        await MakeBAGmArmyAsync();
        await Expedition().SetPartyArmyAsync("A");
        await SvcWithParty().CompleteAsync(id);

        await SvcWithParty().AmendAsync(id, Amend("t1"));

        var t = await T1Async();
        t.ControllingOrderId.Should().Be("B");
        t.OwnerKnown.Should().BeTrue();
        (await Expedition().GetAsync()).PartyTerritoryId.Should().BeNull();
    }

    [Fact]
    public async Task Amending_the_territory_to_a_party_capture_clears_a_stale_gm_army()
    {
        var id = await SeedAsync((b, _) => b.CapturedTerritoryId = null);
        await Expedition().SetPartyArmyAsync("A");
        await SvcWithParty().CompleteAsync(id);
        var campaign = await Campaigns().LoadCampaignAsync();
        campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t1").ControllingOrderId = "B";
        await Campaigns().SaveCampaignAsync(campaign);

        await SvcWithParty().AmendAsync(id, Amend("t1"));

        (await T1Async()).ControllingOrderId.Should().BeNull();
        (await Expedition().GetAsync()).PartyTerritoryId.Should().BeNull();
    }

    [Fact]
    public async Task Party_capture_reveals_the_party_as_the_holder()
    {
        var id = await SeedAsync();
        await Expedition().SetPartyArmyAsync("A");

        await SvcWithParty().CompleteAsync(id);

        var t = await T1Async();
        t.OwnerKnown.Should().BeTrue("the player saw the capture");
        t.KnownControllingPlayerId.Should().Be("p1");
        t.KnownControllingOrderId.Should().BeNull();
    }

    [Fact]
    public async Task Amending_the_territory_to_a_party_capture_reveals_the_party_as_the_holder()
    {
        var id = await SeedAsync((b, _) => b.CapturedTerritoryId = null);
        await Expedition().SetPartyArmyAsync("A");
        await SvcWithParty().CompleteAsync(id);
        (await T1Async()).OwnerKnown.Should().BeFalse();

        await SvcWithParty().AmendAsync(id, Amend("t1"));

        var t = await T1Async();
        t.OwnerKnown.Should().BeTrue();
        t.KnownControllingPlayerId.Should().Be("p1");
    }

    [Fact]
    public async Task Two_players_on_one_sheet_are_told_apart_by_seat()
    {
        var campaign = await Campaigns().LoadCampaignAsync();
        campaign.Players.Clear();
        campaign.Players.Add(new CampaignPlayer { Id = "s1", Name = "Aun'Va" });
        campaign.Players.Add(new CampaignPlayer { Id = "s2", Name = "Shadowsun" });
        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Hab" });
        var crusades = Crusades();
        await crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "A", ArmyName = "A", PlayerId = "p1", SeatId = "s1",
            Units = { new CrusadeUnitCard { Id = "a1", UnitName = "A1" } } });
        await crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "B", ArmyName = "B", PlayerId = "p1", SeatId = "s2",
            Units = { new CrusadeUnitCard { Id = "b1", UnitName = "B1" } } });
        var battle = new BattleRecord
        {
            Status = BattleStatus.Mustered, PointsLimit = 1000, MissionName = "Take and Hold",
            Player1Id = "s1", Player2Id = "s2", Player1OrderId = "A", Player2OrderId = "B",
            WinnerPlayerId = "s2", CapturedTerritoryId = "t1",
            UnitResults =
            {
                // One Marked for Greatness per side: would be refused if both sides shared a key.
                new BattleUnitResult { CardId = "a1", PlayerId = "s1", MarkedForGreatness = true },
                new BattleUnitResult { CardId = "b1", PlayerId = "s2", MarkedForGreatness = true },
            }
        };
        campaign.BattleHistory.Add(battle);
        await Campaigns().SaveCampaignAsync(campaign);

        await Svc().CompleteAsync(battle.Id);

        var after = await Campaigns().LoadCampaignAsync();
        after.Players.Single(p => p.Id == "s2").Wins.Should().Be(1);
        after.Players.Single(p => p.Id == "s1").Losses.Should().Be(1);
        var t1 = after.MapNodes.OfType<Territory>().Single(t => t.Id == "t1");
        (t1.ControllingPlayerId, t1.ControllingOrderId).Should().Be(("s2", null));
        var orders = await Crusades().LoadAllCrusadesAsync();
        orders.Single(o => o.Id == "A").Units.Single().Xp.Should().Be(orders.Single(o => o.Id == "B").Units.Single().Xp);
    }
}
