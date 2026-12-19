# Changelog

## 0.6.8 (2026-12-19) — Sprocket 0.2.57.2

- Restored the campaign menu and battles on Sprocket 0.2.57.2 (Steam build 27481855).
- Updated the bundled AI Orders and UI Kit so the campaign and Cold War Pack can be installed in either order.
- Fixed a compatibility issue that could prevent Director 0.1.6 from preparing encounter cards.

For Sprocket 0.2.56.2 and 0.2.56.3, use Expedition v0.6.7.

## 0.6.7 (2026-11-29) — True Dark Night Battles & Full-Map Varied Long-Range Spawns

- **Fixed Night & Time-of-Day lighting to match Sprocket's true solar cycle:**
  - Verified against `EnvironmentController.SetTimeCycleFraction`: Sprocket maps `0.00` = Sunrise, `0.25` = Noon, `0.50` = Sunset, and **`0.75` = Midnight** (sun disabled and straight below the horizon, moon directly overhead). The previous `0.94` Night setting was actually ~04:30 pre-dawn twilight with a bright sky.
  - Recalibrated all six presets: **Clear Day** (`0.28`), **Dawn** (`0.045`), **Overcast** (`0.34`), **Heavy Fog** (`0.14`), **Dusk** (`0.49`), and **Night** (`0.75`, `950 m` fog) so Night battles are genuinely pitch-dark midnight where thermal/NVG sights and headlights make a real difference.
- **Full-map 360° varied spawns & longer engagement ranges:**
  - Relocates the friendly team to a deterministic, terrain/water/collider-verified perimeter sector around all 360° of the map's playable `WorldBounds` (Line, Wedge, or Staggered formation facing across the map), preferring long-axis/diagonal corridors on rectangular maps instead of spawning both teams at the same native spots every round.
  - Widened center-enemy lateral bearing spread from `±14°` to `±31°` so center forces also appear on varied hills, ridges, and approaches.
  - Added corridor-fitted engagement ranges scaling up to **`1300–1900 m`** in Cold War (`1050–1550 m` Latewar, `850–1250 m` Midwar) when the map supports it, biased toward the middle-to-upper end of each era's range so battles truly use the full map.

## 0.6.6 (2026-11-29) — Dismissible Victory / Defeat Screen (Battlefield View & Photo Mode)

- **Battlefield View on Victory & Defeat screens:**
  - Added a **`VIEW BATTLEFIELD`** button on in-battle Victory and Defeat screens (and enabled the window **`✕`** button and **`Esc`** key to dismiss the result overlay instead of leaving you trapped on the banner).
  - Dismissing the result screen unfreezes the battlefield and returns full camera and Photo Mode control so you can inspect burning wrecks, fly around freely, and capture screenshots.
  - Displays a clean UI Kit reminder bar at the top (**`[Backspace] Return to result · [H] Hide/show this notice`**) — pressing **`Backspace`** at any time brings back the exact Victory/Defeat screen (with zero key conflict with Quality of Life `F1`–`F11` photo hotkeys), and pressing **`H`** hides the notice bar for clean screenshots.

## 0.6.5 (2026-11-29) — Fix Severe Freeze on New Game, Load Game & Slot Archiving

- **Eliminated multi-gigabyte blueprint re-reads on the Save Slots screen:**
  - Opening **Load Game**, **New Game** (when slots are full), or clicking **Delete / Archive** previously ran full `CampaignCatalogueArchive.Read()` validation across every save slot on the Unity UI thread — reading, SHA-256 hashing, and full-DOM JSON-parsing every enemy tank blueprint blob in every slot (up to 5,000+ blueprints / 20+ GB across 8 full slots on every single menu redraw!).
  - Added fast manifest-only validation (`CampaignCatalogueArchive.ReadMetadata`) for slot listing, resume setup, and archive write readback: verifies the archive envelope SHA-256, schema, catalogue version, and blob file presence/size in milliseconds while full per-tank SHA-256 + key verification continues to run on every player design, starter tank, and spawned enemy blueprint.
  - Cached slot summaries in `CampaignControllerHost` (invalidated when opening the slot list or archiving/saving a slot) so confirmation dialogs and menu redraws never re-read unchanged slots.
  - Replaced DOM-allocating `JsonDocument.Parse` inside `CampaignBlueprintBlob.CheckKeys` with a zero-allocation forward-only `Utf8JsonReader` pass.

## 0.6.4 (2026-11-28) — Combat FPS Optimization & Battle-Size Performance Sliders

