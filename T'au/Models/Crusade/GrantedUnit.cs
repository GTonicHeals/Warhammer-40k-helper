namespace Warhammer.Models.Crusade;

// A unit the Game Master lets a player buy with Supply. It may come from any roster file.
public class GrantedUnit
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string RosterId { get; set; } = "";
    public string DatasheetName { get; set; } = "";
    public int Points { get; set; }
    public string Note { get; set; } = "";
    public DateTime GrantedUtc { get; set; } = DateTime.UtcNow;
}
