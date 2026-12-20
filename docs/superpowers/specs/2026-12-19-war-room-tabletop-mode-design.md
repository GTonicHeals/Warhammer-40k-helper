# War Room tabletop mode — design

Concept mock-up (private artifact): https://claude.ai/artifact/AJNETCjrsMNzf1qHKSfTzc

## Intent

The Game Master wants the Crusade Campaign to feel like running a D&D table. Today the War Room
(the TV view) is a scoreboard: territories coloured by seat, a side panel, a battle log. The goal is a
living map the player explores between Battles:

- a **party token** shows where the player's force is;
- every territory wears the **icon of the faction that holds it**, or a "?" when the player has no intel;
- clicking a territory pops up that **faction's art card with only what the player knows**,
  including the **forces** there at one of four intel levels;
- the party **journeys** along links that take days, does **two out-of-combat actions a day**, then
  sleeps — and the GM can **ambush** them.

Who plays: always **one player against the Game Master**. For now the player is **T'au**; the GM runs
**every other faction** (Ultramarines, Renegades, …), and several GM factions hold territories on one
map at the same time. The War Room on the TV is the player's view; the GM runs everything from the
Campaign Editor on a tablet. No logins (see GLOSSARY: Game Master).

## Goals

1. **Map (part 1)**
   - Territory owner becomes the player, one of the GM's armies, or nobody.
   - The player sees an owner only once the GM has revealed it; otherwise "?".
   - Faction icons on the map; faction art card pop-up on click in the War Room.
   - One party token on a territory; preset T'au art or uploaded image.
   - GM moves the party by hand; a capture recorded in the Post-battle Sequence moves it there.
   - The TV updates live when the GM acts on the tablet.
2. **Forces (part 2)**
   - The GM places units from GM Orders of Battle on territories (forces are scattered).
   - The GM picks what the player sees of a territory's forces: Exact, Approximate, Relative, Unknown.
   - Moving the party onto a GM territory offers **Start a battle here** (prefilled Muster).
3. **Journey (part 3)**
   - Links have travel days. A campaign day counter.
   - Each day: two actions, then night. Activities with real effects; an inventory of crafted items.
   - The GM can spring an ambush or other event, at night or on any day.
   - A read-only journal of what happened each day.

Build and ship in that order; each part is usable on its own.

## Non-goals

- Per-player logins or separate per-player intel (one player; the TV is their view).
- The app rolling dice or deciding pass/fail for anything that affects combat.
- Scouting paid with Requisition Points, or any automatic reveal (user rejected both).
- A territory garrisoned by units of more than one army.
- GM-uploaded faction art (bundled art only in this version; see Art).
- GM units moving by themselves; AI opponents.
- Showing the journal in the Campaign Book (the journal is kept so that can come later).

## Anti-goals (would count as failure even if it works)

- **The TV ever showing something the GM didn't reveal.** A click on the War Room never reveals
  anything (already a rule in `WarRoom.razor` `HandleNodeSelected`). Intel never refreshes itself
  behind the fog.
- The GM having to switch pages mid-session to run the journey.
- Combat-affecting results applied without the GM's say-so.

## Constraints and how things work today

- Blazor Server, EF Core + SQLite, one app instance, campaign switching exists. 10th edition only.
- `Territory.ControllingPlayerId` is a **seat** ("p1"/"p2"/null), not a faction. Scoring, the War Room
  strip and standings read it. GM armies are `OrderOfBattle` with `IsGmArmy = true`, each with a
  `Faction` string and `Units` (`CrusadeUnitCard`: `UnitName`, `DatasheetName`, `ModelsLost`,
  `WoundsLost`, `Xp`, `BattleScars`, …).
- Visibility today is binary: `Node.IsPublic` (`TerritoryReveal`). Capture reveals the territory and
  its neighbours (`PostBattleService`, `TerritoryReveal.RevealedByCapture`). Keep that.
- Links: `Node.ConnectedNodeIds` (JSON list per node; `CampaignMapHelpers.BuildEdges` de-duplicates).
- Muster (`/battle/muster`) picks an Order of Battle per side and ticks units.
- Every service is scoped per circuit; nothing pushes changes between screens. The War Room loads
  once in `OnAfterRenderAsync`. **Live TV updates need a new singleton change notifier.**
