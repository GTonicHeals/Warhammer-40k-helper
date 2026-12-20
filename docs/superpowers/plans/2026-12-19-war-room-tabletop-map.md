# War Room Tabletop Mode — Part 1 (Map) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The War Room shows a party token and a faction icon per territory ("?" until the GM reveals the owner), opens a faction art card with only what the player knows, and updates live while the GM reveals owners and moves the party from GM table mode.

**Architecture:** World facts go on `Territory` (holder army + revealed-owner snapshot). The party lives in a new `Expedition` row (one per campaign) behind `ExpeditionService`. A pure `PlayerView` helper turns live state into what the player sees; `CampaignMap` draws faces and the token; a singleton `CampaignChangeNotifier` makes the TV reload. Snapshot fields and the Expedition are written only by targeted updates, never by whole-graph saves.

**Tech Stack:** .NET 10 Blazor Server, EF Core 10 SQLite (`dotnet ef` 10.0.11), xUnit + FluentAssertions + bUnit, `SqliteTestBase`.

**Spec:** `docs/superpowers/specs/2026-12-19-war-room-tabletop-mode-design.md` (section "1. Map", plus "Art" and the my-call paragraphs). Parts 2 (Forces) and 3 (Journey) get their own plans.

## Global Constraints

- 10th edition only; no logins; the Game Master is the only editor (GLOSSARY).
- **A click on the War Room never reveals anything.** The TV shows only what the GM revealed.
- War Room counts (strip, header pills, Standings TERR, node colours, side panel) read what the player knows, not the live holder. Real scoring (VP, editor) still reads the live holder.
- Snapshot fields (`OwnerKnown`, `KnownControllingPlayerId`, `KnownControllingOrderId`) and `Expedition` are written only by targeted updates (`ExecuteUpdateAsync` / dedicated service methods). `SaveCampaignAsync` must keep the stored snapshot.
- Faction colours: T'au `#e0702a`, Ultramarines `#3f7fe0`, Renegades `#b8322a`, other/neutral `#8a8270`.
- Token presets (T'au only): `crisis` Crisis suit, `commander` Commander, `stealth` Stealth suit, `ethereal` Ethereal, `crisis-team` Crisis team. Default preset id: `crisis`.
- Uploaded token: resized in the browser to 256×256 JPEG, stored as a `data:image/jpeg;base64,…` string, max 200 000 characters.
- Art is Games Workshop artwork for this private tool only.
- Motion is off under `prefers-reduced-motion`.
- Run tests with `dotnet test Warhammer.Tests --filter "FullyQualifiedName~<Name>"`; full suite `dotnet test Warhammer.Tests` must stay green at every commit.
- Commit only your own files, by path; never push.

## Review Focus

1. **Stale editor copy saved after a table-mode reveal** — the Campaign Editor's whole-graph save must not wipe a revealed owner. Test in Task 2.
2. **Party army not set** (zero or several non-GM armies) — War Room renders, no token, party-held territories use the neutral look; table mode prompts to pick an army. Tests in Tasks 5 and 8.
3. **Party territory deleted** in the editor (dangling `PartyTerritoryId`) — no token drawn, no exception. Test in Task 6.
4. **Holder army deleted** while a territory still points at it — face falls back to the neutral look, card says "Unknown army". Test in Task 4.
5. **Bad upload** (non-image data URL, over 200 000 chars) — rejected, token unchanged. Test in Task 5.

---

### Task 1: Model, migration and backfill

**Files:**
- Modify: `T'au/Models/Campaign/Territory.cs`
- Create: `T'au/Models/Campaign/Expedition.cs`
- Modify: `T'au/Data/AppDbContext.cs`
- Create: `T'au/Data/TabletopMapBackfill.cs`
- Create: `T'au/Data/Migrations/<timestamp>_AddTabletopMap.cs` (generated)
- Modify: `GLOSSARY.md`
- Test: `Warhammer.Tests/Campaign/TabletopMapMappingTests.cs`

**Interfaces:**
- Produces on `Territory`: `string? ControllingOrderId`, `bool OwnerKnown`, `string? KnownControllingPlayerId`, `string? KnownControllingOrderId`.
- Produces `Expedition { int CampaignId (key, FK → Campaign, cascade); string? PartyOrderId; string? PartyTerritoryId; string TokenPresetId = "crisis"; string? TokenImage; }` and `AppDbContext.Expeditions`.
- Produces `TabletopMapBackfill.Sql : string[]` (run in order by the migration's `Up`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Territory_holder_and_snapshot_round_trip()
// Save a Territory with ControllingOrderId="o1", OwnerKnown=true, KnownControllingPlayerId="p2",
// KnownControllingOrderId="o1"; reload in a new context; all four equal.

[Fact] public async Task Expedition_round_trips_and_defaults_to_crisis()
// Add Expedition { CampaignId = c.Id }; reload: TokenPresetId == "crisis", others null.

[Fact] public async Task Deleting_a_campaign_deletes_its_expedition()

[Fact] public async Task Backfill_gives_gm_seat_territories_the_only_gm_army()
// Campaign A: one GM army (PlayerId "p2"), territory held by "p2" → ControllingOrderId == that army.
// Campaign B: two GM armies with PlayerId "p2", territory held by "p2" → ControllingOrderId stays null.
// Territory held by "p1" (non-GM) → stays null.

[Fact] public async Task Backfill_lets_the_player_keep_what_they_have_seen()
// IsPublic territory held by "p2" → OwnerKnown true, Known* == live values.
// Hidden territory → OwnerKnown false, Known* null.
```
Backfill tests seed through `CreateContext()`, then run each `TabletopMapBackfill.Sql` statement with `ctx.Database.ExecuteSqlRawAsync`.

- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~TabletopMapMappingTests"` — Expected: build FAIL (members missing).

- [ ] **Step 3: Implement the model, mapping and backfill SQL**
  - Map `Expedition` with `HasKey(e => e.CampaignId)` and `HasOne<Campaign>().WithOne().HasForeignKey<Expedition>(e => e.CampaignId).OnDelete(DeleteBehavior.Cascade)`.
  - `TabletopMapBackfill.Sql`: (1) the GM-army update — a Territory whose `ControllingOrderId IS NULL`, whose campaign has exactly one `IsGmArmy = 1` Order of Battle, and whose `ControllingPlayerId` equals that army's `PlayerId`, gets that army's `Id`; (2) `UPDATE Nodes SET OwnerKnown = 1, KnownControllingPlayerId = ControllingPlayerId, KnownControllingOrderId = ControllingOrderId WHERE NodeType = 'Territory' AND IsPublic = 1`.
  - Generate: `dotnet ef migrations add AddTabletopMap --project "T'au/Warhammer.csproj" --output-dir Data/Migrations`. Check it adds the four nullable/defaulted `Nodes` columns (`OwnerKnown INTEGER NOT NULL DEFAULT 0`) and the `Expeditions` table with `TokenPresetId TEXT NOT NULL DEFAULT 'crisis'` (edit the default by hand if EF generated `''`). Append `foreach (var sql in TabletopMapBackfill.Sql) migrationBuilder.Sql(sql);` at the end of `Up`.
  - GLOSSARY, Campaign layer: add **Party** (the player's force on the Campaign Map, shown as one token), **Expedition** (the party's state: army, position, token; later the journey), **Revealed owner** (what the player was last shown about who holds a Territory; only the GM reveals it).

- [ ] **Step 4: Run** the filter again — Expected: PASS. Then the full suite — Expected: PASS.

- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Models/Campaign/Territory.cs" "T'au/Models/Campaign/Expedition.cs" "T'au/Data/AppDbContext.cs" "T'au/Data/TabletopMapBackfill.cs" "T'au/Data/Migrations" GLOSSARY.md Warhammer.Tests/Campaign/TabletopMapMappingTests.cs
git commit -m "feat(map): territory holder army, revealed-owner snapshot and Expedition"
```

---

### Task 2: Change notifier, snapshot-safe save, Reveal owner

**Files:**
- Create: `T'au/Services/CampaignChangeNotifier.cs`
- Modify: `T'au/Services/CampaignManagerService.cs`
- Modify: `T'au/Program.cs`
- Test: `Warhammer.Tests/Campaign/RevealOwnerTests.cs`

**Interfaces:**
- Consumes: Task 1 fields.
- Produces `public sealed class CampaignChangeNotifier { public event Action<int>? Changed; public void Notify(int campaignId); }` registered as a **singleton**.
- Produces `CampaignManagerService(IDbContextFactory<AppDbContext>, ILogger<CampaignManagerService>, CampaignChangeNotifier? notifier = null)` — optional third parameter so existing `new(factory, logger)` calls compile.
- Produces `Task<bool> RevealOwnerAsync(string territoryId)` — copies live holder into the snapshot with one `ExecuteUpdateAsync` on `ctx.Nodes.OfType<Territory>()`; false when no such Territory.
- `SaveCampaignAsync`, `DeleteBattleAsync`, `RevealOwnerAsync` call `notifier?.Notify(campaignId)` after writing.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task RevealOwner_copies_the_live_holder_into_the_snapshot()
// Territory ControllingPlayerId "p2", ControllingOrderId "o1", OwnerKnown false
// → RevealOwnerAsync true; reload: OwnerKnown true, Known* == ("p2","o1").

[Fact] public async Task RevealOwner_returns_false_for_unknown_id()

[Fact] public async Task Saving_a_stale_copy_keeps_the_revealed_owner()   // Review Focus 1
// Load copy A; RevealOwnerAsync(t); change A's territory Name and SaveCampaignAsync(A)
// → reload: Name changed AND OwnerKnown true, Known* unchanged.

[Fact] public async Task Saving_does_not_write_snapshot_fields_from_the_caller()
// Set OwnerKnown=true on the caller's copy without a reveal → after save, stored OwnerKnown false.

[Fact] public async Task Writes_notify_with_the_campaign_id()
// Subscribe to a notifier passed to the service; SaveCampaignAsync and RevealOwnerAsync each raise Changed(campaign.Id).
```

- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~RevealOwnerTests"` — Expected: FAIL.

- [ ] **Step 3: Implement.** In `SaveCampaignAsync`, capture the stored `(OwnerKnown, KnownControllingPlayerId, KnownControllingOrderId)` per tracked Territory before `Reconcile` of `MapNodes`, and restore them on the tracked entities after it (new territories added by the caller start with `OwnerKnown = false`, Known* null). Register `builder.Services.AddSingleton<CampaignChangeNotifier>();` in `Program.cs`.

- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.

- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Services/CampaignChangeNotifier.cs" "T'au/Services/CampaignManagerService.cs" "T'au/Program.cs" Warhammer.Tests/Campaign/RevealOwnerTests.cs
git commit -m "feat(map): reveal a territory's owner; saves keep the revealed owner; change notifier"
```

---

### Task 3: Faction art, token presets and image files

**Files:**
- Create: `T'au/Helpers/FactionArt.cs`, `T'au/Helpers/TokenPresets.cs`
- Create: `T'au/wwwroot/img/factions/{tau,ultramarines,renegades}-{icon,card}.jpg`, `T'au/wwwroot/img/tokens/{crisis,commander,stealth,ethereal,crisis-team}.jpg`
- Test: `Warhammer.Tests/Helpers/FactionArtTests.cs`

**Interfaces:**
- Produces `public sealed record FactionLook(string Key, string Name, string Colour, string? IconUrl, string? CardUrl, string Credit);`
- Produces `static class FactionArt { FactionLook For(string? faction); FactionLook Neutral { get; } }` — keys `tau`, `ultramarines`, `renegades`, `other`. Urls are relative (`img/factions/tau-icon.jpg`).
- Produces `public sealed record TokenPreset(string Id, string Name, string Url);` and `static class TokenPresets { IReadOnlyList<TokenPreset> All; TokenPreset? Find(string id); IReadOnlyList<TokenPreset> ForFaction(string? faction); }` — `ForFaction` returns `All` when `FactionArt.For(faction).Key == "tau"`, else empty.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("T'au Empire", "tau")] [InlineData("Tau Empire", "tau")] [InlineData("T’au Empire", "tau")]
[InlineData("Space Marines", "ultramarines")] [InlineData("Ultramarines", "ultramarines")]
[InlineData("Chaos Space Marines", "renegades")] [InlineData("Renegades", "renegades")]
[InlineData("Astra Militarum", "other")] [InlineData(null, "other")] [InlineData("", "other")]
public void For_matches_faction_names(string? faction, string key)

[Fact] public void Other_factions_have_no_art_and_keep_their_name()
// For("Astra Militarum"): IconUrl null, CardUrl null, Name "Astra Militarum", Colour "#8a8270".

[Fact] public void Colours_match_the_spec()   // tau #e0702a, ultramarines #3f7fe0, renegades #b8322a

[Fact] public void Every_art_file_exists_in_wwwroot()
// For each look's IconUrl/CardUrl and each TokenPresets.All Url: File.Exists under the T'au/wwwroot folder
// (locate it the way existing tests do, e.g. TempWebRoot or a path relative to the test assembly).

[Fact] public void Presets_are_offered_only_to_tau()
// ForFaction("T'au Empire").Select(p => p.Id) == ["crisis","commander","stealth","ethereal","crisis-team"]; ForFaction("Space Marines") empty.
```

- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~FactionArtTests"` — Expected: FAIL.

- [ ] **Step 3: Implement and copy the art.** Matching: lower-case, drop `'` and `’`, then: starts with `tau` → tau; contains `chaos` or `renegade` → renegades; contains `ultramarine` or `space marine` → ultramarines; else other. Copy files (source: session scratchpad `C:\Users\nicod\AppData\Local\Temp\claude\s\871829468512\scratchpad\site\img\`, or the concept artifact's `img/` files via the artifact file tools if that folder is gone):

| Source | Destination |
|---|---|
| `ico-tau.jpg` / `card-tau.jpg` | `img/factions/tau-icon.jpg` / `tau-card.jpg` |
| `ico-ultramarines.jpg` / `card-ultramarines.jpg` | `img/factions/ultramarines-icon.jpg` / `ultramarines-card.jpg` |
| `ico-renegades.jpg` / `card-renegades.jpg` | `img/factions/renegades-icon.jpg` / `renegades-card.jpg` |
| `tok-crisis.jpg`, `tok-farsight.jpg`, `tok-pathfinder.jpg`, `tok-ethereal.jpg`, `tok-vanguard.jpg` | `img/tokens/crisis.jpg`, `commander.jpg`, `stealth.jpg`, `ethereal.jpg`, `crisis-team.jpg` |

Credits: tau "Farsight battlesuit assault — Warhammer Community T'au gallery"; ultramarines "Primaris squad in the ruins — Warhammer Community Space Marines gallery"; renegades "Chaos warband — Warhammer Community Chaos Space Marines gallery"; other "".

- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.

- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Helpers/FactionArt.cs" "T'au/Helpers/TokenPresets.cs" "T'au/wwwroot/img/factions" "T'au/wwwroot/img/tokens" Warhammer.Tests/Helpers/FactionArtTests.cs
git commit -m "feat(map): faction art and T'au token presets"
```

---

### Task 4: PlayerView — what the player sees

**Files:**
- Create: `T'au/Helpers/PlayerView.cs`
- Test: `Warhammer.Tests/Helpers/PlayerViewTests.cs`

**Interfaces:**
- Consumes: Task 1 fields, Task 3 `FactionArt`.
- Produces:
```csharp
public enum SeenOwnerKind { Unknown, Nobody, Party, GmArmy, Seat }   // Seat = a seat with no army ref (incl. "GM, army not set")
public sealed record SeenOwner(SeenOwnerKind Kind, string? OrderId = null, string? Seat = null);
public sealed record NodeFace(string Colour, string? IconUrl, bool Unknown, string Label);
public sealed record OwnerTally(int Party, int Gm, int Nobody, int Unknown);
public static class PlayerView
{
    public static SeenOwner OwnerSeen(Territory t, string? partySeat);
    public static SeenOwner ActualOwner(Territory t, string? partySeat);
    public static bool IsOutOfDate(Territory t, string? partySeat);          // OwnerSeen != ActualOwner, never for party-held
    public static string? SeenSeat(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders, string? partySeat);
    public static OwnerTally Tally(IEnumerable<Territory> visible, string? partySeat);   // GmArmy and Seat both count as Gm
    public static FactionLook? LookOf(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders, string? partyFaction);
    public static NodeFace FaceOf(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders, string? partyFaction);
    public static string OwnerLabel(SeenOwner seen, IReadOnlyDictionary<string, OrderOfBattle> orders,
                                    string? partyFaction, IEnumerable<CampaignPlayer> players);
}
```
- Rules: party-held = `ControllingOrderId == null && ControllingPlayerId == partySeat && partySeat != null` → `Party` (live, ignores snapshot). Otherwise `!OwnerKnown` → `Unknown`; else from Known*: order id → `GmArmy`; seat null → `Nobody`; seat == partySeat → `Party`; other seat → `Seat`.
- Faces: Unknown → `(Neutral colour, null, true, "Unknown")`; Nobody → `(Neutral colour, null, false, "Nobody")`; Party → look of `partyFaction` (Neutral when null); GmArmy → look of that order's `Faction`, **Neutral with label "Unknown army" when the order is missing** (Review Focus 4); Seat → Neutral, label = player name.
- `OwnerLabel`: Party → party faction name (or "Player"); GmArmy → `"{ArmyName} ({Faction})"` or "Unknown army"; Seat → player name or seat id; Nobody → "Nobody"; Unknown → "No intel".

- [ ] **Step 1: Write the failing tests** — one `[Fact]` per rule above, named for it, e.g.:
```csharp
[Fact] public void Party_held_territory_is_seen_live_even_without_a_reveal()
[Fact] public void Unrevealed_territory_is_unknown()
[Fact] public void Revealed_territory_shows_the_snapshot_not_the_live_holder()
// live "o2", snapshot "o1" → GmArmy "o1"; IsOutOfDate true.
[Fact] public void Party_held_territory_is_never_out_of_date()
[Fact] public void Tally_counts_seen_owners_and_puts_unrevealed_in_unknown()
// visible: party-held, snapshot GmArmy, snapshot Seat, snapshot Nobody, unrevealed GM-held → (1, 2, 1, 1)
[Fact] public void Face_of_a_missing_army_is_neutral_unknown_army()
[Fact] public void Face_of_unknown_is_flagged_unknown()
[Fact] public void Party_face_without_party_faction_is_neutral()
[Fact] public void SeenSeat_resolves_gm_army_to_its_player_seat()
```

- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~PlayerViewTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** `PlayerView` per the rules.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Helpers/PlayerView.cs" Warhammer.Tests/Helpers/PlayerViewTests.cs
git commit -m "feat(map): PlayerView works out what the player sees of each territory"
```

---

### Task 5: ExpeditionService

**Files:**
- Create: `T'au/Services/ExpeditionService.cs`
- Modify: `T'au/Program.cs` (`AddScoped<ExpeditionService>()`)
- Test: `Warhammer.Tests/Campaign/ExpeditionServiceTests.cs`

**Interfaces:**
- Consumes: Task 1 `Expedition`, Task 2 notifier, Task 3 `TokenPresets`.
- Produces `ExpeditionService(IDbContextFactory<AppDbContext>, CampaignManagerService campaigns, CampaignChangeNotifier? notifier = null)`:
  - `Task<Expedition> GetAsync()` — current campaign's row; inserts it if missing, with `PartyOrderId` = the only non-GM Order of Battle when there is exactly one, else null.
  - `Task<OrderOfBattle?> GetPartyArmyAsync()` — the party Order of Battle or null.
  - `Task SetPartyArmyAsync(string? orderId)` — throws `InvalidOperationException` unless null or a non-GM order of the current campaign.
  - `Task<bool> MovePartyAsync(string territoryId, bool revealIfHidden = false)` — throws when the id is not a Territory of the current campaign; hidden + `!revealIfHidden` → false, nothing written; hidden + `revealIfHidden` → sets `IsPublic = true` (targeted) then moves.
  - `Task SetTokenPresetAsync(string presetId)` — throws for an unknown id; clears `TokenImage`.
  - `Task SetTokenImageAsync(string dataUrl)` — throws unless it starts with `data:image/` and is ≤ 200 000 chars.
  - `static string TokenUrl(Expedition e)` — `TokenImage` ?? preset url ?? `crisis` url.
  - Every write: targeted update, then `notifier?.Notify(campaignId)`.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task Get_creates_the_row_with_the_only_player_army_as_party()
[Fact] public async Task Get_leaves_party_unset_when_there_are_several_player_armies()   // Review Focus 2
[Fact] public async Task Get_leaves_party_unset_when_there_is_no_player_army()
[Fact] public async Task SetPartyArmy_rejects_a_gm_army()
[Fact] public async Task MoveParty_to_a_visible_territory_moves_it()
[Fact] public async Task MoveParty_to_a_hidden_territory_without_reveal_changes_nothing()
// returns false; PartyTerritoryId unchanged; territory still hidden.
[Fact] public async Task MoveParty_with_reveal_reveals_then_moves()
// returns true; IsPublic true; OwnerKnown still false.
[Fact] public async Task MoveParty_rejects_an_event_node()
[Fact] public async Task SetTokenImage_rejects_non_images_and_oversized_data()   // Review Focus 5
// "data:text/plain;base64,AAA" throws; "data:image/jpeg;base64," + 200_001 chars throws; TokenImage unchanged.
[Fact] public async Task SetTokenPreset_clears_an_uploaded_image()
[Fact] public async Task Writes_notify_with_the_campaign_id()
[Fact] public void TokenUrl_prefers_the_upload_then_the_preset()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~ExpeditionServiceTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** per the interface.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Services/ExpeditionService.cs" "T'au/Program.cs" Warhammer.Tests/Campaign/ExpeditionServiceTests.cs
git commit -m "feat(map): ExpeditionService for the party army, position and token"
```

---

### Task 6: CampaignMap draws faces and the party token

**Files:**
- Modify: `T'au/Components/UI/CampaignMap.razor`
- Test: `Warhammer.Tests/Components/CampaignMapFacesTests.cs`

**Interfaces:**
- Consumes: Task 4 `NodeFace`.
- Produces new parameters: `IReadOnlyDictionary<string, NodeFace>? Faces`, `string? PartyNodeId`, `string? PartyTokenUrl`.
- When `Faces` has the node: render `<div class="map-node-face" data-face="@node.Id" style="--c:{Colour};background-image:url('{IconUrl}')">` (class `unknown` and text `?` when `Unknown`) **instead of** the pip, and no seat colour class (`node-p1`/`node-p2`/`node-neutral`) on that node — use `--c` for its colour. `aria-label` on the node: `"{Name}, {Label}"`.
- Party: when `PartyNodeId` matches a drawn node, render `<div class="map-party" id="map-party" style="left:..%;top:..%">` with a round `.map-party-token` (background `PartyTokenUrl`) and a "Party" tag; `transition: left .6s, top .6s`, none under `prefers-reduced-motion`. Nothing when the id matches no drawn node.
- Without `Faces`/`PartyNodeId`, output is unchanged (editor and existing tests).

- [ ] **Step 1: Write the failing tests** (`JSInterop.Mode = Loose`, as in `CampaignMapSurfaceTests`)
```csharp
[Fact] public void A_face_replaces_the_pip_and_uses_its_colour_and_icon()
[Fact] public void An_unknown_face_shows_a_question_mark_and_no_seat_colour()
// node held by "p2" in the model, face Unknown → no "node-p2" class anywhere on it.
[Fact] public void The_party_token_sits_on_its_territory()
// #map-party style contains the node's left/top percentages; token background is PartyTokenUrl.
[Fact] public void No_party_token_when_its_territory_is_not_drawn()   // Review Focus 3
[Fact] public void Without_faces_the_map_renders_as_before()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~CampaignMapFacesTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** the parameters, markup and CSS in the component's `<style>` block.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Components/UI/CampaignMap.razor" Warhammer.Tests/Components/CampaignMapFacesTests.cs
git commit -m "feat(map): CampaignMap draws faction faces and the party token"
```

---

### Task 7: FactionCard pop-up

**Files:**
- Create: `T'au/Components/UI/FactionCard.razor`
- Test: `Warhammer.Tests/Components/FactionCardTests.cs`

**Interfaces:**
- Consumes: Task 3 `FactionLook`, Task 4 `SeenOwner`.
- Produces `<FactionCard Territory="Territory" Seen="SeenOwner" Look="FactionLook?" OwnerLabel="string" LinkNames="IReadOnlyList<string>" PartyHere="bool" OnClose="EventCallback" />`.
- Markup: overlay `#fc-overlay` (click closes), card `.fc-card` with `role="dialog" aria-modal="true"`, border colour = `Look.Colour`. Banner: when `Seen.Kind` is not Unknown and `Look.CardUrl` is set, a `.fc-art` with that background, title `Territory.Name` and "Held by {OwnerLabel}"; when Unknown, a striped `.fc-art.unknown` with "{Name}: controller unknown"; otherwise a plain banner. Rows (`dt`/`dd`): Controller (`OwnerLabel`, "No intel" when Unknown), Terrain (`TerrainHelpers.Label`), Sitrep (`Description`), Buff (`BuffEffect`), Links (`LinkNames`), and "The party is here" row only when `PartyHere`. Empty values read "No intel". Footer: credit line `Look.Credit` when set; Close button `#fc-close`. Esc closes (same pattern as `GmNotePeek.HandleKeyDown`). Variant A look: bone card `#e9e1cc` on dark scrim, Barlow Condensed headings.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public void Known_owner_shows_the_faction_art_and_holder()
[Fact] public void Unknown_owner_shows_no_art_and_no_intel()
// no .fc-art with background-image; Controller row "No intel"; markup does not contain the live holder's name.
[Fact] public void Empty_fields_read_no_intel()
[Fact] public void Party_row_only_when_the_party_is_here()
[Fact] public void Close_button_backdrop_and_escape_all_close()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~FactionCardTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** the component.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Components/UI/FactionCard.razor" Warhammer.Tests/Components/FactionCardTests.cs
git commit -m "feat(map): faction card pop-up with only what the player knows"
```

---

### Task 8: War Room shows the player's view and updates live

**Files:**
- Modify: `T'au/Components/Pages/Campaign/WarRoom.razor`
- Modify: `Warhammer.Tests/Components/WarRoomTests.cs` (register `CampaignChangeNotifier`, `CrusadeManagerService`, `ExpeditionService`; `JSInterop.Mode = Loose`)
- Test: `Warhammer.Tests/Components/WarRoomTabletopTests.cs`

**Interfaces:**
- Consumes: Tasks 2, 4, 5, 6, 7.
- Loads campaign, `CrusadeManagerService.LoadAllCrusadesAsync()`, `ExpeditionService.GetAsync()`; party seat = party army's `PlayerId`, party faction = its `Faction`.
- Map: `Faces` for every visible Territory via `PlayerView.FaceOf(OwnerSeen(...))`; `PartyNodeId = Expedition.PartyTerritoryId`, `PartyTokenUrl = ExpeditionService.TokenUrl(...)` only when a party army is set.
- Clicking a Territory opens `FactionCard` (and the side panel's territory block shows the same `OwnerLabel` instead of today's live CONTROLLER). Events and notes keep today's behaviour.
- Header pills and control strip: four segments from `PlayerView.Tally` — party (party faction colour, label = party faction name or "Player"), GM (`#b8322a`, "GM"), Nobody, Unknown (striped). Standings TERR per player: count of visible territories whose `PlayerView.SeenSeat(...)` equals that player's `Id`.
- Live: subscribe to `CampaignChangeNotifier.Changed`; when the id is the loaded campaign's, reload everything via `InvokeAsync` and re-render; unsubscribe in `Dispose` (`@implements IDisposable`).

- [ ] **Step 1: Write the failing tests** (seed through services; one non-GM army "T'au Empire" seat p1, one GM army "Space Marines" seat p2)
```csharp
[Fact] public async Task Unrevealed_gm_territory_shows_a_question_mark_and_counts_as_unknown()
// visible territory held by GM army, not revealed → face unknown; strip/pills show Unknown 1, GM 0;
// Standings TERR for p2 is 0; markup never contains the GM army's name.
[Fact] public async Task Revealed_gm_territory_shows_its_faction()
[Fact] public async Task Clicking_a_territory_opens_the_faction_card_and_reveals_nothing()
// after click and close, reload: OwnerKnown still false.
[Fact] public async Task The_party_token_is_drawn_on_its_territory()
[Fact] public async Task No_party_army_means_no_token_and_no_error()   // Review Focus 2
// two non-GM armies, none picked → #map-party absent, page renders.
[Fact] public async Task A_reveal_elsewhere_updates_the_war_room_live()
// render; then RevealOwnerAsync through a second CampaignManagerService sharing the same notifier
// → WaitForAssertion: face no longer unknown.
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~WarRoom"` — Expected: new tests FAIL, existing pass after the setup change.
- [ ] **Step 3: Implement** the page changes.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Components/Pages/Campaign/WarRoom.razor" Warhammer.Tests/Components/WarRoomTests.cs Warhammer.Tests/Components/WarRoomTabletopTests.cs
git commit -m "feat(war-room): faction faces, party token, faction card, player-view counts, live updates"
```

---

### Task 9: Campaign Editor holder picker (Prep)

**Files:**
- Modify: `T'au/Components/Pages/Campaign/CampaignEditor.razor`
- Test: `Warhammer.Tests/Components/CampaignEditorHolderTests.cs`

**Interfaces:**
- Consumes: Task 1 fields; `CrusadeManagerService` (inject; load orders with the campaign).
- `#ce-controller` options: "— Nobody —" (`""`), each player seat as today (`p1`…), then each GM army as `order:{Id}` labelled `"{ArmyName} — {Faction} (GM)"`. Selected value: `order:{ControllingOrderId}` when set, else the seat.
- `SetController`: `order:{id}` → `ControllingOrderId = id`, `ControllingPlayerId = order.PlayerId` (null when empty); a seat → `ControllingOrderId = null`, seat as today; `""` → both null.
- "Army not set" warning `#ce-army-not-set` under the picker when `ControllingOrderId == null` and `ControllingPlayerId` is the `PlayerId` of any GM army and the campaign has 2+ GM armies.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task Gm_armies_are_listed_as_holders()
[Fact] public async Task Picking_a_gm_army_sets_army_and_its_seat()
[Fact] public async Task Picking_a_seat_clears_the_army()
[Fact] public async Task Gm_seat_without_army_shows_the_army_not_set_warning()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~CampaignEditorHolderTests"` — Expected: FAIL.
- [ ] **Step 3: Implement.** Update any existing CampaignEditor test setup that now needs `CrusadeManagerService` registered.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Components/Pages/Campaign/CampaignEditor.razor" Warhammer.Tests/Components/CampaignEditorHolderTests.cs
git commit -m "feat(editor): a territory can be held by one of the GM's armies"
```

---

### Task 10: GM table mode — reveal owner, move party, party army and token

**Files:**
- Modify: `T'au/Components/UI/GmTableMode.razor`
- Modify: `T'au/Components/Pages/Campaign/CampaignEditor.razor` (passes data, handles callbacks with the services)
- Test: `Warhammer.Tests/Components/GmTableModePartyTests.cs`

**Interfaces:**
- Consumes: Tasks 4, 5, 6, 9.
- New `GmTableMode` parameters (keeps it DB-free like `OnNotesChanged`): `Expedition? Expedition`, `IReadOnlyList<OrderOfBattle> Orders`, `EventCallback<string> OnRevealOwner`, `EventCallback<(string TerritoryId, bool Reveal)> OnMoveParty`, `EventCallback<string?> OnPartyArmyChanged`, `EventCallback<string> OnTokenPreset`, `EventCallback<string> OnTokenImage`.
- Territory panel: badge "Player sees: {OwnerLabel of OwnerSeen}"; `#gt-owner-stale` badge "Player's intel is out of date" when `PlayerView.IsOutOfDate`; `#gt-reveal-owner` "Reveal owner" (hidden for party-held); "The party is here" badge when it is; else `#gt-move-party` "Move party here" when `IsPublic`, or `#gt-reveal-move` "Reveal and move" when hidden. All hidden while no party army is set.
- Nothing-selected panel, new "Party" block: `#gt-party-army` select of non-GM orders ("— pick the party's army —" first); `.gt-token[data-token=id]` buttons from `TokenPresets.ForFaction(partyFaction)` with `aria-pressed`; `InputFile` `#gt-token-upload` (`accept="image/*"`) → `RequestImageFileAsync("image/jpeg", 256, 256)` → data URL → `OnTokenImage`; `#gt-army-not-set` list of territories with the Task 9 warning condition.
- The table-mode map passes `PartyNodeId`/`PartyTokenUrl` so the GM sees the token too (no `Faces` for the GM).
- `CampaignEditor` handlers call `CampaignSvc.RevealOwnerAsync` / `ExpeditionService.*`, then mirror the change on its in-memory copy (snapshot fields; `IsPublic = true` on reveal-and-move) and reload the Expedition, so a later whole save cannot undo them.

- [ ] **Step 1: Write the failing tests** (no DB; callbacks recorded)
```csharp
[Fact] public void Reveal_owner_raises_the_callback_with_the_territory()
[Fact] public void Out_of_date_badge_when_the_snapshot_differs()
[Fact] public void Move_party_on_a_visible_territory_and_reveal_and_move_on_a_hidden_one()
// visible → #gt-move-party, callback (id, false); hidden → #gt-reveal-move, callback (id, true).
[Fact] public void Party_controls_are_hidden_until_a_party_army_is_picked()   // Review Focus 2
[Fact] public void Token_presets_show_for_a_tau_party_only()
[Fact] public void Army_not_set_territories_are_listed()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~GmTableMode"` — Expected: new tests FAIL; existing `GmTableModeTests` still pass (new parameters are optional).
- [ ] **Step 3: Implement** both files.
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Components/UI/GmTableMode.razor" "T'au/Components/Pages/Campaign/CampaignEditor.razor" Warhammer.Tests/Components/GmTableModePartyTests.cs
git commit -m "feat(gm-table): reveal owners, move the party, pick the party army and token"
```

---

### Task 11: Captures set the holder and move the party

**Files:**
- Modify: `T'au/Services/Crusade/PostBattleService.cs`
- Test: `Warhammer.Tests/Crusade/PostBattleServiceTests.cs` (add tests)

**Interfaces:**
- Consumes: Task 2 `RevealOwnerAsync`, Task 5 `ExpeditionService`.
- Constructor gains optional `ExpeditionService? expedition = null` (existing `Svc()` keeps compiling; new tests pass one).
- New private `ApplyCapture(Territory t, OrderOfBattle winnerOrder)`, used by `CompleteAsync` and `AmendAsync`: `ControllingPlayerId = battle.WinnerPlayerId` as today; `ControllingOrderId = winnerOrder.IsGmArmy ? winnerOrder.Id : null`.
- After the campaign save: when the winner order is a GM army, `campaigns.RevealOwnerAsync(capturedId)` (the player saw it happen). In `CompleteAsync` only: when the winner order is the party army (`(await expedition.GetAsync()).PartyOrderId`), `expedition.MovePartyAsync(capturedId)`.

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task Gm_capture_sets_the_gm_army_as_holder_and_reveals_it()
[Fact] public async Task Party_capture_clears_the_army_and_moves_the_party_there()
[Fact] public async Task Non_party_player_capture_does_not_move_the_party()
[Fact] public async Task Amending_the_territory_to_a_gm_capture_reveals_it_but_does_not_move_the_party()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~PostBattleServiceTests"` — Expected: new tests FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Services/Crusade/PostBattleService.cs" Warhammer.Tests/Crusade/PostBattleServiceTests.cs
git commit -m "feat(post-battle): captures set the holding army and move the party"
```

---

### Task 12: Campaign Book copies keep holders, reset intel

**Files:**
- Modify: `T'au/Services/CampaignBookService.cs` (`LoadGraphAsync`)
- Test: `Warhammer.Tests/Campaign/CampaignBookServiceTests.cs` (add tests)

**Interfaces:**
- In `LoadGraphAsync`, record old→new army ids while re-iding the kept armies; then for each Territory: `ControllingOrderId` remapped when its army was kept, else `ControllingOrderId = null` and `ControllingPlayerId = null`; always `OwnerKnown = false`, `KnownControllingPlayerId = KnownControllingOrderId = null`. Expedition rows are not copied (a copy starts without one).

- [ ] **Step 1: Write the failing tests**
```csharp
[Fact] public async Task Copy_remaps_the_holder_to_the_kept_army()
[Fact] public async Task Copy_clears_a_holder_whose_army_is_not_kept()
[Fact] public async Task Copy_resets_revealed_owners_and_has_no_expedition()
```
- [ ] **Step 2: Run** `dotnet test Warhammer.Tests --filter "FullyQualifiedName~CampaignBookServiceTests"` — Expected: new tests FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter, then the full suite — Expected: PASS.
- [ ] **Step 5: Commit**
```bash
git add -- "T'au/Services/CampaignBookService.cs" Warhammer.Tests/Campaign/CampaignBookServiceTests.cs
git commit -m "feat(campaign-book): copies keep territory holders and reset revealed owners"
```

---

### Task 13: See it on the real app

- [ ] **Step 1:** Start the app (`dotnet run --project "T'au/Warhammer.csproj" --launch-profile https`), open the War Room and the Campaign Editor's Play view side by side (two tabs).
- [ ] **Step 2:** In table mode pick the party army and a token, move the party, reveal an owner. Expected: the War Room tab updates without a refresh; the token moves; the "?" becomes the faction icon; clicking a territory opens its faction card; strip and Standings count the unrevealed territory as Unknown.
- [ ] **Step 3:** Headless screenshot of the War Room for the record (see the headless-browser memory if the Chrome extension is unavailable). Stop the app you started.