- **Eliminated per-frame Unity scene scans during combat (zero new Harmony hooks):**
  - Cached live `VehicleDesignerCore`, `DeathmatchGameMode`, `MainMenu`, `PauseMenu`, and `GameController` references with safe `WasCollected` checks and throttled fallback scans, removing 3 full-scene `FindObjectOfType` scans per frame plus 14+/s polling during live battles.
  - Backed off `CampaignMusic.SuppressNativeMusic` `FindObjectsOfType<PeriodicAudioPlayer>` scans from 2 Hz to 0.2 Hz once the active scene's music sources are muted.
- **Battle-size FPS sliders (`[Performance]` & Mod Settings):**
  - Added **`MaxFriendlyTanks`** (`1–8`, default `8`) and **`MaxEnemyTanks`** (`3–12`, default `12`) under **Settings → Mod settings → Expedition → Performance** (and `[Performance]` in `sprocket.expedition.cfg`).
  - Lowering these caps shrinks maximum total tanks per battle (for example `4 vs 6` = max 10 tanks instead of 20) while keeping the full enemy budget by fielding fewer, heavier tanks — supported across normal battles, yellow Specials, Era Bosses, and Directed mode.
  - Defaults (`8` / `12`) remain 100% backwards-compatible with existing seeds, saves, and pinned offer checkpoints; custom caps are pinned per round in `OfferEconomy` so changing the slider later never blocks resuming a saved run.

## 0.6.3 (2026-11-28) — Fix FIGHT NOW Disarming Team AI & Reposition Polish

- **Fixed critical `FIGHT NOW` AI bug:** Launching the next battle directly via **FIGHT NOW** (from a battle scene without returning to the designer) called `RequestCampaignReturn()` *after* arming `CampaignEnemyHunt` and `CampaignBossTactics`, which immediately disarmed Expedition's team AI and boss tactics for the next battle and left both sides on vanilla idle map AI. The scene transition now begins first so the previous battle releases cleanly before the new battle's AI is armed.
- **Smoother reposition recovery:** Increased the reposition stuck threshold from `5 s` to `7.5 s` so slower hulls have time to pivot and accelerate, and made a genuinely blocked flank immediately retry the opposite flank instead of braking again at the same spot.

## 0.6.2 (2026-11-28) — In-Game Mod Settings Menu Integration

- **Sprocket Mod Settings menu integration:** Registered all Expedition configuration options in `SprocketKeybinds.ModSettings` (displayed in-game via **Settings → Mod settings → Expedition** when Sprocket Mod Framework `SprocketKeybinds >=0.1.10` + `SprocketUiKit >=0.1.13` is installed; soft dependency so older setups keep working via `.cfg` without error).
- **Cleanly grouped controls:** Organized into **Campaign** (including a dropdown for `Enemy budget multiplier`, text fields for `Custom tank factions` & `Per-battle tank caps`, weather/night toggles, and `Save slots` slider), **Combat AI**, **Music** (toggle, volume slider, playlist toggle, and advanced per-cue WAV track overrides), **Bosses** (including dynamically discovered modded eras), and **Diagnostics** (under *Show advanced*).
- **Instant pool refresh on New Game:** Editing `Custom tank factions`, `Per-battle tank caps`, `Bosses`, `Fill empty modded eras`, or `Test pool` in Mod Settings automatically refreshes the cached pool for your next New Game without restarting Sprocket.

## 0.6.1 (2026-11-28) — Easy Custom Tanks & Combat AI LOS / Movement Fixes

