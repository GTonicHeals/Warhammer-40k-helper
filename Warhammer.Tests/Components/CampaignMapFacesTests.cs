using Bunit;
using FluentAssertions;
using Warhammer.Components.UI;
using Warhammer.Helpers;
using Warhammer.Models.Campaign;
using TestContext = Bunit.TestContext;
using CampaignModel = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Components;

public class CampaignMapFacesTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public CampaignMapFacesTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    private static Territory Terr(string id = "t1", string? holder = "p2") =>
        new() { Id = id, Name = "Ridge", X = 0.25, Y = 0.5, ControllingPlayerId = holder };

    private IRenderedComponent<CampaignMap> Render(List<Node> nodes,
        IReadOnlyDictionary<string, NodeFace>? faces = null, string? party = null, string? token = null) =>
        _ctx.RenderComponent<CampaignMap>(p =>
        {
            p.Add(c => c.Surface, WorldSurfaceSettings.From(new CampaignModel { MapSeed = 1, MapBiome = "tomb" }));
            p.Add(c => c.Nodes, nodes);
            if (faces != null) p.Add(c => c.Faces, faces);
            if (party != null) p.Add(c => c.PartyNodeId, party);
            if (token != null) p.Add(c => c.PartyTokenUrl, token);
        });

    [Fact]
    public void A_face_replaces_the_pip_and_uses_its_colour_and_icon()
    {
        var faces = new Dictionary<string, NodeFace> { ["t1"] = new("#e0702a", "img/f/tau.png", false, "T'au") };
        var cut = Render(new() { Terr("t1", "p1") }, faces);

        var face = cut.Find("[data-face='t1']");
        face.GetAttribute("style").Should().Contain("--c:#e0702a").And.Contain("img/f/tau.png");
        face.ClassList.Should().NotContain("unknown");
        cut.FindAll(".map-node-pip").Should().BeEmpty();
        cut.Find("[data-node-id='t1']").GetAttribute("aria-label").Should().Be("Ridge, T'au");
    }

    [Fact]
    public void An_unknown_face_shows_a_question_mark_and_no_seat_colour()
    {
        var faces = new Dictionary<string, NodeFace> { ["t1"] = new("#8a8270", null, true, "Unknown") };
        var cut = Render(new() { Terr("t1", "p2") }, faces);

        var face = cut.Find("[data-face='t1']");
        face.ClassList.Should().Contain("unknown");
        face.TextContent.Trim().Should().Be("?");
        var node = cut.Find("[data-node-id='t1']");
        node.ClassList.Should().NotContain(new[] { "node-p1", "node-p2", "node-neutral" });
    }

    [Fact]
    public void The_party_token_sits_on_its_territory()
    {
        var cut = Render(new() { Terr() }, party: "t1", token: "img/tokens/crisis.jpg");

        var party = cut.Find("#map-party");
        party.GetAttribute("style").Should().Contain("left:25.00%").And.Contain("top:50.00%");
        cut.Find(".map-party-token").GetAttribute("style").Should().Contain("img/tokens/crisis.jpg");
        party.TextContent.Should().Contain("Party");
    }

    [Fact]
    public void No_party_token_when_its_territory_is_not_drawn()
    {
        Render(new() { Terr() }, party: "gone", token: "x.jpg").FindAll("#map-party").Should().BeEmpty();
    }

    [Fact]
    public void Without_faces_the_map_renders_as_before()
    {
        var cut = Render(new() { Terr("t1", "p2") });

        cut.FindAll("[data-face]").Should().BeEmpty();
        cut.FindAll("#map-party").Should().BeEmpty();
        cut.Find("[data-node-id='t1']").ClassList.Should().Contain("node-p2");
        cut.FindAll(".map-node-pip").Should().HaveCount(1);
    }

    public void Dispose() => _ctx.Dispose();
}
