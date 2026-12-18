# Campaign Book: design

## Why
Setting up a narrative campaign (map, territories, secret events, GM notes, requisitions, GM-run armies) takes hours. The GM wants to put a finished campaign "on the shelf" and later take it off and run it again **for a new group**, without rebuilding it by hand and without the old group's progress.

## Goals
- "Put on shelf": save a cleaned, frozen copy of any campaign to the Campaign Book. The source campaign is untouched.
- "Start a run": create a normal, playable campaign from a book entry, name it, and switch to it.
- Rename and delete book entries.
- Read a book entry before starting it: a summary (a blurb the GM writes, plus generated facts) and the whole campaign, read-only.

## Non-goals
- Editing book entries directly. To change one, start a run, edit it, and shelve it again.
- Export or import as files (could be added on top later).
- Recovering a campaign's true starting state once it has been played. The app doesn't record it.

## Anti-goals
- A book entry must never appear as, or become, the current campaign, and must never show in the campaign list.
- Shelving must never change the source campaign.

## Approaches considered
- **A. Book entries are hidden campaigns (chosen).** Add an `IsBookEntry` flag on `Campaigns`, and use one copy routine for shelving and for starting runs. Book entries are upgraded by normal EF migrations. The risk is that queries which pick or list campaigns must exclude them; tests guard those.
- B. Snapshot blob in a separate table. Fully isolated, but snapshots don't get migrated, so old entries rot.
- C. Export/import files. Portable, but the same rot problem as B, plus manual file handling.

The user picked A for the least new code and no aging problem.

## Behaviour
**Put on shelf** (from a campaign row on the Campaigns page) opens an inline panel:
- Book entry name (defaults to the campaign name).
- Blurb (optional, multi-line): the "back cover", saying what the campaign is about. Can be edited later on the book page.
- Army checkboxes: one per Order of Battle, labelled with army name and faction. Armies with `IsGmArmy` start ticked. Only ticked armies (and their unit cards) are copied.
- Checkbox "Clear all territory control" (unticked by default). Leave it unticked when shelving before play, which keeps starting positions; tick it when shelving mid-run.

The copy is cleaned for a new group:
- Copied as-is: map settings, nodes (new IDs, with `ConnectedNodeIds`, `AttachedToNodeId` and `GmNote.NodeId` remapped), GM notes, requisitions and `RequisitionsSeeded`.
- No battle records.
- Player seats: the same seat IDs (armies reference them), names reset to "Player N" in seat order, all wins, losses and points set to 0.
- Kept armies: new IDs, empty `RequisitionLog`, Requisition Points kept, `CreatedUtc`/`UpdatedUtc` set to now.
- Unit cards of kept armies: new IDs. XP, battles played, battles survived, units destroyed, models lost, wounds lost and Legendary Veterans used are set to 0; honours and scars are cleared.
- Events: every `IsEventRevealed` that is true becomes false.
- GM notes: `IsPublic` false, `RevealedAt` null.
- If "Clear all territory control" is ticked, every node's `ControllingPlayerId` becomes null.
- `IsBookEntry` true, `LastOpenedUtc` null.

**Campaign Book section** (below the campaign list on the Campaigns page, shown to the GM only): one row per entry showing name, the first line of the blurb, territory count and army count. Buttons:
- **Read:** opens the book page (below).
- **Start a run:** asks for a run name (default: entry name). Copies the entry as a live campaign (no further cleaning; `IsBookEntry` false), switches to it, and opens it the same way "Open" does today.
- **Rename** and **Delete:** inline, like campaign rows, with the same "Delete forever" confirm.

**Book page** (`/campaign-book/{id}`, GM only, using the same `_isGm` gate and `GmOnlyNotice` as the Campaign Editor). It is read-only except for the blurb, laid out top to bottom like a book, with a jump list to each section:
1. **Summary:** the blurb (with an Edit button that saves in place; if empty, "No blurb yet" plus an Edit button), then generated facts: map type (biome and landmass), territory count, secret event count, GM note count, each army with its faction, detachment, supply limit and number of units, and requisition count. A **Start a run** button sits here too.
2. **Map:** `CampaignMap` with `IsReadOnly`, showing all nodes and map notes (the GM view, nothing hidden), with no drag and with pan allowed.
3. **Territories:** every node in a stable order (by name), showing type, description, controller at start (if any), linked territories by name, and the secret event text.
4. **GM notes:** title, tags, summary and full content, with the secret shown. Starred notes first, then by creation date.
5. **Armies:** each kept Order of Battle (name, faction, detachment, supply limit, Requisition Points, custom traits) with its unit cards (name, datasheet, points, models, Character/Titanic flags).
6. **Requisitions:** name, cost, timing and effect.

A non-existent id, or the id of a live campaign, shows the NotFound page.

## Constraints
- EF Core + SQLite with `IDbContextFactory`. One new migration adds `IsBookEntry INTEGER NOT NULL DEFAULT 0` and `BookBlurb TEXT NOT NULL DEFAULT ''` to `Campaigns`. Starting a run doesn't carry the blurb over (it's set to empty on the live copy).
- `GmOnlyNotice` currently names the Campaign Editor in its text. Give it a parameter (page name) so the book page can reuse it.
- `CurrentIdQuery`, `ListCampaignsAsync` and `SwitchToAsync` exclude book entries (`SwitchToAsync` throws for one). Any other query that picks "a campaign" must be checked too.
- The copy runs in one transaction.
- Copying is done on loaded entities (all child collections, plus Orders of Battle and unit cards, which hang off the campaign by `CampaignId`), not raw SQL, so new columns copy automatically.

## Left to the builder
- Exact markup and styling (match the existing Campaigns page).
- Where the copy routine lives (`CampaignManagerService`, or a small `CampaignBookService` next to it).
