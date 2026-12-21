using Bunit;
using FluentAssertions;
using Warhammer.Components.UI;
using Warhammer.Models.Campaign;
using TestContext = Bunit.TestContext;
using CampaignModel = Warhammer.Models.Campaign.Campaign;

namespace Warhammer.Tests.Components;

// Holder colours follow the campaign's seats: s1/s2 take the p1/p2 colours, and an army sheet id
// that is not a seat (a GM army on p1 in a new campaign) is not painted as a player.
public class CampaignMapSeatColourTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public CampaignMapSeatColourTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<CampaignMap> Render(string holder, params string[] seats) =>
        _ctx.RenderComponent<CampaignMap>(p =>
        {
            p.Add(c => c.Surface, WorldSurfaceSettings.From(new CampaignModel { MapSeed = 1, MapBiome = "tomb" }));
            p.Add(c => c.Nodes, new List<Node> { new Territory { Id = "t1", Name = "Ridge", X = 0.2, Y = 0.5, ControllingPlayerId = holder } });
            p.Add(c => c.Players, seats.Select(s => new CampaignPlayer { Id = s }).ToList());
        });

    [Fact]
    public void Seat_s2_takes_the_second_player_colour()
        => Render("s2", "s1", "s2").Find("[data-node-id='t1']").ClassList.Should().Contain("node-p2");

    [Fact]
    public void A_sheet_id_that_is_not_a_seat_is_neutral()
        => Render("p1", "s1", "s2").Find("[data-node-id='t1']").ClassList.Should().Contain("node-neutral");

    public void Dispose() => _ctx.Dispose();
}
