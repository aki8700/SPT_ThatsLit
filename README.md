# That's Lit - Logical AI Vision (Unofficial SPT 5.0.0 Port)

> **Unofficial Community Port Notice**
>
> This is an **unofficial community port** of **That's Lit** by **[No3371 / BA](https://github.com/No3371/SPT_ThatsLit)** updated for **SPT 5.0.0 (EFT 1.3.5.1.48982, BepInEx 6 IL2CPP / .NET 10)**, **SAIN 5.0.0 RC**, and optional **Fika 3.0.x / Headless 2.0.x**.
>
> - All credit for the original concept, design, and codebase belongs to **No3371 / BA**.
> - This port is distributed under the original repository's **MIT License** (`Copyright (c) 2023 BA` — see [`LICENSE`](./LICENSE)).
> - I reached out to the original author regarding an SPT 4.1 port, and while waiting with no reply yet, I am sharing this port so the community can enjoy That's Lit on SPT 4.1.x right away. If the original author releases an official SPT 4.1 update or requests this port to be taken down/archived, I will gladly comply immediately.
> - The port maintainer handles questions about this build. See the [SPT 4.1 port on Forge](https://sp-mod.com/mod/3450/thats-lit-logical-ai-vision-spt-41-port).

---

## Supported Versions

- **SPT**: `5.0.x` (`5.0.0` / `5.0.1`, built on SPT `5.0.0` / EFT `1.3.5.1.48982`, BepInEx 6 IL2CPP, `.NET 10`)
- **SAIN**: `5.0.0` RC (optional, recommended)
- **Fika / Headless (Optional)**: Fika `3.0.x` + Fika Headless `2.0.x` via the separate `ThatsLit.Sync` addon download

---

## What's New in This SPT 5.0.0 Port

### SPT 5.0.0 / EFT `1.3.5.1.48982` & BepInEx 6 IL2CPP Migration
- Migrated `ThatsLit.Core` and `ThatsLit.Sync` to **`.NET 10` / BepInEx 6 IL2CPP (`BasePlugin` + `SPTushonka.Reflection`)** with `ClassInjector` registration and `TryCast<>()` / IL2CPP pointer equality safety.
- Moved `ExtraVisibleDistancePatch` from inlined `EnemyInfo.GetAdditionalSensorDistance` to `EnemyPartVision.CalculatePartVisibility` (`[PatchPrefix]` with per-frame/bot/player caching and flash guard).
- Moved `BlindFirePatch` from `CallerCount(0)` `BotAimingData.UpdateEndTargetPoint` to `BotAimingData.CheckDistAndRecalc`, and updated `InitiateShotMonitor` to read `__instance?._player`.
- Replaced stripped `AsyncGPUReadback.Request` overloads with the surviving native `CommandBuffer::Internal_RequestAsyncReadback_6_Injected` icall (resolved via `IL2CPP.il2cpp_resolve_icall` and dispatched via `Graphics.ExecuteCommandBuffer`), and replaced `CountPixelsJob : IJob` with direct managed pixel counting over `ReadOnlySpan<Color32>` from `req.GetDataRaw(0)`.
- Replaced `Newtonsoft.Json` compatibility-file parsing with `System.Text.Json`.
- Replaced `ConditionalWeakTable<BotAimingData, ...>` caches with bounded `IntPtr`-keyed dictionaries cleared on raid end, and fixed IL2CPP container dispatch in `CollectDevices` via `GetIl2CppType()`.

### Optional Fika 3.0.x & Headless 2.0.x Support (`ThatsLit.Sync`)
- Updated `ThatsLit.Sync` for Fika `3.0.x` / Headless `2.0.x` (`Fika.Core.Networking.LiteNetLib`, `FikaPlayer`, cached `FikaServer` / `FikaClient` references, pointer-safe sender verification).
- Syncs both **brightness** and **18-bucket directional grass/prone concealment** (`TerrainScorePacket`) from clients to the host/headless so bots react accurately to every player in Co-op and Headless raids.
- Headless (`-batchmode`) skips GPU camera rendering automatically while keeping local foliage checks and synced brightness/terrain scores active for bots.

### Packaging (`1.416.1`)
- The archive now extracts directly into the SPT root. `README.md` and `LICENSE` live in `BepInEx\plugins\ThatsLit\`, and Fika Sync is a separate addon archive instead of an `Optional_Fika_Sync` folder.

### Stability & Polish (`1.4100.4`–`1.4100.5`)
- Isolated optional SAIN and COMET compatibility hooks in individual exception guards so a third-party update cannot prevent That's Lit from loading, and hardened startup/lifecycle checks (`IsInitialized`, cached `IsBatchMode`, and 64-bit `ModVersionComparable`).
- Unified BepInEx logging under a single `"That's Lit"` source without per-log stack-trace overhead, improved benchmark timing to sub-millisecond precision, and prevented repeated stopwatch warning toasts.
- Cleaned up F12 configuration descriptions, ordering, and ranges (including removing the duplicate `Bot Look Direction Tweaks` toggle in favor of `Nearest Bot Steering` and updating the missing-Sync notice to point to the separate Sync addon download).

### Performance improvements

**Brightness camera.** If you use That's Lit for lighting, enable **F12 > That's Lit > 2. Darkness / Brightness > Throttle Camera** to reduce camera renders. The default is off. The camera keeps readings from six angles. With throttling on, it reuses those readings between renders. The default cap is 18 renders per second during movement or a change in pose, light, gunfire or shadow. After a sweep, the idle cap ranges from 6 Hz in darkness to 1 Hz in bright light. Adjust the active and idle caps with **Camera Max Rate (Hz)** and **Camera Idle Rate (Hz)**. These rates count individual angles. A full sweep takes six renders.

**Foliage checks.** The port indexes static foliage when needed. If the index finds no candidate within 4 m of the player, That's Lit skips the physics query. Otherwise it runs the usual query. **Foliage Spatial Grid** is on by default. Turn it off if another mod adds or moves foliage colliders during a raid.

The port reuses GPU readback buffers and looks up terrain detail cells directly when sampling grass. It preclassifies grass types and caches foliage names and glass-raycast lookups.

---

## Installation

### Single-Player (Solo SPT 5.0.0)
1. Download the release archive (`ThatsLit_1.500.2_SPT5.0.zip`).
2. Extract the **`BepInEx`** folder directly into your SPT root directory (where `EscapeFromTarkov.exe` is located) using 7-Zip or Bandizip.
   - Resulting path: `BepInEx\plugins\ThatsLit\ThatsLit.Core.dll` (along with the `.thatslitcompat.json` files).
3. If using the brightness module, enable **Throttle Camera** in F12 to limit camera renders. If using COMET, choose your [lighting settings](#lighting-with-comet).

### Fika Co-op / Local Headless (Optional)
1. Install `ThatsLit.Core` as above on **both** the client(s) and the host / Headless client.
2. Also download the separate addon (`ThatsLitSync_<version>_Fika3.0.zip`, same version as the main archive) and extract it into your SPT root directory the same way, on **both** the client(s) and the host / Headless client.
   - It adds `BepInEx\plugins\ThatsLit\ThatsLit.Sync.dll` next to `ThatsLit.Core.dll`.
   - *(Solo players without Fika do **not** need the Sync addon.)*

---

## Original Mod Overview (by No3371)

*(The sections below are preserved and lightly updated from the original [No3371/SPT_ThatsLit](https://github.com/No3371/SPT_ThatsLit) README.)*

This is a mod for Single Player Tarkov for tuning bot vision logic to make bots mimic realistic human perception capabilities.

[\[Showcase\]](https://streamable.com/rbvo7q) [\[Showcase\]](https://streamable.com/n889vs) [\[Showcase\]](https://streamable.com/1z135g)
[\[Showcase\]](https://streamable.com/eco0yr) [\[Showcase\]](https://streamable.com/unrili)
[\[Showcase\]](https://imgur.com/a/ORTSSWO) [\[Showcase\]](https://imgur.com/a/ia7FYdS) [\[Showcase\]](https://streamable.com/lhdbbs)
[\[Showcase\]](https://streamable.com/1as7m4) [\[Showcase\]](https://streamable.com/00td1z) [\[Showcase\]](https://streamable.com/810ese)

Let's define ***unfair***: When your bullet hits or whizzes past a bot, it knows your exact position. They can see you perfectly fine in the dark as long as you are within its vision range. They don't care how dense the foliage and grasses around you are.

Yet we struggle to locate bots with our human eyes.

This is why That's Lit exists: **in SPT, we no longer play against human players — bots need to make human-like mistakes just like real players do.**

That's Lit lets AIs overlook you when you are blended in the shadow, or spot you faster when you are lit up by lighting. It also allows you to traverse fields through grasses and bushes without always getting engaged from afar. Additionally, randomness is applied to AI vision checks, so bots are no longer machines that 100% spot you in range or 0% out of range.

By default, 2 meters are displayed at the top left corner for you to learn the mechanic, and they can be disabled in the F12 menu:
- The first is the **brightness meter**, showing how dark (left) and how bright (right) you are.
- The second is the **factor meter** (cubed score), showing the rough effectiveness of your brightness against AIs.

The mod is developed with SAIN and Realism in mind. It works fine without them, though the default experience may feel easier depending on your setup.

**It's very important to have a loadout mod that properly gives bots NVGs or Flashlights in night raids to keep the game balanced.**

---

## Explanation

In short: the mod modifies *SeenCoef*, which determines how long an AI needs to keep you in vision to visually confirm you.

Key factors include:
- **Lighting & Weather**: Time of day, cloudiness, shadows, indoor/outdoor state, winter snow, flashlights, gun flashes, and thunder all affect how visible you are.
- **Active Devices**: Active flashlights and lasers (including IR against NVG bots) heavily expose you.
- **NVGs & Thermals**: Bots with NVGs are largely unaffected by darkness (except very dark corners); bots with Thermals spot players faster unless countered by stims like SJ9.
- **Foliage & Bush Ratting**: Nearby bushes between you and distant bots conceal you (and close-range bush concealment is possible depending on pose and foliage type, though never 100% safe).
- **Grasses (Terrain Details)**: Surrounding grasses within ~3.5 m toward the bot act as visual cover, especially when prone.
- **Elevation, Indoor/Outdoor & Movement**: Bots outside can occasionally overlook players inside buildings; sprinting players are spotted faster while sprinting bots notice off-axis targets slower.
- **Caution System & Memory**: Bots have randomized caution levels; mechanics are nerfed if a bot has recently seen you in the same spot — keep moving!
- **Bosses**: Unaffected by default (optional in F12; bush ratting remains disabled against bosses for balance).
- **Additional Patches**: Delayed bot aim right out of sprint inertia, chance to cancel instant back-of-head spotting on surprise attacks, vision distance compensation for bright/lit/NVG/thermal cases (balancing SAIN's time/weather scaling), and blind-fire scatter.

---

## Configuration

All settings are available through the **F12** BepInEx Configuration Manager menu. If That's Lit is not listed there, verify it is installed in `BepInEx\plugins\ThatsLit\`.

### Maps
The Brightness module is supported on hardcoded maps: **Customs**, **Woods**, **Shoreline**, **Interchange**, **Reserve**, **Lighthouse**, **Streets of Tarkov**, **Ground Zero**, and **Night Factory** (plus optional **Hideout** in Debug settings). It is automatically disabled on **Day Factory** and **The Lab** (bright everywhere, saving FPS), as well as on any unregistered map (such as **The Labyrinth** or custom maps), where other non-brightness modules still operate.

### Custom Gear Compatibility (`*.thatslitcompat.json`)
Custom lights, lasers, NVGs, and thermal scopes/goggles can be registered through any `*.thatslitcompat.json` file placed anywhere inside `BepInEx\plugins\`. See `default.thatslitcompat.json`, `empty.thatslitcompat.json`, and `That's Lit Compat Guide.md` included in the release.

Since 1.4100.2, night vision and thermal goggles without an entry use the generic vanilla values for their type. Lights, lasers, and night vision or thermal scopes still need an entry. The BepInEx log names each unlisted item once per game session (`No thatslitcompat entry for ...`).

---

## Lighting with SAIN

SAIN 4.5.x slows a bot's first sight at night, and That's Lit also delays it from your brightness. From 1.4100.3, That's Lit removes SAIN's night delay for each human player it has brightness for, so darkness is judged once. Bots therefore spot you sooner at night than in earlier versions. If bots now react too fast in the dark, raise **2. Darkness / Brightness > Darkness Impact Offset** (default 0.5, maximum 1) on the machine that hosts the AI. On a headless host, edit `BepInEx\config\bastudio.thatslit.cfg`.

- SAIN's light effects stay: your white light, laser, or IR device still speeds up detection, and so does a bot's own light when you are in its range.
- SAIN still applies its weather modifier, because That's Lit does not model fog or rain. SAIN's night vision distance is unchanged.
- SAIN still applies its night delay to AI targets, to maps without That's Lit brightness, and to human players without it, such as Fika players on a headless AI host without ThatsLit.Sync.

---

## Lighting with COMET

For COMET 1.0.0 through 1.2.0, use SPT 4.1.6 and official SAIN 4.5.1. You can keep your custom SAIN preset. [COMET installation guide](https://github.com/Chazut/COMET/blob/1.2.0/README.md)

COMET adjusts how quickly bots first spot a target in shadow. That's Lit adjusts how quickly bots see a human player. From 1.4100.1, That's Lit detects COMET and skips COMET's lighting adjustment for each human player whose brightness That's Lit samples, so darkness delays first detection only once. COMET still applies its lighting to AI targets and to human players without That's Lit brightness, such as Fika players on a headless AI host without ThatsLit.Sync. The BepInEx log shows `COMET detected: That's Lit handles lighting for the human players it samples.` when the handoff is active. [COMET lighting implementation](https://github.com/Chazut/COMET/blob/1.2.0/Client/LocalExposureAdapter.cs)

| Which mod should handle lighting for human players? | Settings |
| --- | --- |
| That's Lit (default) | Keep the defaults. Leave the That's Lit brightness module on and COMET's **General > Light-based detection** on, so AI targets keep COMET's lighting. |
| COMET | This is the COMET author's recommendation. In F12 under **That's Lit**, leave **1. Main > Enable** on and turn **2. Darkness / Brightness > Enable** off. Grass and foliage concealment still work. For Fika, use the same choice on the clients and the AI host or headless instance. |

COMET's author reports no personal raid test of either pairing. The SAIN AI vs AI limits control sight and hearing between bots separately. [COMET 1.2.0 compatibility guide](https://github.com/Chazut/COMET/blob/1.2.0/README.md#known-overlap)

## Recommended Mods & SAIN Notes

- **SAIN (4.5.x)**:
  - Consider bumping your SAIN preset up by 1 tier since That's Lit slows down bot visual confirmation when you use darkness/cover properly.
  - Check SAIN's **Vision Speed** settings for Movement, Elevation, Peripheral Vision, and Pose to avoid double-stacking modifiers if bots feel too blind.
  - Headshot Protection is less necessary due to per-body-part randomness.
- **Loadout / Overhaul Mods** (e.g., Realism, ALP, etc.): Recommended so night-raid bots properly carry NVGs and flashlights.

---

## Building from Source

```powershell
# Build ThatsLit.Core
dotnet build ThatsLit.Core\ThatsLit.Core.csproj -c Release -p:EFTPath="C:\Path\To\SPT"

# Build optional ThatsLit.Sync (requires Fika.Core.dll in $(EFTPath)\BepInEx\plugins\Fika\)
dotnet build ThatsLit.Sync\ThatsLit.Sync.csproj -c Release -p:EFTPath="C:\Path\To\SPT"
```

---

## Credits & License

- **Original Author**: [No3371 / BA](https://github.com/No3371/SPT_ThatsLit)
- **Original Inspiration / Credits**: Solarint (SAIN), DrakiaXYZ (VersionChecker)
- **License**: [MIT License](./LICENSE) (`Copyright (c) 2023 BA`)
