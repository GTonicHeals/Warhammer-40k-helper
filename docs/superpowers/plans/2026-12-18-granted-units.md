# Granted Units Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The GM grants units, from any faction's roster, to a player's Order of Battle. The player buys them with Supply. A foreign card works everywhere and fights with the owning army's army rule.

**Architecture:** Grants live on `OrderOfBattle.AvailableUnits` (a JSON column). Each card remembers `SourceRosterId` when its datasheet comes from a roster other than the army's. One static resolver (`CardRoster.For`) plus a cached `RosterLoadService.UnitsByNameAsync` replace the four places that currently assume "the army's own roster". The buying logic is pure (`GrantRules`). The army-rule swap is pure (`ArmyRules`).

**Tech Stack:** .NET 10 Blazor Server, EF Core 10 SQLite (`dotnet ef` 10.0.11), xUnit + FluentAssertions + bUnit, `SqliteTestBase`, `TempWebRoot`.

**Spec:** `docs/superpowers/specs/2026-12-18-granted-units-design.md`

## Global Constraints

- Branch `feature/granted-units` (off `feature/campaign-book`). Commit after each task, no push.
- Every existing card has `SourceRosterId == null` and must behave exactly as today.
- Buying is blocked when `SupplyUsed + grant.Points > SupplyLimit`. Exactly at the limit is allowed.
- Only the GM (`User.IsInRole(GmIdentity.Role)`, the same check as `CampaignEditor.razor`) sees grant and remove controls. GM armies (`IsGmArmy`) keep today's open roster picker.
- Empty-list copy, verbatim: `No units available. Your Game Master grants units as the campaign unfolds.`
- Never overwrite `C:\Apps\Warhammer-Helper-Published\campaign.db`. The migration runs on startup (`DbBootstrap.MigrateAsync`).
- Run tests with: `dotnet test Warhammer.Tests --nologo -v q`

## Review Focus

1. **A grant whose datasheet can't be found** (roster file removed, datasheet renamed): the player tile shows "Datasheet not found" and is disabled. Nothing crashes. Test in Task 4.
2. **Two grants of the same datasheet:** buying one removes only that grant (by `Id`), and the other stays. Test in Task 2.
3. **A legacy player army with an empty `PlayerId`:** grants still list and buy, because the roster comes from the grant. Every bought card gets `SourceRosterId = grant.RosterId` whenever that differs from `PlayerId`, including when `PlayerId` is empty. Test in Task 2.
4. **A guest on a player army:** sees the grants and can buy, but sees no "Grant unit" or remove buttons. Test in Task 4.
5. **A foreign card whose source roster is missing in the calculator:** the card is skipped as today and doesn't throw. Test in Task 3.

---

### Task 1: Data model, migration, resolver

**Files:**
- Create: `T'au/Models/Crusade/GrantedUnit.cs`
- Create: `T'au/Services/Crusade/CardRoster.cs`
- Modify: `T'au/Models/Crusade/OrderOfBattle.cs`, `T'au/Models/Crusade/CrusadeUnitCard.cs`, `T'au/Data/AppDbContext.cs`, `T'au/Services/RosterLoadService.cs`
- Create (generated): `T'au/Data/Migrations/<timestamp>_AddGrantedUnits.cs`
- Test: `Warhammer.Tests/Services/CrusadeManagerServiceTests.cs`, `Warhammer.Tests/Campaign/CampaignBookServiceTests.cs`, new `Warhammer.Tests/Crusade/CardRosterTests.cs`

**Interfaces:**
- Produces:
  - `public class GrantedUnit { string Id = Guid.NewGuid().ToString(); string RosterId = ""; string DatasheetName = ""; int Points; string Note = ""; DateTime GrantedUtc = DateTime.UtcNow; }` in namespace `Warhammer.Models.Crusade`.
  - `OrderOfBattle.AvailableUnits : List<GrantedUnit>` (default empty), mapped with `.HasJsonConversion()` beside `RequisitionLog`.
  - `CrusadeUnitCard.SourceRosterId : string?`.
  - `public static class CardRoster { public static string For(OrderOfBattle order, CrusadeUnitCard card); }`. It returns `card.SourceRosterId` when not empty, else `order.PlayerId`.
  - `RosterLoadService.UnitsByNameAsync(string rosterId) : Task<IReadOnlyDictionary<string, Selection>>`. This is `GetPlayableUnits(...).DistinctBy(u => u.Name)`, case-insensitive. It returns an empty dictionary for a missing or empty id and caches per id.

