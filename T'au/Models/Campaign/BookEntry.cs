using Warhammer.Models.Crusade;

namespace Warhammer.Models.Campaign;

// One row of the Campaign Book list: enough to choose an entry without loading its graph.
public record BookEntrySummary(int Id, string Name, string BlurbFirstLine, int TerritoryCount, int ArmyCount);

// A whole book entry for reading: the campaign (players, map, notes) and its Orders of Battle with their units.
public record BookEntry(Campaign Campaign, IReadOnlyList<OrderOfBattle> Armies);
