# That's Lit - Logical AI Vision (Unofficial SPT 5.0.0 Port)

> **Unofficial SPT 5.0.0 Community Port**
>
> This is an **unofficial community port** of **[That's Lit - Logical AI Vision](https://github.com/No3371/SPT_ThatsLit)** by **No3371 / BA**, updated for **SPT 5.0.0 (EFT 1.3.5.1.48982, BepInEx 6 IL2CPP / .NET 10)**, **SAIN 4.6.x**, and optional **Fika 3.0.x / Headless 2.0.x**.
>
> - All credit for the original concept, design, and codebase belongs to **No3371 / BA**.
> - Distributed under the original repository's **MIT License** (`Copyright (c) 2023 BA`).
> - I reached out to the original author regarding an SPT 4.1 port. While waiting for a reply, I am sharing this port so the SPT 4.1.x community can use That's Lit now. If No3371 releases an official SPT 4.1 update or asks for this port to be archived or removed, I will comply immediately.
> - The port maintainer handles questions about this build. See the [SPT 4.1 port on Forge](https://sp-mod.com/mod/3450/thats-lit-logical-ai-vision-spt-41-port).

{.is-info}

## Sections {.tabset}

### Overview

**That's Lit** tunes AI bot vision so bots react to **human players** more like real players do. AI vs. AI detection is unaffected.

[\[Showcase 1\]](https://streamable.com/rbvo7q) [\[Showcase 2\]](https://streamable.com/n889vs) [\[Showcase 3\]](https://streamable.com/1z135g) [\[Showcase 4\]](https://streamable.com/eco0yr) [\[Showcase 5\]](https://streamable.com/unrili) [\[Showcase 6\]](https://imgur.com/a/ORTSSWO) [\[Showcase 7\]](https://imgur.com/a/ia7FYdS) [\[Showcase 8\]](https://streamable.com/lhdbbs) [\[Showcase 9\]](https://streamable.com/1as7m4) [\[Showcase 10\]](https://streamable.com/00td1z) [\[Showcase 11\]](https://streamable.com/810ese)

In vanilla Tarkov, bots see through pitch darkness inside their vision range and ignore dense grass and bushes around you. When a bullet hits or passes near them, they can lock onto your position right away.

**That's Lit** changes how bots visually confirm human players:

- **Shadow and lighting stealth**: Bots take longer to spot you in darkness and spot you faster under bright lights, muzzle flashes, or active flashlights.
- **Grass and foliage concealment**: Dense terrain grass and nearby bushes or trees reduce detection chance, especially at range or when you crouch or go prone.
- **Human-like recognition and surprise delays**: Per-part sight checks, simulated gaze focus, and first-encounter delays prevent instant lock-ons when bots face away, sprint, or catch only a partial silhouette.

#### Performance Note (Especially with Fika)

That's Lit has a reputation for being heavy, but with **Fika** (especially on a **Fika client** or **Fika Headless** setup), client FPS drop is very low:

- **Bot vision stays off your game client**: When a Fika host or Headless instance runs the bots, That's Lit's bot vision checks run there rather than on your client, while Headless skips GPU camera rendering automatically.
- **Only your own player is sampled**: Each Fika client runs the brightness camera and grass sampling only for the local player and syncs compact scores through `ThatsLit.Sync`. Remote players use proxy scores instead of local cameras or terrain sampling.
- **Built-in port optimizations**: **Foliage Spatial Grid** (on by default), reused GPU readback buffers, and optional **2. Darkness / Brightness > Throttle Camera** keep client sampling overhead low. See the **SPT 4.1 Port & Performance** tab for details.

#### Understanding the HUD

Under **F12 > That's Lit > 6. Info**, five HUD elements are enabled by default (plus **InfoOffset** and **Info Font Size Override** for layout):

1. **Lighting Info**: Displays two bars. The top bar shows your brightness score (`-1` dark on the left to `+1` bright on the right). The bottom bar shows the cubed brightness factor (`score^3`), which stays near flat between `-0.3` and `+0.3` and scales strongly at high brightness or deep darkness.
2. **Equipment Info**: Displays active visible and IR lights or lasers on your current weapon and headwear versus your holstered or slung weapons (`V ◆◇ IR ◆◇ / ...`). Hidden when no light or laser is active.
3. **Foliage Info**: Displays the `FOLIAGE` bar when you stand near detected bushes or trees.
4. **Terrain Info**: Displays the `TERRAIN` bar when surrounding grass gives concealment, switching between prone and upright scoring based on your pose.
5. **Weather Info**: Displays a `CLEAR` or `CLOUDY` indicator while the brightness module is active.

These indicators are local hints only. In a raid, each bot evaluates your angle, distance, pose, line of sight, and optics individually. To test the brightness system quickly, load into **Night Factory**, move between shadows and lights, and watch the meters shift.

#### Difficulty and Balance Note

That's Lit is tuned around **SAIN** and gear loadout mods. It works standalone, though default settings can feel forgiving depending on your mod list.

> **Important for Night Raids:** Use a loadout mod (such as Realism or ALP) that equips bots with **NVGs or flashlights** at night so combat stays balanced. Because That's Lit post-processes vision on top of vanilla or AI mods, try raising your SAIN preset first before heavily changing That's Lit's multipliers in F12.

{.is-warning}

### How It Works

#### Core Vision Pipeline

In EFT `0.16.9`, That's Lit hooks `EnemyInfo.GetVisibilityChangeSpeedK` to adjust how long a bot must keep you in line of sight before spotting you. It converts the base visibility speed to seconds, applies active stealth or exposure modifiers, and converts the result back to speed. A companion hook on `EnemyPartVision.UpdateVisibility` keeps per-body-part sight thresholds isolated per part.

All final changes obey two global limits:

- Speed-ups never cut sight time below **50%** of the original value.
- **5. Tweaks > Final Impact Scale (Slower)**, **Final Impact Scale (Faster)**, and **Final Offset** scale or shift every final adjustment.

#### Lighting, Weather, and Seasons

- **6-angle observer camera**: A dedicated camera (default `64x64` via **7. Performance > Resolution Level**, range `32x32` to `128x128`) renders only your player model from six angles and combines the readings so a single lit side stands out.
- **Ambient and weather model**: Combines pixel brightness with per-map ambient curves driven by time of day, cloudiness, sun and moon shadow raycasts (ignoring glass), overhead cover, bunkers, Interchange parking or Ground Zero basement adjustments, and winter snow. Sunny days make you much easier to spot than overcast days, and bright moonlight can still expose you in the open.
- **Winter raids**: Winter snow raises outdoor ambient brightness and halves the night-grass darkness bonus, so avoid open snowy ground.
- **Sudden light changes and contrast**: Sharp increases in brightness over 1 to 3 seconds (flashlights, muzzle flashes, lightning) and high side-to-side contrast in darkness increase visibility.
- **Close-range fallback**: Within 1 to 11 m, especially while moving fast, darkness stealth is reduced so bots do not stay blind at point-blank range. Tune overall strength with **2. Darkness / Brightness > Darkness Impact Offset** and **Brightness Impact Offset** (both default `0.5`, range `0` to `1`).

![Lighting example 1](https://imgur.com/iyCbmNa.png)
![Lighting example 2](https://imgur.com/yXk3Wpo.png)

#### Active Devices, NVGs, and Thermals

- **Flashlights and lasers**: Enabled by **9. Balance > Equipment Check** (default on). Active visible lights and lasers on your current weapon, headwear, and (at lower weight) slung or holstered weapons increase visibility and weaken grass, foliage, and darkness stealth.
- **Direct flashlight reaction**: With **5. Tweaks > Extra Flashlight Reaction** (default on), shining a visible light within 7.5° directly at a bot (up to 40 m, with at least 3 upper body parts visible) cuts its sight time by up to 75%. Shining a light elsewhere within 15 m can also speed up the nearest bot.
- **IR devices**: IR flashlights and IR lasers expose you to bots actively using **NVGs** (goggles or NVG scopes).
- **AI NVGs**: Bots using NVG goggles or scopes nullify most darkness within the optic's field of view, though extreme darkness (`score < -0.65` and `< -0.85`) still weakens their NVGs slightly.
- **AI Thermals**: Bots using thermal goggles or scopes (within effective distance and field of view) ignore darkness, terrain grass, and bush ratting and treat your brightness as high (`0.7`). Taking a stimulator with the `BodyTemperature` buff (such as **SJ9**) drops that thermal brightness bonus back to `0`.
- **Optic zoom**: Bots without goggles periodically simulate looking through mounted scopes, scaling effective distance by the optic's zoom inside the scope's field of view.

#### Foliage and Bush Ratting

- **Distant foliage cover** (**4. Grasses & Foliage > Enable Foliage**, default on): Samples static foliage colliders within **4 m** every ~0.45 s while moving and checks up to **7. Performance > Foliage Samples** (default `1`, max `5`) objects between you and each bot (up to 90° off the line to the bot). It has no effect within **10 m** and ramps quadratically to 100% at **110 m** (16% at 50 m). Scaled by **Foliage Impact Scale**, stronger in low poses and darkness, and halved when a bot looks straight at you.
- **Close-range bush ratting** (**4. Grasses & Foliage > Enable Bush Ratting**, default on; [Preview](https://streamable.com/01r3pb)): Lets nearby bots overlook you inside supported dense bushes, hedges, ferns, and short trees when they have not recently seen you nearby (unseen, moved more than 30 to 50 m from your last seen position, or unseen for 150 to 300 s and moved more than 10 to 20 m). Pose and distance rules vary by foliage type. Slightly weaker in winter, halved against followers, raiders, rogues, snipers, or active lights, and **always disabled against bosses**.

#### Grasses (Terrain Details)

- **Directional 5x5 grass sampling** (**4. Grasses & Foliage > Enable Grasses**, default on): Reads a **5x5 grid** of GPU Instancer terrain detail cells around your feet (including across terrain tile boundaries) into **18 directional and angle buckets**, so only grass in the direction of the checking bot counts.
- **Pose and slope rules**: Strongest when **prone**. Lying head-up or feet-down on a slope facing a bot reduces prone cover. Crouched and standing grass cover is weaker within 11 m and when a bot looks down at you. Weakened by active lights or lasers, ignored by thermals, and up to 1.5x stronger at 110 m+.

![Grass concealment example](https://imgur.com/vIcDGZB.png)

- *Note*: Rare decorative plants placed manually by BSG ([example](https://imgur.com/a/W6Z2HaF)) are not part of Unity's terrain detail system and cannot be sampled. Solid hard cover is always safer than grass or bushes.

#### Position, Movement, Partial Visibility, and Bot Behavior

- **Elevation and anti-sniper**: Bots looking upward (> 15°) can overlook players in low poses. To prevent rooftop cheese, an anti-sniper check can cap sight time to 1 s when you are outdoors more than 5 m above a stationary bot (within 250 m, within 15° horizontally) with open sky overhead.
- **Outside vs. inside**: Bots outdoors take longer to spot a player who has been inside a building for at least 1 s without an active visible light.
- **Movement** (**5. Tweaks > Movement Impact**, default on): Sprinting bots take up to ~33% longer to spot off-axis targets (30° to 75°). Stationary bots spot up to ~20% faster. Moving or sprinting players are spotted up to ~20% faster unless prone or in extreme darkness (`score < -0.7`).
- **Body parts recognition** (**5. Tweaks > Body Parts Recognition**, default on): Exposing fewer body parts delays recognition, especially off-axis and beyond 10 m.
- **Simulated free look** (**5. Tweaks > Bot Simulated Free Look**, default on): When a bot has not seen its goal enemy for more than 2 s, it shifts a virtual gaze focus across its forward arc (narrowed when aiming or wearing goggles).
- **Distance reset and combat continuity**: Once a bot spots you, distance concealment resets until you break line of sight (~1.6 s at 110 m+, ~8.3 s at 50 m, ~9.6 s at 10 m; up to ~3x longer if you stay near your last seen spot). Stealth delays are also suppressed for ~0.2 s right after being seen, and reduced if you fire straight at the bot or use a mounted weapon.
- **Caution and bot tiers**: Bots are assigned fixed caution tiers by ID (`Id % 10`): **20%** cautious (harder to fool), **30%** standard, and **50%** careless (easier to fool). Followers, Raiders, Rogues, Scav Snipers, and Cultist Warriors receive half-strength stealth effects. **Bosses** are excluded by default (**9. Balance > Include Bosses** enables half-strength vision effects without bush ratting). **9. Balance > PMC Only Mode** limits the mod to PMC bots.

#### Additional Fairness Patches

- **Encountering Patch** (**3. Encountering Patch > Enable**, default on): When a non-boss bot first "sees" you while facing away (70° to 100°+ beyond 3.5 m) or during a long-range surprise attack (10 to 110 m), That's Lit can cancel instant lock-on and send a vague danger point (2 to 50 m radius) instead. It also adds a brief aim delay (`_nextAimingDelay`, reset cleanly after `CalcTimeShoot` with SAIN 4.5.x) and a chance to miss the first shot when a bot acquires you unexpectedly or while sprinting.
- **Nearest Bot Steering** (**5. Tweaks > Nearest Bot Steering**, default on): Lets the nearest non-sprinting bot occasionally glance sideways, or turn toward you at close range (< 5 m) after recently seeing you or noticing your flashlight beam hit a nearby surface (< 20 m).
- **Vision Distance Compensation** (**2. Darkness / Brightness > Extra Vision Distance Scale**, default `1`): Extends sensor distance (reduced by fog, while respecting SAIN vision-cone rejections) for thermals, NVGs in darkness (up to +100 m), bright daytime ambience, and lit players in darkness. Set to `0` if you play without SAIN and want vanilla spotting ranges.
- **Blind-Fire Scatter** (**9. Balance > Force Blind Fire Scatter**, default on): Scatters bot blind-fire aim points (`0.35 m` at 3 m up to `5 m` at 200 m, capped at 45% of distance).
- **Alternative Reaction Fluctuation** (**5. Tweaks > Alternative Reaction Fluctuation**, default on): Adds subtle caution-based variance to sight time when the Brightness module is disabled or unsupported on the map.

#### Maps and Limitations

- **Supported brightness maps**: **Customs**, **Woods**, **Shoreline**, **Interchange**, **Reserve**, **Lighthouse**, **Streets of Tarkov**, **Ground Zero**, and **Night Factory** (each toggleable in **2. Darkness / Brightness**), plus optional **8. Debug > Hideout**.
- **Auto-disabled maps**: Brightness is automatically disabled on **Day Factory**, **The Lab**, and any unregistered or custom map (such as **The Labyrinth**). Foliage and terrain grass checks are also disabled on Factory, The Lab, and Hideout. Non-brightness modules still run on unregistered maps.
- **Sound is unchanged**: Bots still hear footsteps, gunfire, and reloads normally.

### SPT 5.0 Port & Performance

#### Supported Versions

- **SPT**: `5.0.x` (`5.0.0` / `5.0.1`, built for SPT `5.0.0` / EFT `1.3.5.1.48982`, BepInEx 6 IL2CPP / `.NET 10`)
- **SAIN**: `4.6.x` (optional, recommended)
- **Fika / Headless**: Optional Fika `3.0.x` + Fika Headless `2.0.x` via the separate `ThatsLit.Sync` addon

#### What Changed in This SPT 5.0.0 Port

- **BepInEx 6 IL2CPP & `.NET 10` migration**:
  - Migrated `ThatsLit.Core` and `ThatsLit.Sync` to `BasePlugin` + `SPTushonka.Reflection`, registered `ThatsLitGameworld` / `ThatsLitPlayer` / behaviour hosts via `ClassInjector`, and updated type checks, equality checks, and container traversal for IL2CPP.
  - Moved `ExtraVisibleDistancePatch` to `EnemyPartVision.CalculatePartVisibility` (`[PatchPrefix]` with per-frame caching and flash guard), moved `BlindFirePatch` to `BotAimingData.CheckDistAndRecalc`, and updated `InitiateShotMonitor` to read `__instance?._player`.
  - Replaced stripped `AsyncGPUReadback.Request` overloads with the surviving native `CommandBuffer::Internal_RequestAsyncReadback_6_Injected` icall (resolved via `IL2CPP.il2cpp_resolve_icall` and dispatched via `Graphics.ExecuteCommandBuffer`), and replaced `CountPixelsJob : IJob` with direct managed pixel counting over `ReadOnlySpan<Color32>` from `req.GetDataRaw(0)`.
  - Replaced `Newtonsoft.Json` compatibility parsing with `System.Text.Json`.
  - Replaced `ConditionalWeakTable<BotAimingData, ...>` caches with bounded `IntPtr`-keyed dictionaries cleared on raid end.
- **Optional Fika `3.0.x` and Headless `2.0.x` Sync (`ThatsLit.Sync`)**:
  - Syncs client **brightness** and **18-bucket directional grass concealment (prone and non-prone)** (`TerrainScorePacket`) over Fika 3.0 LiteNetLib with rate-limiting, cached network manager references, and pointer-safe sender verification.
  - Headless (`-batchmode`) skips GPU camera creation automatically while keeping foliage checks and synced client scores active for bots.
- **Packaging and version numbering**:
  - Releases before `1.416.1` were numbered `1.4100.x`. The current line starts at `1.416.1` (a SemVer number lower than `1.4100.5`), so delete old `ThatsLit.Core.dll` and `ThatsLit.Sync.dll` files before upgrading.
  - `1.416.1` matches `1.4100.5` in gameplay, with a fixed archive layout that extracts straight into the SPT root and ships Fika Sync as a separate addon zip.
- **Stability and F12 cleanup**:
  - Unified logging under `"That's Lit"`, tightened F12 labels and ranges, replaced the duplicate `Bot Look Direction Tweaks` toggle with `Nearest Bot Steering`, and pointed the missing-Sync notice to the separate Sync download.

#### Performance improvements

**Brightness camera.** If you use That's Lit for lighting, enable **F12 > That's Lit > 2. Darkness / Brightness > Throttle Camera** to reduce camera renders. The default is off. The camera keeps readings from six angles. With throttling on, it reuses those readings between renders. The default cap is 18 renders per second during movement or a change in pose, light, gunfire or shadow. After a sweep, the idle cap ranges from 6 Hz in darkness to 1 Hz in bright light. Adjust the active and idle caps with **Camera Max Rate (Hz)** and **Camera Idle Rate (Hz)**. These rates count individual angles. A full sweep takes six renders. (Default **7. Performance > Resolution Level** is `2`, or `64x64`.)

**Foliage checks.** The port indexes static foliage when needed. If the index finds no candidate within 4 m of the player, That's Lit skips the physics query. Otherwise it runs the usual query. **Foliage Spatial Grid** is on by default. Turn it off if another mod adds or moves foliage colliders during a raid.

The port reuses GPU readback buffers and looks up terrain detail cells directly when sampling grass. It preclassifies grass types and caches foliage names and glass-raycast lookups.

### Installation & Fika

#### Single-Player (Solo SPT 5.0.0)
1. Download **`ThatsLit_1.500.2_SPT5.0.zip`**.
2. Extract the **`BepInEx`** folder directly into your SPT root folder (where `EscapeFromTarkov.exe` lives) using 7-Zip or Bandizip.
   - Verify you have `BepInEx\plugins\ThatsLit\ThatsLit.Core.dll` and the `.thatslitcompat.json` files.
3. Launch the game and press **F12** to confirm **That's Lit** appears in the Configuration Manager.
4. If using the brightness module, enable **2. Darkness / Brightness > Throttle Camera** to limit camera renders. With COMET, choose the lighting settings in the **COMET** tab.

> **Solo players do NOT need the Fika Sync addon.** It is a separate download and is not included in this archive.

{.is-info}

#### Fika Co-op & Local Headless (Optional)
1. Install `BepInEx\plugins\ThatsLit\` (from step 2 above) on all clients and on the host or Headless instance.
2. Download the separate **That's Lit Sync** addon (`ThatsLitSync_<version>_Fika3.0.zip`, same version as the main archive) and extract it into your SPT root folder on all clients and on the host or Headless instance (so `ThatsLit.Core.dll` and `ThatsLit.Sync.dll` sit side by side in `BepInEx\plugins\ThatsLit\`).
3. On Headless (`-batchmode`), GPU camera rendering is skipped automatically while bots use each client's synced brightness, synced 18-bucket directional grass concealment (prone and non-prone), and local foliage checks.

#### Custom Gear Compatibility (`*.thatslitcompat.json`)
Custom lights, lasers, NVGs, and thermal optics/goggles from other mods can be registered by dropping any `*.thatslitcompat.json` file anywhere inside `BepInEx\plugins\`. Refer to `default.thatslitcompat.json`, `empty.thatslitcompat.json`, and `That's Lit Compat Guide.md` included in the zip.

> **Known harmless error in 1.416.1:** the BepInEx log shows `Scope: _example_scope template is invalid` at every startup. It comes from a typo in the sample entry of `empty.thatslitcompat.json` and affects nothing else. Ignore it, or delete `empty.thatslitcompat.json` if you do not use it as a template.

{.is-warning}

Night vision and thermal goggles without an entry use the generic vanilla values for their type. Lights, lasers, and night vision or thermal scopes still need an entry. The BepInEx log names each unlisted item once per game session (`No thatslitcompat entry for ...`).

### SAIN

SAIN 4.5.x slows a bot's first sight at night, and That's Lit also delays it from your brightness. That's Lit removes SAIN's night delay for each human player it has brightness for, so darkness is judged once. Bots therefore spot you sooner at night than in earlier versions. If bots now react too fast in the dark, raise **2. Darkness / Brightness > Darkness Impact Offset** (default 0.5, maximum 1) on the machine that hosts the AI. On a headless host, edit `BepInEx\config\bastudio.thatslit.cfg`.

- SAIN's light effects stay: your white light, laser, or IR device still speeds up detection, and so does a bot's own light when you are in its range.
- SAIN still applies its weather modifier, because That's Lit does not model fog or rain in its brightness score (fog only scales down distance compensation). This handoff leaves SAIN's night vision distance reduction intact, while That's Lit separately compensates distance for bright scenes, active lights, NVGs, and thermals via **2. Darkness / Brightness > Extra Vision Distance Scale**.
- SAIN still applies its night delay to AI targets, to maps without That's Lit brightness, and to human players without it, such as Fika players on a headless AI host without ThatsLit.Sync.

### COMET

For COMET 1.0.0 through 1.3.0, use SPT 4.1.6 and official SAIN 4.5.1. You can keep your custom SAIN preset. [COMET installation guide](https://github.com/Chazut/COMET/blob/1.3.0/README.md)

COMET adjusts how quickly bots first spot a target in shadow. That's Lit adjusts how quickly bots see a human player. That's Lit detects COMET and skips COMET's lighting adjustment for each human player whose brightness That's Lit samples, so darkness delays first detection only once. COMET still applies its lighting to AI targets and to human players without That's Lit brightness, such as Fika players on a headless AI host without ThatsLit.Sync. The BepInEx log shows `COMET detected: That's Lit handles lighting for the human players it samples. COMET keeps lighting for AI targets.` when the handoff is active. [COMET lighting implementation](https://github.com/Chazut/COMET/blob/1.3.0/Client/LocalExposureAdapter.cs)

| Which mod should handle lighting for human players? | Settings |
| --- | --- |
| That's Lit (default) | Keep the defaults. Leave the That's Lit brightness module on and COMET's **General > Light-based detection** on, so AI targets keep COMET's lighting. |
| COMET | This is the COMET author's recommendation. In F12 under **That's Lit**, leave **1. Main > Enable** on and turn **2. Darkness / Brightness > Enable** off. Grass and foliage concealment still work. For Fika, use the same choice on the clients and the AI host or headless instance. |

COMET's author reports no personal raid test of either pairing. The SAIN AI vs AI limits control sight and hearing between bots separately. [COMET 1.3.0 compatibility guide](https://github.com/Chazut/COMET/blob/1.3.0/README.md#known-overlap)

### Compatibility

Status of other mods with That's Lit `1.416.1`. The port maintainer played raids on SPT 4.1.6 with Fika Headless with all of the mods below installed together and found no problems.

| Status | Mods |
| --- | --- |
| Handled in code | **SAIN 4.5.x** (night delay handoff), **COMET** (lighting handoff), **Fika 2.4.x / Headless** (via the Sync addon). See their tabs. |
| Played together in raids, no issues found | ORBIT 3.5.0, ODT Engine Fixes 0.26.1, BotTraversal 2.0.0, DrakiaXYZ Waypoints and BigBrain, SAINPersonalityMixer, MoreBots, Skills Extended, Progressive Bot System, Realism, ShadowFlickerFix, AmandsGraphics, HollywoodFX, SamSWAT Time and Weather Changer, NVGSightDimmer, PerfectCulling, Manimal maps |

Lighting, graphics, weather, culling, and custom map mods can change what the brightness camera measures. If bots seem too blind or too sharp with such a mod, compare with that mod disabled and adjust **2. Darkness / Brightness > Darkness Impact Offset**. Reports are welcome on the [GitHub repository](https://github.com/aki8700/SPT_ThatsLit/issues).

Mods that change which bots spawn or what gear they carry (Progressive Bot System, Realism) matter at night: bots need NVGs or lights for night raids to stay balanced.

### Recommended Mods & SAIN

#### SAIN (4.5.x) Tuning Tips

- **Raise your SAIN preset by one tier**: Because That's Lit slows bot recognition when you use shadow and cover, stepping up your SAIN preset (for example, to *I Like Pain* or *Death Wish*) keeps gunfights sharp. SAIN sets how lethal bots are once they see you; That's Lit sets how humanly blind they are while you hide.
- **Night visibility**: Because That's Lit replaces SAIN's night sight delay for human players it samples (see the **SAIN** tab), tune **2. Darkness / Brightness > Darkness Impact Offset** (default `0.5`, range `0` to `1`) on the AI host instead of SAIN's `Night Vision Modifier`. SAIN's `Night Vision Modifier` only affects AI targets and players or maps without That's Lit brightness.
- **Vision distance**: **2. Darkness / Brightness > Extra Vision Distance Scale** (default `1`) compensates for SAIN's time and weather distance reductions when you are lit or bots use NVGs or thermals. Set it to `0` if you run without SAIN.
- **Not Looking At Bot**: SAIN slows bots when you face away from them. Lower or disable it in SAIN if stacking with That's Lit feels too forgiving.

![SAIN Not Looking At Bot](https://i.imgur.com/CnscljG.jpeg)

- **Vision Speed Modifiers**:
  - **Movement**: Prefer either SAIN's movement modifier or **5. Tweaks > Movement Impact** so sprinting penalties do not double-stack. Note that disabling **Movement Impact** in That's Lit also turns off its sprinting-bot and stationary-bot modifiers.
  - **Elevation**: Works alongside SAIN. Lower SAIN's elevation modifier if high-ground stealth feels too strong.
  - **Peripheral Vision and Pose**: Both stack safely with That's Lit (which applies angle and pose per mechanic). Tune them down in SAIN if bots seem too slow to spot crouched or prone players in peripheral view.

![SAIN Movement](https://i.imgur.com/RjKIxTu.jpeg)
![SAIN Elevation](https://i.imgur.com/ED6FFhz.jpeg)
![SAIN Peripheral Vision](https://i.imgur.com/zhgljRQ.jpeg)
![SAIN Pose](https://i.imgur.com/Z3KkF0r.jpeg)

- **Headshot Protection**: Less needed with That's Lit because per-body-part checks add natural variation.

#### Other Pairings and Visual Mod Notes

- **Night loadout mods (Realism, ALP)**: Recommended so bots carry NVGs and flashlights in night raids. Do not stack multiple loadout mods together.
- **Spawn and AI behavior mods (Questing Bots, Looting Bots, SWAG+DONUTS / ORBIT)**: Pair cleanly with That's Lit for varied raids.
- **Visual overhauls, Reshade, and grass mods**: Post-processing or Reshade presets that brighten dark areas change what you see on screen, not the raw scene the observer camera measures, so bots can seem too blind in areas that look bright to you. Mods that remove terrain grass rendering (like GrassCutter) work cleanly because no grass data is reported. See the **Compatibility** tab for raid-tested mods.

### Credits & Fun Facts

#### Original Author's Fun Facts (by No3371)

- What we see on screen is heavily post-processed. Raw Unity cameras observe a much darker, paler scene than the player's eyes do.
- In Tarkov, the first-person player character has **no thorax** (only arms and legs), so lights hitting only the chest cannot be observed directly.
- No3371 started learning EFT modding by downloading Solarint's SAIN, stripping it down to understand BepInEx and Tarkov's AI internals, and building That's Lit from there.

#### Credits & License

- **Original Author & Mod**: [No3371 / BA (`No3371/SPT_ThatsLit`)](https://github.com/No3371/SPT_ThatsLit)
- **Original Credits**: Solarint (SAIN), DrakiaXYZ (VersionChecker)
- **SPT 5.0.0 Port Source Code**: [aki8700/SPT_ThatsLit](https://github.com/aki8700/SPT_ThatsLit)
- **License**: **MIT License** (`Copyright (c) 2023 BA`)

{.endtabset}