- [ ] **Step 1: Write the failing tests**
  - `CardRosterTests.Card_without_source_uses_the_army_roster`: `For(new OrderOfBattle{PlayerId="p1"}, new CrusadeUnitCard())` is `"p1"`.
  - `CardRosterTests.Card_with_source_uses_its_own_roster`: with `SourceRosterId="p3"` the result is `"p3"`.
  - `CrusadeManagerServiceTests.Grants_and_source_roster_round_trip`: save an order with `AvailableUnits = { new GrantedUnit{RosterId="p3", DatasheetName="Intercessor Squad", Points=80, Note="Came over with Vey"} }` and one card with `SourceRosterId="p3"`. Reload. Both values are equal.
  - `CampaignBookServiceTests.Starting_a_run_keeps_grants_and_source_rosters`: shelve a campaign whose army has one grant and one `SourceRosterId="p3"` card, then `StartRunAsync`. The new run's army has the grant and the card's `SourceRosterId` (`CleanForNewGroup` must not clear them).

- [ ] **Step 2: Run the tests and check they fail** (compile errors on the missing members).

- [ ] **Step 3: Implement the model, mapping and resolver**, then generate the migration: `dotnet ef migrations add AddGrantedUnits --project "T'au/Warhammer.csproj" --output-dir Data/Migrations`. Check that the migration adds `AvailableUnits TEXT NOT NULL DEFAULT '[]'` to `OrdersOfBattle` and a nullable `SourceRosterId TEXT` to `CrusadeUnitCards`. Edit the default by hand if EF generated `''`.

- [ ] **Step 4: Run the full test suite.** Expected: all pass.

- [ ] **Step 5: Commit** `feat(granted-units): AvailableUnits grants, card SourceRosterId and CardRoster resolver`

---

### Task 2: GrantRules (grant, remove, buy)

**Files:**
- Create: `T'au/Services/Crusade/GrantRules.cs`
- Test: `Warhammer.Tests/Crusade/GrantRulesTests.cs`

**Interfaces:**
- Consumes: Task 1 types. `CrusadeUnitFlags.FromKeywords(RosterHelper.GetKeywords(sel))`, and `UnitStrength.FromRoster(sel)` for model count and wounds per model (see how `CrusadeDetail.FillStrengthFromRoster` uses it).
- Produces:
  - `public enum BuyOutcome { Bought, NotFound, OverSupply, DatasheetMissing }`
  - `public static GrantedUnit GrantRules.Grant(OrderOfBattle order, string rosterId, Selection unit, string note, DateTime nowUtc)`. It appends a grant with `Points` from the selection's pts cost (the same source as `AvailableUnit.Points` in `CrusadeDetail`) and returns it.
  - `public static bool GrantRules.Remove(OrderOfBattle order, string grantId)`
  - `public static (BuyOutcome Outcome, CrusadeUnitCard? Card) GrantRules.Buy(OrderOfBattle order, string grantId, Selection? datasheet)`. On `Bought`:
    - it adds a card (`UnitName` and `DatasheetName` = grant name, `TotalPoints` = grant points, flags, strength, `IsCharacter` from the flags);
    - it sets `SourceRosterId = grant.RosterId` when that differs from `order.PlayerId`, otherwise `null`;
    - it removes the grant.

    `datasheet == null` gives `DatasheetMissing`, and nothing changes.

- [ ] **Step 1: Write the failing tests**
  - `Buying_adds_the_card_and_removes_the_grant`
  - `Buying_a_foreign_grant_sets_SourceRosterId` (army `p1`, grant `p3`, so the card is `"p3"`)
  - `Buying_an_own_roster_grant_leaves_SourceRosterId_null`
  - `Buying_over_the_supply_limit_is_refused_and_changes_nothing` (limit 100, used 50, grant 80)
  - `Buying_exactly_to_the_limit_is_allowed` (limit 130, used 50, grant 80)
  - `Buying_one_of_two_identical_grants_keeps_the_other`
  - `Legacy_army_without_PlayerId_buys_with_the_grant_roster` (`PlayerId=""`, grant `p3`, so the card is `"p3"`)
  - `Missing_datasheet_returns_DatasheetMissing_and_changes_nothing`
  - `Grant_takes_points_from_the_selection` (a selection with pts 80 gives `Points == 80`)

  Build selections from small inline roster JSON, as `CrusadeDetailTests.RosterJson` does.

- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter GrantRulesTests`. Expected: FAIL (does not compile).
- [ ] **Step 3: Implement `GrantRules`.**
- [ ] **Step 4: Run** the same filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(granted-units): GrantRules grant, remove and buy with supply check`

