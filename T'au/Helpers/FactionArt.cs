namespace Warhammer.Helpers;

public sealed record FactionLook(string Key, string Name, string Colour, string? IconUrl, string? CardUrl, string Credit);

public static class FactionArt
{
    private const string NeutralColour = "#8a8270";

    private static readonly FactionLook Tau = new("tau", "T'au Empire", "#e0702a",
        "img/factions/tau-icon.jpg", "img/factions/tau-card.jpg",
        "Farsight battlesuit assault — Warhammer Community T'au gallery");

    private static readonly FactionLook Ultramarines = new("ultramarines", "Ultramarines", "#3f7fe0",
        "img/factions/ultramarines-icon.jpg", "img/factions/ultramarines-card.jpg",
        "Primaris squad in the ruins — Warhammer Community Space Marines gallery");

    private static readonly FactionLook Renegades = new("renegades", "Renegades", "#b8322a",
        "img/factions/renegades-icon.jpg", "img/factions/renegades-card.jpg",
        "Chaos warband — Warhammer Community Chaos Space Marines gallery");

    public static FactionLook Neutral { get; } = new("other", "Unknown", NeutralColour, null, null, "");

    public static FactionLook For(string? faction)
    {
        if (string.IsNullOrWhiteSpace(faction)) return Neutral;

        var f = faction.Trim().ToLowerInvariant().Replace("'", "").Replace("’", "");
        if (f.StartsWith("tau")) return Tau;
        if (f.Contains("chaos") || f.Contains("renegade")) return Renegades;
        if (f.Contains("ultramarine") || f.Contains("space marine")) return Ultramarines;
        return Neutral with { Name = faction.Trim() };
    }
}
