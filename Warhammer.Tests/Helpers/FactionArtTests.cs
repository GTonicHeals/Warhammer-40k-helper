using FluentAssertions;
using Warhammer.Helpers;

namespace Warhammer.Tests.Helpers;

public class FactionArtTests
{
    [Theory]
    [InlineData("T'au Empire", "tau")] [InlineData("Tau Empire", "tau")] [InlineData("T’au Empire", "tau")]
    [InlineData("Space Marines", "ultramarines")] [InlineData("Ultramarines", "ultramarines")]
    [InlineData("Chaos Space Marines", "renegades")] [InlineData("Renegades", "renegades")]
    [InlineData("Xenos - T'au Empire", "tau")] [InlineData("Imperium - Adeptus Astartes - Space Marines", "ultramarines")]
    [InlineData("Imperium - Adeptus Astartes - Raven Guard", "other")] [InlineData("Chaos - Chaos Space Marines", "renegades")]
    [InlineData("Tauntaun Riders", "other")]
    [InlineData("Astra Militarum", "other")] [InlineData(null, "other")] [InlineData("", "other")]
    public void For_matches_faction_names(string? faction, string key) =>
        FactionArt.For(faction).Key.Should().Be(key);

    [Fact]
    public void Other_factions_have_no_art_and_keep_their_name()
    {
        var look = FactionArt.For("Astra Militarum");
        look.IconUrl.Should().BeNull();
        look.CardUrl.Should().BeNull();
        look.Name.Should().Be("Astra Militarum");
        look.Colour.Should().Be("#8a8270");
    }

    [Fact]
    public void Colours_match_the_spec()
    {
        FactionArt.For("T'au Empire").Colour.Should().Be("#e0702a");
        FactionArt.For("Ultramarines").Colour.Should().Be("#3f7fe0");
        FactionArt.For("Renegades").Colour.Should().Be("#b8322a");
    }

    [Fact]
    public void Every_art_file_exists_in_wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "T'au", "wwwroot")))
            dir = dir.Parent;
        (dir is null).Should().BeFalse();
        var root = Path.Combine(dir!.FullName, "T'au", "wwwroot");

        var urls = new[] { "T'au Empire", "Ultramarines", "Renegades" }
            .Select(FactionArt.For)
            .SelectMany(l => new[] { l.IconUrl, l.CardUrl })
            .Concat(TokenPresets.All.Select(p => p.Url))
            .ToList();
        urls.Should().HaveCount(11);
        foreach (var url in urls)
        {
            url.Should().NotBeNull();
            File.Exists(Path.Combine(root, url!)).Should().BeTrue($"{url} should exist");
        }
    }

    [Fact]
    public void Unknown_prefixed_faction_keeps_its_full_name() =>
        FactionArt.For("Imperium - Adeptus Astartes - Raven Guard").Name
            .Should().Be("Imperium - Adeptus Astartes - Raven Guard");

    [Fact]
    public void Presets_offered_for_prefixed_tau_string() =>
        TokenPresets.ForFaction("Xenos - T'au Empire").Should().BeEquivalentTo(TokenPresets.All);

    [Fact]
    public void Presets_are_offered_only_to_tau()
    {
        TokenPresets.ForFaction("T'au Empire").Select(p => p.Id)
            .Should().Equal("crisis", "commander", "stealth", "ethereal", "crisis-team");
        TokenPresets.ForFaction("Space Marines").Should().BeEmpty();
        TokenPresets.Find("commander")!.Name.Should().Be("Commander");
    }
}
