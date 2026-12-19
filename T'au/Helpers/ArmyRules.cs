using Warhammer.Models;

namespace Warhammer.Helpers;

// A roster's army rule (For The Greater Good, Oath of Moment, ...) and the swap that gives a
// unit granted from another faction the owning army's rule instead of its own.
public static class ArmyRules
{
    // The roster's force rules that name an Army Faction, which is how army rules read in the data.
    public static IReadOnlyList<Rule> Of(RosterRoot? roster) =>
        roster?.Roster?.Forces?.FirstOrDefault()?.Rules?
            .Where(r => r.Description?.Contains("Army Faction", StringComparison.OrdinalIgnoreCase) == true)
            .DistinctBy(r => r.Name)
            .ToList()
        ?? [];

    public static List<Rule> Swap(IEnumerable<Rule> abilities, IReadOnlyList<Rule> sourceArmyRules, IReadOnlyList<Rule> hostArmyRules)
    {
        var drop = sourceArmyRules.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return abilities.Where(a => !drop.Contains(a.Name))
            .Concat(hostArmyRules)
            .DistinctBy(r => r.Name)
            .OrderBy(r => r.Name)
            .ToList();
    }
}
