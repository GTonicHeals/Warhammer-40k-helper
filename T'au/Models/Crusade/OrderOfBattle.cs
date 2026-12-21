using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Warhammer.Models.Crusade;

public class OrderOfBattle
{
    public const int RequisitionPointsMax = 10;

    [Key] public string Id { get; set; } = Guid.NewGuid().ToString();
    public int CampaignId { get; set; }
    public string ArmyName { get; set; } = "";
    public string Faction { get; set; } = "";
    public string DetachmentName { get; set; } = "";
    public string PlayerId { get; set; } = "";   // home army sheet (roster file p1, p2, ...); the roster lookup uses it; empty = legacy
    public string? SeatId { get; set; }          // the CampaignPlayer this army plays as; player armies only
    public bool IsGmArmy { get; set; }           // true = an army the Game Master runs; false = a player's army
    public int SupplyLimit { get; set; } = 1000;
    public int RequisitionPoints { get; set; } = 5;
    public List<CrusadeUnitCard> Units { get; set; } = new();
    public List<CrusadeTrait> CustomTraits { get; set; } = new(); // user-added relics & traits scoped to this crusade
    public List<Warhammer.Models.Campaign.RequisitionPurchase> RequisitionLog { get; set; } = new(); // Requisitions bought, oldest first
    public List<GrantedUnit> AvailableUnits { get; set; } = new(); // units the GM lets this army buy
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    // What a battle side or territory holder is keyed by: the seat, or the army sheet for an unseated (GM) army.
    [NotMapped, JsonIgnore]
    public string SideKey => string.IsNullOrEmpty(SeatId) ? PlayerId : SeatId;

    [NotMapped, JsonIgnore]
    public int SupplyUsed => Units.Sum(u => u.TotalPoints);

    [NotMapped, JsonIgnore]
    public int SupplyRemaining => SupplyLimit - SupplyUsed;
}
