# Sprocket Expedition

<!-- sp-compat {"hamish.sprocket": "0.2.57.2", "bepinex.bepinex": "6.0.0-be.788"} -->

A standalone roguelite campaign mode for Sprocket. You start with an era-appropriate tank and a fleet budget, pick battles from risk-tiered encounter cards, fight custom-placed AI formations, earn funds and bonus items, upgrade your design in the designer between fights, and push through every playable era into Endless mode.

- Version: `0.6.8` (Public Beta)
- **For Sprocket 0.2.57.2** (Steam build `27481855`), download [Expedition v0.6.8](https://github.com/RoanWassink/SprocketExpedition/releases/tag/v0.6.8).
- **For Sprocket 0.2.56.2 or 0.2.56.3**, use [Expedition v0.6.7](https://github.com/RoanWassink/SprocketExpedition/releases/tag/v0.6.7).
- Plugin GUID: `sprocket.expedition`
- Author: Nero

## Requirements

1. Sprocket `0.2.57.2` on Windows x64 for this release.
2. BepInEx 6 IL2CPP (`6.0.0-be.788`) with the [Sprocket Mod Loader](https://github.com/Hans21223/Sprocket-Mod-Loader) patch (`v1.2.3` or newer).
3. Included in the release ZIP:
   - Sprocket UI Kit (`0.1.13`, MIT), required shared UI library.
   - Sprocket Keybinds (`0.1.10`, MIT), which enables `Settings > Mod settings > Expedition` and `Mod keybinds`.
   - Sprocket AI Orders (`0.5.4`, GPL-3.0-only), the tactical map and ally command mod. Expedition hands control of ordered friendly tanks over to you automatically.

## Installation

1. Close Sprocket completely.
2. Make sure BepInEx 6 (patched with Sprocket Mod Loader) is installed. If you just installed BepInEx, start Sprocket once and close it again.
3. Download `SprocketExpedition-v0.6.8.zip` from [Releases](https://github.com/RoanWassink/SprocketExpedition/releases/tag/v0.6.8). Do not use GitHub's *Code -> Download ZIP*, because that only contains source code.
4. Extract the contents of the ZIP directly into your Sprocket game folder (the folder containing `Sprocket.exe`), merging with `BepInEx`:
   ```text
   <Sprocket>\BepInEx\
       plugins\
           SprocketExpedition\       (Core + Game DLLs, Audio\, docs)
           SprocketAIOrders\         (AI strategy / tactical orders mod)
           SprocketUiKit\            (Required UI library)
           SprocketKeybinds\         (In-game Mod Settings & keybinds)
       config\SprocketExpedition\
           custom-tanks\             (Drop your own .blueprint files here)
           custom-tanks-dangerous\   (Dangerous-only .blueprint files)
   ```
5. Optional, for [Cold War Pack v1.5.2](https://github.com/RoanWassink/SprocketColdWarPack/releases/tag/v1.5.2) users only: download `SprocketExpedition-ColdWarTanks-v0.6.8.zip` and extract it into your Sprocket game folder to add 20 Cold War and modern tank blueprints to `custom-tanks\`. Those tanks require [Sprocket Cold War Pack](https://github.com/RoanWassink/SprocketColdWarPack).
6. Launch Sprocket through Steam. An **Expedition** button appears in the main menu directly below *Custom Battle*.

### Updating and rollback

Back up your `BepInEx\plugins\SprocketExpedition\` folder and `BepInEx\config\sprocket.expedition.cfg` before updating. Saved runs live under `BepInEx\config\SprocketExpedition\slots\` and are not touched when updating DLLs. To uninstall, close Sprocket and delete `BepInEx\plugins\SprocketExpedition\`.

## How it works

### Campaign loop

1. Open **Expedition > New Game** from the main menu.
2. Pick your starting era (any playable installed era with usable tanks, ordered by start date), campaign length (*Short: 2/era*, *Standard: 3/era*, or *Full: 4/era*), difficulty (*Recruit*, *Regular*, *Veteran*, *Ace*, plus optional *+5% per era*), and Ironman mode.
3. You enter the tank designer with an era-appropriate starter tank and a fleet budget for at least two copies. Modify or build your tank within your budget and era technology limit.
4. Click **Play** to pick one of three battle cards (*Cautious*, *Standard*, or *Dangerous*), or face the era boss on the final battle of each era.
   - Normal rounds have a 25% chance to include a yellow Special battle (*Rat Plague*, *Steel Wall*, *Crossfire*, or *1v1 Ace Duel*) with a special reward.
   - Cards show the map preview (across 6 Deathmatch maps including snow-covered *Taiga*), weather and time-of-day badge (*Dawn*, *Day*, *Overcast*, *Foggy*, *Dusk*, or *Night*, with thermal/NVG/headlight advisories on Night cards), enemy composition, estimated enemy cost vs. your budget, supply bonus, and reward item.
   - Once your tank is confirmed for the era, choose **FIGHT NOW** to jump straight into the next battle, or **REFIT & FIGHT** to upgrade in the designer first.
5. Win to earn risk-scaled funds (`+4%` Cautious, `+6%` Standard, `+10%` Dangerous, `+12%` Boss), supply, score, and rarity-scaled items (managed through **ITEMS & SHOP**). Completing an era converts your earned supply points into Requisition Points (REQ) that you can spend in the Era Requisition Shop on permanent budget expansions, Rare/Ultra Rare supply drops, or tactical rerolls. Winning an era also saves your victorious tank as a Veteran candidate for future runs.
6. After completing the final era, choose **Finish** or continue into **Endless** mode.

### Retries, retreat, and Ironman

In normal mode you get unlimited retries on defeat with the same round offers. *Return to Editor* from the pause menu is free before contact; after contact (a tank loss or 60 s of combat) it counts as a retreat.

In Ironman mode one defeat ends the run permanently with a terminal record and a `×1.3` score multiplier, and *Return to Editor* is disabled once contact is made. The defeat screen shows per-tank losses (*Destroyed by ... at ... m*) and battle statistics (rounds fired, hits, accuracy, hits taken, hits survived, kills, longest hit, battle duration).

### Combat AI and spawning

Battles vary across Wedge, Line, Echelon, Column, Scattered, Pincer, Swarm, Split, Defensive, and Ambush layouts with terrain, slope, collider, and water checks. Both sides rally, seek clear firing lines, advance when blocked, and reposition laterally if stuck without firing progress.

Turretless and limited-arc designs are detected from their blueprints as casemate ambushers, placed on high ground facing the approach, and hold position while engaging. Bosses take one of four behaviours: *Fortress* (holds defensive ground), *Hunter* (pursues with fast flankers), *Battery* (engages at range and withdraws sideways if rushed), and *Veteran*. Issuing native orders or using Sprocket AI Orders hands control of those friendly tanks to you for the rest of the battle.

### Save slots

There are 8 save slots by default (configurable from 4 to 12 in `[Campaign] SaveSlots`). Each run pins its own catalogue archive so adding or changing blueprints later never breaks an in-progress run. When all slots are full, New Game lets you archive an existing run and immediately start a new one.

## Sprocket Cold War Pack integration

Expedition works completely standalone on vanilla Sprocket (WWI to Latewar), using Sprocket's built-in tanks and any custom tanks you add.

If you also install [Sprocket Cold War Pack](https://github.com/RoanWassink/SprocketColdWarPack), Expedition detects all three Cold War eras (`Coldwar1`, `Coldwar2`, `Coldwar3`) automatically and extends the campaign through modern armoured warfare. Later eras bring longer engagement distances and pitch-dark night battles where Cold War Pack's thermal sights, image intensifiers, IR searchlights, and headlights become genuinely useful, alongside Tactical AI, Plate Destruction, Expanded Ballistics, and the bundled AI Orders.

If you want extra modern opponents right away, the optional `SprocketExpedition-ColdWarTanks-v0.6.8.zip` addon adds 20 Cold War and modern tank blueprints (`2S38`, `T-72A/B`, `T-80B/BVM`, `T-84 Oplot-M`, `T-90A`, `Leopard 1/2A4/2A5/2A6`, `STRV-122A`, `Puma II`, `PzH6000`, `VRRC`, and more) to `custom-tanks\`. That optional addon requires Sprocket Cold War Pack because those blueprints use Cold War Pack parts.

## Adding custom enemy tanks

Out of the box, Expedition uses Sprocket's built-in vehicle blueprints across every playable era (WWI to Latewar in vanilla). You can add or update custom tanks at any time with no scripts:

1. Drop any normal `.blueprint` file directly into `BepInEx\config\SprocketExpedition\custom-tanks\` (or `custom-tanks-dangerous\` to restrict tough designs strictly to **Dangerous** encounter cards, never as bosses, rewards, or on Cautious/Standard cards). Overwrite a file whenever you update a design and your next New Game picks it up automatically.
2. Link your own Sprocket factions directly: by default Expedition reads the `Expedition Spawns` faction (`Documents\My Games\Sprocket\Factions\Expedition Spawns\Blueprints\Vehicles\`). You can list one or more of your own Sprocket factions in `Settings > Mod settings > Expedition > Source Factions` (or in `BepInEx\config\sprocket.expedition.cfg`, semicolon-separated, e.g. `Expedition Spawns;MyFaction`). Saving a tank in Sprocket's designer makes the updated version available for your next New Game without copying files. `Autosave.blueprint` is skipped automatically in every faction and drop-in folder.
3. Designs referencing parts not installed in your current game are skipped safely with a warning in `BepInEx\LogOutput.log`, preventing empty or instant-victory spawns. Changes to your blueprint pool apply to new runs, while active runs keep their pinned catalogue.

## Configuration

With Sprocket Keybinds (`>=0.1.10`) and Sprocket UI Kit (`>=0.1.13`), both bundled in the release ZIP, you can edit all Expedition options in-game under `Settings > Mod settings > Expedition`. Changes to pool settings (`SourceFactions`, `DesignCaps`, `Bosses`, and similar) apply on your next New Game without restarting Sprocket.

Settings are stored in `BepInEx\config\sprocket.expedition.cfg`:

| Section | Key | Default | Description |
|---|---|---|---|
| `Campaign` | `SaveSlots` | `8` | Number of save slots (`4` to `12`, restart to apply). |
| `Campaign` | `DifficultyEnemyBudget` | `1.25` | Enemy budget multiplier (`1.0`, `1.25`, `1.5`, `2.0`). Also editable in-game. |
| `Campaign` | `DifficultyEraProgression` | `true` | Increase enemy budget target by +5% per later era. |
| `Campaign` | `WeatherAndTime` | `true` | Vary lighting, fog and clouds across battles (*Dawn*, *Day*, *Overcast*, *Foggy*, *Dusk*, *Night*). |
| `Campaign` | `NightBattles` | `true` | Allow dark night battles (especially in Cold War eras) where thermal/NVG sights and headlights shine. |
| `Campaign` | `EnemyHunt` | `true` | Enable Expedition team AI (rally, seek-and-destroy, flanking, ambush). |
| `Campaign` | `CameraHeightVision` | `true` | Match AI spotting height to third-person camera height above hull. |
| `Campaign` | `SourceFactions` | `Expedition Spawns` | Semicolon-separated Sprocket faction names to load custom tanks from directly (e.g. `Expedition Spawns;MyFaction`). |
| `Campaign` | `DesignCaps` | *(empty)* | Per-battle cap for specific designs, e.g. `King Tiger=2;Panther=3`. |
| `Campaign` | `SpreadTanksIntoEmptyLaterEras` | `true` | Populate empty later modded eras (e.g. Cold War eras) with higher-cost designs from the previous era. |
| `Campaign` | `TestPool` | `false` | Opt-in testing mode: pull enemies only from `BepInEx\config\SprocketExpedition\test-pool\`. |
| `Performance` | `MaxFriendlyTanks` | `8` | Maximum friendly tanks in battle including your own (`1` to `8`). Lowering reduces total tanks for higher FPS. |
| `Performance` | `MaxEnemyTanks` | `12` | Maximum enemy tanks per newly generated battle (`3` to `12`). Keeps the full enemy budget by fielding fewer, heavier tanks for higher FPS. |
| `BossBlueprints` | `<Era>` | *(empty)* | Override an era's boss with `\|`-separated design names from the upcoming era (e.g. `Midwar = King Tiger\|Panther`). |
| `Combat` | `AmbusherDesigns` / `NotAmbusherDesigns` | *(empty)* | Semicolon-separated overrides for casemate Ambusher role detection. |
| `Expedition Music` | `Enabled` / `Volume` / `Playlist` | `true` / `0.35` / `true` | Enable soundtrack, set gain (`0` to `1`), and advance tracks in playlist mode. |
| `Expedition Music` | `Background`, `Build`, `Combat`, `Boss`, `Victory`, `Defeat`, `Combat<Era>` | Built-in WAVs | Comma-separated WAV files relative to `BepInEx\plugins\SprocketExpedition\Audio\` (e.g. `Local\my-track.wav`). |
| `Diagnostics` | `BattleStatsHooks` | `true` | Observe shots, hits, and kills for the defeat screen. Turn `false` if a future game update causes issues. |
| `Diagnostics` | `DetailedLogging` | `false` | Verbose trace logging in `BepInEx\LogOutput.log`. |

## Known limitations (Public Beta)

- Expedition checks the exact SHA-256 hash of `GameAssembly.dll` at startup and disables itself on unverified Sprocket updates to avoid crashes from native signature changes. After a Sprocket update, wait for an updated Expedition build.
- Core campaign rules, offer generation, save/restore, and hook safety are covered by automated tests; full end-to-end playtesting across all eras, bosses, and mods is ongoing during this beta.
- Battles use all six native Deathmatch maps: *Defence*, *Fields*, *Dunes*, *Taiga* (snow), *Railway*, and *No Tank's Land*, capped at 8 friendly tanks (including the player) and 12 enemy tanks (20 total) to stay within native map spawn marker limits.
- Never extract or run developer tools inside the Sprocket install directory from a low-integrity sandbox; if Sprocket starts at Low integrity, saving designs in the editor can fail.

## Credits and legal notices

- Code license: GNU General Public License v3.0, see [LICENSE](LICENSE).
- Third-party code notice: designer event handoff and scene setup patterns were adapted with reference to [Hans21223/Sprocket-Battle-Editor](https://github.com/Hans21223/Sprocket-Battle-Editor/tree/v0.18.1) (MIT License), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Battle Editor is not a runtime dependency.
- Soundtrack: all six bundled WAV tracks were created by the author (Nero) using Suno, see [Audio/MUSIC-NOTICE.md](assets/audio/MUSIC-NOTICE.md). The GPL-3.0 code license and MIT third-party notice cover code only, not the audio recordings.

## Building from source

Requires the .NET 8 SDK (targeting `net6.0` x64) and a local Sprocket install with BepInEx 6 interop generated and Sprocket UI Kit installed:

```powershell
# Build the campaign plugin (produces SprocketExpedition.Game.dll and SprocketExpedition.Core.dll)
dotnet build src/SprocketExpedition.Game -c Release -p:CampaignBuild=true -p:OutputPath=bin/V060 -p:GameRoot="<path-to-Sprocket>"

# Run all managed test suites and static checks
powershell -ExecutionPolicy Bypass -File tools/Verify-All.ps1 -GameRoot "<path-to-Sprocket>"
```

Do not redistribute Sprocket's native or generated interop assemblies.
