using Warhammer.Models.Campaign;
using Warhammer.Models.Crusade;

namespace Warhammer.Helpers;

/// <summary>Seat = a seat with no army ref (incl. "GM, army not set").</summary>
public enum SeenOwnerKind { Unknown, Nobody, Party, GmArmy, Seat }

public sealed record SeenOwner(SeenOwnerKind Kind, string? OrderId = null, string? Seat = null);
public sealed record NodeFace(string Colour, string? IconUrl, bool Unknown, string Label);
public sealed record OwnerTally(int Party, int Gm, int Nobody, int Unknown);

/// <summary>Works out what the player sees of each territory (only what the GM revealed).</summary>
public static class PlayerView
{
    private const string UnknownArmy = "Unknown army";

    private static bool IsPartyHeld(Territory t, string? partySeat)
        => partySeat != null && t.ControllingOrderId == null && t.ControllingPlayerId == partySeat;

    private static SeenOwner From(string? orderId, string? seat, string? partySeat)
    {
        if (orderId != null) return new SeenOwner(SeenOwnerKind.GmArmy, orderId);
        if (seat == null) return new SeenOwner(SeenOwnerKind.Nobody);
        if (seat == partySeat) return new SeenOwner(SeenOwnerKind.Party);
        return new SeenOwner(SeenOwnerKind.Seat, Seat: seat);
    }

    public static SeenOwner OwnerSeen(Territory t, string? partySeat)
    {
        if (IsPartyHeld(t, partySeat)) return new SeenOwner(SeenOwnerKind.Party);
        if (!t.OwnerKnown) return new SeenOwner(SeenOwnerKind.Unknown);
        return From(t.KnownControllingOrderId, t.KnownControllingPlayerId, partySeat);
    }

    public static SeenOwner ActualOwner(Territory t, string? partySeat)
    {
        if (IsPartyHeld(t, partySeat)) return new SeenOwner(SeenOwnerKind.Party);
        return From(t.ControllingOrderId, t.ControllingPlayerId, partySeat);
    }

    public static bool IsOutOfDate(Territory t, string? partySeat)
        => !IsPartyHeld(t, partySeat) && OwnerSeen(t, partySeat) != ActualOwner(t, partySeat);

    public static string? SeenSeat(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders, string? partySeat)
        => seen.Kind switch
        {
            SeenOwnerKind.Party => partySeat,
            SeenOwnerKind.Seat => seen.Seat,
            SeenOwnerKind.GmArmy when seen.OrderId != null && orders.TryGetValue(seen.OrderId, out var o)
                => string.IsNullOrEmpty(o.PlayerId) ? null : o.PlayerId,
            _ => null,
        };

    public static OwnerTally Tally(IEnumerable<Territory> visible, string? partySeat)
    {
        int party = 0, gm = 0, nobody = 0, unknown = 0;
        foreach (var t in visible)
        {
            switch (OwnerSeen(t, partySeat).Kind)
            {
                case SeenOwnerKind.Party: party++; break;
                case SeenOwnerKind.GmArmy:
                case SeenOwnerKind.Seat: gm++; break;
                case SeenOwnerKind.Nobody: nobody++; break;
                default: unknown++; break;
            }
        }
        return new OwnerTally(party, gm, nobody, unknown);
    }

    public static FactionLook? LookOf(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders, string? partyFaction)
        => seen.Kind switch
        {
            SeenOwnerKind.Party => FactionArt.For(partyFaction),
            SeenOwnerKind.GmArmy => seen.OrderId != null && orders.TryGetValue(seen.OrderId, out var o)
                ? FactionArt.For(o.Faction) : FactionArt.Neutral,
            SeenOwnerKind.Seat => FactionArt.Neutral,
            _ => null,
        };

    public static NodeFace FaceOf(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders,
                                  string? partyFaction, IEnumerable<CampaignPlayer>? players = null)
    {
        var neutral = FactionArt.Neutral;
        switch (seen.Kind)
        {
            case SeenOwnerKind.Unknown: return new NodeFace(neutral.Colour, null, true, "Unknown");
            case SeenOwnerKind.Nobody: return new NodeFace(neutral.Colour, null, false, "Nobody");
            case SeenOwnerKind.Seat:
                return new NodeFace(neutral.Colour, null, false, SeatName(seen.Seat, players));
            case SeenOwnerKind.GmArmy when seen.OrderId == null || !orders.ContainsKey(seen.OrderId):
                return new NodeFace(neutral.Colour, null, false, UnknownArmy);
        }
        var look = LookOf(seen, orders, partyFaction) ?? neutral;
        var label = seen.Kind == SeenOwnerKind.Party ? "Player" : look.Name;
        return new NodeFace(look.Colour, look.IconUrl, false, label);
    }

    public static string OwnerLabel(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders,
                                    string? partyFaction, IEnumerable<CampaignPlayer> players)
        => seen.Kind switch
        {
            SeenOwnerKind.Party => string.IsNullOrWhiteSpace(partyFaction) ? "Player" : FactionArt.For(partyFaction).Name,
            SeenOwnerKind.GmArmy => seen.OrderId != null && orders.TryGetValue(seen.OrderId, out var o)
                ? $"{o.ArmyName} ({o.Faction})" : UnknownArmy,
            SeenOwnerKind.Seat => SeatName(seen.Seat, players),
            SeenOwnerKind.Nobody => "Nobody",
            _ => "No intel",
        };

    private static string SeatName(string? seat, IEnumerable<CampaignPlayer>? players)
        => players?.FirstOrDefault(p => p.Id == seat)?.Name ?? seat ?? "Unknown";
}
