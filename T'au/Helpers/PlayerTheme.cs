namespace Warhammer.Helpers;

public static class PlayerTheme
{
    // The colour key for a battle side: a seat takes the p-colour of its place among the campaign's
    // players (ordered by id), so s1/s2 look like p1/p2 did. Any other key is returned unchanged.
    public static string SeatColourKey(string sideKey, IEnumerable<Warhammer.Models.Campaign.CampaignPlayer> players)
    {
        var index = players.Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal).ToList().IndexOf(sideKey);
        return index < 0 ? sideKey : $"p{index + 1}";
    }

    public static string GetColor(string playerId) => playerId.ToLowerInvariant() switch
    {
        "p1" => "#ffc107",
        "p2" => "#5dade2",
        "p3" => "#2ecc71",
        "p4" => "#a855f7",
        "p5" => "#e74c3c",
        _    => "#f39c12",
    };

    // CSS-variable form for use inside <style> blocks that consume design tokens
    public static string GetColorVar(string playerId) => playerId.ToLowerInvariant() switch
    {
        "p1" => "var(--c-p1, #ffc107)",
        "p2" => "var(--c-p2, #5dade2)",
        "p3" => "var(--c-p3, #2ecc71)",
        "p4" => "var(--c-p4, #a855f7)",
        "p5" => "var(--c-p5, #e74c3c)",
        _    => "var(--c-accent, #f39c12)",
    };

    // Mid-tone shade used for backgrounds (datasheet headers, bordered boxes)
    public static string GetAccentColor(string playerId) => playerId.ToLowerInvariant() switch
    {
        "p1" => "#a04000",
        "p2" => "#2e86c1",
        "p3" => "#1e8449",
        "p4" => "#7c3aed",
        "p5" => "#c0392b",
        _    => "#d68910",
    };

    public static string GetGradientColor(string playerId) => playerId.ToLowerInvariant() switch
    {
        "p1" => "darkred",
        "p2" => "#154360",
        "p3" => "#145a32",
        "p4" => "#4a235a",
        "p5" => "#641e16",
        _    => "#7e5109",
    };

    public static string GetLabel(string playerId)
    {
        if (int.TryParse(playerId.TrimStart('p', 'P'), out var n))
            return $"P{n}";
        return playerId.ToUpperInvariant();
    }
}
