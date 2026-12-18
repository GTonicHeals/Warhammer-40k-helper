# Campaign Book Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let the GM shelve a cleaned copy of a campaign in a Campaign Book, read it (summary + whole campaign), and start fresh runs from it for a new group.

**Architecture:** Book entries are ordinary `Campaigns` rows with `IsBookEntry = true`, hidden from every "current campaign" and campaign-list query. A new `CampaignBookService` copies the campaign graph on detached (`AsNoTracking`) entities with fresh IDs, both to shelve (copy + clean) and to start a run (plain copy). The UI is a GM-only section on the Campaigns page plus a read-only `/campaign-book/{id}` page.

**Tech Stack:** .NET 10 Blazor Server (InteractiveServer), EF Core 10 + SQLite, xUnit + FluentAssertions + bUnit, `SqliteTestBase` (real SQLite).

**Spec:** `docs/superpowers/specs/2026-12-17-campaign-book-design.md`

## Global Constraints

- New columns: `Campaigns.IsBookEntry INTEGER NOT NULL DEFAULT 0` and `Campaigns.BookBlurb TEXT NOT NULL DEFAULT ''`, in one migration named `AddCampaignBook`.
- A book entry is never the current campaign, never appears in `ListCampaignsAsync`, and `SwitchToAsync` throws for one.
- Shelving never modifies the source campaign. Each copy runs in one transaction (one `SaveChangesAsync`).
- Copies use loaded entities (not raw SQL), so new columns copy automatically.
- GM gating uses `AuthState.User.IsInRole(GmIdentity.Role)`, the same as `CampaignEditor`.
- Seat names reset to `"Player N"` (1-based, in seat order sorted by `Id`).
- Run from the repo root: tests with `dotnet test Warhammer.slnx`.

## Review Focus

1. **Shelving the current campaign:** the source stays current, and the book entry has `LastOpenedUtc == null`. Test in Task 2: `Shelving_the_current_campaign_keeps_it_current`.
2. **Links pointing outside the campaign** (a dangling ID in `ConnectedNodeIds` or `AttachedToNodeId`): copied unchanged, no crash. Test in Task 2: `Dangling_links_are_copied_unchanged`.
3. **No armies ticked, or a campaign with no armies:** shelving still works and produces 0 armies. Test in Task 2: `Shelving_with_no_armies_kept_copies_none`.
4. **Two runs from one entry are independent:** editing a run doesn't change the entry or the other run. Test in Task 2: `Runs_are_independent_of_the_entry_and_each_other`.
5. **Book page given a live campaign's ID:** shows "not found", never that campaign's secrets. Test in Task 4: `Live_campaign_id_shows_not_found`.

---

### Task 1: Book entry columns, migration, and hiding book entries

**Files:**
- Modify: `T'au/Models/Campaign/Campaign.cs` (add `public bool IsBookEntry { get; set; }` and `public string BookBlurb { get; set; } = "";`, each with a one-line comment)
- Create: `T'au/Data/Migrations/<timestamp>_AddCampaignBook.cs` (generated)
- Modify: `T'au/Services/CampaignManagerService.cs`
- Test: `Warhammer.Tests/Campaign/CampaignBookHidingTests.cs`

**Interfaces:**
- Produces: `Campaign.IsBookEntry`, `Campaign.BookBlurb`. `CurrentIdQuery`, `ListCampaignsAsync` and `SwitchToAsync` ignore or refuse book entries.

- [ ] **Step 1: Write failing tests** (in class `CampaignBookHidingTests : SqliteTestBase`, seeded like `CampaignSwitchingTests`):
  - `Book_entry_is_never_current`: seed a book entry "Book" with `LastOpenedUtc = now` and a live campaign "Live" with `LastOpenedUtc = now - 1h`. `GetCurrentCampaignIdAsync()` returns Live's ID.
  - `Only_book_entries_seeds_a_default_live_campaign`: seed only a book entry. `GetCurrentCampaignIdAsync()` returns a new ID ≠ the entry's, and that campaign has `IsBookEntry == false`.
  - `List_excludes_book_entries`: seed Live and Book. `ListCampaignsAsync()` names are exactly `["Live"]`.
  - `Switching_to_a_book_entry_throws`: `SwitchToAsync(bookId)` throws `InvalidOperationException`.
