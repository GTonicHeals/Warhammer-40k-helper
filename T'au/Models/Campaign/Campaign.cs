using System.ComponentModel.DataAnnotations;

namespace Warhammer.Models.Campaign;

public class Campaign
{
    [Key]
    public int Id { get; set; }

    public string CampaignName   { get; set; } = "Narrative Campaign";
    public int    MapSeed        { get; set; } = Random.Shared.Next(1, 999_999);
    public string MapBiome       { get; set; } = "agri";
    public int    MapOctaves     { get; set; } = 4;
    public double MapLacunarity  { get; set; } = 2.0;
    public double MapPersistence { get; set; } = 0.5;
    public double MapScale       { get; set; } = 2.0;
    public double MapOffsetX     { get; set; } = 0.0;
    public double MapOffsetY     { get; set; } = 0.0;

    // World Surface controls; see WorldSurfaceSettings. Landmass is one of continent|archipelago|pangea|random.
    public double MapSeaLevel    { get; set; } = 0.35;
    public string MapLandmass    { get; set; } = "continent";
    public int    MapRivers      { get; set; } = 4;
    public double MapRuggedness  { get; set; } = 0.5;
    public double MapFeatures    { get; set; } = 0.5;

    public List<CampaignPlayer> Players       { get; set; } = new();
    public List<Node>           MapNodes      { get; set; } = new();
    public List<BattleRecord>   BattleHistory { get; set; } = new();
    public List<GmNote>         GmNotebook    { get; set; } = new();

    // What an Order of Battle can buy with Requisition Points; edited in the Campaign Editor.
    public List<Requisition>    Requisitions  { get; set; } = new();
    // The default list is given once. Without this flag a list the Game Master emptied would refill.
    public bool                 RequisitionsSeeded { get; set; }

    // The current campaign is the one opened most recently; null on campaigns never switched to.
    public DateTime?            LastOpenedUtc { get; set; }

    // A Campaign Book entry: a cleaned, shelved copy to start new runs from. Never current, never listed.
    public bool                 IsBookEntry   { get; set; }
    // The book entry's "back cover", written by the GM. Empty on live campaigns.
    public string               BookBlurb     { get; set; } = "";
}