- GM table mode (`GmTableMode.razor`, inside the Campaign Editor's Play view) is where the GM runs a
  session. New GM controls go there.
- Look: variant A (bone cards on a dark table, Barlow Condensed) per the UI rollout.
- **Stale copies overwrite newer saves.** `SaveCampaignAsync` / `SaveCrusadeAsync` write back the
  caller's whole copy. With the TV sending action requests while the GM edits on the tablet, intel
  snapshots, unit placements and Expedition state must be written with targeted updates, never as
  part of a whole-graph save from an older copy (Campaign Editor's unsaved copy, `CrusadeDetail`).
- **Campaign Book copies (my call).** `CampaignBookService` copies campaigns with new ids. Keep the
  map structure, link days, and holders/placements that point to armies being kept (remapped to the new
  ids); holders pointing to an army not kept become Nobody. Reset owner/forces snapshots and the
  Expedition.

## Approaches considered

- **A — grow the existing campaign model:** all new state on Campaign/Territory. Least new code,
  but the campaign gets busy, and the journey (the part that will grow most) is tangled into it.
- **B — separate Expedition module with its own GM page:** clean, but another page at the table,
  and it still reaches into territories and Crusade armies.
- **C — event-sourced journal:** War Room rebuilt from a log of GM actions. "Last seen" for free,
  but the most work, and fixing a mistake means rewriting history.
- **Picked: A + B mixed.** World facts live on the campaign (territory owner, revealed intel, placed
  units, link days). The journey lives in its own **Expedition** section (party position, day,
  trip, actions, night, inventory, journal). **One GM screen:** journey controls sit inside GM table
  mode next to the map controls. A plain read-only journal stands in for C's story log.

## Design

### 1. Map

**Owner.** A territory's actual holder is one of: the player, a GM Order of Battle, or nobody.
Add a GM-army reference to Territory (e.g. `ControllingOrderId`), set only when a GM army holds it.
`ControllingPlayerId` keeps meaning the seat, so scoring is unchanged (a GM-army holder = the GM's seat).
The GM picks the holder in the Campaign Editor from: Player, each GM army (by army name + faction),
Nobody.

**Owner intel.** The player sees a **revealed owner snapshot**, not the live owner:
- Territories the player holds always show the player's faction (live).
- Anything else shows "?" until the GM presses **Reveal owner**; the snapshot stores what was true
  then. If the holder changes later, the player keeps seeing the old one until the GM reveals again.
  The GM view shows a "player's intel is out of date" mark when snapshot ≠ actual.
- A capture by the player makes it player-held (so it shows live). A capture by the GM sets the
  holder to the GM army that fought (`BattleRecord.Player2OrderId`/`Player1OrderId`, whichever is the
  GM army); the player saw it happen, so the snapshot updates too.
- `IsPublic` (territory visible at all) is unchanged and independent.

**Faction.** The faction shown comes from the holder's Order of Battle `Faction`.

**The party army (my call).** The Expedition stores which non-GM Order of Battle is the party, picked
by the GM in GM table mode; it defaults to the campaign's only non-GM army when there is exactly one,
and is unset otherwise (party features stay hidden until it's picked). Real campaigns have several
non-GM armies (campaign 1: p1 T'au, p2 Ultramarines, p3 Raven Guard) and one where the player is Space
Marines against a GM T'au army, so deriving it isn't safe. Its seat is "the player" everywhere:
holder picker, capture logic, Muster side 1, Quiet night, activity targets. The five T'au token
presets are offered when the party army is T'au; otherwise upload only.

**What the War Room counts (my call, from the first anti-goal).** The control strip, the TERR count
in Standings and the node colours read what the player knows, not the live holder: player-held
territories count for the player, revealed-owner snapshots count for their faction/the GM, and
everything else goes into an **Unknown** bucket. Real scoring (VP, what the GM sees in the editor)
still reads the live holder.

**Hidden territories (my call, from "the GM reveals by hand").** The party can only be moved to, or
start a trip to, a territory that is visible (`IsPublic`). For a hidden one the GM view offers
**Reveal and move** (one click that sets `IsPublic` then moves); owner and forces stay unknown.

**Existing campaigns on migration (my call).** A territory held by the GM seat with no GM army behind
it gets the campaign's only GM army when there is exactly one; otherwise it becomes "GM, army not set":
it shows a neutral GM icon to the GM and "?" to the player, and the GM view lists such territories to
fix. Revealed territories keep what the player has seen so far: their current holder becomes the
revealed-owner snapshot. Forces intel starts at Unknown everywhere.

**Faction icon and card.** War Room map nodes for territories show a round icon in the faction's
colour; "?" on a striped dark disc when unknown. Clicking opens a centred card: faction art banner,
territory name, "Held by …", then rows — Controller, Terrain, Sitrep, Buff, Links, Forces (part 2),
and "The party is here" when it is. Unknown values read "No intel". Close button, Esc, backdrop.
Event and note pins keep their current behaviour.

**Party token.** One per campaign (Expedition). Sits on a territory; drawn above nodes with a
"Party" tag; moves with a short animation (off under `prefers-reduced-motion`). Token picker in the
GM view: five T'au presets + upload. GM **Move party here** on any territory (in GM table mode).
After a Post-battle Sequence where the **player** captured a territory, the party moves there.

**Live updates.** A singleton notifier raises "campaign N changed" after any save; War Room and GM
table mode subscribe and reload. Applies to all three parts.

### 2. Forces

**Placement.** Add a nullable territory reference to `CrusadeUnitCard` (e.g. `StationedTerritoryId`),
used for GM armies only. A unit is on at most one territory; placing it elsewhere moves it. Units on
a territory must belong to that territory's holder army. Unplaced units are "elsewhere". When the
player captures a territory, its placed units become unplaced (GM decides where they retreat).
Casualties stay on the Crusade Card as today; placement doesn't change after a Battle.

**Relative size.** The GM picks a size label per territory: Patrol, Small force, Medium force,
Large force, Overwhelming. Set by hand, not computed.

**Forces intel levels** (picked per territory by the GM, independent of owner intel):

| Level | Player sees |
|---|---|
| Unknown | No intel |
| Relative | The size label |
| Approximate | Size label + "about N units" (N = count of placed units; deliberately vague) |
| Exact | Size label + count + each unit's name and datasheet ("Brother Aurelian, Redemptor Dreadnought") |

Like the owner, the player sees a **snapshot taken at reveal** (level, label, count, list). Changing
the garrison later doesn't change what the player sees until the GM reveals again; GM view flags it.

**Start a battle here.** When the GM moves the party onto a territory held by a GM army (by hand or
on arriving from a journey), the GM view offers **Start a battle here** (dismissable). It opens Muster
with side 1 = the player's Order of Battle, side 2 = the holder army, the territory's placed units
ticked, and the territory remembered as the Battle's location (pre-selected as the capture target
in the Post-battle Sequence). The GM can change everything in Muster as today.

### 3. Journey (Expedition section)

**Travel days.** Every link has a number of days (default 1), same both ways, edited in the
Campaign Editor; shown on the dashed line in both views.

**Expedition state.** Party territory; token (preset id or uploaded image); campaign day; current
trip (from, to, days total, days done) or none; phase (Day with actions used 0–2, or Night); inventory
(items with counts); salvage parts; journal.

**A day.**
1. GM starts a trip from GM table mode: pick a linked destination. The token leaves and sits on the
   link, shown proportionally ("Day 1 of 3"). Without a trip, days still pass where the party stands.
2. **Two actions.** The TV shows the two action slots and the activity list; the player taps to
   choose (a request only — nothing applies from the TV). The GM sees the request and resolves it.
3. **Night.** After both actions (or when the GM ends the day), night: the GM chooses Quiet night,
   Spring an ambush/event, or just moves placed units around. Then **Next day**: day +1, actions reset,
   trip advances one day; on the last day the party arrives (and part 2's offer may appear).
4. The GM can spring an event on any day, not only at night.

**Resolving actions — two kinds:**
- **Combat-affecting** (changes wounds, models, scars, XP): rolled at the table; the GM marks
  **Pass** or **Fail**; on Pass the app applies the effect to the chosen Crusade Card; on Fail nothing
  but the journal entry.
- **Other**: applies directly when the GM confirms.

**Activity catalog (v1):**

| Activity | Kind | Effect on Pass/confirm |
|---|---|---|
| Field repairs | combat | One unit: lost wounds restored (`WoundsLost = 0`) |
| Tend the wounded | combat | One unit: lost models restored (`ModelsLost = 0`) |
| Treat a scar | combat | One unit: remove one chosen Battle Scar |
| Drill | combat | One unit: +1 XP |
| Craft supplies | other | Spend parts → add one item to inventory |
| Scout ahead | other | GM raises owner intel and/or forces intel of a linked territory |
| Intercept comms | other | GM raises forces intel of any territory |
| Question a prisoner | other | Only after a Battle; journal note with the GM's answer |
| Salvage | other | + parts (GM sets how many; GM may also award 1 RP) |
| Fortify camp | other | Tonight's camp is fortified: an ambush tonight gives the player warning/first turn (shown on the ambush card) |
| Forced march | other | Uses both actions; current trip −1 day remaining |

**Items (v1):** Nanocrystal sealant (restore D3 wounds on a unit after a Battle), Spare drone parts
(restore one drone model), Stim injectors (one unit ignores a Battle Scar for one Battle). Using an
item is combat-affecting: GM marks the result, app applies wound/model changes; Stim injectors are a
table effect (app only removes the item and notes it).

**Quiet night:** every unit on the player's Order of Battle recovers 1 lost wound (GM's choice to
grant — it's their call, so it's offered, not automatic).

**Ambush / event card.** Full-screen card on the TV: title, text, optional art (faction art of the
ambushers). An ambush picks a GM army and any of its units (placed nearby or not) and offers Start a
battle here → Muster prefilled as in part 2. A non-combat event is just the card + journal entry. Existing
`CampaignEvent` nodes can be sprung as such a card.

**Battles in the day (decided with the GM).**
- A Battle takes the rest of the day: starting one forfeits any unused actions; once its Post-battle
  Sequence completes, the phase is Night.
- An ambush on a link has no territory: Muster gets no location and the Battle no capture target.
  Afterwards the trip continues; the GM can turn the party back by hand.
- If the GM wins a Battle on the party's territory, the party stays; the GM moves it back by hand if
  the story says so. "Start a battle here" isn't offered again until the party moves.
- "After a Battle" (Question a prisoner, after-battle items) lasts until the end of the next day.

**Journal.** One entry per thing that happened (action + result, night, event, arrival, battle
offered), stamped with campaign day. Read-only; shown in GM table mode. Corrections are made by
fixing the state by hand; the journal isn't rewritten.

## Art

Source: Warhammer Community "Warhammer art through the years" galleries (T'au, Space Marines, Chaos
Space Marines). Games Workshop copyright: fine for this private home tool, never published publicly.
Selected and cropped files (320 px square tokens/icons, ~1000 px cards) are attached to the concept
artifact as `img/*.jpg` (readable with the artifact file tools); copy them into `wwwroot/img/factions/` and `wwwroot/img/tokens/`.

- Cards: T'au = Farsight battlesuit assault (T'au gallery pic 7), Ultramarines = Primaris squad in
  ruins (Space Marines gallery image 16), Renegades = Chaos warband (CSM gallery pic 6).
- Token presets (T'au): Crisis suit, Commander (red, sword), Stealth suit, Ethereal, Crisis team.
- Faction → art mapping by the Order of Battle `Faction` string (T'au Empire, Space Marines/
  Ultramarines, Chaos Space Marines/Renegades). Any other faction: a plain disc in a neutral colour
  with the faction's initial, and the card without a banner image.
- Uploaded token: resized to 256 px square on upload, stored with the campaign (builder picks DB
  vs file under the campaign data folder; the hosted service has its own data folder).

## Left to the builder

- Exact column/table shapes, migrations, and whether Expedition is its own table or owned JSON.
- Link-days storage (per-node map vs edge table), keeping it symmetric.
- Notifier shape and reload granularity.
- Layout of the new GM table mode controls, within the existing look.
- Faction-string matching rules for art (case/alias handling).
- Tests: follow the repo's existing bUnit/xUnit patterns (`Warhammer.Tests`).
