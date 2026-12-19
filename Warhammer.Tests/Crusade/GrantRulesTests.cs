using System.Text.Json;
using FluentAssertions;
using Warhammer.Models;
using Warhammer.Models.Crusade;
using Warhammer.Services.Crusade;

namespace Warhammer.Tests.Crusade;

public class GrantRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 20, 0, 0, DateTimeKind.Utc);

    private static Selection Sel(string json) =>
        JsonSerializer.Deserialize<Selection>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private static readonly Selection Intercessors = Sel("""
        { "name": "Intercessor Squad", "type": "unit", "number": 1, "costs": [ { "name": "pts", "value": 80 } ],
          "selections": [ { "name": "Intercessor", "type": "model", "number": 5,
            "profiles": [ { "typeName": "Unit", "name": "Intercessor", "characteristics": [ { "name": "W", "$text": "2" } ] } ] } ] }
        """);

    private static readonly Selection Captain = Sel("""
        { "name": "Captain", "type": "model", "number": 1, "costs": [ { "name": "pts", "value": 80 } ],
          "categories": [ { "name": "Character" } ],
          "profiles": [ { "typeName": "Unit", "name": "Captain", "characteristics": [ { "name": "W", "$text": "5" } ] } ] }
        """);

    private static OrderOfBattle Army(string playerId = "p1", int limit = 1000, int used = 0)
    {
        var o = new OrderOfBattle { PlayerId = playerId, SupplyLimit = limit };
        if (used > 0) o.Units.Add(new CrusadeUnitCard { UnitName = "Old", TotalPoints = used });
        return o;
    }

    [Fact]
    public void Grant_takes_points_from_the_selection()
    {
        var o = Army();
        var g = GrantRules.Grant(o, "p3", Intercessors, "Came over with Vey", Now);
        g.Points.Should().Be(80);
        g.RosterId.Should().Be("p3");
        g.DatasheetName.Should().Be("Intercessor Squad");
        g.Note.Should().Be("Came over with Vey");
        g.GrantedUtc.Should().Be(Now);
        o.AvailableUnits.Should().ContainSingle().Which.Should().BeSameAs(g);
    }

    [Fact]
    public void Buying_adds_the_card_and_removes_the_grant()
    {
        var o = Army();
        var g = GrantRules.Grant(o, "p1", Captain, "", Now);

        var (outcome, card) = GrantRules.Buy(o, g.Id, Captain);

        outcome.Should().Be(BuyOutcome.Bought);
        o.AvailableUnits.Should().BeEmpty();
        o.Units.Should().ContainSingle().Which.Should().BeSameAs(card);
        card!.UnitName.Should().Be("Captain");
        card.DatasheetName.Should().Be("Captain");
        card.TotalPoints.Should().Be(80);
        card.IsCharacter.Should().BeTrue();
        (card.ModelCount, card.WoundsPerModel).Should().Be((1, 5));
    }

    [Fact]
    public void Buying_a_foreign_grant_sets_SourceRosterId()
    {
        var o = Army("p1");
        var g = GrantRules.Grant(o, "p3", Intercessors, "", Now);
        var (_, card) = GrantRules.Buy(o, g.Id, Intercessors);
        card!.SourceRosterId.Should().Be("p3");
        (card.ModelCount, card.WoundsPerModel).Should().Be((5, 2));
    }

    [Fact]
    public void Buying_an_own_roster_grant_leaves_SourceRosterId_null()
    {
        var o = Army("p1");
        var g = GrantRules.Grant(o, "p1", Intercessors, "", Now);
        GrantRules.Buy(o, g.Id, Intercessors).Card!.SourceRosterId.Should().BeNull();
    }

    [Fact]
    public void Buying_over_the_supply_limit_is_refused_and_changes_nothing()
    {
        var o = Army(limit: 100, used: 50);
        var g = GrantRules.Grant(o, "p3", Intercessors, "", Now);

        var (outcome, card) = GrantRules.Buy(o, g.Id, Intercessors);

        outcome.Should().Be(BuyOutcome.OverSupply);
        card.Should().BeNull();
        o.Units.Should().HaveCount(1);
        o.AvailableUnits.Should().ContainSingle();
    }

    [Fact]
    public void Buying_exactly_to_the_limit_is_allowed()
    {
        var o = Army(limit: 130, used: 50);
        var g = GrantRules.Grant(o, "p3", Intercessors, "", Now);
        GrantRules.Buy(o, g.Id, Intercessors).Outcome.Should().Be(BuyOutcome.Bought);
        o.SupplyUsed.Should().Be(130);
    }

    [Fact]
    public void Buying_one_of_two_identical_grants_keeps_the_other()
    {
        var o = Army();
        var first = GrantRules.Grant(o, "p3", Intercessors, "", Now);
        var second = GrantRules.Grant(o, "p3", Intercessors, "", Now);

        GrantRules.Buy(o, first.Id, Intercessors);

        o.AvailableUnits.Should().ContainSingle().Which.Id.Should().Be(second.Id);
    }

    [Fact]
    public void Legacy_army_without_PlayerId_buys_with_the_grant_roster()
    {
        var o = Army("");
        var g = GrantRules.Grant(o, "p3", Intercessors, "", Now);
        GrantRules.Buy(o, g.Id, Intercessors).Card!.SourceRosterId.Should().Be("p3");
    }

    [Fact]
    public void Missing_datasheet_returns_DatasheetMissing_and_changes_nothing()
    {
        var o = Army();
        var g = GrantRules.Grant(o, "p3", Intercessors, "", Now);

        GrantRules.Buy(o, g.Id, null).Should().Be((BuyOutcome.DatasheetMissing, (CrusadeUnitCard?)null));

        o.Units.Should().BeEmpty();
        o.AvailableUnits.Should().ContainSingle();
    }

    [Fact]
    public void Unknown_grant_returns_NotFound() =>
        GrantRules.Buy(Army(), "nope", Intercessors).Outcome.Should().Be(BuyOutcome.NotFound);

    [Fact]
    public void Remove_drops_only_that_grant()
    {
        var o = Army();
        var a = GrantRules.Grant(o, "p3", Intercessors, "", Now);
        var b = GrantRules.Grant(o, "p3", Captain, "", Now);
        GrantRules.Remove(o, a.Id).Should().BeTrue();
        GrantRules.Remove(o, a.Id).Should().BeFalse();
        o.AvailableUnits.Should().ContainSingle().Which.Id.Should().Be(b.Id);
    }
}
