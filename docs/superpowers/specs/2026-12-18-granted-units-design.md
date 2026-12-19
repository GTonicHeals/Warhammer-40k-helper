# Granted Units: a GM-managed buy list per Order of Battle

Date: 2026-12-18. Branch: `feature/granted-units` (off `feature/campaign-book`, which is what the live service runs).

## Intent

The campaign hands units to players as they capture territories and play events: a rescued Breacher Team, a Riptide winched from the lake, Hollow Wing Space Marines who come over to the Greater Good. The Game Master decides what each player may recruit. Players then spend Supply to add those units to their Order of Battle. A granted unit may come from any faction's roster, and fights with the owning army's faction rules.

## Goals

- Each player Order of Battle has an **Available to buy** list. Only the GM can add or remove entries.
- A grant names a datasheet from **any roster file** (p1, p2, p3, ...), plus an optional note saying why it was granted ("Freed at Stockade 9").
- The player's **Select Unit to Add** shows only that list, not their whole roster file.
- Buying a unit adds its Crusade card, counts it against the Supply Limit, and **removes the grant**. Buying is **blocked** when it would go over the Supply Limit.
- A card bought from another faction's roster keeps working everywhere a card works today: the Crusade page (strength, flags, upgrades), the post-battle flow and the Wound Calculator.
- **The same faction buff:** in the Wound Calculator a granted foreign unit shows the owning army's detachment rule (already true, since the rule comes from the army) and the owning army's army rule in place of its own (for example For the Greater Good instead of Oath of Moment).

## Non-goals

- Units are not granted automatically by capturing a node or revealing an event (option B, kept as a possible follow-up).
- No new rules for stratagems. A foreign unit simply shows whatever matches its datasheet and the army's detachment, which for a Space Marine unit in a T'au detachment is nothing. That is correct.
- No change to GM armies or to Requisitions.

## Anti-goals

- A player able to add any unit from their roster file without a grant. Today's open picker must go away for player armies.
- A granted card that silently drops out of the Wound Calculator or the post-battle flow because its datasheet is not in the army's own roster file.

## Approaches considered

- **A. A buy list on each Order of Battle, filled by the GM (chosen).** It matches how the GM runs the story: grants happen at the table, from the GM notes, whenever the story says so. It is the smallest build that does what was asked.
- B. Grants attached to map nodes and events, applied on capture or reveal. Less clicking, but a much larger build that fights the story whenever it bends, so the GM would override it by hand anyway. A can grow into B later.
- C. No list: the GM adds cards directly from any roster. Smallest of all, but players never buy anything.

## Design

### Data

- `OrderOfBattle.AvailableUnits`: a list of `GrantedUnit { Id, RosterId, DatasheetName, Points, Note, GrantedUtc }`, stored as a JSON column like `RequisitionLog` (`HasJsonConversion`), with an EF migration that defaults it to `'[]'`.
- `CrusadeUnitCard.SourceRosterId` (nullable text column). `null` or empty means the army's own roster (`OrderOfBattle.PlayerId`), so every existing card keeps working unchanged.
- One resolver, used everywhere a card's datasheet is looked up today (Crusade page, post-battle, Wound Calculator, local-storage importer): roster = `card.SourceRosterId ?? army.PlayerId`, then find the datasheet by name in that roster.

### Crusade page (`CrusadeDetail`)

- **GM view** of a player army: an "Available to buy" panel. "Grant unit" opens a picker with a roster selector (every roster file that exists) and the units in that roster, with points and a free-text note. Each grant can be removed.
- **Player view** (and the GM looking at it): "Select Unit to Add" lists the grants, showing name, points, source faction and note. Picking one fills the card from the grant's roster (strength, CHARACTER/TITANIC/XP flags), sets `SourceRosterId` when it differs from the army's roster, removes the grant and saves. When the unit would push Supply over the limit, the tile is disabled and shows by how much.
- With an empty list, the player sees: "No units available. Your Game Master grants units as the campaign unfolds."
- GM armies (`IsGmArmy`) keep today's open roster picker, so the GM can still build the opposition freely.

### Wound Calculator

- Crusade cards resolve through the resolver, so foreign cards appear in their army's group.
- For a card whose `SourceRosterId` differs from the army's roster, the army-rule ability from the source datasheet is replaced by the army rule of the owning roster. In the roster data an army rule reads "If your Army Faction is ...". The owning roster's army rule is read from its own units.

### Campaign Book

- Shelving a campaign and starting a run copy `AvailableUnits` and `SourceRosterId` along with the rest of the army, so a book entry can come with starting grants.

## Left to the builder

- Exactly how the army rule is detected and swapped (the "If your Army Faction is" heuristic or a better signal in the roster data), as long as it is covered by tests.
- Layout of the GM panel. It should follow the existing Crusade page look (Bootstrap plus the variant A tokens).
- Whether the roster list comes from `GetActivePlayerIdsAsync` or from a scan of `wwwroot/p*.json`. It must include p3 (the Hollow Wing) and p4.

## Rollout

Tests (xUnit, `Warhammer.Tests`) for the resolver, the grant-to-card purchase (supply block, grant removed, `SourceRosterId` set) and the army-rule swap. Then a browser check, a merge into `feature/campaign-book`, and a redeploy of the service. Stopping the service needs the user to approve a UAC prompt. The live `campaign.db` is never overwritten; the migration runs on startup.