---

### Task 3: Foreign cards resolve everywhere, and the army-rule swap

**Files:**
- Create: `T'au/Helpers/ArmyRules.cs`
- Modify: `T'au/Models/Calculator/UnitEntry.cs`, `T'au/Components/Pages/WoundCalculator.razor` (`AddCrusadeUnitsAsync`, and the four `GetAbilities(entry.Unit)` call sites at the attacker and defender select and refresh), `T'au/Components/Pages/Battle/PostBattle.razor` (`_rosters` load and `RosterUnitOf`)
- Test: new `Warhammer.Tests/Helpers/ArmyRulesTests.cs`, `Warhammer.Tests/Components/PostBattleTests.cs`

**Interfaces:**
- Consumes: `CardRoster.For` and `RosterLoadService.UnitsByNameAsync` (Task 1).
- Produces:
  - `public static IReadOnlyList<Rule> ArmyRules.Of(RosterRoot? roster)`. These are the first force's `Rules` whose `Description` contains `"Army Faction"` (case-insensitive), distinct by `Name`. In the real data, p1 gives `For The Greater Good`, and p3 gives `Oath of Moment` but not `Lone Operative`.
  - `public static List<Rule> ArmyRules.Swap(IEnumerable<Rule> abilities, IReadOnlyList<Rule> sourceArmyRules, IReadOnlyList<Rule> hostArmyRules)`. It drops abilities whose `Name` is in the source set, adds the host rules, then returns the list distinct by name and ordered by name.
  - `UnitEntry` gains a trailing optional parameter `IReadOnlyList<Rule>? ArmyRuleSwapFrom = null, IReadOnlyList<Rule>? ArmyRuleSwapTo = null`. The calculator's `AbilitiesOf(UnitEntry e)` applies `Swap` when both are set, otherwise it falls back to `GetAbilities(e.Unit)`.

- [ ] **Step 1: Write the failing tests**
  - `ArmyRulesTests.Of_returns_rules_that_mention_Army_Faction_only`: a force with rules [`Oath of Moment` "Restriction: Army Faction Adeptus Astartes", `Lone Operative` "Unless part of an Attached unit"] gives only `Oath of Moment`.
  - `ArmyRulesTests.Swap_replaces_the_source_army_rule_with_the_host_rule`: abilities [`Oath of Moment`, `Leader`] with source [`Oath of Moment`] and host [`For The Greater Good`] gives [`For The Greater Good`, `Leader`].
  - `PostBattleTests.Foreign_card_finds_its_datasheet_in_its_source_roster`: army `p1` (roster file without Intercessors), card `SourceRosterId="p3"` (roster file with `Intercessor Squad`, 5 models with W2). The post-battle unit row shows the strength from p3. Follow the existing PostBattleTests setup.
  - `PostBattleTests.Foreign_card_with_a_missing_roster_does_not_throw`: the same setup with no p3 file. The page renders.

- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
  - **PostBattle:** key `_rosters` by roster id. Load `UnitsByNameAsync` for each distinct `CardRoster.For(order, card)`. `RosterUnitOf` looks up `CardRoster.For(OrderOf(r), card)`.
  - **WoundCalculator `AddCrusadeUnitsAsync`:** look each card up in `UnitsByNameAsync(CardRoster.For(crusade, card))`. When that differs from `crusade.PlayerId`, pass `ArmyRules.Of(source roster)` and `ArmyRules.Of(army roster)` into the new `UnitEntry` parameters. Keep `PlayerId: crusade.PlayerId` and `DetachmentName: crusade.DetachmentName`, so colour and detachment rule stay the army's.
- [ ] **Step 4: Run the full suite.** Expected: all pass.
- [ ] **Step 5: Commit** `feat(granted-units): foreign cards resolve in post-battle and calculator with the host army rule`

---

### Task 4: Crusade page: GM grant panel and the player's buy list

**Files:**
- Modify: `T'au/Components/Pages/Crusade/CrusadeDetail.razor`
- Test: `Warhammer.Tests/Components/CrusadeDetailTests.cs`

