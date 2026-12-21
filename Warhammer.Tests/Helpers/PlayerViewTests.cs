using FluentAssertions;
using Warhammer.Helpers;
using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;

namespace Warhammer.Tests.Helpers;

public class PlayerViewTests
{
    private const string Seat = "p1";

    private static Dictionary<string, OrderOfBattle> Orders() => new()
    {
        ["o1"] = new OrderOfBattle { Id = "o1", ArmyName = "Iron Hand", Faction = "Ultramarines", PlayerId = "p2", IsGmArmy = true },
    };

    private static Territory T(bool known = false, string? knownPlayer = null, string? knownOrder = null,
                               string? livePlayer = null, string? liveOrder = null) => new()
    {
        OwnerKnown = known, KnownControllingPlayerId = knownPlayer, KnownControllingOrderId = knownOrder,
        ControllingPlayerId = livePlayer, ControllingOrderId = liveOrder,
    };

    [Fact] public void Party_held_territory_is_seen_live_even_without_a_reveal()
        => PlayerView.OwnerSeen(T(livePlayer: Seat), Seat).Kind.Should().Be(SeenOwnerKind.Party);

    [Fact] public void Unrevealed_territory_is_unknown()
        => PlayerView.OwnerSeen(T(livePlayer: "p2", liveOrder: "o1"), Seat).Kind.Should().Be(SeenOwnerKind.Unknown);

    [Fact] public void Revealed_territory_shows_the_snapshot_not_the_live_holder()
    {
        var t = T(known: true, knownOrder: "o1", livePlayer: "p2", liveOrder: "o2");
        var seen = PlayerView.OwnerSeen(t, Seat);
        seen.Kind.Should().Be(SeenOwnerKind.GmArmy);
        seen.OrderId.Should().Be("o1");
        PlayerView.ActualOwner(t, Seat).OrderId.Should().Be("o2");
        PlayerView.IsOutOfDate(t, Seat).Should().BeTrue();
    }

    [Fact] public void Party_held_territory_is_never_out_of_date()
        => PlayerView.IsOutOfDate(T(known: true, knownPlayer: "p2", livePlayer: Seat), Seat).Should().BeFalse();

    [Fact] public void Revealed_nobody_and_other_seat_and_own_seat_snapshots()
    {
        PlayerView.OwnerSeen(T(known: true), Seat).Kind.Should().Be(SeenOwnerKind.Nobody);
        PlayerView.OwnerSeen(T(known: true, knownPlayer: Seat), Seat).Kind.Should().Be(SeenOwnerKind.Party);
        var s = PlayerView.OwnerSeen(T(known: true, knownPlayer: "p2"), Seat);
        s.Kind.Should().Be(SeenOwnerKind.Seat);
        s.Seat.Should().Be("p2");
    }

    [Fact] public void Tally_counts_seen_owners_and_puts_unrevealed_in_unknown()
    {
        var list = new[]
        {
            T(livePlayer: Seat),
            T(known: true, knownOrder: "o1"),
            T(known: true, knownPlayer: "p2"),
            T(known: true),
            T(livePlayer: "p2", liveOrder: "o1"),
        };
        PlayerView.Tally(list, Seat).Should().Be(new OwnerTally(1, 1, 1, 2));
    }

    [Fact] public void Face_of_a_missing_army_is_neutral_unknown_army()
    {
        var seen = new SeenOwner(SeenOwnerKind.GmArmy, "gone");
        var face = PlayerView.FaceOf(seen, Orders(), "T'au Empire");
        face.Colour.Should().Be(FactionArt.Neutral.Colour);
        face.IconUrl.Should().BeNull();
        face.Label.Should().Be("Unknown army");
        PlayerView.OwnerLabel(seen, Orders(), "T'au Empire", []).Should().Be("Unknown army");
    }

    [Fact] public void Face_of_unknown_is_flagged_unknown()
    {
        var face = PlayerView.FaceOf(new SeenOwner(SeenOwnerKind.Unknown), Orders(), null);
        face.Should().Be(new NodeFace(FactionArt.Neutral.Colour, null, true, "Unknown"));
        PlayerView.OwnerLabel(new SeenOwner(SeenOwnerKind.Unknown), Orders(), null, []).Should().Be("No intel");
    }

    [Fact] public void Party_face_without_party_faction_is_neutral()
    {
        var face = PlayerView.FaceOf(new SeenOwner(SeenOwnerKind.Party), Orders(), null);
        face.Colour.Should().Be(FactionArt.Neutral.Colour);
        face.Unknown.Should().BeFalse();
        PlayerView.OwnerLabel(new SeenOwner(SeenOwnerKind.Party), Orders(), null, []).Should().Be("Player");
    }

    [Fact] public void Party_face_uses_the_party_faction()
        => PlayerView.FaceOf(new SeenOwner(SeenOwnerKind.Party), Orders(), "T'au Empire").Colour.Should().Be("#e0702a");

    [Fact] public void Gm_army_face_and_label_use_the_army()
    {
        var seen = new SeenOwner(SeenOwnerKind.GmArmy, "o1");
        PlayerView.FaceOf(seen, Orders(), null).Colour.Should().Be("#3f7fe0");
        PlayerView.OwnerLabel(seen, Orders(), null, []).Should().Be("Iron Hand (Ultramarines)");
    }

    [Fact] public void Seat_with_no_army_shows_as_unknown()
    {
        var seen = new SeenOwner(SeenOwnerKind.Seat, Seat: "p2");
        var players = new[] { new CampaignPlayer { Id = "p2", Name = "Bob" } };
        var face = PlayerView.FaceOf(seen, Orders(), null, players);
        face.Label.Should().Be("Unknown");
        face.Unknown.Should().BeTrue();
        face.IconUrl.Should().BeNull();
        PlayerView.OwnerLabel(seen, Orders(), null, players).Should().Be("Unknown");
        PlayerView.OwnerLabel(new SeenOwner(SeenOwnerKind.Nobody), Orders(), null, []).Should().Be("Nobody");
    }

    [Fact] public void SeenSeat_resolves_gm_army_to_its_player_seat()
    {
        PlayerView.SeenSeat(new SeenOwner(SeenOwnerKind.GmArmy, "o1"), Orders(), Seat).Should().Be("p2");
        PlayerView.SeenSeat(new SeenOwner(SeenOwnerKind.Party), Orders(), Seat).Should().Be(Seat);
        PlayerView.SeenSeat(new SeenOwner(SeenOwnerKind.Unknown), Orders(), Seat).Should().BeNull();
    }

    [Fact]
    public void SideName_prefers_player_then_army()
    {
        var players = new[] { new CampaignPlayer { Id = "s1", Name = "Aun'Va" } };
        var orders  = new[] { new OrderOfBattle { ArmyName = "Hollow Wing", PlayerId = "p3", IsGmArmy = true } };

        PlayerView.SideName("s1", players, orders).Should().Be("Aun'Va");
        PlayerView.SideName("p3", players, orders).Should().Be("Hollow Wing");
        PlayerView.SideName("p9", players, orders).Should().Be("P9");
    }
}
