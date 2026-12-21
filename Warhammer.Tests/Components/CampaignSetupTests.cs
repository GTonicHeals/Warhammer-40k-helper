using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Campaign;
using Warhammer.Services;
using Warhammer.Services.Auth;
using Warhammer.Tests.Services;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class CampaignSetupTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly TempWebRoot _webRoot = new();

    public CampaignSetupTests()
    {
        _webRoot.WriteRosterFile("p1", PlayerSetupServiceTests.TauSheet);
        _webRoot.WriteRosterFile("p3", PlayerSetupServiceTests.OtherSheet);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var factory = CreateFactory();
        var campaigns = new CampaignManagerService(factory, NullLogger<CampaignManagerService>.Instance);
        var crusades = new CrusadeManagerService(factory, campaigns, NullLogger<CrusadeManagerService>.Instance);
        var rosters = new RosterLoadService(_webRoot.BuildMockEnv().Object, NullLogger<RosterLoadService>.Instance);
        _ctx.Services.AddSingleton(campaigns);
        _ctx.Services.AddSingleton(crusades);
        _ctx.Services.AddSingleton(rosters);
        _ctx.Services.AddSingleton(new PlayerSetupService(factory, campaigns, crusades, rosters, NullLogger<PlayerSetupService>.Instance));
        _ctx.Services.AddSingleton(new ExpeditionService(factory, campaigns));
        _ctx.Services.AddSingleton(new CampaignBookService(factory, campaigns, NullLogger<CampaignBookService>.Instance));
        _ctx.Services.AddSingleton(new CampaignChangeNotifier());
        campaigns.CreateCampaignAsync("Fresh").GetAwaiter().GetResult();
    }

    private CampaignManagerService Campaigns => _ctx.Services.GetRequiredService<CampaignManagerService>();
    private string Uri => _ctx.Services.GetRequiredService<NavigationManager>().Uri;

    private void AsGm() => _ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role);

    private IRenderedComponent<CampaignSetup> RenderSetup()
    {
        var cut = _ctx.RenderComponent<CampaignSetup>();
        cut.WaitForElement(".setup-name");
        return cut;
    }

    private static async Task FillAsync(IRenderedComponent<CampaignSetup> cut, string name, string supply = "1000")
    {
        await cut.Find(".setup-name").ChangeAsync(new ChangeEventArgs { Value = name });
        await cut.Find(".setup-sheet").ChangeAsync(new ChangeEventArgs { Value = "p1" });
        await cut.Find(".setup-supply").ChangeAsync(new ChangeEventArgs { Value = supply });
        cut.WaitForElement("[data-setup-unit='Breacher Team']");
        await cut.Find("[data-setup-unit='Breacher Team']").ClickAsync(new());
    }

    [Fact]
    public void Non_gm_sees_only_the_gm_notice()
    {
        _ctx.AddTestAuthorization().SetAuthorized("player");
        var cut = _ctx.RenderComponent<CampaignSetup>();
        cut.WaitForElement("#gm-only-notice");
        cut.FindAll(".setup-name").Should().BeEmpty();
    }

    [Fact]
    public async Task Done_creates_player_and_opens_editor()
    {
        AsGm();
        var cut = RenderSetup();
        await FillAsync(cut, "Aun'Va");

        await cut.Find("#setup-done").ClickAsync(new());

        cut.WaitForAssertion(() => Uri.Should().EndWith("campaign-editor"));
        Campaigns.Invalidate();
        var campaign = await Campaigns.LoadCampaignAsync();
        campaign.Players.Should().ContainSingle(p => p.Id == "s1" && p.Name == "Aun'Va");
        var army = _ctx.Services.GetRequiredService<CrusadeManagerService>().Crusades.Should().ContainSingle().Subject;
        army.SeatId.Should().Be("s1");
        army.Units.Should().ContainSingle(u => u.DatasheetName == "Breacher Team");
    }

    [Fact]
    public async Task Over_limit_total_is_red()
    {
        AsGm();
        var cut = RenderSetup();
        await FillAsync(cut, "Aun'Va", supply: "50");

        cut.Find(".setup-total").ClassList.Should().Contain("text-danger");
        cut.Find(".setup-total").TextContent.Should().Contain("90 / 50 pts");
        cut.Find("#setup-done").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task Missing_name_shows_error_and_stays()
    {
        AsGm();
        var cut = RenderSetup();
        await FillAsync(cut, " ");

        await cut.Find("#setup-done").ClickAsync(new());

        cut.WaitForElement(".alert-danger").TextContent.Should().Contain("needs a name");
        Uri.Should().NotEndWith("campaign-editor");
    }

    [Fact]
    public async Task Add_player_adds_a_second_card()
    {
        AsGm();
        var cut = RenderSetup();

        await cut.Find("#setup-add-player").ClickAsync(new());

        cut.FindAll(".setup-name").Should().HaveCount(2);
    }

    [Fact]
    public void Campaigns_new_opens_setup()
    {
        AsGm();
        var cut = _ctx.RenderComponent<Campaigns>();
        cut.WaitForElement("#new-campaign");

        cut.Find("#new-campaign").Click();

        cut.WaitForAssertion(() => Uri.Should().EndWith("campaign-setup"));
    }

    [Fact]
    public void Editor_shows_banner_and_add_player_when_no_players()
    {
        AsGm();
        var cut = _ctx.RenderComponent<CampaignEditor>();
        cut.WaitForElement("#no-players-banner").TextContent.Should().Contain("This campaign has no players yet.");
        cut.Find("#no-players-banner a").GetAttribute("href").Should().Be("campaign-setup");
        cut.Find("#add-player").GetAttribute("href").Should().Be("campaign-setup");
    }

    [Fact]
    public void War_room_banner_is_hidden_from_players()
    {
        _ctx.AddTestAuthorization().SetAuthorized("player");
        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForElement(".wr-root");
        cut.FindAll("#no-players-banner").Should().BeEmpty();
    }

    [Fact]
    public void War_room_banner_shows_for_gm()
    {
        AsGm();
        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForElement("#no-players-banner");
    }

    public new void Dispose()
    {
        _ctx.Dispose();
        _webRoot.Dispose();
        base.Dispose();
    }
}
