using FluentAssertions;
using Warhammer.Helpers;
using Warhammer.Models;

namespace Warhammer.Tests.Helpers;

public class ArmyRulesTests
{
    private static Rule R(string name, string description = "") => new() { Name = name, Description = description };

    [Fact]
    public void Of_returns_rules_that_mention_Army_Faction_only()
    {
        var roster = new RosterRoot { Roster = new Roster { Forces = [ new Force { Rules =
            [ R("Oath of Moment", "Restriction: Army Faction Adeptus Astartes"),
              R("Lone Operative", "Unless part of an Attached unit"),
              R("Oath of Moment", "If your Army Faction is Adeptus Astartes") ] } ] } };

        ArmyRules.Of(roster).Select(r => r.Name).Should().Equal("Oath of Moment");
    }

    [Fact]
    public void Of_a_missing_roster_is_empty() => ArmyRules.Of(null).Should().BeEmpty();

    [Fact]
    public void Swap_replaces_the_source_army_rule_with_the_host_rule() =>
        ArmyRules.Swap([R("Oath of Moment"), R("Leader")], [R("Oath of Moment")], [R("For The Greater Good")])
            .Select(r => r.Name).Should().Equal("For The Greater Good", "Leader");
}
