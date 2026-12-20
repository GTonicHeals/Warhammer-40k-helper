using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Campaign;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

// The War Room (the TV) shows the player's view: faces from the revealed snapshot, the party token,
// the faction card, counts from what the player knows, and live updates from the GM's writes.
public class WarRoomTabletopTests : SqliteTestBase, IDisposable
{
    private const string GmArmyName = "Hammer of Macragge";
    private const string UltramarinesColour = "#3f7fe0";
    private const string UltramarinesCredit = "Primaris squad";

    private readonly TestContext _ctx = new();
    private readonly CampaignChangeNotifier _notifier = new();
    private readonly IDbContextFactory<Warhammer.Data.AppDbContext> _factory;
    private readonly HoldableFactory _crusadeFactory;

    public WarRoomTabletopTests()
    {
        _factory = CreateFactory();
        var campaigns = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);
        _ctx.Services.AddSingleton(_notifier);
        _ctx.Services.AddSingleton(campaigns);
        _crusadeFactory = new HoldableFactory(_factory);
        _ctx.Services.AddSingleton(new CrusadeManagerService(_crusadeFactory, campaigns, NullLogger<CrusadeManagerService>.Instance));
        _ctx.Services.AddSingleton(new ExpeditionService(_factory, campaigns, _notifier));
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private CampaignManagerService Campaigns  => _ctx.Services.GetRequiredService<CampaignManagerService>();
    private CrusadeManagerService  Crusades   => _ctx.Services.GetRequiredService<CrusadeManagerService>();
    private ExpeditionService      Expedition => _ctx.Services.GetRequiredService<ExpeditionService>();

