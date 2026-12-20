using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Warhammer.Components.UI;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;
using CampaignModel = Warhammer.Models.Campaign.Campaign;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

// GM table mode's party controls: no DB, every action is a callback the page handles.
public class GmTableModePartyTests : IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly List<string> _revealed = new();
    private readonly List<(string TerritoryId, bool Reveal)> _moves = new();
    private readonly List<string?> _armies = new();
    private readonly List<string> _presets = new();
    private readonly List<string> _images = new();

    public GmTableModePartyTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    private static readonly OrderOfBattle Tau =
        new() { Id = "o-tau", ArmyName = "Vior'la Hunters", Faction = "T'au Empire", PlayerId = "p1" };
    private static readonly OrderOfBattle Marines =
        new() { Id = "o-um", ArmyName = "Ultramarines 2nd", Faction = "Ultramarines", PlayerId = "p1" };
    private static readonly OrderOfBattle Horde =
        new() { Id = "gm1", ArmyName = "Bad Moons", Faction = "Orks", PlayerId = "p2", IsGmArmy = true };
    private static readonly OrderOfBattle Cult =
        new() { Id = "gm2", ArmyName = "Red Corsairs", Faction = "Chaos Space Marines", PlayerId = "p2", IsGmArmy = true };

    private static CampaignModel Campaign() => new()
    {
        Players = { new CampaignPlayer { Id = "p1", Name = "Nico" }, new CampaignPlayer { Id = "p2", Name = "GM" } },
        MapNodes =
        {
            // Held by the party (p1, no army).
            new Territory { Id = "home", Name = "Dal'yth Landing", X = 0.2, Y = 0.2, IsPublic = true, ControllingPlayerId = "p1" },
            // Visible, held by a GM army, owner never revealed.
            new Territory { Id = "vis", Name = "Hive Tarsus", X = 0.5, Y = 0.5, IsPublic = true,
                            ControllingPlayerId = "p2", ControllingOrderId = "gm1" },
            // Hidden, nobody holds it.
            new Territory { Id = "hid", Name = "Vault of Ash", X = 0.8, Y = 0.8 },
        },
    };

    private static Expedition Party(string? orderId = "o-tau", string? at = null) =>
        new() { CampaignId = 1, PartyOrderId = orderId, PartyTerritoryId = at };

    private IRenderedComponent<GmTableMode> Render(CampaignModel c, Expedition? e, params OrderOfBattle[] orders) =>
        _ctx.RenderComponent<GmTableMode>(p => p
            .Add(x => x.Campaign, c)
            .Add(x => x.Expedition, e)
            .Add(x => x.Orders, orders.Length == 0 ? new[] { Tau, Horde } : orders)
            .Add(x => x.OnRevealOwner, EventCallback.Factory.Create<string>(this, id => _revealed.Add(id)))
            .Add(x => x.OnMoveParty, EventCallback.Factory.Create<(string, bool)>(this, m => _moves.Add(m)))
            .Add(x => x.OnPartyArmyChanged, EventCallback.Factory.Create<string?>(this, id => _armies.Add(id)))
            .Add(x => x.OnTokenPreset, EventCallback.Factory.Create<string>(this, id => _presets.Add(id)))
            .Add(x => x.OnTokenImage, EventCallback.Factory.Create<string>(this, url => _images.Add(url))));

    private static void Select(IRenderedComponent<GmTableMode> cut, string nodeId) =>
        cut.Find($".map-node[data-node-id='{nodeId}']").Click();

    [Fact]
    public void Reveal_owner_raises_the_callback_with_the_territory()
    {
        var cut = Render(Campaign(), Party());
        Select(cut, "vis");

        cut.Find("#gt-side").TextContent.Should().Contain("Player sees: No intel");
        cut.Find("#gt-reveal-owner").Click();

        _revealed.Should().Equal("vis");
    }

    [Fact]
    public void Reveal_owner_is_hidden_on_a_party_held_territory()
    {
        var cut = Render(Campaign(), Party());
        Select(cut, "home");

        cut.FindAll("#gt-reveal-owner").Should().BeEmpty();
        cut.Find("#gt-owner-seen").TextContent.Should().Be("Player sees: T'au Empire");
    }

    [Fact]
    public void Out_of_date_badge_when_the_snapshot_differs()
    {
        var c = Campaign();
        var vis = (Territory)c.MapNodes[1];
        // Revealed while nobody held it; a GM army has taken it since.
        vis.OwnerKnown = true;
        var cut = Render(c, Party());
        Select(cut, "vis");

        cut.Find("#gt-owner-seen").TextContent.Should().Be("Player sees: Nobody");
        cut.Find("#gt-owner-stale").TextContent.Should().Be("Player's intel is out of date");

        // Snapshot caught up with the live holder: no badge.
        vis.KnownControllingPlayerId = "p2";
        vis.KnownControllingOrderId = "gm1";
        cut.SetParametersAndRender(p => p.Add(x => x.Campaign, c));
        Select(cut, "vis");
        cut.Find("#gt-owner-seen").TextContent.Should().Be("Player sees: Bad Moons (Orks)");
        cut.FindAll("#gt-owner-stale").Should().BeEmpty();
    }

    [Fact]
    public void Never_revealed_territory_shows_no_intel_and_no_stale_badge()
    {
        var cut = Render(Campaign(), Party());
        Select(cut, "vis");

        cut.Find("#gt-owner-seen").TextContent.Should().Be("Player sees: No intel");
        cut.FindAll("#gt-owner-stale").Should().BeEmpty("a territory never revealed is not out of date, only unknown");
    }

    [Fact]
    public void Move_party_on_a_visible_territory_and_reveal_and_move_on_a_hidden_one()
    {
        var cut = Render(Campaign(), Party(at: "home"));

        Select(cut, "vis");
        cut.FindAll("#gt-reveal-move").Should().BeEmpty();
        cut.Find("#gt-move-party").Click();

        Select(cut, "hid");
        cut.FindAll("#gt-move-party").Should().BeEmpty();
        cut.Find("#gt-reveal-move").Click();

        _moves.Should().Equal(("vis", false), ("hid", true));
    }

    [Fact]
    public void The_party_is_here_replaces_the_move_buttons()
    {
        var cut = Render(Campaign(), Party(at: "vis"));
        Select(cut, "vis");

        cut.Find("#gt-party-here").TextContent.Should().Be("The party is here");
        cut.FindAll("#gt-move-party").Should().BeEmpty();
        cut.FindAll("#gt-reveal-move").Should().BeEmpty();
    }

    [Fact]
    public async Task Party_controls_are_hidden_until_a_party_army_is_picked()
    {
        var cut = Render(Campaign(), Party(orderId: null), Tau, Marines, Horde);
        Select(cut, "vis");

        cut.FindAll("#gt-owner-seen, #gt-owner-stale, #gt-reveal-owner, #gt-move-party, #gt-reveal-move, #gt-party-here")
            .Should().BeEmpty();
        cut.Find("#gt-side").TextContent.Should().Contain("Pick the party's army");

        // Nothing selected: the Party block asks for an army, offering only player armies.
        await cut.InvokeAsync(() => cut.Instance.OnHotkey("escape"));
        var options = cut.FindAll("#gt-party-army option")
            .Select(o => (o.GetAttribute("value"), o.TextContent.Trim())).ToList();
        options.Should().Equal(
            ("", "— pick the party's army —"),
            ("o-tau", "Vior'la Hunters (T'au Empire)"),
            ("o-um", "Ultramarines 2nd (Ultramarines)"));
        cut.FindAll(".gt-token").Should().BeEmpty();
        cut.FindAll("#gt-token-upload").Should().BeEmpty();

        cut.Find("#gt-party-army").Change("o-um");
        _armies.Should().Equal("o-um");
    }

    [Fact]
    public void Party_army_dangling_on_a_gm_army_counts_as_not_set()
    {
        var cut = Render(Campaign(), Party(orderId: "gm1"));
        Select(cut, "vis");

        cut.FindAll("#gt-reveal-owner").Should().BeEmpty();
        cut.FindAll("#gt-move-party").Should().BeEmpty();
    }

    [Fact]
    public void Token_presets_show_for_a_tau_party_only()
    {
        var e = Party();
        e.TokenPresetId = "stealth";
        var cut = Render(Campaign(), e, Tau, Marines, Horde);

        cut.FindAll(".gt-token").Select(b => b.GetAttribute("data-token"))
            .Should().Equal("crisis", "commander", "stealth", "ethereal", "crisis-team");
        cut.Find(".gt-token[data-token='stealth']").GetAttribute("aria-pressed").Should().Be("true");
        cut.Find(".gt-token[data-token='crisis']").GetAttribute("aria-pressed").Should().Be("false");
        cut.Find("#gt-token-upload").GetAttribute("accept").Should().Be("image/*");

        cut.Find(".gt-token[data-token='ethereal']").Click();
        _presets.Should().Equal("ethereal");

        cut.SetParametersAndRender(p => p.Add(x => x.Expedition, Party(orderId: "o-um")));
        cut.FindAll(".gt-token").Should().BeEmpty("only the T'au have token presets");
        cut.FindAll("#gt-token-upload").Should().HaveCount(1, "any party can upload its own token");
    }

    [Fact]
    public void Uploaded_token_presses_no_preset()
    {
        var e = Party();
        e.TokenImage = "data:image/jpeg;base64,AAAA";
        var cut = Render(Campaign(), e);

        cut.FindAll(".gt-token[aria-pressed='true']").Should().BeEmpty();
    }

    [Fact]
    public void Army_not_set_territories_are_listed()
    {
        var c = Campaign();
        // Held by the GM's seat with no army, and the GM runs two armies on that seat.
        ((Territory)c.MapNodes[2]).ControllingPlayerId = "p2";
        var cut = Render(c, Party(), Tau, Horde, Cult);

        var list = cut.Find("#gt-army-not-set");
        list.TextContent.Should().Contain("Vault of Ash");
        list.TextContent.Should().NotContain("Hive Tarsus").And.NotContain("Dal'yth Landing");

        // With a single GM army there is nothing to pick.
        cut.SetParametersAndRender(p => p.Add(x => x.Orders, new[] { Tau, Horde }));
        cut.FindAll("#gt-army-not-set").Should().BeEmpty();
    }

    [Fact]
    public void The_gm_map_shows_the_party_token()
    {
        var cut = Render(Campaign(), Party(at: "vis"));

        cut.FindAll(".map-party-token").Should().HaveCount(1);
        cut.Find(".map-party-token").GetAttribute("style").Should().Contain("img/tokens/crisis.jpg");
    }

    [Fact]
    public void No_token_on_the_gm_map_without_a_party_army()
    {
        var cut = Render(Campaign(), Party(orderId: null, at: "vis"));
        cut.FindAll(".map-party-token").Should().BeEmpty();
    }

    // bUnit's files cannot go through the browser's resize: stand in for it, and record the format asked for.
    public class UploadableTable : GmTableMode
    {
        public List<string> Formats { get; } = new();

        protected override Task<IBrowserFile> ShrinkTokenAsync(IBrowserFile file, string format)
        {
            Formats.Add(format);
            return Task.FromResult(file);
        }
    }

    private IRenderedComponent<UploadableTable> RenderUploadable(Func<string, Task> onImage) =>
        _ctx.RenderComponent<UploadableTable>(p => p
            .Add(x => x.Campaign, Campaign())
            .Add(x => x.Expedition, Party())
            .Add(x => x.Orders, new[] { Tau, Horde })
            .Add(x => x.OnTokenImage, EventCallback.Factory.Create<string>(this, onImage)));

    [Fact]
    public void Upload_sends_a_base64_jpeg_data_url_the_service_accepts()
    {
        var cut = RenderUploadable(url => { _images.Add(url); return Task.CompletedTask; });

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[] { 1, 2, 3, 250 }, "t.png", contentType: "image/png"));

        cut.Instance.Formats.Should().Equal("image/jpeg");
        _images.Should().Equal(ExpeditionService.JpegDataUrlPrefix + Convert.ToBase64String(new byte[] { 1, 2, 3, 250 }));
    }

    [Fact]
    public void Upload_too_large_to_read_says_so()
    {
        var cut = RenderUploadable(url => { _images.Add(url); return Task.CompletedTask; });

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[ExpeditionService.MaxTokenImageChars + 1], "big.jpg"));

        cut.WaitForAssertion(() => cut.Find(".gt-toast").TextContent.Should().Contain("too large"));
        _images.Should().BeEmpty();
    }

    [Fact]
    public void A_failure_in_the_parent_is_not_reported_as_too_large()
    {
        var cut = RenderUploadable(_ => throw new IOException("disk on fire"));

        try { cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[] { 1, 2, 3 }, "t.jpg")); }
        catch (IOException) { /* the parent's own failure, not the upload's */ }

        cut.FindAll(".gt-toast").Should().BeEmpty();
        cut.Markup.Should().NotContain("too large");
    }

    public void Dispose() => _ctx.Dispose();
}
