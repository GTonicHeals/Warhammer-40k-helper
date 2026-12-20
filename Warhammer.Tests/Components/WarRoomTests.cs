using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Components.Pages.Campaign;
using Warhammer.Models.Campaign;
using Warhammer.Tests.TestInfrastructure;
using TestContext = Bunit.TestContext;

namespace Warhammer.Tests.Components;

public class WarRoomTests : SqliteTestBase, IDisposable
{
    private readonly TestContext _ctx = new();

    public WarRoomTests()
    {
        var factory  = CreateFactory();
        var notifier = new CampaignChangeNotifier();
        var campaigns = new CampaignManagerService(factory, NullLogger<CampaignManagerService>.Instance, notifier);
        _ctx.Services.AddSingleton(notifier);
        _ctx.Services.AddSingleton(campaigns);
        _ctx.Services.AddSingleton(new CrusadeManagerService(factory, campaigns, NullLogger<CrusadeManagerService>.Instance));
        _ctx.Services.AddSingleton(new ExpeditionService(factory, campaigns, notifier));
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private CampaignManagerService Campaigns => _ctx.Services.GetRequiredService<CampaignManagerService>();

    // No territories are seeded, so the page skips the JS-backed CampaignMap.
    private async Task<IRenderedComponent<WarRoom>> RenderWithBattlesAsync()
    {
        var campaign = await Campaigns.LoadCampaignAsync();
        campaign.BattleHistory.Add(new BattleRecord { Id = "m1", MissionName = "Unfinished", Status = BattleStatus.Mustered });
        campaign.BattleHistory.Add(new BattleRecord { Id = "c1", MissionName = "Finished",   Status = BattleStatus.Completed, WinnerPlayerId = "p1" });
        await Campaigns.SaveCampaignAsync(campaign);

        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForAssertion(() => cut.FindAll(".wr-table tbody tr.wr-battle-row").Count.Should().Be(2));
        return cut;
    }

    private static Task Click(IRenderedComponent<WarRoom> cut, string selector) =>
        cut.Find(selector).ClickAsync(new MouseEventArgs());

    [Fact]
    public async Task Deleting_a_battle_asks_for_confirmation_then_removes_it()
    {
        var cut = await RenderWithBattlesAsync();

        await Click(cut, "#wr-del-m1");
        cut.FindAll(".wr-table tbody tr.wr-battle-row").Count.Should().Be(2, "nothing is deleted before confirming");

        await Click(cut, "#wr-del-yes-m1");

        cut.FindAll(".wr-table tbody tr.wr-battle-row").Count.Should().Be(1);
        cut.Markup.Should().NotContain("Unfinished").And.Contain("Finished");
        (await Campaigns.LoadCampaignAsync()).BattleHistory.Should().ContainSingle().Which.Id.Should().Be("c1");
    }

    [Fact]
    public async Task Completed_battles_link_to_the_amend_page()
    {
        var cut = await RenderWithBattlesAsync();

        cut.Find("#wr-amend-c1").GetAttribute("href").Should().Be("battle/c1/amend");
        cut.FindAll("#wr-amend-m1").Should().BeEmpty();
    }

    [Fact]
    public async Task Cancelling_the_confirmation_keeps_the_battle()
    {
        var cut = await RenderWithBattlesAsync();

        await Click(cut, "#wr-del-m1");
        await Click(cut, "#wr-del-no-m1");

        cut.FindAll("#wr-del-yes-m1").Should().BeEmpty();
        (await Campaigns.LoadCampaignAsync()).BattleHistory.Should().HaveCount(2);
    }

    [Fact]
    public async Task Confirming_a_completed_battle_warns_that_its_results_are_kept()
    {
        var cut = await RenderWithBattlesAsync();

        await Click(cut, "#wr-del-m1");
        cut.FindAll(".wr-del-note").Should().BeEmpty("a Mustered battle applied nothing");
        await Click(cut, "#wr-del-no-m1");

        await Click(cut, "#wr-del-c1");
        cut.Find(".wr-del-note").TextContent.Should().Contain("kept");
    }

    [Fact]
    public async Task Hidden_territories_are_not_shown_counted_or_named()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var campaign = await Campaigns.LoadCampaignAsync();
        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Hab", IsPublic = true, ControllingPlayerId = "p1", X = 0.2, Y = 0.2,
                                              ConnectedNodeIds = { "t2" } });
        campaign.MapNodes.Add(new Territory { Id = "t2", Name = "Secret Vault", ControllingPlayerId = "p1", X = 0.6, Y = 0.6,
                                              ConnectedNodeIds = { "t1" } });
        await Campaigns.SaveCampaignAsync(campaign);

        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForElement(".map-node[data-node-id='t1']");

        cut.FindAll(".map-node[data-node-id='t2']").Should().BeEmpty();
        cut.FindAll(".map-edge").Should().BeEmpty();
        await cut.Find(".map-node[data-node-id='t1']").ClickAsync(new MouseEventArgs());
        cut.Markup.Should().NotContain("Secret Vault");
        // No party army and nothing revealed: the one visible territory counts as Unknown.
        cut.Find(".wr-strip-unknown").GetAttribute("style").Should().Contain("width:100%");
    }

    [Fact]
    public async Task With_every_territory_hidden_the_map_still_shows_public_notes()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var campaign = await Campaigns.LoadCampaignAsync();
        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Secret Vault", X = 0.6, Y = 0.6 });
        campaign.GmNotebook.Add(new GmNote { Id = "n1", Title = "Landing Zone", IsPublic = true, X = 0.3, Y = 0.3 });
        await Campaigns.SaveCampaignAsync(campaign);

        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForElement(".map-note-pin[data-node-id='n1']");

        cut.FindAll(".wr-no-nodes").Should().BeEmpty();
        cut.Markup.Should().NotContain("Secret Vault");
    }

    [Fact]
    public async Task Clicking_a_territory_does_not_reveal_its_hidden_events()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var campaign = await Campaigns.LoadCampaignAsync();
        campaign.MapNodes.Add(new Territory { Id = "t1", Name = "Hab", IsPublic = true, X = 0.2, Y = 0.2 });
        campaign.MapNodes.Add(new CampaignEvent { Id = "e1", Name = "Ambush", SecretEventText = "Orks in the reeds",
                                                  AttachedToNodeId = "t1", X = 0.25, Y = 0.25 });
        await Campaigns.SaveCampaignAsync(campaign);

        var cut = _ctx.RenderComponent<WarRoom>();
        cut.WaitForElement(".map-node[data-node-id='t1']");

        await cut.Find(".map-node[data-node-id='t1']").ClickAsync(new MouseEventArgs());

        cut.Markup.Should().NotContain("Ambush");
        cut.Markup.Should().NotContain("Orks in the reeds");
        var saved = (await Campaigns.LoadCampaignAsync()).MapNodes;
        saved.OfType<CampaignEvent>().Single().IsEventRevealed.Should().BeFalse();
    }

    public new void Dispose()
    {
        _ctx.Dispose();
        base.Dispose();
    }
}