    // t1: visible, held by the GM army (seat p2). t2: visible, nobody. t3: hidden.
    private async Task SeedAsync(bool secondPlayerArmy = false)
    {
        var campaign = await Campaigns.LoadCampaignAsync();
        await Crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "tau1", ArmyName = "Farsight Hunters", Faction = "T'au Empire", PlayerId = "p1" });
        await Crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "gm1", ArmyName = GmArmyName, Faction = "Space Marines", PlayerId = "p2", IsGmArmy = true });
        if (secondPlayerArmy)
            await Crusades.SaveCrusadeAsync(new OrderOfBattle { Id = "tau2", ArmyName = "Second Sept", Faction = "T'au Empire", PlayerId = "p1" });

        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Hive Tarsus", IsPublic = true, X = 0.2, Y = 0.2,
                                              ControllingPlayerId = "p2", ControllingOrderId = "gm1", ConnectedNodeIds = { "t2", "t3" } });
        campaign.MapNodes.Add(new Territory { Id = "t2", Name = "Kroot Encampment", IsPublic = true, X = 0.5, Y = 0.5,
                                              ConnectedNodeIds = { "t1" } });
        campaign.MapNodes.Add(new Territory { Id = "t3", Name = "Secret Vault", X = 0.8, Y = 0.8, ConnectedNodeIds = { "t1" } });
        await Campaigns.SaveCampaignAsync(campaign);
    }

    private IRenderedComponent<WarRoom> RenderPage()
    {
        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForElement(".map-node[data-node-id='t1']");
        return cut;
    }

    private static string Count(IRenderedComponent<WarRoom> cut, string pill) =>
        cut.Find($"#wr-pill-{pill} strong").TextContent.Trim();

    private static string Terr(IRenderedComponent<WarRoom> cut, string playerId) =>
        cut.Find($"#wr-terr-{playerId}").TextContent.Trim();

    [Fact]
    public async Task Unrevealed_gm_territory_shows_a_question_mark_and_counts_as_unknown()
    {
        await SeedAsync();
        var cut = RenderPage();

        cut.Find(".map-node-face[data-face='t1']").ClassList.Should().Contain("unknown");
        Count(cut, "unknown").Should().Be("2", "t2 was never revealed either");
        Count(cut, "gm").Should().Be("0");
        Count(cut, "nobody").Should().Be("0");
        cut.FindAll(".wr-strip-gm").Should().BeEmpty();
        cut.Find(".wr-strip-unknown").GetAttribute("style").Should().Contain("width:100%");
        Terr(cut, "p2").Should().Be("0");
        cut.Markup.Should().NotContain(GmArmyName);

        // The card trusts its caller: nothing of the live holder leaks through it.
        await cut.Find(".map-node[data-node-id='t1']").ClickAsync(new MouseEventArgs());
        cut.Find("#fc-overlay").TextContent.Should().Contain("controller unknown");
        cut.Markup.Should().NotContain(GmArmyName)
            .And.NotContain(UltramarinesColour)
            .And.NotContain(UltramarinesCredit)
            .And.NotContain("Space Marines")
            .And.NotContain("Ultramarines");
        cut.Find(".wr-side-col").TextContent.Should().Contain("NO INTEL");
    }

    [Fact]
    public async Task Revealed_gm_territory_shows_its_faction()
    {
        await SeedAsync();
        await Campaigns.RevealOwnerAsync("t1");
        var cut = RenderPage();

        var face = cut.Find(".map-node-face[data-face='t1']");
        face.ClassList.Should().NotContain("unknown");
        face.GetAttribute("style").Should().Contain(UltramarinesColour);
        Count(cut, "gm").Should().Be("1");
        Count(cut, "unknown").Should().Be("1");
        Terr(cut, "p2").Should().Be("1");

        await cut.Find(".map-node[data-node-id='t1']").ClickAsync(new MouseEventArgs());
        var card = cut.Find("#fc-overlay").TextContent;
        card.Should().Contain(GmArmyName).And.Contain("Kroot Encampment");
        card.Should().NotContain("Secret Vault", "links name only visible territories");
        cut.Find(".wr-side-col").TextContent.Should().Contain(GmArmyName.ToUpperInvariant());
    }

    [Fact]
    public async Task Clicking_a_territory_opens_the_faction_card_and_reveals_nothing()
    {
        await SeedAsync();
        var cut = RenderPage();

        await cut.Find(".map-node[data-node-id='t1']").ClickAsync(new MouseEventArgs());
        cut.FindAll("#fc-overlay").Should().ContainSingle();
        await cut.Find("#fc-close").ClickAsync(new MouseEventArgs());
        cut.FindAll("#fc-overlay").Should().BeEmpty();

        var saved = (await Campaigns.LoadCampaignAsync()).MapNodes.OfType<Territory>().Single(t => t.Id == "t1");
        saved.OwnerKnown.Should().BeFalse();
    }

    [Fact]
    public async Task The_party_token_is_drawn_on_its_territory()
    {
        await SeedAsync();
        (await Expedition.MovePartyAsync("t2")).Should().BeTrue();
        var expedition = await Expedition.GetAsync();
        var cut = RenderPage();

        var party = cut.Find("#map-party");
        party.GetAttribute("style").Should().Contain("left:50.00%");
        cut.Find(".map-party-token").GetAttribute("style").Should().Contain(ExpeditionService.TokenUrl(expedition));
    }

    [Fact]
    public async Task No_party_army_means_no_token_and_no_error()
    {
        await SeedAsync(secondPlayerArmy: true);
        (await Expedition.MovePartyAsync("t2")).Should().BeTrue();
        var cut = RenderPage();

        cut.FindAll("#map-party").Should().BeEmpty();
        cut.FindAll(".map-node").Should().HaveCount(2);
        cut.Find("#wr-pill-party").TextContent.Should().Contain("PLAYER");
    }

    [Fact]
    public async Task A_party_held_territory_counts_for_the_party_in_its_colour()
    {
        await SeedAsync();
        var campaign = await Campaigns.LoadCampaignAsync();
        campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t2").ControllingPlayerId = "p1";
        await Campaigns.SaveCampaignAsync(campaign);
        var cut = RenderPage();

        Count(cut, "party").Should().Be("1");
        cut.Find("#wr-pill-party").TextContent.Should().Contain("T'AU EMPIRE");
        cut.Find(".wr-strip-party").GetAttribute("style").Should().Contain("#e0702a");
        cut.Find(".map-node-face[data-face='t2']").GetAttribute("style").Should().Contain("#e0702a");
        Terr(cut, "p1").Should().Be("1");
    }

    [Fact]
    public async Task A_reveal_elsewhere_updates_the_war_room_live()
    {
        await SeedAsync();
        var cut = RenderPage();
        cut.Find(".map-node-face[data-face='t1']").ClassList.Should().Contain("unknown");

        // The GM's tab: its own scoped service, sharing the singleton notifier.
        var gmTab = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);
        await gmTab.RevealOwnerAsync("t1");

        cut.WaitForAssertion(() =>
            cut.Find(".map-node-face[data-face='t1']").ClassList.Should().NotContain("unknown"));
        Count(cut, "gm").Should().Be("1");
    }

    [Fact]
    public async Task A_change_after_the_page_is_gone_is_ignored()
    {
        await SeedAsync();
        var cut = RenderPage();
        _ctx.DisposeComponents();

        var gmTab = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);
        var act = () => gmTab.RevealOwnerAsync("t1");
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Hiding_the_selected_territory_elsewhere_clears_the_side_panel()
    {
        await SeedAsync();
        var cut = RenderPage();
        await cut.Find(".map-node[data-node-id='t2']").ClickAsync(new MouseEventArgs());
        cut.Find(".wr-side-col").TextContent.Should().Contain("KROOT ENCAMPMENT");

        // The GM hides it, rewrites its text and saves from another tab.
        var gmTab = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);
        var campaign = await gmTab.LoadCampaignAsync();
        var t2 = campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t2");
        t2.IsPublic = false;
        t2.Description = "The kroot are traitors";
        await gmTab.SaveCampaignAsync(campaign);

        cut.WaitForAssertion(() => cut.FindAll(".map-node[data-node-id='t2']").Should().BeEmpty());
        cut.Find(".wr-side-col").TextContent.Should().Contain("[ SELECT A NODE ]");
        cut.Markup.Should().NotContain("The kroot are traitors").And.NotContain("Kroot Encampment");
    }

    [Fact]
    public async Task Hiding_the_selected_event_elsewhere_clears_the_side_panel()
    {
        await SeedAsync();
        var seeded = await Campaigns.LoadCampaignAsync();
        seeded.MapNodes.Add(new CampaignEvent { Id = "e1", Name = "Ambush", IsEventRevealed = true, X = 0.4, Y = 0.4 });
        await Campaigns.SaveCampaignAsync(seeded);
        var cut = RenderPage();
        await cut.Find(".map-node[data-node-id='e1']").ClickAsync(new MouseEventArgs());
        cut.Find(".wr-side-col").TextContent.Should().Contain("AMBUSH");

        var gmTab = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);
        var campaign = await gmTab.LoadCampaignAsync();
        var e1 = campaign.MapNodes.OfType<CampaignEvent>().Single();
        e1.IsEventRevealed = false;
        e1.SecretEventText = "Orks in the reeds";
        await gmTab.SaveCampaignAsync(campaign);

        cut.WaitForAssertion(() => cut.FindAll(".map-node[data-node-id='e1']").Should().BeEmpty());
        cut.Find(".wr-side-col").TextContent.Should().Contain("[ SELECT A NODE ]");
        cut.Markup.Should().NotContain("Orks in the reeds");
    }

    [Fact]
    public async Task Making_the_selected_note_private_elsewhere_clears_the_side_panel()
    {
        await SeedAsync();
        var seeded = await Campaigns.LoadCampaignAsync();
        seeded.GmNotebook.Add(new GmNote { Id = "n1", Title = "Landing Zone", Content = "Drop here", IsPublic = true, X = 0.3, Y = 0.3 });
        await Campaigns.SaveCampaignAsync(seeded);
        var cut = RenderPage();
        await cut.Find(".map-note-pin[data-node-id='n1']").ClickAsync(new MouseEventArgs());
        cut.Find(".wr-side-col").TextContent.Should().Contain("LANDING ZONE");

        var gmTab = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);
        var campaign = await gmTab.LoadCampaignAsync();
        var note = campaign.GmNotebook.Single(n => n.Id == "n1");
        note.IsPublic = false;
        note.Content = "Actually a trap";
        await gmTab.SaveCampaignAsync(campaign);

        cut.WaitForAssertion(() => cut.FindAll(".map-note-pin[data-node-id='n1']").Should().BeEmpty());
        cut.Find(".wr-side-col").TextContent.Should().Contain("[ SELECT A NODE ]");
        cut.Markup.Should().NotContain("LANDING ZONE").And.NotContain("Drop here");
    }

    [Fact]
    public async Task An_older_reload_finishing_last_does_not_bring_back_a_hidden_territory()
    {
        await SeedAsync();
        var cut = RenderPage();
        var gmTab = new CampaignManagerService(_factory, NullLogger<CampaignManagerService>.Instance, _notifier);

        // Reload A reads the campaign with the vault revealed, then stalls before it can assign.
        var holdA = _crusadeFactory.HoldNext();
        var campaign = await gmTab.LoadCampaignAsync();
        campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t3").IsPublic = true;
        await gmTab.SaveCampaignAsync(campaign);

        // Reload B reads the vault hidden again and finishes first.
        campaign = await gmTab.LoadCampaignAsync();
        campaign.MapNodes.OfType<Territory>().Single(t => t.Id == "t3").IsPublic = false;
        await gmTab.SaveCampaignAsync(campaign);
        cut.WaitForAssertion(() => cut.FindAll(".map-node[data-node-id='t3']").Should().BeEmpty());

        // A finishes last with its stale read: it must not be applied.
        holdA.SetResult();
        await Task.Delay(50);
        cut.Render();
        cut.FindAll(".map-node[data-node-id='t3']").Should().BeEmpty();
        cut.Markup.Should().NotContain("Secret Vault");
    }

    // Lets a test hold the next CreateDbContextAsync call until it releases it.
    private sealed class HoldableFactory(IDbContextFactory<Warhammer.Data.AppDbContext> inner)
        : IDbContextFactory<Warhammer.Data.AppDbContext>
    {
        private TaskCompletionSource? _next;

        public TaskCompletionSource HoldNext() =>
            _next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public Warhammer.Data.AppDbContext CreateDbContext() => inner.CreateDbContext();

        public async Task<Warhammer.Data.AppDbContext> CreateDbContextAsync(CancellationToken ct = default)
        {
            var hold = Interlocked.Exchange(ref _next, null);
            if (hold is not null) await hold.Task;
            return inner.CreateDbContext();
        }
    }

    public new void Dispose()
    {
        _ctx.Dispose();
        base.Dispose();
    }
}