- [ ] **Step 2: Run** `dotnet test Warhammer.slnx --filter CampaignBookHidingTests`. Expected: fails to compile (`IsBookEntry` doesn't exist).
- [ ] **Step 3: Add the properties.** Generate the migration: `dotnet ef migrations add AddCampaignBook --project "T'au/Warhammer.csproj"`. Check that it only adds the two columns, with defaults `false`/`""`.
- [ ] **Step 4: Filter `!c.IsBookEntry`** in `CurrentIdQuery` and in `ListCampaignsAsync`'s query. In `SwitchToAsync`, add `&& !c.IsBookEntry` to the `Where`, so `updated == 0` throws for a book entry.
- [ ] **Step 5: Run** the filter above, then the full suite. Expected: all pass.
- [ ] **Step 6: Commit** `feat(campaign-book): IsBookEntry/BookBlurb columns; book entries never current or listed`.

### Task 2: CampaignBookService (shelve, list, load, blurb, start run)

**Files:**
- Create: `T'au/Services/CampaignBookService.cs`
- Create: `T'au/Models/Campaign/BookEntrySummary.cs`, `T'au/Models/Campaign/BookEntry.cs`
- Modify: `T'au/Program.cs` (register `CampaignBookService` with the same lifetime as `CampaignManagerService`)
- Test: `Warhammer.Tests/Campaign/CampaignBookServiceTests.cs`

**Interfaces:**
- Consumes: Task 1 columns; `CampaignManagerService.SwitchToAsync(int)` and `LoadCampaignAsync()`.
- Produces:
  - `public record BookEntrySummary(int Id, string Name, string BlurbFirstLine, int TerritoryCount, int ArmyCount);`
  - `public record BookEntry(Campaign Campaign, IReadOnlyList<OrderOfBattle> Armies);` (Campaign includes Players, MapNodes and GmNotebook; Armies include Units)
  - `public class CampaignBookService(IDbContextFactory<AppDbContext> dbFactory, CampaignManagerService campaigns, ILogger<CampaignBookService> logger)`
    - `Task<IReadOnlyList<OrderOfBattle>> ListArmiesAsync(int campaignId)`: no units; ordered by `ArmyName`
    - `Task<int> ShelveAsync(int campaignId, string name, string blurb, IReadOnlyCollection<string> keptArmyIds, bool clearTerritoryControl)`: returns the new entry's ID. A blank name uses the source's name.
    - `Task<IReadOnlyList<BookEntrySummary>> ListAsync()`: ordered by `Name`. `TerritoryCount` counts `Territory` nodes. `BlurbFirstLine` is the first non-empty line, or `""`.
    - `Task<BookEntry?> LoadAsync(int bookEntryId)`: `null` when the ID is missing or not a book entry
    - `Task SetBlurbAsync(int bookEntryId, string blurb)`: trims; no-op for a non-book ID
    - `Task<Campaign> StartRunAsync(int bookEntryId, string name)`: copies the entry as live (`IsBookEntry = false`, `BookBlurb = ""`, `LastOpenedUtc = null`); a blank name uses the entry name. Then `campaigns.SwitchToAsync(newId)` and returns `campaigns.LoadCampaignAsync()`. Throws `InvalidOperationException` for a non-book ID.
  - Renaming and deleting book entries reuse `CampaignManagerService.RenameCampaignAsync` and `DeleteCampaignAsync` (an entry is never current, so delete is allowed).

One private copy routine serves both shelving and starting a run. Load the campaign with `AsNoTracking`, including Players, MapNodes and GmNotebook (not BattleHistory), and load the Orders of Battle `Where(CampaignId == id)` with `Include(Units)`. Then:
- set `Campaign.Id = 0`
- give every node a new GUID, building a map from old ID to new ID
- rewrite `ConnectedNodeIds`, `CampaignEvent.AttachedToNodeId` and `GmNote.NodeId` through the map, leaving IDs that aren't in it unchanged
- give notes, armies and unit cards new GUIDs
- set `CampaignPlayer.CampaignId` and `OrderOfBattle.CampaignId` after the campaign gets its ID

Save in one context: add the campaign, `SaveChangesAsync` to get the ID, set the armies' `CampaignId`, `AddRange` them, then `SaveChangesAsync` again, all inside `ctx.Database.BeginTransactionAsync()`. The cleaning applied when shelving is exactly the spec's "copy is cleaned" list.

- [ ] **Step 1: Write failing tests.** Add a seed helper that builds a "played" source campaign:
  - 2 seats `p1`/`p2`, named "Will" and "Phil", with non-zero Wins, Losses, VP and CP
  - territories `t1` (controlled by `p1`) and `t2` (controlled by `p2`), linked to each other
  - an event `e1` with `IsEventRevealed = true` and `AttachedToNodeId = "t1"`
  - a note with `IsPublic = true`, `RevealedAt` set and `NodeId = "t2"`
  - a battle record
  - army `gm` (`IsGmArmy = true`, with a `RequisitionLog` entry and a unit with Xp 12, BattlesPlayed 3, BattlesSurvived 2, UnitsDestroyed 4, ModelsLost 1, WoundsLost 2, LegendaryVeteransUsed 1, one honour and one scar)
  - army `pl` (`IsGmArmy = false`)
  - one requisition, with `RequisitionsSeeded = true`

  Tests:
  - `Shelve_copies_setup_and_cleans_play_state`: shelve with kept `["gm"]` and `clearTerritoryControl: false`. Load the entry and assert:
    - it's a book entry with name and blurb as given
    - 2 territories and 1 event, all with new IDs (none equal to `t1`, `t2` or `e1`), and links that point to each other's new IDs
    - the event's `AttachedToNodeId` is the new ID of `t1`, and its `IsEventRevealed` is false
    - the note is private, with `RevealedAt == null` and `NodeId` = the new ID of `t2`
    - seats `p1` and `p2` are named "Player 1" and "Player 2", with all stats 0
    - there are no battles
    - there is exactly 1 army (from `gm`) with a new ID and an empty `RequisitionLog`. Its `RequisitionPoints` is unchanged. Its unit has all the counters above at 0 and empty honours and scars.
    - the requisitions are equal to the source's
    - the territories keep their control (`p1` and `p2`)
  - `Shelve_can_clear_territory_control`: with `true`, every territory's `ControllingPlayerId` is null.
  - `Shelving_leaves_the_source_untouched`: after shelving, reload the source (by ID via a context). Its stats, control, reveal flags, note visibility, battle count, both armies and the unit's XP are all unchanged.
  - `Shelving_the_current_campaign_keeps_it_current`: (Review Focus 1)
  - `Dangling_links_are_copied_unchanged`: the source node links to `"ghost"`. The copy keeps `"ghost"` (Review Focus 2).
  - `Shelving_with_no_armies_kept_copies_none`: (Review Focus 3)
  - `List_summarises_entries`: blurb `"\n  Ten against the storm\nmore"` gives `BlurbFirstLine == "Ten against the storm"`, `TerritoryCount == 2` and `ArmyCount == 1`. Live campaigns are not listed.
  - `Load_returns_null_for_live_campaign`
  - `SetBlurb_updates_entry`
  - `StartRun_creates_current_live_copy`: the result has `IsBookEntry == false`, the given name, an empty blurb, it's current, its node IDs differ from the entry's, and it has 1 army.
  - `StartRun_rejects_live_campaign_id`
  - `Runs_are_independent_of_the_entry_and_each_other`: start 2 runs and set a territory's control in run 1. The entry and run 2 are unchanged (Review Focus 4).
- [ ] **Step 2: Run** `dotnet test Warhammer.slnx --filter CampaignBookServiceTests`. Expected: fails to compile.
- [ ] **Step 3: Implement** the records, the service and the DI registration as specified above.
- [ ] **Step 4: Run** the filter above, then the full suite. Expected: all pass.
- [ ] **Step 5: Commit** `feat(campaign-book): CampaignBookService shelves, lists, loads and starts runs`.

### Task 3: Campaigns page (Put on shelf panel and Campaign Book section)

**Files:**
- Modify: `T'au/Components/Pages/Campaign/Campaigns.razor`
- Test: `Warhammer.Tests/Components/CampaignBookSectionTests.cs`

**Interfaces:**
- Consumes: the Task 2 service; `[CascadingParameter] Task<AuthenticationState>? AuthState` with `_isGm`, as in `CampaignEditor`.
- Produces these element IDs, for tests and for Task 4's links:
  - `#campaign-book` (section)
  - `.shelve-btn` (per campaign row)
  - `#shelve-name`, `#shelve-blurb`, `.shelve-army` (checkbox per army, `value` = army ID), `#shelve-clear-control`, `#shelve-confirm`
  - `.book-entry` (row)
  - `.book-read` (a link to `campaign-book/{id}`)
  - `.book-start`, `#run-name`, `#run-confirm`
  - `.book-rename`, `.book-delete`

Behaviour is exactly as the spec's "Put on shelf" and "Campaign Book section" describe. Rename and delete follow the existing inline row patterns (`_renamingId` and `_deletingId` style, with "Delete forever"). After shelving or deleting, reload the book list. After `StartRunAsync`, navigate the way `OpenAsync` does today.

- [ ] **Step 1: Write failing bUnit tests.** Use the setup from `CampaignEditorGmGateTests` and register both services:
  - `Non_GM_sees_no_book_section_or_shelve_buttons`
  - `GM_shelve_panel_ticks_GM_armies_by_default`: seed armies `gm` (GM) and `pl`. Click `.shelve-btn`. The `.shelve-army` boxes for `gm` and `pl` are checked and unchecked respectively.
  - `GM_shelving_adds_a_book_entry`: set the name to "Arc I" and the blurb, then confirm. A `.book-entry` containing "Arc I" appears, and the service's `ListAsync()` has 1 entry.
  - `GM_can_delete_a_book_entry`: click `.book-delete`, then "Delete forever". There are no `.book-entry` rows left.
  - `GM_start_run_switches_to_new_campaign`: click `.book-start`, set `#run-name` to "Run 2" and confirm. `GetCurrentCampaignIdAsync()` is the ID of the new live campaign "Run 2".
- [ ] **Step 2: Run** `dotnet test Warhammer.slnx --filter CampaignBookSectionTests`. Expected: fails.
- [ ] **Step 3: Implement** in `Campaigns.razor`, matching the existing markup and classes.
- [ ] **Step 4: Run** the filter above, then the full suite. Expected: all pass.
- [ ] **Step 5: Commit** `feat(campaign-book): shelve campaigns and manage the Campaign Book from the Campaigns page`.

### Task 4: Book page (`/campaign-book/{id}`)

**Files:**
- Create: `T'au/Components/Pages/Campaign/CampaignBook.razor` (plus a `.razor.css` if needed)
- Modify: `T'au/Components/UI/GmOnlyNotice.razor` (add `[Parameter] public string PageName { get; set; } = "Campaign Editor";` and use it in the text)
- Test: `Warhammer.Tests/Components/CampaignBookPageTests.cs`

**Interfaces:**
- Consumes: `CampaignBookService.LoadAsync`, `SetBlurbAsync` and `StartRunAsync`; `CampaignMap` (`Nodes`, `MapNotes`, `IsReadOnly=true`, `Surface`, `AllowPan=true`, `AllowDrag=false`). Build `Surface` the same way `CampaignEditor` does for its map.
- Produces these element IDs:
  - `#book-summary`, `#book-blurb`, `#book-blurb-edit`, `#book-blurb-text`, `#book-blurb-save`, `#book-facts`, `#book-start`
  - `#book-map`, `#book-territories`, `#book-notes`, `#book-armies`, `#book-requisitions`

Sections, their contents and their order are exactly as the spec's "Book page" list describes. A `null` result from `LoadAsync` renders the same content as `NotFound.razor`, as an `#book-not-found` element. Non-GM users get `<GmOnlyNotice PageName="Campaign Book" />`.

- [ ] **Step 1: Write failing bUnit tests** (shelve the Task 2 seed first, then render with `Id` = the entry's ID):
  - `Non_GM_sees_notice`: `#gm-only-notice` contains "Campaign Book", and there is no `#book-summary`.
  - `GM_sees_all_sections`: all six section IDs are present.
  - `Facts_count_territories_events_notes_and_requisitions`: `#book-facts` contains "2 territories", "1 secret event", "1 GM note" and "1 requisition", plus the GM army's name and faction.
  - `Territories_show_secret_event_text`: `#book-territories` contains the event's `SecretEventText`.
  - `Blurb_can_be_edited`: click Edit, set the text and save. `#book-blurb` shows it, and `LoadAsync` returns it.
  - `Start_run_from_book_page_switches`: click `#book-start` and confirm with the default name. The current campaign is a new live one named after the entry.
  - `Live_campaign_id_shows_not_found`: render with the source's (live) ID. `#book-not-found` is present, and the source's note content is absent (Review Focus 5).
- [ ] **Step 2: Run** `dotnet test Warhammer.slnx --filter CampaignBookPageTests`. Expected: fails.
- [ ] **Step 3: Implement** the page and the `GmOnlyNotice` parameter. Singular and plural fact wording: "1 territory" / "2 territories", "1 secret event" / "n secret events", and the same pattern for notes and requisitions.
- [ ] **Step 4: Run** the filter above, then the full suite. Expected: all pass, including the existing `CampaignEditorGmGateTests`, whose notice still says "Campaign Editor".
- [ ] **Step 5: Commit** `feat(campaign-book): read-only Campaign Book page with summary and editable blurb`.
