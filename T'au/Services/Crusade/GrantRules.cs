using Warhammer.Helpers;
using Warhammer.Models;
using Warhammer.Models.Crusade;

namespace Warhammer.Services.Crusade;

public enum BuyOutcome { Bought, NotFound, OverSupply, DatasheetMissing }

// The Game Master's buy list on an Order of Battle: grant, remove, and buy with Supply.
public static class GrantRules
{
    public static GrantedUnit Grant(OrderOfBattle order, string rosterId, Selection unit, string note, DateTime nowUtc)
    {
        var grant = new GrantedUnit
        {
            RosterId = rosterId,
            DatasheetName = unit.Name,
            Points = PointsOf(unit),
            Note = note.Trim(),
            GrantedUtc = nowUtc,
        };
        order.AvailableUnits.Add(grant);
        return grant;
    }

    public static bool Remove(OrderOfBattle order, string grantId) =>
        order.AvailableUnits.RemoveAll(g => g.Id == grantId) > 0;

    // Points past the Supply Limit if this grant were bought; 0 when it fits.
    public static int OverBy(OrderOfBattle order, GrantedUnit grant) =>
        Math.Max(0, order.SupplyUsed + grant.Points - order.SupplyLimit);

    // isCharacter overrides the CHARACTER keyword (the Crusade page's checkbox).
    public static (BuyOutcome Outcome, CrusadeUnitCard? Card) Buy(
        OrderOfBattle order, string grantId, Selection? datasheet, bool? isCharacter = null)
    {
        var grant = order.AvailableUnits.FirstOrDefault(g => g.Id == grantId);
        if (grant is null) return (BuyOutcome.NotFound, null);
        if (datasheet is null) return (BuyOutcome.DatasheetMissing, null);
        if (OverBy(order, grant) > 0) return (BuyOutcome.OverSupply, null);

        var flags = CrusadeUnitFlags.FromKeywords(RosterHelper.GetKeywords(datasheet));
        var (count, wounds) = UnitStrength.FromRoster(datasheet);
        var card = new CrusadeUnitCard
        {
            UnitName = grant.DatasheetName,
            DatasheetName = grant.DatasheetName,
            TotalPoints = grant.Points,
            IsCharacter = isCharacter ?? flags.IsCharacter,
            IsTitanic = flags.IsTitanic,
            XpEligible = flags.XpEligible,
            ModelCount = count,
            WoundsPerModel = wounds,
            SourceRosterId = grant.RosterId == order.PlayerId ? null : grant.RosterId,
        };
        order.Units.Add(card);
        order.AvailableUnits.Remove(grant);
        return (BuyOutcome.Bought, card);
    }

    public static int PointsOf(Selection unit)
    {
        var cost = unit.Costs?.FirstOrDefault(c => c.Name == "pts");
        return cost is null ? 0 : (int)Math.Round(cost.Value);
    }
}
