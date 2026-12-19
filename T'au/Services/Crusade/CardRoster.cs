using Warhammer.Models.Crusade;

namespace Warhammer.Services.Crusade;

// Which roster file holds a card's datasheet: its own source roster when it was granted
// from another faction, otherwise the army's roster.
public static class CardRoster
{
    public static string For(OrderOfBattle order, CrusadeUnitCard card) =>
        string.IsNullOrEmpty(card.SourceRosterId) ? order.PlayerId : card.SourceRosterId;
}
