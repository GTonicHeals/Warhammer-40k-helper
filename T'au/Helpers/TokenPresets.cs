namespace Warhammer.Helpers;

public sealed record TokenPreset(string Id, string Name, string Url);

public static class TokenPresets
{
    public const string DefaultId = "crisis";

    public static IReadOnlyList<TokenPreset> All { get; } =
    [
        new("crisis", "Crisis suit", "img/tokens/crisis.jpg"),
        new("commander", "Commander", "img/tokens/commander.jpg"),
        new("stealth", "Stealth suit", "img/tokens/stealth.jpg"),
        new("ethereal", "Ethereal", "img/tokens/ethereal.jpg"),
        new("crisis-team", "Crisis team", "img/tokens/crisis-team.jpg"),
    ];

    public static TokenPreset? Find(string id) =>
        All.FirstOrDefault(p => p.Id == id);

    public static IReadOnlyList<TokenPreset> ForFaction(string? faction) =>
        FactionArt.For(faction).Key == "tau" ? All : [];
}
