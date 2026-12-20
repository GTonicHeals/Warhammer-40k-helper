# Player Armies Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A campaign player is a Crusade army that the GM sets up when creating the campaign (with starting units from any army sheet). The GM-only buy list is never shown to players.

**Architecture:** A new `OrderOfBattle.SeatId` links a player army to its `CampaignPlayer` row. `OrderOfBattle.SideKey` (`SeatId ?? PlayerId`) replaces `PlayerId` wherever a battle side or territory holder is keyed. `PlayerId` keeps meaning "home army sheet" for roster lookups. A startup backfill seats legacy armies. A new GM-only `/campaign-setup` page creates players, armies and starting cards through `PlayerSetupService`.

**Tech Stack:** .NET 10 Blazor Server (InteractiveServer), EF Core 10 + SQLite, xUnit + bUnit + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-12-20-player-armies-design.md`

## Global Constraints

- New seat ids are `s1`, `s2`, ... (the next free number in the campaign). Legacy seats keep `p1`/`p2`.
- `OrderOfBattle.PlayerId` column is **not** renamed. It means home army sheet. Update its comment only.
- The live `campaign.db` is never overwritten. Schema changes go through an EF migration that runs on startup (`DbBootstrap.MigrateAsync`).
- GM check everywhere: `(await AuthState).User.IsInRole(GmIdentity.Role)`. The existing pattern is in `CrusadeDetail.razor:1031`.
- Hidden-from-player markup must not *render* for non-GM (no CSS hiding).
- Starting units may exceed the Supply Limit (shown red, not blocked). GM buys from the grant list stay blocked over Supply (`GrantRules.Buy`).
- Empty-setup banner copy: "This campaign has no players yet." with a link "Set up players" → `campaign-setup`.
- Commit messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Commit by path. Never stage `T'au/campaign.db`.

## Review Focus

