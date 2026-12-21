using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Crusade;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Services;
using Warhammer.Services.Auth;
using Warhammer.Tests.Services;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class CrusadeManagerTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly TempWebRoot _webRoot = new();

    public CrusadeManagerTests()
    {
        _webRoot.WriteRosterFile("p1", PlayerSetupServiceTests.TauSheet);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var factory = CreateFactory();
        var campaigns = new CampaignManagerService(factory, NullLogger<CampaignManagerService>.Instance);
        _ctx.Services.AddSingleton(campaigns);
        _ctx.Services.AddSingleton(new CrusadeManagerService(factory, campaigns, NullLogger<CrusadeManagerService>.Instance));
        _ctx.Services.AddSingleton(new RosterLoadService(_webRoot.BuildMockEnv().Object, NullLogger<RosterLoadService>.Instance));
    }

    private CrusadeManagerService Crusades => _ctx.Services.GetRequiredService<CrusadeManagerService>();

    private async Task SeedSeatedAsync()
    {
        var campaigns = _ctx.Services.GetRequiredService<CampaignManagerService>();
        var c = await campaigns.LoadCampaignAsync();
        c.Players.Add(new CampaignPlayer { Id = "s1", Name = "Aun'Va" });
        await campaigns.SaveCampaignAsync(c);
        await Crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "A", ArmyName = "Vior'la Sept", PlayerId = "p1", SeatId = "s1" });
    }

    [Fact]
    public async Task Non_gm_cannot_create_or_delete()
    {
        _ctx.AddTestAuthorization().SetAuthorized("player");
        await SeedSeatedAsync();
        var cut = _ctx.RenderComponent<CrusadeManager>();
        cut.WaitForElement(".crusade-card");

        cut.FindAll(".new-crusade-form").Should().BeEmpty();
        cut.FindAll(".crusade-delete-btn").Should().BeEmpty();
    }

    [Fact]
    public async Task Seated_army_shows_its_player_name()
    {
        _ctx.AddTestAuthorization().SetAuthorized("player");
        await SeedSeatedAsync();
        var cut = _ctx.RenderComponent<CrusadeManager>();

        cut.WaitForElement(".crusade-card .seat-badge").TextContent.Should().Contain("Aun'Va");
    }

    [Fact]
    public async Task Gm_form_creates_a_gm_army()
    {
        _ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role);
        var cut = _ctx.RenderComponent<CrusadeManager>();
        cut.WaitForElement(".new-crusade-form select");

        cut.Find(".new-crusade-form").TextContent.Should().Contain("Begin a New GM Army");
        await cut.Find(".new-crusade-form input").ChangeAsync(new ChangeEventArgs { Value = "Hollow Wing" });
        await cut.Find(".new-crusade-form select").ChangeAsync(new ChangeEventArgs { Value = "p1" });
        await cut.Find(".new-crusade-form .btn-warning").ClickAsync(new());

        var army = Crusades.Crusades.Should().ContainSingle().Subject;
        army.IsGmArmy.Should().BeTrue();
        army.SeatId.Should().BeNull();
    }

    public new void Dispose()
    {
        _ctx.Dispose();
        _webRoot.Dispose();
        base.Dispose();
    }
}
