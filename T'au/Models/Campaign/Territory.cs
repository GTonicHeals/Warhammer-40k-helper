namespace Warhammer.Models.Campaign;

public class Territory : Node
{
    public string     BuffEffect          { get; set; } = "";
    public string?    ControllingPlayerId { get; set; }
    public string?    ControllingOrderId  { get; set; }   // the army holding it (live truth)

    // What the player was last shown. Written only by targeted updates, never by whole-graph saves.
    public bool       OwnerKnown               { get; set; }
    public string?    KnownControllingPlayerId { get; set; }
    public string?    KnownControllingOrderId  { get; set; }

    public int        VictoryPointValue   { get; set; } = 1;
    public TerrainType TerrainType        { get; set; } = TerrainType.Standard;
}