- **Effortless custom tank placement & updates:**
  - Added plain drop-in folders `BepInEx\config\SprocketExpedition\custom-tanks\` and `custom-tanks-dangerous\` (auto-created with a `README.txt`): drop any normal `.blueprint` file directly with no hashes or blob scripts, and overwrite to update.
  - Added `[Campaign] SourceFactions` (default `Expedition Spawns`, semicolon-separated) so players can point Expedition directly at their own Sprocket build faction(s) without copying files.
  - Tanks from `custom-tanks*` and `SourceFactions` automatically supersede older `community-blueprints` copies with the same design name.
  - Skipped `Autosave.blueprint` in every scanned faction folder, and deduplicated extra faction scans newest-first so stale copies in other factions never shadow updated tanks.
- **Combat AI LOS & movement fixes (zero new Harmony hooks):**
  - **Fixed reposition freeze / ping-pong loop:** When a stalled tank started a reposition move, switching to another visible enemy on the next 0.25 s tick immediately cancelled the move and trapped the tank in `HaltTask`. Reposition moves now commit until arrival, travel distance, timeout, or early stuck detection (5 s with <3 m movement).
  - **Fixed shooting without LOS:** Replaced the false-positive `2.5 m` roof-to-roof ray check with the primary gun's actual world `FirePosition` (with a conservative `1.55 m` barrel-height fallback), and added immediate `HoldFire` + attack cancellation whenever gun-level LOS is blocked (always restored to `FireAtWill` on clear shot, player handoff, or battle end).
  - **Fixed blocked tanks standing still behind ridges:** Blocked tanks now bypass the alternating cover gate (a tank without LOS cannot provide covering fire anyway) and advance/flank around close ridges instead of reversing to a 200–300 m stand-off anchor.
  - **Gun depression / elevation stall detection:** Tanks facing a target whose native aiming axes report `TargetAchievable == false` for 2.5 s reposition immediately instead of waiting 8 s.

## 0.6.0 (2026-11-28) — Fast Cache, 6 Maps, Weather & Night Battles, Gameplay & Balance Overhaul

- **Blazing-fast blueprint cache (schema v2):**
  - Eliminated redundant full-file reads, SHA-256 hashing, and JSON parsing before cache lookup on warm restarts; unchanged blueprints resolve directly from `card-metadata.json` via file identity (`length` + `mtime` + blob size) while full byte-hash verification still runs when spawning or pinning.
  - Per-entry part GUID storage means installing unrelated part mods or toggling optional modes no longer wipes the entire cache; removing a required mod part invalidates only affected tanks.
  - Broken/unreadable blueprints are now negatively cached so they are not re-parsed on every New Game.
- **6 Deathmatch maps (including snow):** Expanded the map pool from 3 to all 6 native Deathmatch maps: *Defence*, *Fields*, *Dunes*, *Taiga* (snow), *Railway*, and *No Tank's Land* (with proper `NTL_CustomBattle.png` splash thumbnail lookup).
- **Dynamic weather & night battles:** Added deterministic lighting, fog, and cloud presets (*Dawn*, *Clear Day*, *Overcast*, *Heavy Fog*, *Dusk*, and *Night*) applied via `BattleConfig.Environment`, with color-coded badges on offer cards and thermal/NVG/headlight advisories on Night cards (configurable via `[Campaign] WeatherAndTime` and `[Campaign] NightBattles`; Cautious cards stay bright so players are never forced into darkness unprepared).
- **Risk/reward & balance overhaul (schema 9):**
  - Default difficulty adjusted from Veteran (`1.5×`) to Regular (`1.25×`) for smoother late-era pacing (existing user configs are preserved).
  - Victory earned funds now scale with risk: `+4%` Cautious, `+6%` Standard, `+10%` Dangerous, `+12%` Boss.
  - Item rarity (*Common* / *Rare* / *Ultra Rare*) now scales item strength in addition to duration across budget, discount, salvage, war bonds, and contract bonuses.
  - Added **1v1 Ace Duel** as a new yellow Special battle preset.
  - Added the **Era Requisition Shop** inside *ITEMS & SHOP*: supply points earned during an era convert into spendable Requisition Points (`REQ`) on era completion for permanent `+8%` budget expansions, Rare/Ultra Rare supply drops, or tactical offer rerolls.
  - Improved starter tank selection for non-WWI eras (picks a solid lower-mid vehicle instead of the cheapest outlier prototype).
  - Silenced redundant boss-config warnings caused by inherited earlier-era entries.
- **Faster campaign pacing & UX:**
  - Added selectable **Campaign Length** on the New Game screen (*Short: 2/era*, *Standard: 3/era*, *Full: 4/era*).
  - Added direct **FIGHT NOW** button alongside **REFIT & FIGHT** on offer cards when your tank is already confirmed for the current era, skipping unnecessary designer reloads between fights.
  - Added an active-item / requisition reminder bar on the encounter selection screen.

## 0.5.0 (2026-11-21) — First Public Beta (Sprocket 0.2.56.3)

- **Sprocket 0.2.56.3 support:** Qualified Steam build `26757044` (`GameAssembly.dll` SHA-256 `77FC6017…`) alongside `0.2.56.2` (`3E580828…`) after a full native signature, RVA/ICF, field layout, and code audit.
- **Battle stats friendly-fire fix:** Friendly-fire hits no longer increment `Hits taken` or steal `Destroyed by` attribution from enemy attackers on the defeat screen.
- **Removed dead hooks:** Removed unused no-op `ProofWinPatch` and `ProofLossPatch` prefixes on `MissionScenarioGameState` to keep the Harmony patch surface minimal.
- **Public-release cleanup:**
  - Cleared personal default entries in `[Campaign] DesignCaps` (now empty by default; existing user configs keep their own values).
  - Removed personal fallback faction name from `CampaignFactionDesigns`.
  - Updated menu header text from internal development notice to `SPROCKET EXPEDITION · PUBLIC BETA` and clarified the Ironman description on the New Game screen.
  - Eliminated redundant full-file reads during New Game era availability checks for community markers.
- **Documentation & packaging:** Rewrote `README.md` for public players, added GPL-3.0 `LICENSE`, cleaned up `CHANGELOG.md`, and added automated tests for friendly-fire filtering and vanilla-only stock tank generation.

## 0.4.6 (2026-11-18) — Sprocket 0.2.56.3 Hook Audit

- Audited all active native patch targets against Steam build `26757044` (`77FC6017…`); confirmed identical signatures, unique ICF RVAs, and unchanged field layouts.
- Synced public source under clean `sprocket.expedition` identifiers (without any private director provider).

## 0.4.0 – 0.4.5 (2026-11-16) — Stability, Caching & Extension Contracts

- **Persistent card metadata cache:** Blueprint header metadata caches to `BepInEx/config/SprocketExpedition/cache/card-metadata.json` (invalidated by file identity, eras, game hash, and native part database) to avoid re-scanning unchanged pools on every start.
- **Exact part-GUID validation:** All `objects[].guid` values are verified against Sprocket's live native part database before a design enters the catalogue; unbuilt enemy hulls without crew are excluded from blocking victory.
- **Tolerant v7 encounter generator:** Thematic formations that previously failed on tight cost pools now relax to equal costs or fall back to a validated non-thematic card instead of blocking the run.
- **Aligned team limits:** Planning and spawn safety share strict limits of 8 friendly tanks (including player) and 12 enemy tanks (20 total), preventing native spawn overflows.
- **Optional managed director contract:** Added a neutral `IRoundDirector` extension hook (`v8` schema) with bounded async preparation and deterministic `v7` fallback. No external provider is bundled.

## 0.3.10 – 0.3.13 (2026-11-05 to 2026-11-14) — Formations, Boss Candidates, Caps & Slots

- **Staged spawn formations (0.3.13):** Seven varied formations (Wedge, Line, Echelon Left/Right, Column, Scattered, Pincer) with true 60–90° flank anchors, staged fallbacks, and water-layer checks.
- **Multiple boss candidates (0.3.12):** `[BossBlueprints]` accepts `|`-separated candidates per era, deterministically selected per seed and round.
- **Per-design battle caps (0.3.11):** Added `[Campaign] DesignCaps` and skipped `Autosave*.blueprint` in `Expedition Spawns`.
- **Save slots flow (0.3.10):** Increased default save slots to 8 (configurable 4–12), added direct *Delete & start new* when slots are full, and gated synthetic fixture catalogues behind `[Diagnostics] AllowFixtureCatalogue`.

## 0.3.0 – 0.3.9 (2026-11-01 to 2026-11-03) — Schema 6/7 Rules, AI & Defeat Screen

- **Designer crash hotfix (0.3.9):** Removed the shrapnel battle-stats hook (ICF-folded native address), added a native body guard before patching battle-stats hooks, and added `[Diagnostics] BattleStatsHooks`.
- **Specials, Ambushes & Boss characters (0.3.8):** Schema 7 adds yellow Special rounds (*Rat Plague*, *Steel Wall*, *Crossfire*), wider Ambush frequency, and distinct boss behaviours (*Fortress*, *Hunter*, *Battery*).
- **Dangerous-only pool (0.3.7):** Added `community-blueprints-dangerous\` for designs restricted exclusively to Dangerous encounter cards.
- **Defeat screen & battle stats (0.3.6):** Added *Losses* (*destroyed by ... at ... m*) and per-tank/team *Battle stats* on defeat.
- **Stalled-AI flanking (0.3.5):** Halted AI tanks that make no firing progress for 8 s reposition laterally to find a shot.
- **Casemate Ambushers & seek-and-destroy (0.3.3):** Blueprint-based casemate detection with elevated ambush placement, zero artificial reaction delay, and clear-shot stop/advance movement.
- **Test pool (0.3.1 – 0.3.4):** Opt-in `[Campaign] TestPool` rotation with native part validation and CSV reporting.
- **Schema 6 rework (0.3.0):** Four battles per era (0.70/0.90/1.10 + boss), fixed round offers, unlimited normal retries, Ironman mode, Retire run, decimal scoring, and `stats/battles.csv`.

## 0.2.0 (2026-10-31) — Sprocket UI Kit & Dynamic Eras

- Ported the Expedition menu and battle HUD to the shared **Sprocket UI Kit** (`sprocket.uikit >=0.1.3 <0.2.0`) with map splash thumbnails, cost bars, rarity accents, and result banners.
- Switched from hardcoded eras to Sprocket's dynamic `VehicleClassifications.eras` list ordered by start date, supporting modded eras automatically.
- Added `[Diagnostics] DetailedLogging`.
