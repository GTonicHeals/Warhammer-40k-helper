using Bunit;
using Bunit.TestDoubles;
using Warhammer.Services.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Campaign;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class CampaignEditorTableModeTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();

    public CampaignEditorTableModeTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role);
        var campaignSvc = new CampaignManagerService(CreateFactory(), NullLogger<CampaignManagerService>.Instance);
        _ctx.Services.AddSingleton(campaignSvc);
        _ctx.Services.AddSingleton(new CrusadeManagerService(CreateFactory(), campaignSvc, NullLogger<CrusadeManagerService>.Instance));
        _ctx.Services.AddSingleton(new ExpeditionService(CreateFactory(), campaignSvc));
    }

    private CampaignManagerService Fresh() => new(CreateFactory(), NullLogger<CampaignManagerService>.Instance);

    [Fact]
    public async Task Play_swaps_the_map_editor_for_table_mode_and_quick_notes_autosave()
    {
        var cut = _ctx.RenderComponent<CampaignEditor>();
        cut.WaitForElement("#ce-mode-play");
        cut.FindAll(".gt-root").Should().BeEmpty("the editor opens in Prep");

        await cut.Find("#ce-mode-play").ClickAsync(new MouseEventArgs());
        cut.FindAll(".gt-root").Should().HaveCount(1);
        cut.FindAll(".ce-form-panel").Should().BeEmpty("node editing is a Prep job");

        await cut.Find("#gt-capture-open").ClickAsync(new MouseEventArgs());
        await cut.Find("#gt-capture-input").InputAsync(new() { Value = "P1 bribed the Kroot" });
        await cut.Find("#gt-capture-form").SubmitAsync();

        var saved = await Fresh().LoadCampaignAsync();
        saved.GmNotebook.Should().ContainSingle(n => n.Title == "P1 bribed the Kroot" && n.IsInbox);

        await cut.Find("#ce-mode-prep").ClickAsync(new MouseEventArgs());
        cut.FindAll(".gt-root").Should().BeEmpty();
        cut.FindAll(".ce-form-panel").Should().HaveCount(1);
    }

    [Fact]
    public async Task Prep_note_pin_opens_the_peek_and_Edit_leaves_the_edit_card()
    {
        var svc = Fresh();
        var campaign = await svc.LoadCampaignAsync();
        campaign.GmNotebook.Add(new Warhammer.Models.Campaign.GmNote
        {
            Title = "Vault of Tarsus", Summary = "Sealed since M39", Secret = "Holds a C'tan shard", X = 0.4, Y = 0.4,
        });
        await svc.SaveCampaignAsync(campaign);
        var noteId = campaign.GmNotebook.Single().Id;

        var cut = _ctx.RenderComponent<CampaignEditor>();
        cut.WaitForElement($".map-note-pin[data-node-id='{noteId}']");
        await cut.Find($".map-note-pin[data-node-id='{noteId}']").ClickAsync(new MouseEventArgs());

        var peek = cut.Find("#gnp-overlay");
        peek.TextContent.Should().Contain("Sealed since M39").And.Contain("Holds a C'tan shard");
        cut.FindAll("#gnp-reveal").Should().BeEmpty("Prep has no reveal flow");

        await cut.Find("#gnp-edit").ClickAsync(new MouseEventArgs());
        cut.FindAll("#gnp-overlay").Should().BeEmpty();
        cut.Find(".ce-editor-title-input").GetAttribute("value").Should().Be("Vault of Tarsus");
    }

    private async Task<IRenderedComponent<CampaignEditor>> PlayWithPartyAsync()
    {
        var campaigns = Fresh();
        var crusades = new CrusadeManagerService(CreateFactory(), campaigns, NullLogger<CrusadeManagerService>.Instance);
        await crusades.SaveCrusadeAsync(new Warhammer.Models.Crusade.OrderOfBattle
            { Id = "o-tau", ArmyName = "Vior'la Hunters", Faction = "T'au Empire", PlayerId = "p1" });
        await crusades.SaveCrusadeAsync(new Warhammer.Models.Crusade.OrderOfBattle
            { Id = "gm1", ArmyName = "Bad Moons", Faction = "Orks", PlayerId = "p2", IsGmArmy = true });

        var campaign = await campaigns.LoadCampaignAsync();
        campaign.MapNodes.Add(new Warhammer.Models.Campaign.Territory
            { Id = "vis", Name = "Hive Tarsus", X = 0.4, Y = 0.4, IsPublic = true, ControllingPlayerId = "p2", ControllingOrderId = "gm1" });
        campaign.MapNodes.Add(new Warhammer.Models.Campaign.Territory { Id = "hid", Name = "Vault of Ash", X = 0.7, Y = 0.7 });
        await campaigns.SaveCampaignAsync(campaign);

        var cut = _ctx.RenderComponent<CampaignEditor>();
        cut.WaitForElement("#ce-mode-play");
        await cut.Find("#ce-mode-play").ClickAsync(new MouseEventArgs());
        return cut;
    }

    private Task<Warhammer.Models.Campaign.Territory> SavedAsync(string id) =>
        Fresh().LoadCampaignAsync().ContinueWith(t => t.Result.MapNodes.OfType<Warhammer.Models.Campaign.Territory>().Single(x => x.Id == id));

    [Fact]
    public async Task Table_mode_reveals_and_moves_and_a_later_save_keeps_them()
    {
        var cut = await PlayWithPartyAsync();
        var expeditions = new ExpeditionService(CreateFactory(), Fresh());
        (await expeditions.GetAsync()).PartyOrderId.Should().Be("o-tau", "the only player army is picked for you");

        await cut.Find(".map-node[data-node-id='vis']").ClickAsync(new MouseEventArgs());
        await cut.Find("#gt-reveal-owner").ClickAsync(new MouseEventArgs());
        cut.Find("#gt-owner-seen").TextContent.Should().Be("Player sees: Bad Moons (Orks)");

        await cut.Find(".map-node[data-node-id='hid']").ClickAsync(new MouseEventArgs());
        await cut.Find("#gt-reveal-move").ClickAsync(new MouseEventArgs());
        cut.Find("#gt-party-here").TextContent.Should().Be("The party is here");
        cut.FindAll(".map-party-token").Should().HaveCount(1);

        // Back in Prep, a whole-campaign save must not undo either.
        await cut.Find("#ce-mode-prep").ClickAsync(new MouseEventArgs());
        await cut.Find("#campaign-save").ClickAsync(new MouseEventArgs());

        var vis = await SavedAsync("vis");
        vis.OwnerKnown.Should().BeTrue();
        vis.KnownControllingOrderId.Should().Be("gm1");
        (await SavedAsync("hid")).IsPublic.Should().BeTrue();
        (await expeditions.GetAsync()).PartyTerritoryId.Should().Be("hid");
    }

    [Fact]
    public async Task Table_mode_sets_the_party_army_and_token()
    {
        var cut = await PlayWithPartyAsync();
        var expeditions = new ExpeditionService(CreateFactory(), Fresh());

        await cut.Find("#gt-party-army").ChangeAsync(new ChangeEventArgs { Value = "" });
        (await expeditions.GetAsync()).PartyOrderId.Should().BeNull();
        cut.FindAll(".gt-token").Should().BeEmpty();

        await cut.Find("#gt-party-army").ChangeAsync(new ChangeEventArgs { Value = "o-tau" });
        await cut.Find(".gt-token[data-token='commander']").ClickAsync(new MouseEventArgs());

        (await expeditions.GetAsync()).TokenPresetId.Should().Be("commander");
        cut.Find(".gt-token[data-token='commander']").GetAttribute("aria-pressed").Should().Be("true");
    }

    [Fact]
    public async Task Moving_to_a_territory_revealed_only_in_unsaved_prep_tells_the_gm_and_moves_nothing()
    {
        var cut = await PlayWithPartyAsync();
        await cut.Find("#ce-mode-prep").ClickAsync(new MouseEventArgs());
        await cut.Find("#ce-reveal-all").ClickAsync(new MouseEventArgs());   // public here, hidden in the DB
        await cut.Find("#ce-mode-play").ClickAsync(new MouseEventArgs());

        await cut.Find(".map-node[data-node-id='hid']").ClickAsync(new MouseEventArgs());
        await cut.Find("#gt-move-party").ClickAsync(new MouseEventArgs());

        cut.Find(".gt-toast").TextContent.Should().Contain("Save your Prep changes first");
        cut.FindAll("#gt-party-here").Should().BeEmpty();
        var expeditions = new ExpeditionService(CreateFactory(), Fresh());
        (await expeditions.GetAsync()).PartyTerritoryId.Should().BeNull();
        (await SavedAsync("hid")).IsPublic.Should().BeFalse();
    }

    [Fact]
    public async Task Moving_to_a_territory_never_saved_tells_the_gm_and_moves_nothing()
    {
        var cut = await PlayWithPartyAsync();
        await AddUnsavedTerritoryAsync(cut, "Fresh Ground");
        var newId = NewNodeId(cut);

        await cut.Find($".map-node[data-node-id='{newId}']").ClickAsync(new MouseEventArgs());
        await cut.Find("#gt-reveal-move").ClickAsync(new MouseEventArgs());

        cut.Find(".gt-toast").TextContent.Should().Contain("Save your Prep changes first");
        var expeditions = new ExpeditionService(CreateFactory(), Fresh());
        (await expeditions.GetAsync()).PartyTerritoryId.Should().BeNull();
    }

    [Fact]
    public async Task Revealing_the_owner_of_an_unsaved_territory_tells_the_gm()
    {
        var cut = await PlayWithPartyAsync();
        await AddUnsavedTerritoryAsync(cut, "Fresh Ground");
        var newId = NewNodeId(cut);

        await cut.Find($".map-node[data-node-id='{newId}']").ClickAsync(new MouseEventArgs());
        await cut.Find("#gt-reveal-owner").ClickAsync(new MouseEventArgs());

        cut.Find(".gt-toast").TextContent.Should().Contain("Save your Prep changes first");
        (await Fresh().LoadCampaignAsync()).MapNodes.Should().NotContain(n => n.Id == newId);
    }

    // Back to Prep, add a territory through the form, no Save, then Play again.
    private static async Task AddUnsavedTerritoryAsync(IRenderedComponent<CampaignEditor> cut, string name)
    {
        await cut.Find("#ce-mode-prep").ClickAsync(new MouseEventArgs());
        await cut.Find("input[placeholder='e.g. Sector Alpha']").ChangeAsync(new ChangeEventArgs { Value = name });
        await cut.FindAll("button").Single(b => b.TextContent.Contains("Add Territory")).ClickAsync(new MouseEventArgs());
        await cut.Find("#ce-mode-play").ClickAsync(new MouseEventArgs());
    }

    private static string NewNodeId(IRenderedComponent<CampaignEditor> cut) =>
        cut.FindAll(".map-node").Select(n => n.GetAttribute("data-node-id")!)
           .Single(id => id is not "vis" and not "hid");

    void IDisposable.Dispose()
    {
        _ctx.Dispose();
        base.Dispose();
    }
}