1. **Two players sharing one home sheet** (two T'au armies): Muster must allow them on opposite sides, and post-battle must split units by side correctly. Test: Task 2.
2. **A legacy campaign where two player armies share the sheet matching seat `p1`**: only the oldest gets the seat, and re-running the backfill changes nothing. Test: Task 1.
3. **A legacy GM army whose sheet id equals a seat id** (e.g. a GM army on `p2` while seat `p2` exists): the backfill must not seat it. Test: Task 1.
4. **A non-GM opening `/crusade/{id}` for an army with grants**: no grant name, count or hint appears anywhere in the markup. Test: Task 5.
5. **Setup "Done" with a player missing name or sheet**: the save is refused with a message, and nothing is half-written. Test: Task 3 (service validates before any write).

---

### Task 1: Seat column, side key, legacy backfill

**Files:**
- Modify: `T'au/Models/Crusade/OrderOfBattle.cs`
- Create: `T'au/Data/Migrations/<timestamp>_AddOrderSeat.cs` (+ Designer, snapshot), via `dotnet ef migrations add AddOrderSeat --project "T'au"`
- Create: `T'au/Data/SeatBackfill.cs`
- Modify: `T'au/Program.cs` (call after `DbBootstrap.MigrateAsync(ctx)`, line 53)
- Test: `Warhammer.Tests/Data/SeatBackfillTests.cs`

**Interfaces:**
- Produces: `string? OrderOfBattle.SeatId { get; set; }`, `[NotMapped, JsonIgnore] string OrderOfBattle.SideKey => string.IsNullOrEmpty(SeatId) ? PlayerId : SeatId;`
- Produces: `static Task<int> SeatBackfill.RunAsync(AppDbContext ctx)`, which returns the number of armies seated.

Backfill rule: for each campaign, for each `CampaignPlayer` p, among armies with `CampaignId == p.CampaignId && !IsGmArmy && SeatId == null && PlayerId == p.Id`, seat the one with the earliest `CreatedUtc`, unless some army in that campaign already has `SeatId == p.Id`. Book entries (`Campaign.IsBookEntry`) are included. The backfill is idempotent. (Doing this in C# at startup rather than in migration SQL is a builder call: tests use `EnsureCreated`, so only C# is testable.)

- [ ] **Step 1: Write failing tests** in `SeatBackfillTests : SqliteTestBase`:
  - `Seats_the_player_army_whose_sheet_matches_a_seat`: campaign with players p1, p2. Armies A (p1, player), B (p2, player). After the run, A.SeatId == "p1", B.SeatId == "p2", and it returns 2.
  - `Two_player_armies_on_one_sheet_only_the_oldest_is_seated`: A (p1, Created 2026-01-01), A2 (p1, Created 2026-02-01). A.SeatId == "p1", A2.SeatId null.
  - `Gm_army_is_never_seated`: GM army G with PlayerId "p2" and seat p2 present, no player army on p2. G.SeatId null.
  - `Second_run_changes_nothing`: the second call returns 0.
  - `SideKey_falls_back_to_sheet`: `new OrderOfBattle{PlayerId="p3"}.SideKey == "p3"`, and with SeatId "s1" it is "s1".
- [ ] **Step 2:** Run `dotnet test --filter SeatBackfillTests`. Expected: build FAIL (no `SeatId`).
- [ ] **Step 3:** Add `SeatId` and `SideKey` to `OrderOfBattle`. Change the `PlayerId` comment to `// home army sheet (roster file p1, p2, ...); the roster lookup uses it; empty = legacy`. Add the migration. Implement `SeatBackfill.RunAsync`. Call it in `Program.cs` right after `MigrateAsync`, and log the count.
- [ ] **Step 4:** Run `dotnet test --filter SeatBackfillTests`. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(crusade): seat links a player army to its campaign player`.

### Task 2: Key battle sides and holders by seat

**Files:**
- Modify: `T'au/Components/Pages/Battle/Muster.razor` (lines 71-74, 167, 190-193, 228-233)
- Modify: `T'au/Components/Pages/Battle/PostBattle.razor` (`PlayerName`, line 165)
- Modify: `T'au/Components/Pages/Battle/AmendBattle.razor` (`PlayerName`, line 207)
- Modify: `T'au/Components/Pages/Campaign/WarRoom.razor` (`PartySeat` line 323, battle winner class line 233, scoreboard line 194)
- Modify: `T'au/Components/UI/GmTableMode.razor` (`PartySeat` line 331, lines 746-747)
- Modify: `T'au/Helpers/PlayerView.cs` (`SeenSeat`: `o.PlayerId` → `o.SideKey`)
- Modify: `T'au/Components/Pages/Campaign/CampaignEditor.razor` (holder badge lines 245-250, `SetController` line 708)
- Modify: `T'au/Helpers/PlayerTheme.cs`
- Test: `Warhammer.Tests/Components/MusterTests.cs`, `Warhammer.Tests/Helpers/PlayerThemeTests.cs` (create if absent)

**Interfaces:**
- Consumes: `OrderOfBattle.SideKey` (Task 1).
- Produces: `static string PlayerTheme.SeatColourKey(string sideKey, IReadOnlyList<CampaignPlayer> players)` returns `"p{n}"`, where n is the seat's 1-based position in `players` ordered by `Id` (ordinal). It returns `sideKey` unchanged when the key isn't a seat. Callers pass the result to the existing `GetColor`/`GetColorVar`. The WarRoom `wr-text-p1/p2` class uses the same key.
- Produces: one shared name lookup, `static string PlayerView.SideName(string sideKey, IEnumerable<CampaignPlayer> players, IEnumerable<OrderOfBattle> orders)`. It returns the player name if the seat exists, otherwise the army name of the order whose `SideKey` matches, otherwise `sideKey.ToUpperInvariant()`. PostBattle, AmendBattle, WarRoom and GmTableMode use it.

Rules:
- Muster: `Player1Id = o1.SideKey`, `ResultFor(u, o1.SideKey)`. "Taken" and `PlayersDiffer` compare `SideKey`. `Label(o)` shows `o.SideKey.ToUpperInvariant()` replaced by the player name when seated.
- CampaignEditor holder badge: look up any `Campaign.Players` id (not hard-coded `p1`/`p2`). The badge colour comes from `SeatColourKey`. `SetController` for a GM army sets `ControllingPlayerId = order.SideKey`.
- `PostBattleService` already works with `battle.Player1Id`/`WinnerPlayerId` and so needs no change.

- [ ] **Step 1: Write failing tests**:
  - MusterTests `Two_players_on_the_same_sheet_can_muster_against_each_other`: seed players s1, s2 and armies X (PlayerId p1, SeatId s1) and Y (PlayerId p1, SeatId s2), each with one card. Pick both and begin. The stored battle has `Player1Id == "s1"`, `Player2Id == "s2"`, and the unit results' `PlayerId` values are s1 and s2.
  - MusterTests `Same_seat_cannot_be_on_both_sides`: two armies with SeatId null and PlayerId p3 (GM armies). The option on the other side is disabled (the existing behaviour, now via SideKey).
  - PlayerThemeTests `Seat_colour_follows_seat_order`: players [s1, s2], so `SeatColourKey("s2", players) == "p2"`. Players [p1, p2] give `SeatColourKey("p1", …) == "p1"`. An unknown key `"p4"` is returned unchanged.
  - PlayerView test `SideName_prefers_player_then_army`: covers the three cases above.
- [ ] **Step 2:** Run `dotnet test --filter "MusterTests|PlayerThemeTests|PlayerView"`. Expected: the new tests FAIL.
- [ ] **Step 3:** Implement the rules above in the listed files.
- [ ] **Step 4:** Run `dotnet test`. Expected: the whole suite PASSES, including existing PostBattle/AmendBattle/WarRoom/GmTableMode tests (legacy p1/p2 data must behave as before).
- [ ] **Step 5:** Commit: `refactor(battle): key sides and holders by seat, not army sheet`.

### Task 3: Player setup service; campaigns start with no players

**Files:**
- Create: `T'au/Services/PlayerSetupService.cs`
- Modify: `T'au/Services/CampaignManagerService.cs` (`CreateDefault`, line 307: no seeded players)
- Modify: `T'au/Program.cs` (register `PlayerSetupService` scoped, like `CrusadeManagerService`)
- Test: `Warhammer.Tests/Services/PlayerSetupServiceTests.cs`; update `CampaignSwitchingTests`/`CampaignManagerServiceTests` if any assert two default players.

**Interfaces:**
- Consumes: `GrantRules.PointsOf(Selection)`, `UnitStrength.FromRoster`, `CrusadeUnitFlags.FromKeywords`, `RosterHelper.GetKeywords`, `RosterLoadService.LoadRosterAsync(string)`.
- Produces:
  ```csharp
  public sealed record StartingUnit(string RosterId, string DatasheetName);
  public sealed record PlayerDraft(string Name, string HomeSheetId, string ArmyName, int SupplyLimit, IReadOnlyList<StartingUnit> Units);
  public sealed class PlayerSetupService(IDbContextFactory<AppDbContext> dbFactory, CampaignManagerService campaigns,
                                         CrusadeManagerService crusades, RosterLoadService rosters, ILogger<PlayerSetupService> logger)
  {
      // Validates every draft first (non-blank Name, HomeSheetId a loadable roster, every unit found in its roster);
      // throws ArgumentException naming the first bad draft and writes nothing. Then, in one SaveChanges:
      // a CampaignPlayer (Id = NextSeatId) and a player OrderOfBattle per draft (Faction = catalogue name,
      // DetachmentName as CrusadeManager.Create reads it, SeatId set), cards built as GrantRules.Buy builds them
      // (SourceRosterId null when RosterId == HomeSheetId). Returns the new seat ids in draft order.
      public Task<IReadOnlyList<string>> AddPlayersAsync(IReadOnlyList<PlayerDraft> drafts);
      public static string NextSeatId(IEnumerable<string> existingIds); // "s" + (max existing s-number + 1); ignores p-ids
  }
  ```
  Factor the card-building out of `GrantRules.Buy` into `public static CrusadeUnitCard GrantRules.CardFor(string datasheetName, int points, Selection datasheet, string rosterId, string homeSheetId, bool? isCharacter = null)`. `Buy` then calls it, so the two can't drift. After saving, call `campaigns` to drop its cached campaign (`Campaign = null`, the same as `SwitchToAsync` does) and `crusades.LoadAllCrusadesAsync()`.

- [ ] **Step 1: Write failing tests** (use `TempWebRoot` with the `RosterJson` from `CrusadeDetailTests`, written as p1.json and a second sheet p3.json):
  - `Creates_player_army_and_starting_cards`: one draft (Name "Aun'Va", sheet p1, Supply 500, units [p1 Breacher Team, p3 Riptide Battlesuit]). The result is ["s1"]. The campaign has player s1 "Aun'Va". The army has SeatId s1, PlayerId p1, SupplyLimit 500 and 2 cards. The Breacher card has `SourceRosterId` null, ModelCount 10 and TotalPoints 90. The Riptide card has `SourceRosterId` "p3".
  - `Over_supply_starting_units_are_allowed`: Supply 100 with the same two units saves both cards.
  - `Bad_draft_writes_nothing`: drafts [valid, Name ""]. It throws `ArgumentException`, and there are 0 players and 0 armies.
  - `NextSeatId_skips_legacy_ids`: `NextSeatId(["p1","p2"]) == "s1"`, `NextSeatId(["s1","s3","p1"]) == "s4"`.
  - CampaignManagerServiceTests `New_campaign_has_no_players`.
  - The existing GrantRules buy tests still pass unchanged.
- [ ] **Step 2:** Run `dotnet test --filter "PlayerSetupServiceTests|CampaignManagerServiceTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement as specified.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(campaign): player setup service; new campaigns start empty`.

### Task 4: `/campaign-setup` page and entry points

**Files:**
- Create: `T'au/Components/Pages/Campaign/CampaignSetup.razor` (+ `.razor.css` if needed)
- Create: `T'au/Components/UI/UnitSheetPicker.razor`. This is the sheet selector plus unit tile grid, extracted from the CrusadeDetail grant picker (lines 167-200). CrusadeDetail switches to it.
- Modify: `T'au/Components/Pages/Campaign/Campaigns.razor` (`CreateAsync`, line 434: navigate to `campaign-setup`)
- Modify: `T'au/Components/Pages/Campaign/CampaignEditor.razor` and `WarRoom.razor` (GM-only "Add player" button near players; the no-players banner)
- Test: `Warhammer.Tests/Components/CampaignSetupTests.cs`

**Interfaces:**
- Consumes: `PlayerSetupService.AddPlayersAsync`, `PlayerDraft`, `StartingUnit` (Task 3); `RosterLoadService.GetActivePlayerIdsAsync()`.
- Produces: `UnitSheetPicker` with parameters `IReadOnlyList<string> RosterIds`, `Func<string, IEnumerable<Selection>> UnitsOf`, `string SelectedRoster`, `EventCallback<string> SelectedRosterChanged`, `EventCallback<(string RosterId, Selection Unit)> OnPick`, `string? HighlightedUnit`.

Page behaviour:
- `@page "/campaign-setup"`, InteractiveServer. A non-GM sees `<GmOnlyNotice />` and nothing else.
- Starts with one player card. Each card has inputs `.setup-name`, `.setup-sheet` (select, `"{id} — {catalogue}"`), `.setup-army`, `.setup-supply` (default 1000), a `UnitSheetPicker` that appends a `StartingUnit` per click, and the chosen units as a removable list with a running total `"{used} / {limit} pts"`. Over the limit gets class `text-danger`.
- `#setup-add-player` adds a card, and `#setup-done` calls `AddPlayersAsync`. On `ArgumentException` it shows `.alert-danger` with the message and stays on the page. On success it navigates to `campaign-editor` (`forceLoad: true`, as `CreateAsync` does).
- Banner: shown to the GM in War Room and Campaign Editor when `Campaign.Players.Count == 0` (copy per Global Constraints). The "Add player" buttons (`#add-player`) link to `campaign-setup`.

- [ ] **Step 1: Write failing bUnit tests** (pattern: `CampaignEditorGmGateTests` for auth, `CrusadeDetailTests` for services/roster):
  - `Non_gm_sees_only_the_gm_notice`.
  - `Done_creates_player_and_opens_editor`: fill name, pick sheet p1, click a Breacher tile, click Done. `PlayerSetupService` stores player s1 with 1 card, and the `NavigationManager` URI ends in `campaign-editor`.
  - `Over_limit_total_is_red`: Supply 50 plus Breacher (90) gives the total element class `text-danger`, with Done still enabled.
  - `Missing_name_shows_error_and_stays`.
  - `Campaigns_new_opens_setup` (in `CampaignBookPageTests` or a new test): clicking `#new-campaign` navigates to `campaign-setup`.
  - `War_room_banner_when_no_players` (GM sees it; non-GM does not).
- [ ] **Step 2:** Run `dotnet test --filter "CampaignSetupTests"`. Expected: FAIL.
- [ ] **Step 3:** Implement. Move the CrusadeDetail grant picker onto `UnitSheetPicker`, keeping its ids (`grant-roster`, `data-grant-unit`) so existing tests keep passing.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(campaign): GM sets up players and starting units on campaign creation`.

### Task 5: Hide the buy list from players; GM buys for them

**Files:**
- Modify: `T'au/Components/Pages/Crusade/CrusadeDetail.razor`
- Modify: `T'au/Components/Pages/Crusade/CrusadeManager.razor`
- Test: `Warhammer.Tests/Components/CrusadeDetailTests.cs`, `Warhammer.Tests/Components/CrusadeManagerTests.cs` (create)

**Interfaces:**
- Consumes: `CrusadeManagerService.UpdateGrantsAsync`, `GrantRules.Buy`/`OverBy`, `OrderOfBattle.SeatId`, `PlayerView.SideName`.

Rules:
- CrusadeDetail, player army (`!IsGmArmy`):
  - Non-GM: the `add-unit-form` block (lines 205-224) and the buy modal (line 590) do not render.
  - GM: the grant panel's each `.grant-row` gets a `data-buy-grant="@g.Id"` button "Buy". It runs `GrantRules.Buy` inside `UpdateGrantsAsync`, and is disabled with title/text `over Supply by {n}` when `OverBy > 0` or the datasheet is missing.
  - The old player-side button and modal are removed. Move the existing `isCharacter` checkbox into the buy step only if an existing test needs it, otherwise use the keyword flag.
- CrusadeManager: the `.new-crusade-form` and `.crusade-delete-btn` render only for the GM (inject `AuthenticationState` like Campaigns.razor). New crusades from this form are always `IsGmArmy = true`, and the label reads "Begin a New GM Army". Seated armies show the player name badge (`PlayerView.SideName`) before the army name.

- [ ] **Step 1: Write failing tests**:
  - CrusadeDetailTests `Non_gm_sees_no_trace_of_the_buy_list`: player army with a grant {Breacher Team, Note "Freed at Stockade 9"}, rendered without the GM role. `cut.Markup` contains none of "Breacher Team", "Freed at Stockade 9", "available", "Select Unit to Add", "grant".
  - `Gm_buys_a_grant_for_the_player`: rendered with the GM role, Supply 1000. Clicking `[data-buy-grant]` gives the stored army 1 card "Breacher Team" and an empty `AvailableUnits`.
  - `Gm_buy_is_blocked_over_supply`: Supply 50. The button is disabled, and its markup contains "over Supply by 40".
  - Update existing CrusadeDetail tests that drove the player-side modal (`data-buy-grant` in the modal) to the GM panel button.
  - CrusadeManagerTests `Non_gm_cannot_create_or_delete`: no `.new-crusade-form`, no `.crusade-delete-btn`.
  - `Gm_form_creates_a_gm_army`: create gives the stored army `IsGmArmy == true`.
- [ ] **Step 2:** Run `dotnet test --filter "CrusadeDetailTests|CrusadeManagerTests"`. Expected: the new tests FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(crusade): buy list is GM-only; GM buys granted units for players`.

### Task 6: End-to-end verification

- [ ] **Step 1:** Run `dotnet test`. Expected: all pass, 0 failed.
- [ ] **Step 2:** Run against a **copy** of the live DB:
  1. Copy `C:\Apps\...\campaign.db` (the live service folder, see the hosting memory) to the scratchpad.
  2. Start `dotnet run --launch-profile https` with `ConnectionStrings__DefaultConnection="Data Source=<copy path>"`.
  3. The startup log shows `SeatBackfill` seating the legacy player armies.
  4. Open the War Room, battle list and post-battle of an old campaign. Scoreboard names, winners and map holders match what the live site shows.
- [ ] **Step 3:** Browser check as GM (Development): New campaign → setup with two players on the same sheet (p1), each with a starting unit → editor → Muster those two players against each other → post-battle shows both sides correctly.
- [ ] **Step 4:** Browser check as a non-GM (`ASPNETCORE_ENVIRONMENT=Production`, empty `Gm__TailscaleLogins`): `/crusade` has no create form and no delete buttons. `/crusade/{id}` of an army with grants shows only its cards. View-source contains no grant names.
- [ ] **Step 5:** Report the results to the user. Merging and redeploying the service are separate steps the user approves (UAC prompt).
