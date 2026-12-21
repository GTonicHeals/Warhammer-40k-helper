using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Warhammer.Services;
using Warhammer.Tests.TestInfrastructure;

namespace Warhammer.Tests.Services;

public class PlayerSetupServiceTests : SqliteTestBase, IDisposable
{
    private readonly TempWebRoot _webRoot = new();
    private readonly CampaignManagerService _campaigns;
    private readonly PlayerSetupService _svc;

    public const string TauSheet = """
        { "roster": { "forces": [ { "catalogueName": "Xenos - T'au Empire", "selections": [
          { "name": "Detachment", "type": "upgrade", "selections": [ { "name": "Kauyon" } ] },
          { "name": "Breacher Team", "type": "unit", "number": 1, "costs": [ { "name": "pts", "value": 90 } ],
            "selections": [
              { "name": "Shas'ui", "type": "model", "number": 1,
                "profiles": [ { "typeName": "Unit", "name": "Shas'ui", "characteristics": [ { "name": "W", "$text": "2" } ] } ] },
              { "name": "Fire Warriors", "type": "model", "number": 9,
                "profiles": [ { "typeName": "Unit", "name": "Fire Warriors", "characteristics": [ { "name": "W", "$text": "1" } ] } ] } ] }
        ] } ] } }
        """;

    public const string OtherSheet = """
        { "roster": { "forces": [ { "catalogueName": "Xenos - T'au Empire", "selections": [
          { "name": "Riptide Battlesuit", "type": "model", "number": 1, "costs": [ { "name": "pts", "value": 190 } ],
            "profiles": [ { "typeName": "Unit", "name": "Riptide", "characteristics": [ { "name": "W", "$text": "14" } ] } ] }
        ] } ] } }
        """;

    public PlayerSetupServiceTests()
    {
        _webRoot.WriteRosterFile("p1", TauSheet);
        _webRoot.WriteRosterFile("p3", OtherSheet);
        var factory = CreateFactory();
        _campaigns = new CampaignManagerService(factory, NullLogger<CampaignManagerService>.Instance);
        var crusades = new CrusadeManagerService(factory, _campaigns, NullLogger<CrusadeManagerService>.Instance);
        var rosters = new RosterLoadService(_webRoot.BuildMockEnv().Object, NullLogger<RosterLoadService>.Instance);
        _svc = new PlayerSetupService(factory, _campaigns, crusades, rosters, NullLogger<PlayerSetupService>.Instance);
    }

    private static PlayerDraft Draft(string name = "Aun'Va", int supply = 500) => new(name, "p1", "Vior'la Sept", supply,
        [new StartingUnit("p1", "Breacher Team"), new StartingUnit("p3", "Riptide Battlesuit")]);

    [Fact]
    public async Task Creates_player_army_and_starting_cards()
    {
        await _campaigns.CreateCampaignAsync("Fresh");

        var seats = await _svc.AddPlayersAsync([Draft()]);

        seats.Should().Equal("s1");
        var campaign = await _campaigns.LoadCampaignAsync();
        campaign.Players.Should().ContainSingle(p => p.Id == "s1" && p.Name == "Aun'Va");
        await using var ctx = CreateContext();
        var army = await ctx.OrdersOfBattle.Include(o => o.Units).SingleAsync();
        army.SeatId.Should().Be("s1");
        army.PlayerId.Should().Be("p1");
        army.IsGmArmy.Should().BeFalse();
        army.SupplyLimit.Should().Be(500);
        army.ArmyName.Should().Be("Vior'la Sept");
        army.Faction.Should().Be("Xenos - T'au Empire");
        army.DetachmentName.Should().Be("Kauyon");
        army.CampaignId.Should().Be(campaign.Id);
        var breachers = army.Units.Single(u => u.DatasheetName == "Breacher Team");
        breachers.SourceRosterId.Should().BeNull();
        breachers.ModelCount.Should().Be(10);
        breachers.TotalPoints.Should().Be(90);
        army.Units.Single(u => u.DatasheetName == "Riptide Battlesuit").SourceRosterId.Should().Be("p3");
    }

    [Fact]
    public async Task Over_supply_starting_units_are_allowed()
    {
        await _campaigns.CreateCampaignAsync("Fresh");

        await _svc.AddPlayersAsync([Draft(supply: 100)]);

        await using var ctx = CreateContext();
        (await ctx.CrusadeUnitCards.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Bad_draft_writes_nothing()
    {
        await _campaigns.CreateCampaignAsync("Fresh");

        var act = () => _svc.AddPlayersAsync([Draft(), Draft(name: " ")]);

        await act.Should().ThrowAsync<ArgumentException>();
        await using var ctx = CreateContext();
        (await ctx.CampaignPlayers.CountAsync()).Should().Be(0);
        (await ctx.OrdersOfBattle.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Unknown_unit_is_refused()
    {
        await _campaigns.CreateCampaignAsync("Fresh");

        var act = () => _svc.AddPlayersAsync([new PlayerDraft("A", "p1", "X", 1000, [new StartingUnit("p1", "Ghost")])]);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*Ghost*");
    }

    [Fact]
    public void NextSeatId_skips_legacy_ids()
    {
        PlayerSetupService.NextSeatId(["p1", "p2"]).Should().Be("s1");
        PlayerSetupService.NextSeatId(["s1", "s3", "p1"]).Should().Be("s4");
    }

    [Fact]
    public async Task New_campaign_has_no_players()
    {
        var c = await _campaigns.CreateCampaignAsync("Fresh");

        c.Players.Should().BeEmpty();
    }

    public new void Dispose()
    {
        _webRoot.Dispose();
        base.Dispose();
    }
}
