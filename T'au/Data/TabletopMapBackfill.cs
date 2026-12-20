namespace Warhammer.Data;

// Data fix-ups run by the AddTabletopMap migration, in order. Kept here so tests can run them too.
public static class TabletopMapBackfill
{
    public static readonly string[] Sql =
    [
        // A territory held by a GM seat gets that seat's army when the campaign has exactly one GM army for it.
        """
        UPDATE Nodes SET ControllingOrderId = (
            SELECT o.Id FROM OrdersOfBattle o
            WHERE o.CampaignId = Nodes.CampaignId AND o.IsGmArmy = 1 AND o.PlayerId = Nodes.ControllingPlayerId)
        WHERE NodeType = 'Territory' AND ControllingOrderId IS NULL AND ControllingPlayerId IS NOT NULL
          AND (SELECT COUNT(*) FROM OrdersOfBattle o
               WHERE o.CampaignId = Nodes.CampaignId AND o.IsGmArmy = 1) = 1
          AND (SELECT COUNT(*) FROM OrdersOfBattle o
               WHERE o.CampaignId = Nodes.CampaignId AND o.IsGmArmy = 1 AND o.PlayerId = Nodes.ControllingPlayerId) = 1
        """,
        // Rows that predate the column must not read back as NULL.
        "UPDATE Nodes SET OwnerKnown = 0 WHERE NodeType = 'Territory' AND OwnerKnown IS NULL",
        // The player keeps what they have already seen.
        "UPDATE Nodes SET OwnerKnown = 1, KnownControllingPlayerId = ControllingPlayerId, KnownControllingOrderId = ControllingOrderId WHERE NodeType = 'Territory' AND IsPublic = 1"
    ];
}
