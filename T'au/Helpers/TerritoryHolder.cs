using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;

namespace Warhammer.Helpers;

public static class TerritoryHolder
{
    // "Army not set": a seat holds the territory with no army named, and the GM runs two or more
    // armies, one of them on that seat, so it is unclear which army holds it.
    public static bool ArmyNotSet(Territory t, IEnumerable<OrderOfBattle> orders)
    {
        if (t.ControllingOrderId is not null || t.ControllingPlayerId is not { } pid) return false;
        var gmArmies = orders.Where(o => o.IsGmArmy).ToList();
        return gmArmies.Count >= 2 && gmArmies.Any(a => a.PlayerId == pid);
    }
}
