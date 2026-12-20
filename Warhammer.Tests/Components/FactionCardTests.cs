using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Warhammer.Components.UI;
using Warhammer.Helpers;
using Warhammer.Models.Campaign;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class FactionCardTests : IDisposable
{
    private readonly TestContext _ctx = new();
    private int _closed;

    public FactionCardTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    private static Territory Terr() => new()
    {
        Name = "Hive Spire", Description = "Gun lines on the ridge", BuffEffect = "+1 CP",
        TerrainType = TerrainType.Ruins, ControllingOrderId = "secret-live-army",
    };

    private IRenderedComponent<FactionCard> Render(Territory t, SeenOwner seen, FactionLook? look, string label,
        IReadOnlyList<string>? links = null, bool party = false) =>
        _ctx.RenderComponent<FactionCard>(p => p
            .Add(x => x.Territory, t).Add(x => x.Seen, seen).Add(x => x.Look, look)
            .Add(x => x.OwnerLabel, label).Add(x => x.LinkNames, links ?? new List<string>())
            .Add(x => x.PartyHere, party)
            .Add(x => x.OnClose, EventCallback.Factory.Create(this, () => _closed++)));


    [Fact]
    public void Known_owner_shows_the_faction_art_and_holder()
    {
        var look = FactionArt.For("Ultramarines");
        var cut = Render(Terr(), new SeenOwner(SeenOwnerKind.GmArmy, "o1"), look, "Smurfs (Ultramarines)", new[] { "Ridge", "Docks" });

        cut.Find(".fc-art").GetAttribute("style").Should().Contain(look.CardUrl!);
        cut.Find(".fc-card").GetAttribute("style").Should().Contain(look.Colour);
        cut.Find(".fc-art").TextContent.Should().Contain("Hive Spire").And.Contain("Held by Smurfs (Ultramarines)");
        cut.Markup.Should().Contain("Ruins").And.Contain("Gun lines on the ridge").And.Contain("+1 CP")
            .And.Contain("Ridge, Docks").And.Contain(look.Credit);
        cut.Find(".fc-card").GetAttribute("role").Should().Be("dialog");
    }

    [Fact]
    public void Unknown_owner_shows_no_art_and_no_intel()
    {
        var cut = Render(Terr(), new SeenOwner(SeenOwnerKind.Unknown), null, "No intel");

        cut.FindAll(".fc-art").Should().ContainSingle().Which.ClassList.Should().Contain("unknown");
        cut.Markup.Should().NotContain("background-image");
        cut.Find(".fc-art").TextContent.Should().Contain("Hive Spire: controller unknown");
        cut.FindAll("dt").First(d => d.TextContent == "Controller").NextElementSibling!.TextContent.Should().Be("No intel");
        cut.Markup.Should().NotContain("secret-live-army");
    }

    [Fact]
    public void Seat_with_no_army_reads_as_unknown_not_held()
    {
        var cut = Render(Terr(), new SeenOwner(SeenOwnerKind.Seat, Seat: "gm"), null, "Unknown");

        cut.Find(".fc-art").ClassList.Should().Contain("unknown");
        cut.Markup.Should().NotContain("Held by");
        cut.FindAll("dt").First(d => d.TextContent == "Controller").NextElementSibling!.TextContent.Should().Be("No intel");
    }

    [Fact]
    public void Empty_fields_read_no_intel()
    {
        var t = new Territory { Name = "Bare", Description = "", BuffEffect = "" };
        var cut = Render(t, new SeenOwner(SeenOwnerKind.Nobody), FactionArt.Neutral, "Nobody");

        foreach (var key in new[] { "Sitrep", "Buff", "Links" })
            cut.FindAll("dt").First(d => d.TextContent == key).NextElementSibling!.TextContent.Should().Be("No intel");
    }

    [Fact]
    public void Party_row_only_when_the_party_is_here()
    {
        Render(Terr(), new SeenOwner(SeenOwnerKind.Party), FactionArt.For("Tau"), "T'au Empire").Markup
            .Should().NotContain("The party is here");
        Render(Terr(), new SeenOwner(SeenOwnerKind.Party), FactionArt.For("Tau"), "T'au Empire", party: true).Markup
            .Should().Contain("The party is here");
    }

    [Fact]
    public void Close_button_backdrop_and_escape_all_close()
    {
        var cut = Render(Terr(), new SeenOwner(SeenOwnerKind.Nobody), FactionArt.Neutral, "Nobody");
        cut.Find("#fc-close").Click();
        cut.Find("#fc-overlay").Click();
        cut.Find(".fc-card").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _closed.Should().Be(3);
    }

    public void Dispose() => _ctx.Dispose();
}
