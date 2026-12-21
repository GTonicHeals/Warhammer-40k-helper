# Player armies: a player is a Crusade army, set up by the GM

Date: 2026-12-20. Builds on `2026-12-18-granted-units-design.md`.

## Intent

The roster files (`wwwroot/p1.json`, `p2.json`, ...) are **army sheets**: a library of datasheets, nothing more. Today the app treats them as players too. The campaign's "Player 1 / Player 2" rows have the ids `p1`/`p2`, and every army, battle and unit result is keyed by its army sheet's id. The user wants a **player to be a Crusade army** (Order of Battle). The Game Master creates it when setting up a campaign, picks its starting units from any army sheet, and grants more units as the story unfolds. Players see only the units actually in their army. What the GM plans to hand out next stays hidden.

## Goals

1. **Campaign setup.** Creating a campaign leads the GM through setting up its players. For each player the GM gives:
   - a name,
   - a **home army sheet** (sets faction and detachment, as the "Begin a New Crusade" form does today),
   - an army name and a Supply Limit,
   - **starting units**, picked from any army sheet.

   Starting units go straight into the army as Crusade cards. They are not bought. The setup needs at least one player. The GM can add more players later.
2. **One player = one Crusade army.** Each campaign player row is linked to exactly one player Order of Battle. Battles, VP, wins and losses, territory ownership, the War Room and post-battle all identify a side by that link, never by the army sheet. Two players may share the same home army sheet (two T'au players).
3. **Hidden from players.** For anyone who is not the GM, none of the following is rendered anywhere under `/crusade` and `/crusade/{id}`:
   - the "Available to buy" panel,
   - the "Select Unit to Add" button and its picker,
   - the "N available" count,
   - the empty-list hint,
   - the "Begin a New Crusade" form.

   The GM buys a granted unit **for** the player from the existing GM panel. The Supply check is unchanged (`GrantRules.Buy`). Blazor Server renders on the server, so markup that isn't rendered never reaches the browser.
4. **Existing campaigns keep working** with no hand repair. That includes the live `campaign.db`, which is never overwritten.

## Non-goals

- No player logins. "Player" still means "not the GM" (Tailscale identity, `GmIdentity`). Any non-GM visitor can still open every player army's page.
- No change to how grants are made, to GM armies, Requisitions or the Wound Calculator.
- No automatic grants from nodes or events.

## Anti-goals

- A player who can find out what the GM has queued up, whether from the page, the unit count or the HTML.
- An old campaign whose battles, scoreboard or map ownership break or reassign after the upgrade.
- Two players forced onto different army sheets just because the old code keyed on the sheet id.

## Approaches considered

- **A. The GM buys for the player from a private list (chosen).** It keeps Supply as a real constraint and reuses the buy list and `GrantRules` that already exist. The list becomes the GM's plan of what is coming.
- B. No buy list: every grant adds the card directly. Simpler, but Supply stops being a choice anyone makes, and it throws away the granted-units work.
- For linking players to armies: a **seat** id on the Order of Battle (chosen, see Data) instead of replacing `CampaignPlayer` with the Order of Battle outright. A seat keeps every stored battle valid: for old data the seat *is* the old `p1`/`p2`. Replacing `CampaignPlayer` outright would mean rewriting stored battle records and the scoreboard.

## Design

### Data

- `OrderOfBattle.SeatId` (nullable text, new column). It holds the `CampaignPlayer.Id` this army plays as. It is set only on player armies and is unique per campaign among them.
- `OrderOfBattle.PlayerId` keeps its column name but means **home army sheet** from now on. It is used for the roster lookup (`card.SourceRosterId ?? army.PlayerId`), the faction and the detachment, exactly as today. Rename it in code comments only. A column rename is not worth the migration risk.
- A **side key** helper, `OrderOfBattle.SideKey => SeatId ?? PlayerId`. Everywhere a battle side is keyed today by `o.PlayerId` uses `SideKey` instead:
  - `Muster`: `Player1Id`/`Player2Id`, `ResultFor`, and the "same army sheet" block, which becomes "same side key".
  - `PostBattle`, `AmendBattle`, `PostBattleService.ApplyCapture`.
  - `PlayerView`, `WarRoom`, `GmTableMode` (party seat).
  - GM armies have no seat, so they keep keying by sheet as now.
- **New seat ids** are `s1`, `s2`, ..., so they never collide with army sheet ids (`p*`). Old seats keep `p1`/`p2`.
- **Migration.** Add the column. Then, in the same migration as SQL, for each campaign and each player army (`IsGmArmy = 0`) whose `PlayerId` equals a `CampaignPlayer.Id` in that campaign: set `SeatId = PlayerId`. If two player armies in one campaign share that sheet, link the oldest (`CreatedUtc`). Stored battles and territories need no rewrite, because their old `p1`/`p2` values already equal the seat.
- `CreateDefault()` no longer seeds "Player 1 / Player 2". Players come from the setup step.

### Campaign setup (new page `/campaign-setup`, GM only)

- "New campaign" on `/campaigns` creates the campaign (no players) and opens `/campaign-setup` instead of the editor.
- The page shows a list of players being set up. Each one is a card with: name, home army sheet (dropdown of every sheet from `RosterLoadService.GetActivePlayerIdsAsync`, labelled with catalogue name), army name, Supply Limit (default 1000), and a starting-units picker.
- The starting-units picker reuses the grant picker: an army-sheet selector, a unit grid and a quantity of one per click. It shows the running points total against the Supply Limit. Going over the limit is allowed but shown in red. The GM is setting up the story, so this is not blocked.
- "Add player" adds another card. "Done" saves everything in one go:
  - one `CampaignPlayer { Id = next s-id, Name }`,
  - one `OrderOfBattle { SeatId, PlayerId = home sheet, Faction, DetachmentName, SupplyLimit, IsGmArmy = false }` per player,
  - the starting units as cards, built the same way `GrantRules.Buy` builds them (strength, flags, `SourceRosterId` when the unit's sheet differs from the home sheet).

  It then opens the Campaign Editor.
- Leaving setup without finishing leaves a campaign with no players. Opening it later, the War Room and the editor show a GM-only banner, "This campaign has no players yet", with a link to `/campaign-setup`.
- The same page serves "Add player" for an existing campaign. It is reached from a button in the Campaign Editor's players area and from the War Room scoreboard (GM only).
- A campaign started from a **Campaign Book** entry already brings its players and armies (and their seats, which the book must copy). It skips setup.

### Crusade pages

- `/crusade` (`CrusadeManager`):
  - "Begin a New Crusade" renders only for the GM. It stays the way to make GM armies, and its player option is removed: players are made in setup.
  - Delete buttons render only for the GM.
  - Each player army card shows the player's name (from its seat) next to the army name.
  - No grant count is shown anywhere.
- `/crusade/{id}` (`CrusadeDetail`):
  - For a non-GM viewing a player army, the whole `add-unit-form` block and the buy modal do not render.
  - The GM's "Available to buy" panel gains a **Buy** button per grant. It calls the existing `GrantRules.Buy` through `UpdateGrantsAsync`, is disabled with "over Supply by N" when it would not fit, and leaves the grant in place.
  - The GM's player-side "Select Unit to Add" button and modal go away, because the panel's Buy replaces them.
  - GM armies keep the open roster picker.

### Scoreboard and names

- Everywhere a player's name is shown (War Room scoreboard, battle list, post-battle, amend battle, GM table), look it up by side key in `Campaign.Players`. Fall back to the army name, then the key.
- `PlayerTheme` colours: key by seat order within the campaign (first seat gets the p1 colour, second the p2 colour, ...), so `s1`/`s2` look like `p1`/`p2` did.

### Campaign Book

Shelving and starting a run copy `SeatId` with the army and keep `CampaignPlayer` ids. Existing book entries are already migrated (see Migration).

## Left to the builder

- The layout of `/campaign-setup`. Follow the variant A look used by the Crusade and editor pages.
- Whether the starting-units picker becomes a shared component with the CrusadeDetail grant picker, or a copy.
- Exactly where the "Add player" buttons sit.

## Rollout

- **Tests (xUnit, `Warhammer.Tests`):**
  - the migration seat backfill, including two player armies on one sheet and GM armies untouched,
  - `SideKey` in Muster, PostBattle and capture with two players sharing one army sheet,
  - setup save (player, army and cards created; `SourceRosterId` set for foreign units),
  - GM buy for a player (Supply block, grant removed),
  - the non-GM render of `CrusadeDetail`/`CrusadeManager` containing none of the hidden markup (bUnit, or a render-to-string check).
- **Then:**
  1. a browser check as GM and as non-GM (`Gm:TailscaleLogins` empty with a non-Development environment),
  2. a run against a copy of the live `campaign.db` to confirm old campaigns still show the right scoreboard, battles and map owners,
  3. merge and redeploy. Stopping the service needs the user to approve a UAC prompt.