**Interfaces:**
- Consumes: `GrantRules`, `CardRoster`, `RosterLoadService.UnitsByNameAsync` and `GetActivePlayerIdsAsync` (for the GM's roster selector), `GmIdentity.Role` through `[CascadingParameter] Task<AuthenticationState>? AuthState` as in `CampaignEditor.razor`.
- Produces these DOM hooks, which the tests use:
  - `#grant-panel`: the GM-only panel
  - `#grant-open`: the "Grant unit" button
  - `#grant-roster`: the roster `<select>`
  - `[data-grant-unit='<name>']`: unit tiles in the grant picker
  - `#grant-note`: the note input
  - `#grant-confirm`
  - `[data-remove-grant='<id>']`
  - `[data-buy-grant='<id>']`: player tiles in the "Select Unit to Add" modal, with `disabled` when over supply or the datasheet is missing
  - `.grant-empty`: the empty-list message

- [ ] **Step 1: Write the failing tests** (bUnit; the GM uses `_ctx.AddTestAuthorization().SetAuthorized("gm").SetRoles(GmIdentity.Role)`, the guest uses `SetNotAuthorized()`). Roster files go through `_webRoot.WriteRosterFile("p1", ...)` and `("p3", ...)`.
  - `Gm_grants_a_unit_from_another_roster`: on a player army `p1`, open `#grant-open`, choose `p3` in `#grant-roster`, pick `Intercessor Squad`, type the note "Came over with Vey", confirm. The saved order has one grant: `RosterId "p3"`, `Points 80`, note as typed.
  - `Guest_sees_grants_but_no_grant_controls`: the order has one grant. There is no `#grant-panel`, no `#grant-open` and no `[data-remove-grant]`. The add modal lists `[data-buy-grant]` with the grant's name and note.
  - `Player_buys_a_grant`: clicking the `[data-buy-grant]` tile and confirming saves a card with `SourceRosterId "p3"` and removes the grant.
  - `Grant_over_supply_is_disabled`: limit 100, a used card at 50 and a grant at 80. The tile has `disabled` and shows `+30 over`.
  - `Grant_with_missing_datasheet_is_disabled`: a grant for a datasheet absent from its roster. The tile is disabled and reads `Datasheet not found`.
  - `Empty_list_shows_the_message`: the player army has no grants. `.grant-empty` text equals the copy in Global Constraints.
  - `Gm_army_keeps_the_open_roster_picker`: change the existing `Adding_a_unit_takes_its_size_from_the_roster` to use `IsGmArmy = true` (player armies no longer list the whole roster), and keep its assertions.
  - `Gm_removes_a_grant`: clicking `[data-remove-grant]` saves the order without it.

- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter CrusadeDetailTests`. Expected: the new tests fail.
- [ ] **Step 3: Implement.**
  - **Player armies:** the "Select Unit to Add" button always shows, and its modal lists `AvailableUnits` instead of `_availableUnits`. Each tile shows name, points, the source roster's force `CatalogueName` (shortened after the last " - ") and the note. Confirming calls `GrantRules.Buy` with the datasheet from `UnitsByNameAsync(grant.RosterId)`, then saves. The CHARACTER checkbox defaults from flags as today.
  - **GM armies:** today's modal, unchanged.
  - **The GM panel** sits above the Order of Battle list on player armies only.
  - **Existing card lookups:** replace the single-roster lookups (`RosterUnitOf`, `FlagsFor`, the strength back-fill and `_ambiguousSizes`) with lookups keyed by `CardRoster.For(_crusade, card)`. Load every distinct roster id the cards and grants use.
- [ ] **Step 4: Run the full suite.** Expected: all pass.
- [ ] **Step 5: Commit** `feat(granted-units): GM grant panel and player buy list on the Crusade page`

---

### Task 5: Browser check, merge, deploy

- [ ] **Step 1:** Run `dotnet run --project "T'au" --launch-profile https` (dev database). Check by browser (Chrome tools, or headless Edge per memory):
  - as the GM, grant a p3 Intercessor Squad to a p1 army;
  - buy it;
  - open the Wound Calculator, pick that unit, and see `For The Greater Good` in its abilities with no `Oath of Moment`, plus the army's detachment rule.

  Stop the server you started.
- [ ] **Step 2:** Run the full suite again, then merge into `feature/campaign-book`: `git switch feature/campaign-book && git merge --no-ff feature/granted-units`.
- [ ] **Step 3: Deploy** (ask the user first: it needs a UAC prompt).
  - Back up the live db to `C:\Apps\Warhammer-Helper-Published\backups\`.
  - Stop the `WarhammerHelper` service.
  - Run `dotnet publish "T'au" -c Release -o C:\Apps\Warhammer-Helper-Published`, excluding or not touching `campaign.db`.
  - Start the service.
  - Check that `curl http://localhost:7200/` returns 200 and that the `OrdersOfBattle.AvailableUnits` column now exists in the live db.
