using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Campaign;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Services.Auth;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class CampaignEditorHolderTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();

    public CampaignEditorHolderTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role);
        var campaigns = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        _ctx.Services.AddSingleton(campaigns);
        _ctx.Services.AddSingleton(new CrusadeManagerService(CreateFactory(), campaigns, NullLogger<CrusadeManagerService>.Instance));
        _ctx.Services.AddSingleton(new ExpeditionService(CreateFactory(), campaigns));
    }

    private CampaignManagerService Fresh() => new(CreateFactory(), NullLogger<CampaignManagerService>.Instance);

    private async Task<IRenderedComponent<CampaignEditor>> RenderAsync(int gmArmies, string? controllingPlayerId = null,
                                                                       bool partyArmy = false)
    {
        var campaigns = Fresh();
        var crusades = new CrusadeManagerService(CreateFactory(), campaigns, NullLogger<CrusadeManagerService>.Instance);
        for (var i = 1; i <= gmArmies; i++)
            await crusades.SaveCrusadeAsync(new OrderOfBattle { Id = $"gm{i}", ArmyName = $"Horde {i}", Faction = "Orks", PlayerId = "p2", IsGmArmy = true });
        if (partyArmy)
            await crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "party", ArmyName = "Shas Cadre", Faction = "Xenos - T'au Empire", PlayerId = "p1" });

        var campaign = await campaigns.LoadCampaignAsync();
        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Hab t1", X = 0.5, Y = 0.5, ControllingPlayerId = controllingPlayerId });
        await campaigns.SaveCampaignAsync(campaign);

        var cut = _ctx.RenderComponent<CampaignEditor>();
        cut.WaitForElement(".map-node[data-node-id='t1']");
        await cut.Find(".map-node[data-node-id='t1']").ClickAsync(new MouseEventArgs());
        return cut;
    }

    private async Task<Territory> SavedAsync() =>
        (await Fresh().LoadCampaignAsync()).MapNodes.OfType<Territory>().Single(t => t.Id == "t1");

    private static Task Pick(IRenderedComponent<CampaignEditor> cut, string value) =>
        cut.Find("#ce-controller").ChangeAsync(new ChangeEventArgs { Value = value });

    [Fact]
    public async Task Gm_armies_are_listed_as_holders()
    {
        var cut = await RenderAsync(2);

        var options = cut.FindAll("#ce-controller option").Select(o => (o.GetAttribute("value"), o.TextContent.Trim())).ToList();
        options.Should().Contain(("order:gm1", "Horde 1 — Orks (GM)"));
        options.Should().Contain(("order:gm2", "Horde 2 — Orks (GM)"));
        options.First().Should().Be(("", "— Nobody —"));
    }

    [Fact]
    public async Task Picking_a_gm_army_sets_army_and_its_seat()
    {
        var cut = await RenderAsync(2);

        await Pick(cut, "order:gm2");
        await cut.Find("#campaign-save").ClickAsync(new MouseEventArgs());

        var saved = await SavedAsync();
        saved.ControllingOrderId.Should().Be("gm2");
        saved.ControllingPlayerId.Should().Be("p2");
    }

    [Fact]
    public async Task Picking_a_seat_clears_the_army()
    {
        var cut = await RenderAsync(2, partyArmy: true);
        await Pick(cut, "order:gm1");

        await Pick(cut, "p1");
        await cut.Find("#campaign-save").ClickAsync(new MouseEventArgs());

        var saved = await SavedAsync();
        saved.ControllingOrderId.Should().BeNull();
        saved.ControllingPlayerId.Should().Be("p1");
    }

    [Fact]
    public async Task Gm_seat_without_army_shows_the_army_not_set_warning()
    {
        var cut = await RenderAsync(2, controllingPlayerId: "p2");
        cut.FindAll("#ce-army-not-set").Should().HaveCount(1);

        await Pick(cut, "order:gm1");
        cut.FindAll("#ce-army-not-set").Should().BeEmpty();
    }

    [Fact]
    public async Task Only_seats_with_their_own_army_are_listed_by_army()
    {
        var cut = await RenderAsync(1, partyArmy: true);

        var options = cut.FindAll("#ce-controller option").Select(o => (o.GetAttribute("value"), o.TextContent.Trim())).ToList();
        options.Should().Equal(
            ("", "— Nobody —"),
            ("p1", "Player 1 — Shas Cadre"),
            ("order:gm1", "Horde 1 — Orks (GM)"));
    }

    [Fact]
    public async Task A_seat_the_territory_already_holds_stays_listed()
    {
        var cut = await RenderAsync(1, controllingPlayerId: "p2");

        var values = cut.FindAll("#ce-controller option").Select(o => o.GetAttribute("value")).ToList();
        values.Should().Contain("p2").And.NotContain("p1");
        cut.Find("#ce-controller").GetAttribute("value").Should().Be("p2");
    }

    public new void Dispose()
    {
        _ctx.Dispose();
        base.Dispose();
    }
}
