# Silksong Dream Gauntlet

A **BepInEx 5** mod for **Hollow Knight: Silksong** that adds a Dream Shrine in **Bellhart** (`Belltown`), letting you enter a Memory Dream arena (`MapZone.MEMORY`) and fight **179 regular enemies one by one** up to the final foe for a **5,000 Rosary** reward.

---

## Features

- **Dual Bellhart Shrines (`Belltown`)**
  - **Dream Shrine (`x = 39.5`):** Pale Weaver monolith — fight all **179 regular enemies** one by one for a **+5,000 Rosary** reward.
  - **Void / Black-Threaded Shrine (`x = 44.0`):** Obsidian-violet monolith right beside it — fight all **179 enemies possessed by Silksong's native `BlackThreadState`** (2x HP, Void pulse & tendrils, Void silk-drain damage, Black-Thread attacks) for a **+10,000 Rosary** reward.
  - Requires **Needolin** + **Elegy of the Deep (Act 3)** (`hasNeedolin && hasNeedolinMemoryPowerup`).
  - Enter either dream just like the Heart Bosses: hold **Down + Needolin (Triangle)** near the shrine.
- **Dedicated Memory Stage (`DreamGauntlet_Arena`)**
  - Runs as a `MapZone.MEMORY` dream stage with non-lethal wake-up back to Bellhart if defeated (all pre-dream Health, Silk, Tools, and Rosaries are safely restored).
  - You can also awaken early at any time by holding **Down + Needolin** near the left Dream Barrier.
- **179 Arena-Compatible Enemies & Dynamic Boss Soundtrack**
  - Includes **26 new DLC "Bay" enemies** from the updated game (Gull Small/Mid/Boss, Jelly Tiny/Giant, Prawn, Prawn Kelp, Squid, Squid Blueblood, Woodtock Small/Large, Clam Goomba, Clam Air, Catcher / Catcher Fly / Catcher Long, Pirate Fly, Pirate Cannonball, Pirate Hookfly, Pirate Hookshot, Pirate Crab, Pirate Huge, Pirate Boss, Pirate Boss Kelp, Blueblood Angel, Blueblood Whale) plus the Bay soundtrack cues.
  - Excludes bosses and environment-locked enemies (lava turrets, underwater swimmers, coal-wall rollers, wood/bell burrowers, ceiling hangers).
- **Pre-Run Enemy Count Selector (Default 1, up to 5)**
  - Before wave 1 starts, a panel asks how many clones of each enemy should spawn (default **x1**). Change with **Left / Right**, confirm with **Jump / Attack / Enter**.
  - The chosen count is saved to `BepInEx/config/com.silksong.dreamgauntlet.cfg` under `[Gameplay] EnemiesPerWave` and shown in the HUD (e.g. `Wave 12 / 179 x3`).
  - Lazy Addressables scene streaming (`MaxCachedScenes = 10`) with background prefetching of the next distinct scene.
  - Dynamic chapter-by-chapter Silksong boss & combat soundtrack (`GauntletMusicDirector`).
  - Weaver Dream Summon portal telegraph before each spawn.
- **Milestones, Records & Localization**
  - Restores **+2 Masks & +3 Silk** every 25 waves cleared (`25, 50, 75, 100, 125, 150`).
  - Saves separate **Normal** and **Void** Best Wave / Clear Count records to `BepInEx/config/SilksongDreamGauntlet_Progress.txt`.
  - Bilingual UI (**English** & **Persian / FA** with built-in Arabic Presentation Forms-B RTL shaping).

---

## Installation (Players)

1. Install **BepInEx 5 (x64)** for *Hollow Knight: Silksong*.
2. Copy `SilksongDreamGauntlet.dll` into:
   ```text
   <GameDir>/BepInEx/plugins/SilksongDreamGauntlet/SilksongDreamGauntlet.dll
   ```
3. Launch the game with an **Act 3** save (Needolin + Elegy of the Deep unlocked) and visit **Bellhart**.

---

## Building from Source

Requires **.NET SDK** (targeting `netstandard2.1`) and a local copy of *Hollow Knight: Silksong* with BepInEx 5 installed.

```bash
dotnet build SilksongDreamGauntlet.csproj -c Release -p:GameDir="C:\Path\To\Hollow Knight Silksong"
```

The compiled assembly is output to:
```text
bin/Release/netstandard2.1/SilksongDreamGauntlet.dll
```

---

## Project Structure

| File | Purpose |
| --- | --- |
| `DreamGauntletPlugin.cs` | BepInEx entry point and Harmony patches (`GameManager`, `CustomSceneManager`, `CameraLockArea`, `TestGameObjectActivator`) |
| `DreamGauntletSession.cs` | Session state, queued Rosary reward, template stash, and personal best persistence |
| `BellhartDreamShrine.cs` | Bellhart shrine visuals, Down + Needolin trigger, and safe return endpoints (`RespawnMarker` / `TransitionPoint`) |
| `DreamGauntletArena.cs` | Memory stage preparation, Dream Barriers, wave loop, 25-wave milestones, HUD, and `DreamSummonPortal` |
| `AddressablesSceneIndex.cs` | Runtime Addressables scene locator index and LRU scene streamer (`SceneLoaderCache`) |
| `EnemySanitizer.cs` | Inactive staging instantiation, persistence/drop stripping, orientation normalization, bounds guard, and dormant FSM waking |
| `VoidBlackThreadHelper.cs` | Native Act 3 `BlackThreadState` Void possession hooks & fallback attack support for Void Gauntlet mode |
| `GauntletMusicDirector.cs` | Addressables `MusicCue` indexer & chapter-based combat soundtrack controller |
| `EnemyManifest.cs` | Curated manifest of 179 arena-compatible enemies (base game + DLC "Bay") |
| `LocalizationText.cs` | Bilingual EN/FA text and built-in `PersianShaper` |

---

## License

MIT License — see [LICENSE](LICENSE).
