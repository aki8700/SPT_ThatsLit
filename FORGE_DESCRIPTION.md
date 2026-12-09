# That's Lit - Logical AI Vision (Unofficial SPT 4.1.x Port)

> **Unofficial SPT 4.1.x Community Port**
>
> This is an **unofficial community port** of **[That's Lit - Logical AI Vision](https://github.com/No3371/SPT_ThatsLit)** originally created by **No3371 / BA**, updated for **SPT 4.1.x (EFT 0.16.9.5.40743)**, **SAIN 4.5.x**, and optional **Fika 2.4.x / Headless 1.5.x**.
>
> - All credit for the original concept, design, and codebase belongs to **No3371 / BA**.
> - Released under the original repository's **MIT License** (`Copyright (c) 2023 BA`).
> - I reached out to the original author regarding an SPT 4.1 port, and since there has been no reply yet, I am sharing this port so the SPT 4.1.x community can use That's Lit now. If No3371 releases an official SPT 4.1 update or requests this port to be archived/removed, I will gladly comply immediately.
> - The port maintainer handles questions about this build. See the [SPT 4.1 port on Forge](https://sp-mod.com/mod/3450/thats-lit-logical-ai-vision-spt-41-port).

{.is-info}

## Sections {.tabset}

### Overview

**That's Lit** is a Single Player Tarkov mod that tunes bot vision logic so AIs mimic realistic human perception capabilities.

[\[Showcase 1\]](https://streamable.com/rbvo7q) [\[Showcase 2\]](https://streamable.com/n889vs) [\[Showcase 3\]](https://streamable.com/1z135g) [\[Showcase 4\]](https://streamable.com/eco0yr) [\[Showcase 5\]](https://streamable.com/unrili) [\[Showcase 6\]](https://imgur.com/a/ORTSSWO) [\[Showcase 7\]](https://imgur.com/a/ia7FYdS) [\[Showcase 8\]](https://streamable.com/lhdbbs) [\[Showcase 9\]](https://streamable.com/1as7m4) [\[Showcase 10\]](https://streamable.com/00td1z) [\[Showcase 11\]](https://streamable.com/810ese)

Let's define ***unfair***: when your bullet hits or whizzes past a bot, it instantly knows your exact position. Bots can see you perfectly fine in pitch darkness as long as you are inside their vision range, and they don't care how dense the foliage and grasses around you are — while we struggle to spot bots with human eyes.

This is why **That's Lit** exists: **in SPT, we no longer play against human players — bots need to make human-like mistakes just like real players do.**

- **Shadow & Lighting Stealth**: Bots can overlook you when you blend into shadows, or spot you faster when you are lit up by lights. Imagine ratting in Night Factory.
- **Grass & Foliage Concealment**: Traverse fields through dense grasses and bushes without always getting laser-engaged from afar. Imagine proning in Woods.
- **Imperfect Human-Like Reactions**: Randomness is applied to AI vision checks so bots are no longer machines that spot you 100% inside range and 0% outside range — you can sneak at night, duck into trees/bushes to break aim, and not always get shot the millisecond you peek cover.

#### Understanding the HUD Meters

By default, **2 meters** are displayed in the top-left corner so you can learn the mechanics (both can be disabled in the **F12** menu):

1. **Brightness Meter**: Shows how dark (left) or how bright (right) you currently are.
2. **Factor Meter**: Cubed brightness score — gives a rough idea of how strongly AIs are actually affected by your brightness.

These meters are only a general indicator: in-raid, every bot is affected individually based on its position, angle, distance, gear, and line of sight. To immediately feel the effect, load into **Night Factory**, watch the meters as you move between light and shadow, or sit in darkness and watch bots walk past you.

#### Difficulty & Balance Note

That's Lit was designed with **SAIN** and **Realism** in mind. It works standalone without them, though the default experience may feel easier depending on your mod list.

> **Important for Night Raids:** Use a loadout mod (such as Realism, ALP, etc.) that properly equips bots with **NVGs or Flashlights** at night to keep combat balanced. Because That's Lit acts as a post-processor on top of vanilla/other AI mods, try bumping up your SAIN preset before heavily tuning That's Lit's multipliers (though all positive/negative impacts are fully configurable in F12).

{.is-warning}

### How It Works

In short, That's Lit delays (or speeds up) bot reaction time in the way a human eye sees a silhouette yet fails to immediately recognize it. Most modules adjust **`SeenCoef`** — the value controlling how long an AI must keep you in sight before visually confirming you.

#### Lighting, Weather & Seasons
- Time of day, cloudiness, shadows, indoor/outdoor state, and season all affect ambient visibility. **Sunny days make you much more visible than overcast/cloudy days.**
- During the brightest hours of a clear moonlit night, you can be nearly as visible as in daytime; stick to shadows and avoid light sources.
- **Winter raids** apply balance adjustments that make you slightly easier to spot — avoid open snowy ground.

![Lighting example 1](https://imgur.com/iyCbmNa.png)
![Lighting example 2](https://imgur.com/yXk3Wpo.png)

- Being illuminated by **any light source** (flashlights, muzzle flashes, lightning/thunder, lamps) hurts your stealth, especially when lighting flickers or changes suddenly.

#### Active Devices, NVGs & Thermals
- **Flashlights & Lasers**: Leaving a flashlight or laser turned on heavily exposes you (**including IR devices** against bots wearing NVGs). Toggle them wisely.
- **AI NVGs**: Bots wearing NVGs are mostly unaffected by darkness, especially at close range (very dark corners still weaken their NVGs somewhat).
- **AI Thermals**: Bots using thermal optics/goggles are largely unaffected by darkness and spot you faster — **taking stims like SJ9** nullifies this and restores stealth against thermals.

#### Foliage & Bush Ratting
- **Distant Foliage Cover**: Nearby foliage standing between you and an AI lowers detection chance (scales with angle up to 90°; configurable up to 5 sampled bushes in F12 to help against multiple bots from different angles). No effect within 10 m; ramps smoothly up to 100% effectiveness at 110 m (~25% at 50 m).
- **Close-Range Bush Ratting** ([\[Preview\]](https://streamable.com/01r3pb)): Hiding properly inside dense foliage lets AIs overlook you even at close range, similar to live Tarkov. Different bushes and short trees have different pose/height requirements — and you can still be spotted anytime if a bot walks close or turns right toward you.

#### Grasses (Terrain Details)
- Surrounding terrain grasses within **~3.5 m** in the direction of the bot act as real visual cover — you can crawl prone through dense daytime grass to slip past enemies.

![Grass concealment example](https://imgur.com/vIcDGZB.png)

- *Note*: A few rare decorative plants manually placed by BSG ([example](https://imgur.com/a/W6Z2HaF)) are not part of Unity's terrain detail system and cannot be detected. Physical hard cover is always safer than grass or bushes.

#### Elevation, Indoor/Outdoor, Movement & Memory
- **Elevation**: AIs have a chance to overlook players positioned higher up, especially in low poses.
- **Outside vs. Inside**: Bots outdoors have a small chance to miss players inside buildings (does not apply at close range or when looking straight at you).
- **Movement**: Sprinting players are spotted faster (unless very dark); sprinting bots notice off-axis targets slower; stationary bots spot you faster.
- **Distance Bonus & Reset**: Most concealment mechanics are much stronger at long range. Once spotted, you lose the distance bonus until you break line of sight (~1.5 s at 110 m+, longer up close or if actively targeted).
- **Caution System & Memory**: Similar to SAIN personalities, ~10–20% of bots are *cautious* (harder to fool) and ~30–50% are *careless* (easier to fool). Mechanics are heavily nerfed if a bot saw you recently or at the same spot — **keep relocating!**
- **Bosses**: Unaffected by default (optional in F12; Bush Ratting remains disabled against bosses for balance).

#### Additional Fairness Patches
- **Sprint Inertia Aim Delay**: Delays bot aim right after exiting a sprint so they stop instant *head,eyes* shots while sliding out of inertia.
- **Surprise-Attack Back-of-Head Cancel**: When a bot is told it "sees" you while facing away (or during a long-range surprise attack), That's Lit can cancel instant lock-on and instead alert the bot to seek cover from your general direction.
- **Vision Distance Compensation**: Restores reasonable bot vision distance when ambience is bright, when you are lit up in the dark, or when bots wear NVGs/thermals — balancing out SAIN's simple time/weather distance reduction.
- **Blind-Fire Scatter**: Forces bots' aim point to scatter randomly when blind-firing.
- **Optional Reaction Fluctuation**: When the Brightness module is turned off, adds subtle human-like variation to confirmation times (enabled by default).

#### Notes & Compatibility
- AIs still hear you — especially with SAIN, noise will give you away even in pitch darkness.
- Because vision checks happen per body part with added randomness, *head,eyes* deaths tend to occur less frequently as a side effect.
- **That's Lit rarely conflicts with other mods**: it adjusts vision calculation values rather than replacing AI behavior trees.
- **Maps**: The Brightness module is supported on hardcoded maps: **Customs**, **Woods**, **Shoreline**, **Interchange**, **Reserve**, **Lighthouse**, **Streets of Tarkov**, **Ground Zero**, and **Night Factory** (plus optional **Hideout** in Debug settings). Brightness is automatically disabled on **Day Factory**, **The Lab** (bright everywhere, saving FPS), and any unregistered map (such as **The Labyrinth** or custom maps), while other non-brightness modules still operate.

### SPT 4.1 Port & Performance

#### Supported Versions
- **SPT**: `4.1.x` (built for SPT `4.1.6` / EFT `0.16.9.5.40743`; startup-tested on a Fika Headless host)
- **SAIN**: `4.5.x` (optional, recommended; startup-tested with `4.5.1`)
- **COMET**: optional (startup-tested with `1.3.0`; see the COMET tab)
- **Fika / Headless**: Optional Fika `2.4.x` + Fika Headless `1.5.x` via the separate `ThatsLit.Sync` addon (startup-tested with Fika `2.4.6`)

#### What Changed in This SPT 4.1.x Port
- **EFT `0.16.9.5.40743` & SAIN `4.5.x` Compatibility**:
  - Updated `SeenCoefPatch` (corrected speed/time polarity + double precision + `_allPartsVision.HasLineOfSight`), `PartVisionThresholdPatch`, `ExtraVisibleDistancePatch` (prevents SAIN double distance addition + thermal goggle support), `EncounteringPatch` (`AimingManager.CurrentAiming` + visibility clear), and `BlindFirePatch`.
  - Updated terrain grass sampling for EFT 0.16.9 GPU Instancer (`GPUInstancerDetailCell`) and safe `TarkovApplication.Exist` lookup.
  - Added SAIN `4.5.x` `_nextAimingDelay` compatibility. *(The `Interrupt SAIN No Bush` option is removed because SAIN 4.5.x no longer has the component it hooked.)*
  - Disabled upstream SPT 3.10 `UpdateNotifier` checks so no false update warnings appear.
- **Optional Fika `2.4.x` + Headless `1.5.x` Support (`ThatsLit.Sync`)**:
  - Full client-to-host synchronization of **brightness** and **18-bucket directional grass/prone concealment** (`TerrainScorePacket`) over Fika 2.4 LiteNetLib.
  - Headless (`-batchmode`) automatically bypasses GPU camera creation while keeping foliage and synced client brightness/grass scores active for bots.
- **Version numbering**: Releases before 1.416.1 were numbered `1.4100.x`. The current line starts at `1.416.1`, which is a plain SemVer number but lower than `1.4100.5`. Delete the old `ThatsLit.Core.dll` / `ThatsLit.Sync.dll` before upgrading. `1.416.1` is the old `1.4100.5` with the archive layout fixed (it extracts straight into the SPT root, and Fika Sync is a separate archive), and no gameplay change.
- **Stability & Polish**:
  - Optional SAIN and COMET compatibility hooks are isolated in individual exception guards, so a third-party update cannot break plugin load. Startup and lifecycle checks are hardened.
  - Logging goes through a single `"That's Lit"` source without per-log stack-trace overhead, and repeated stopwatch warning toasts are suppressed.
  - F12 descriptions, ordering, and ranges are cleaned up. The duplicate `Bot Look Direction Tweaks` toggle is replaced by `Nearest Bot Steering`, and the missing-Sync notice points to the separate Sync addon download.

#### Performance improvements

**Brightness camera.** If you use That's Lit for lighting, enable **F12 > That's Lit > 2. Darkness / Brightness > Throttle Camera** to reduce camera renders. The default is off. The camera keeps readings from six angles. With throttling on, it reuses those readings between renders. The default cap is 18 renders per second during movement or a change in pose, light, gunfire or shadow. After a sweep, the idle cap ranges from 6 Hz in darkness to 1 Hz in bright light. Adjust the active and idle caps with **Camera Max Rate (Hz)** and **Camera Idle Rate (Hz)**. These rates count individual angles. A full sweep takes six renders.

**Foliage checks.** The port indexes static foliage when needed. If the index finds no candidate within 4 m of the player, That's Lit skips the physics query. Otherwise it runs the usual query. **Foliage Spatial Grid** is on by default. Turn it off if another mod adds or moves foliage colliders during a raid.

The port reuses GPU readback buffers and looks up terrain detail cells directly when sampling grass. It preclassifies grass types and caches foliage names and glass-raycast lookups.

### Installation & Fika

#### Single-Player (Solo SPT 4.1.x)
1. Download **`ThatsLit_1.416.1_SPT4.1.zip`**.
2. Extract the **`BepInEx`** folder directly into your SPT root folder (where `EscapeFromTarkov.exe` lives) using 7-Zip or Bandizip.
   - Verify you have `BepInEx\plugins\ThatsLit\ThatsLit.Core.dll` and the `.thatslitcompat.json` files.
3. Launch the game and press **F12** to confirm **That's Lit** appears in the Configuration Manager.
4. If using the brightness module, enable **Throttle Camera** to limit camera renders. With COMET, choose the lighting settings in the **COMET** tab.

> **Solo players do NOT need the Fika Sync addon.** It is a separate download and is not included in this archive.

{.is-info}

#### Fika Co-op & Local Headless (Optional)
1. Install `BepInEx\plugins\ThatsLit\` (from step 2 above) on **both** all clients and the host / Headless instance.
2. Download the separate **That's Lit Sync** addon (`ThatsLitSync_<version>_Fika2.4.zip`, same version as the main archive) and extract it into your SPT root folder on **both** all clients and the host / Headless instance (so `ThatsLit.Core.dll` and `ThatsLit.Sync.dll` sit side by side in `BepInEx\plugins\ThatsLit\`).
3. On Headless (`-batchmode`), GPU camera rendering is skipped automatically while bots use each client's synced brightness, synced 18-bucket prone grass concealment, and local foliage checks.

#### Custom Gear Compatibility (`*.thatslitcompat.json`)
Custom lights, lasers, NVGs, and thermal optics/goggles from other mods can be registered by dropping any `*.thatslitcompat.json` file anywhere inside `BepInEx\plugins\`. Refer to `default.thatslitcompat.json`, `empty.thatslitcompat.json`, and `That's Lit Compat Guide.md` included in the zip.

> **Known harmless error in 1.416.1:** the BepInEx log shows `Scope: _example_scope template is invalid` at every startup. It comes from a typo in the sample entry of `empty.thatslitcompat.json` and affects nothing else. Ignore it, or delete `empty.thatslitcompat.json` if you do not use it as a template.

{.is-warning}

Night vision and thermal goggles without an entry use the generic vanilla values for their type. Lights, lasers, and night vision or thermal scopes still need an entry. The BepInEx log names each unlisted item once per game session (`No thatslitcompat entry for ...`).

### SAIN

SAIN 4.5.x slows a bot's first sight at night, and That's Lit also delays it from your brightness. That's Lit removes SAIN's night delay for each human player it has brightness for, so darkness is judged once. Bots therefore spot you sooner at night than in earlier versions. If bots now react too fast in the dark, raise **2. Darkness / Brightness > Darkness Impact Offset** (default 0.5, maximum 1) on the machine that hosts the AI. On a headless host, edit `BepInEx\config\bastudio.thatslit.cfg`.

- SAIN's light effects stay: your white light, laser, or IR device still speeds up detection, and so does a bot's own light when you are in its range.
- SAIN still applies its weather modifier, because That's Lit does not model fog or rain. SAIN's night vision distance is unchanged.
- SAIN still applies its night delay to AI targets, to maps without That's Lit brightness, and to human players without it, such as Fika players on a headless AI host without ThatsLit.Sync.

### COMET

For COMET 1.0.0 through 1.3.0, use SPT 4.1.6 and official SAIN 4.5.1. You can keep your custom SAIN preset. [COMET installation guide](https://github.com/Chazut/COMET/blob/1.3.0/README.md)

COMET adjusts how quickly bots first spot a target in shadow. That's Lit adjusts how quickly bots see a human player. That's Lit detects COMET and skips COMET's lighting adjustment for each human player whose brightness That's Lit samples, so darkness delays first detection only once. COMET still applies its lighting to AI targets and to human players without That's Lit brightness, such as Fika players on a headless AI host without ThatsLit.Sync. The BepInEx log shows `COMET detected: That's Lit handles lighting for the human players it samples.` when the handoff is active. [COMET lighting implementation](https://github.com/Chazut/COMET/blob/1.3.0/Client/LocalExposureAdapter.cs)

| Which mod should handle lighting for human players? | Settings |
| --- | --- |
| That's Lit (default) | Keep the defaults. Leave the That's Lit brightness module on and COMET's **General > Light-based detection** on, so AI targets keep COMET's lighting. |
| COMET | This is the COMET author's recommendation. In F12 under **That's Lit**, leave **1. Main > Enable** on and turn **2. Darkness / Brightness > Enable** off. Grass and foliage concealment still work. For Fika, use the same choice on the clients and the AI host or headless instance. |

COMET's author reports no personal raid test of either pairing. The SAIN AI vs AI limits control sight and hearing between bots separately. [COMET 1.3.0 compatibility guide](https://github.com/Chazut/COMET/blob/1.3.0/README.md#known-overlap)

### Compatibility

Status of other mods with That's Lit `1.416.1`. "Startup-tested" means the mod loaded together with That's Lit on a Fika Headless host (SPT 4.1.6) with no errors in the BepInEx log. It is not a raid test. Mods in the last group were not tested at all.

| Status | Mods |
| --- | --- |
| Handled in code | **SAIN 4.5.x** (night delay handoff), **COMET** (lighting handoff), **Fika 2.4.x / Headless** (via the Sync addon). See their tabs. |
| Startup-tested together | ORBIT 3.5.0, ODT Engine Fixes 0.26.1, BotTraversal 2.0.0, DrakiaXYZ Waypoints and BigBrain, SAINPersonalityMixer, MoreBots, Skills Extended, Progressive Bot System (server side) |
| Can change what the brightness camera measures (not tested) | Lighting and graphics mods (ShadowFlickerFix, AmandsGraphics, HollywoodFX), time and weather changers (SamSWAT Time and Weather Changer), NVG scope or goggle brightness mods (NVGSightDimmer), culling mods (PerfectCulling), and custom maps with their own lighting (Manimal maps). Realism (client side) was not part of the startup test either. |

If bots seem too blind or too sharp after adding a mod from the last row, compare with that mod disabled and adjust **2. Darkness / Brightness > Darkness Impact Offset**. Reports are welcome on the [GitHub repository](https://github.com/aki8700/SPT_ThatsLit/issues).

Mods that change which bots spawn or what gear they carry (Progressive Bot System, Realism) matter at night: bots need NVGs or lights for night raids to stay balanced.

### Recommended Mods & SAIN

#### SAIN (4.5.x) Tuning Tips
- **Try one tier harder**: Because That's Lit slows bot recognition when you use darkness and concealment well, raising your SAIN preset by a tier (e.g., *I Like Pain* or *Death Wish*) gives a very rewarding PvP-like feel. **SAIN decides how dangerous bots are when they clearly see you; That's Lit decides how humanly blind they become when you use cover and shadows.**
- **Night Visibility Tuning**: Because That's Lit replaces SAIN's night sight delay for human players it samples, adjust **That's Lit > 2. Darkness / Brightness > Darkness Impact Offset** (default `0.5`, range `0`–`1`) on the AI host rather than SAIN's `Night Vision Modifier` — lower it if bots feel too blind at night, or raise it if bots react too fast in the dark. (SAIN's `Night Vision Modifier` only affects AI targets and maps or players without That's Lit brightness.)
- **Not Looking At Bot**: SAIN nerfs bots when you aren't facing them; consider adjusting or disabling this if stacking with That's Lit feels too forgiving.

![SAIN Not Looking At Bot](https://i.imgur.com/CnscljG.jpeg)

- **Vision Speed Modifiers**:
  - **Movement**: Pick either SAIN's or That's Lit's movement modifier — stacking both can over-buff/over-nerf sprinting visibility.
  - **Elevation**: Usually fine with both enabled; tweak if high-ground stealth feels too strong.
  - **Peripheral Vision & Pose**: Both work alongside That's Lit (That's Lit applies them per-mechanic rather than globally); tune down in SAIN if bots seem unaware in peripheral view or too slow to spot crouched/prone players.

![SAIN Movement](https://i.imgur.com/RjKIxTu.jpeg)
![SAIN Elevation](https://i.imgur.com/ED6FFhz.jpeg)
![SAIN Peripheral Vision](https://i.imgur.com/zhgljRQ.jpeg)
![SAIN Pose](https://i.imgur.com/Z3KkF0r.jpeg)

- **Headshot Protection**: Less necessary with That's Lit thanks to per-body-part recognition randomness.

#### Other Great Pairings & Visual Mod Notes
- **Night Loadout Mods (Realism, ALP, etc.)**: Strongly recommended so bots spawn with proper NVGs and flashlights in night raids. *(Do not stack multiple loadout mods together.)*
- **Spawn / AI Behavior Mods (Questing Bots, Looting Bots, SWAG+DONUTS / ORBIT)**: Pair naturally with That's Lit for lively, unpredictable raids.
- **Visual Overhaul / Reshade Mods**: Mods or Reshade presets that artificially brighten dark scenes only change what *you* see, not the underlying lighting the camera measures — which can make bots seem unreasonably blind in areas that look bright on your monitor. Mods that disable terrain grass rendering (like GrassCutter) work cleanly since no grass data is reported.

### Credits & Fun Facts

#### Original Author's Fun Facts (by No3371)
- What we see on screen is heavily post-processed — raw Unity cameras observe a much darker, paler scene than the player's eyes do.
- In Tarkov, the first-person player character literally has **no thorax** (you are just a running pair of arms and legs), so lights hitting only the chest can't be observed directly.
- No3371 started learning EFT modding by downloading Solarint's SAIN, stripping it down to understand BepInEx and Tarkov's AI internals, and building That's Lit from there.

#### Credits & License
- **Original Author & Mod**: [No3371 / BA (`No3371/SPT_ThatsLit`)](https://github.com/No3371/SPT_ThatsLit)
- **Original Credits**: Solarint (SAIN), DrakiaXYZ (VersionChecker)
- **SPT 4.1.x Port Source Code**: [aki8700/SPT_ThatsLit](https://github.com/aki8700/SPT_ThatsLit)
- **License**: **MIT License** (`Copyright (c) 2023 BA`)

{.endtabset}
