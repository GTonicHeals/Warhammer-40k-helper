namespace Warhammer.Models.Campaign;

// The party's state on the Campaign Map. One row per campaign.
public class Expedition
{
    public int     CampaignId       { get; set; }
    public string? PartyOrderId     { get; set; }
    public string? PartyTerritoryId { get; set; }
    public string  TokenPresetId    { get; set; } = "crisis";
    public string? TokenImage       { get; set; }
}
