#define DEBUG_DETAILS
using SPT.Reflection.Patching;
using EFT;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Comfort.Common;
using EFT.InventoryLogic;
using EFT.HealthSystem;


namespace ThatsLit
{
    public class SeenCoefPatch : ModulePatch
    {
        private static readonly AccessTools.FieldRef<EnemyInfo, Dictionary<BodyPartType, EnemyPartVision>> _allPartsVisionRef
            = AccessTools.FieldRefAccess<EnemyInfo, Dictionary<BodyPartType, EnemyPartVision>>("_allPartsVision");

        protected override MethodBase GetTargetMethod()
        {
            // EFT 40743: the old seen-coef method (returning "seconds to be seen") is replaced by
            // GetVisibilityChangeSpeedK, which returns a SPEED multiplier K. Time to full visibility is
            // t = 1 / (VISIBILITY_CHANGE_SPEED * K). The pipeline below still works in the seconds domain,
            // so K is converted to seconds on entry and back to K on exit (polarity: more seconds => smaller K).
            return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetVisibilityChangeSpeedK));
        }

        internal static bool TryGetTarget(EnemyInfo info, out ThatsLitPlayer player, out BotImpactType botImpactType)
        {
            player = null;
            botImpactType = BotImpactType.DEFAULT;
            if (info == null || info.Person == null)
                return false;

            var players = Singleton<ThatsLitGameworld>.Instance?.AllThatsLitPlayers;
            if (players == null || !players.TryGetValue(info.Person, out player) || player == null || player.Player == null)
            {
                player = null;
                return false;
            }

            if (!ThatsLitPlugin.EnabledMod.Value
             || (ThatsLitPlugin.FinalImpactScaleDelaying.Value == 0 && ThatsLitPlugin.FinalImpactScaleFastening.Value == 0 && ThatsLitPlugin.FinalOffset.Value == 0f))
            {
                player = null;
                return false;
            }

            WildSpawnType? role = info.Owner?.Profile?.Info?.Settings?.Role;
            if (ThatsLitPlugin.PMCOnlyMode.Value && !Utility.IsPMCSpawnType(role))
            {
                player = null;
                return false;
            }

            WildSpawnType spawnType = role ?? WildSpawnType.assault;
            botImpactType = Utility.GetBotImpactType(spawnType);
            if ((botImpactType == BotImpactType.BOSS && !ThatsLitPlugin.IncludeBosses.Value)
             || Utility.IsExcludedSpawnType(spawnType))
            {
                player = null;
                botImpactType = BotImpactType.DEFAULT;
                return false;
            }

            return true;
        }

        internal static bool AppliesBrightness(EnemyInfo info)
            => info?.Owner?.LookSensor != null
            && info.Person != null
            && ThatsLitPlugin.EnabledLighting.Value
            && TryGetTarget(info, out var player, out _)
            && player.PlayerLitScoreProfile?.HasFreshScore() == true;

        [ThreadStatic] internal static BotOwner _lastThresholdBot;
        [ThreadStatic] internal static int _lastThresholdFrame;
        [ThreadStatic] internal static float _lastThresholdVcs;
        [ThreadStatic] internal static Dictionary<BodyPartType, EnemyPartVision> _lastThresholdParts;

        [PatchPostfix]
        // SAIN's patches are SPT ModulePatches whose Harmony id is the patch class name, so "me.sol.sain" alone never matched.
        [HarmonyAfter("me.sol.sain", "VisionSpeedPatch")]
        public static void PatchPostfix(EnemyInfo __instance, float personalLastSeenTime, Vector3 personalLastSeenPos, float deltaTime, ref float __result)
        {
            // Always clear previous enemy's threshold context so non-That's-Lit enemies (e.g. AI vs AI) in the same frame never inherit it.
            _lastThresholdBot = null;
            _lastThresholdFrame = 0;
            _lastThresholdVcs = 0f;
            _lastThresholdParts = null;

            // Don't use GoalEnemy here because it only change when engaging new enemy (it'll stay indifinitely if not engaged with new enemy)
            // Also they could search without having visual?

            float k0 = __result;
            if (!(k0 > 1e-6f) || float.IsInfinity(k0) || float.IsNaN(k0)) return;
            if (__instance == null || __instance.Person == null) return;
            var owner = __instance.Owner;
            if (owner == null || owner.LookSensor == null) return;

            if (!TryGetTarget(__instance, out ThatsLitPlayer player, out BotImpactType botImpactType))
                return;

            var lookSettings = owner.Settings?.FileSettings?.Look;
            float vcs = lookSettings?.VISIBILITY_CHANGE_SPEED ?? 1f;
            if (!(vcs > 0f) || float.IsInfinity(vcs) || float.IsNaN(vcs)) vcs = 1f;
            double seenSecD = 1.0 / ((double)k0 * (double)vcs);
            if (double.IsNaN(seenSecD) || double.IsInfinity(seenSecD) || seenSecD >= 8888.0) return;
            float seenSec = (float)seenSecD;
            if (seenSec >= 8888f || float.IsNaN(seenSec) || float.IsInfinity(seenSec))
                return;

            var original = seenSec;
            int frameCount = Time.frameCount;
            var debugInfo = player.DebugInfo;

            if (debugInfo != null && ThatsLitPlayer.IsDebugSampleFrame && debugInfo.lastDebugResetFrame != frameCount)
            {
                debugInfo.lastDebugResetFrame = frameCount;
                debugInfo.calcedLastFrame = 0;
                debugInfo.IsBushRatting = false;
            }

            ThatsLitPlugin.swSeenCoef.MaybeResume();
            try
            {
                var eftPlayer = player.Player;
                var botPlayer = owner.GetPlayer;
                var playerParts = eftPlayer.MainParts;
                var botParts = owner.MainParts;
                if (botPlayer == null
                 || playerParts == null || !playerParts.TryGetValue(BodyPartType.body, out var playerBody) || playerBody == null
                 || botParts == null || !botParts.TryGetValue(BodyPartType.head, out var botHead) || botHead == null)
                    return;

                var gameworld = Singleton<ThatsLitGameworld>.Instance;
                float now = Time.time;
                Vector3 playerPos = eftPlayer.Position;
                Vector3 botPos = owner.Position;
                Vector3 botHeadPos = botHead.Position;
                Vector3 enemyLastPosReal = __instance.EnemyLastPositionReal;

                float pVelSqr = eftPlayer.Velocity.sqrMagnitude;
                float pSpeedFactor = pVelSqr <= 1f ? 0f : (pVelSqr >= 25f ? 1f : (Mathf.Sqrt(pVelSqr) - 1f) * 0.25f);

                var caution = ((owner.Id % 10) + 10) % 10; // 0 -> HIGH, 1 -> HIGH-MID, 2,3,4 -> MID, 5,6,7,8,9 -> LOW
                float sinceSeen = __instance.HaveSeen ? Mathf.Max(0f, now - personalLastSeenTime) : 1e6f;
                float lastSeenPosDeltaSqr = (playerPos - enemyLastPosReal).sqrMagnitude;
                float lastSeenPosDelta = lastSeenPosDeltaSqr > 0f ? Mathf.Sqrt(lastSeenPosDeltaSqr) : 0f;

                float deNullification = 0;

                BifacialTransform BotTransform = owner.Transform;
                Vector3 eyeToPlayerBody = playerBody.Position - botHeadPos;

                bool isInPronePose = eftPlayer.IsInPronePose;
                float maxPoseLevel = (eftPlayer.Physical != null && eftPlayer.Physical.MaxPoseLevel > 0f)
                    ? eftPlayer.Physical.MaxPoseLevel
                    : 1f;
                float pPoseFactor = Utility.GetPoseFactor(eftPlayer.PoseLevel, maxPoseLevel, isInPronePose);
                pPoseFactor = Mathf.Max(pPoseFactor, 0.05f);

                float rand1 = UnityEngine.Random.Range(0f, 1f);
                float rand2 = UnityEngine.Random.Range(0f, 1f);
                float rand3 = UnityEngine.Random.Range(0f, 1f);
                float rand4 = UnityEngine.Random.Range(0f, 1f);
                float rand5 = UnityEngine.Random.Range(0f, 1f);

                Player.FirearmController botFC = botPlayer.HandsController as Player.FirearmController;
                Player.FirearmController playerFC = eftPlayer.HandsController as Player.FirearmController;
                Vector3 botVisionDir = botPlayer.LookDirection;
                var visionAngleDelta = Vector3.Angle(botVisionDir, eyeToPlayerBody);
                var visionAngleDelta90Clamped = Mathf.InverseLerp(0, 90f, visionAngleDelta);
                float visionAngleDeltaHorizontal = -1f; // Lazily computed only when NVG/Thermal goggle or Anti-sniper needs it
                // negative if looking down (from higher pos), 0 when looking straight...
                float eyeToPlayerBodyHorizMag = Mathf.Sqrt(eyeToPlayerBody.x * eyeToPlayerBody.x + eyeToPlayerBody.z * eyeToPlayerBody.z);
                var visionAngleDeltaVerticalSigned = Mathf.Atan2(eyeToPlayerBody.y, eyeToPlayerBodyHorizMag) * Mathf.Rad2Deg;
                float visionAngleDeltaToLast = __instance.HaveSeen
                    ? Vector3.Angle(enemyLastPosReal - botHeadPos, eyeToPlayerBody)
                    : 180f;

                float secRepeated = Mathf.Max(lookSettings?.SEC_REPEATED_SEEN ?? 1f, 1e-4f);
                float distRepeated = Mathf.Max((float)(lookSettings?.DIST_REPEATED_SEEN ?? 1.0), 1e-4f);
                var sinceSeenFactorSqr = Mathf.Clamp01(sinceSeen / secRepeated);
                var sinceSeenFactorSqrSlow = Mathf.Clamp01(sinceSeen / (secRepeated * 2f));
                sinceSeenFactorSqr = sinceSeenFactorSqr * sinceSeenFactorSqr;
                sinceSeenFactorSqrSlow = sinceSeenFactorSqrSlow * sinceSeenFactorSqrSlow;
                float seenPosDeltaFactorSqr;
                if (__instance.HaveSeen)
                {
                    seenPosDeltaFactorSqr = Mathf.Clamp01((float)(lastSeenPosDelta / distRepeated / 4f));
                    seenPosDeltaFactorSqr = Mathf.Lerp(seenPosDeltaFactorSqr, 0, Mathf.InverseLerp(45f, 0f, visionAngleDeltaToLast));
                    seenPosDeltaFactorSqr = seenPosDeltaFactorSqr * seenPosDeltaFactorSqr;
                }
                else
                {
                    seenPosDeltaFactorSqr = 1f;
                }

                float notSeenRecentAndNear = Mathf.Clamp01(seenPosDeltaFactorSqr + sinceSeenFactorSqrSlow) + sinceSeenFactorSqr / 3f;

                var dis = eyeToPlayerBody.magnitude;
                float zoomedDis = dis;
                float disFactor = Mathf.InverseLerp(10f, 110f, dis);
                float disFactorSmooth = 0;
                bool inThermalView = false;
                bool inNVGView = false;
                float insideTime = Mathf.Max(0, now - player.lastOutside);

                float facingShotFactor = 0f;
                float sinceLastShot = now - player.lastShotTime;
                if (player.lastShotVector != Vector3.zero && sinceLastShot < 0.5f)
                {
                    float shotAngleDelta = Vector3.Angle(-eyeToPlayerBody, player.lastShotVector); // only needed for a recent shot
                    facingShotFactor = Mathf.InverseLerp(15f, 0f, shotAngleDelta) * Mathf.InverseLerp(0.5f, 0f, sinceLastShot);
                }

                ThatsLitCompat.ScopeTemplate activeScope = null;
                BotNightVisionData nightVision = owner.NightVision;
                ThatsLitCompat.GoggleTemplate activeGoggle = null;
                if (nightVision?.UsingNow == true)
                    activeGoggle = ThatsLitCompat.FindGoggle(nightVision.NightVisionItem);
                if (activeGoggle != null)
                {
                    float botVisionPitch = Mathf.Atan2(botVisionDir.y, Mathf.Sqrt(botVisionDir.x * botVisionDir.x + botVisionDir.z * botVisionDir.z)) * Mathf.Rad2Deg;
                    float goggleVerticalAngleDelta = Mathf.Abs(visionAngleDeltaVerticalSigned - botVisionPitch);
                    visionAngleDeltaHorizontal = Vector2.Angle(new Vector2(botVisionDir.x, botVisionDir.z), new Vector2(eyeToPlayerBody.x, eyeToPlayerBody.z));
                    if (nightVision.NightVisionItem?.Template?.Mask == NightVisionComponent.EMask.Thermal
                     && activeGoggle.thermal != null
                     && activeGoggle.thermal.effectiveDistance > dis)
                    {
                        if (activeGoggle.thermal.verticalFOV > goggleVerticalAngleDelta
                         && activeGoggle.thermal.horizontalFOV > visionAngleDeltaHorizontal)
                        {
                            inThermalView = true;
                        }
                    }
                    else if (nightVision.NightVisionItem?.Template?.Mask != NightVisionComponent.EMask.Thermal
                          && activeGoggle.nightVision != null)
                    {
                        if (activeGoggle.nightVision.verticalFOV > goggleVerticalAngleDelta
                         && activeGoggle.nightVision.horizontalFOV > visionAngleDeltaHorizontal)
                        {
                            inNVGView = true;
                        }
                    }
                }
                else if (Mathf.Sin(now / (1 + 0.1f * caution) + (botPos.x + botPos.z) % 2f) > 0.5f) // Fake ADS, because bots don't really aim around for looking out
                {
                    EFT.InventoryLogic.SightComponent sightMod = botPlayer.ProceduralWeaponAnimation?.CurrentAimingMod;
                    if (sightMod != null)
                        activeScope = ThatsLitCompat.FindScope(sightMod);
                    if (activeScope != null) {
                        float currentZoom = sightMod.GetCurrentOpticZoom();
                        if (!(currentZoom > 0f) || float.IsInfinity(currentZoom)) currentZoom = 1f;

                        if (visionAngleDelta <= 60f / currentZoom) // In scope fov
                        {
                            disFactor = Mathf.InverseLerp(10, 110f, dis / currentZoom);
                            zoomedDis /= currentZoom;
                            if (activeScope?.thermal != null  && dis <= activeScope.thermal.effectiveDistance)
                            {
                                inThermalView = true;
                            }
                            else if (activeScope?.nightVision != null)
                                inNVGView = true;
                        }
                    }
                }

                if (inThermalView && eftPlayer.ActiveHealthController?.HasStimulatorBuff(EStimulatorBuffType.BodyTemperature) == true)
                {
                    inThermalView = false;
                }

                if (disFactor > 0)
                {
                    // var disFactorLong = Mathf.Clamp01((dis - 10) / 300f);
                    // To scale down various sneaking bonus
                    // The bigger the distance the bigger it is, capped to 110m
                    disFactorSmooth = (disFactor + disFactor * disFactor) * 0.5f; // 0.25df => 0.156dfs / 0.5df => 0.325dfs / 0.75df => 0.656dfs
                    disFactor = disFactor * disFactor; // A slow accelerating curve, 110m => 1, 10m => 0, 50m => 0.16
                                                       // The disFactor is to scale up effectiveness of various mechanics by distance
                                                       // Once player is seen, it should be suppressed unless the player is out fo visual for sometime, to prevent interrupting long range fight
                    float t = sinceSeen / (8f * (1.2f - disFactor)) / (0.33f + 0.67f * seenPosDeltaFactorSqr * sinceSeenFactorSqr);
                    disFactor = Mathf.Lerp(0, disFactor, t); // Takes 1.6 seconds out of visual for the disFactor to reset for AIs at 110m away, 9.6s for 10m, 8.32s for 50m, if it's targeting the player, 3x the time
                                                                                                                              // disFactorLong = Mathf.Lerp(0, disFactorLong, sinceSeen / (8f * (1.2f - disFactorLong)) / (isGoalEnemy ? 0.33f : 1f)); // Takes 1.6 seconds out of visual for the disFactor to reset for AIs at 110m away, 9.6s for 10m, 8.32s for 50m, if it's targeting the player, 3x the time
                    disFactorSmooth = Mathf.Lerp(0, disFactorSmooth, t);
                }

                var canSeeLight = player.LightAndLaserState.VisibleLight;
                if (!canSeeLight && inNVGView && player.LightAndLaserState.IRLight) canSeeLight = true;
                var canSeeLaser = player.LightAndLaserState.VisibleLaser;
                if (!canSeeLaser && inNVGView && player.LightAndLaserState.IRLaser) canSeeLaser = true;
                if (visionAngleDelta > 110) canSeeLight = false;
                if (visionAngleDelta > 85) canSeeLaser = false;

                var lastNearest = player.lastNearest;
                bool nearestAI = ReferenceEquals(lastNearest, owner);
                if (!nearestAI)
                {
                    float currentBotDistanceSqr = (playerPos - botPos).sqrMagnitude;
                    if (lastNearest == null || lastNearest.IsDead || !lastNearest.isActiveAndEnabled
                     || (playerPos - lastNearest.Position).sqrMagnitude > currentBotDistanceSqr)
                    {
                        player.lastNearest = owner;
                        nearestAI = true;
                        if (debugInfo != null)
                            debugInfo.lastNearest = Mathf.Sqrt(currentBotDistanceSqr);
                    }
                }
                bool shouldLogSeenCoef = debugInfo != null && nearestAI
                    && (!__instance.IsVisible || frameCount % ThatsLitPlayer.DEBUG_INTERVAL == ThatsLitPlayer.DEBUG_INTERVAL - 1);
                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcFrom = original;
                }

                // ======
                // Overhead overlooking
                // ======
                // Overlook close enemies at higher attitude and in low pose
                if (!canSeeLight)
                {
                    var overheadChance = Mathf.InverseLerp(15f, 90f, visionAngleDeltaVerticalSigned);
                    overheadChance *= overheadChance;
                    overheadChance = overheadChance / Mathf.Clamp(pPoseFactor, 0.2f, 1f);
                    overheadChance *= notSeenRecentAndNear;
                    overheadChance *= Mathf.Clamp01(1f - pSpeedFactor * 2f);
                    overheadChance *= 1 + disFactor;

                    switch (caution)
                    {
                        case 0:
                            overheadChance /= 2f;
                            break;
                        case 1:
                            overheadChance /= 1.4f;
                            break;
                        case 2:
                            overheadChance /= 1.15f;
                            break;
                        case 3:
                        case 4:
                        case 5:
                            break;
                        case 6:
                        case 7:
                        case 8:
                        case 9:
                            overheadChance *= 1.2f;
                            break;
                    }

                    if (rand1 < Mathf.Clamp(overheadChance, 0, 0.995f))
                    {
                        seenSec += rand5 * 0.1f;
                        seenSec *= 10 + rand2 * 100;
                    }
                }
                // ======
                // Inside overlooking
                // ======
                if (!canSeeLight)
                {
                    bool botIsInside = owner.AIData?.IsInside == true;
                    bool playerIsInside = eftPlayer.AIData?.IsInside == true;
                    if (!botIsInside && playerIsInside && insideTime >= 1)
                    {
                        var insideImpact = dis * Mathf.Clamp01(visionAngleDeltaVerticalSigned / 40f) * Mathf.Clamp01(visionAngleDelta / 60f) * (0.3f * seenPosDeltaFactorSqr + 0.7f * sinceSeenFactorSqr); // 50m -> 2.5/25 (BEST ANGLE), 10m -> 0.5/5
                        seenSec *= 1 + insideImpact * (0.75f + rand3 * 0.05f * caution);
                    }
                }

                // ======
                // Global random overlooking
                // ======
                float globalOverlookChance = 0.01f / pPoseFactor;
                globalOverlookChance *= 1 + (6f + 0.5f * caution) * Mathf.InverseLerp(10f, 110f, zoomedDis) * notSeenRecentAndNear; // linear
                if (canSeeLight)
                    globalOverlookChance /= 2f - Mathf.InverseLerp(10f, 110f, dis);
                // 110m unseen => 200% (Prone), 22% (Crouch), 10% (Stand) !1 CHECK
                // 40m unseen => 74% (Prone), 8.14% (Crouch)
                // 20m unseen => 38% (Prone), 4.18%% (Crouch)
                // 10m unseen => 20% (Prone), 2.2% (Crouch)

                globalOverlookChance *= 0.35f + 0.65f * Mathf.InverseLerp(5f, 90f, visionAngleDelta);
                if (debugInfo != null && nearestAI)
                {
                    debugInfo.lastGlobalOverlookChance = globalOverlookChance;
                    debugInfo.nearestOffset = eyeToPlayerBody;
                }
                globalOverlookChance *= botImpactType != BotImpactType.DEFAULT? 0.5f : 1f;
                if (rand5 < globalOverlookChance)
                {
                    seenSec *= 10 + rand1 * 10; // Instead of set it to flat 8888, so if the player has been in the vision for quite some time, this don't block
                }

                bool hasFreshLitScore = player.PlayerLitScoreProfile?.HasFreshScore() == true;
                float score, factor;

                if (!ThatsLitPlugin.EnabledLighting.Value || !hasFreshLitScore)
                {
                    score = factor = 0;
                }
                else if (inThermalView)
                {
                    score = factor = 0.7f;
                }
                else
                {
                    score = player.PlayerLitScoreProfile.frame0.multiFrameLitScore; // -1 ~ 1

                    if (score < 0 && inNVGView)
                    {
                        float fluctuation = 1f + (rand2 - 0.5f) * 0.2f;
                        if (activeGoggle?.nightVision != null)
                        {
                            if (score < -0.85f)
                            {
                                score *= 1f - Mathf.Clamp01(activeGoggle.nightVision.nullificationExtremeDark * fluctuation); // It's really dark, slightly scale down
                            }
                            else if (score < -0.65f)
                                score *= 1f - Mathf.Clamp01(activeGoggle.nightVision.nullificationDarker * fluctuation); // It's quite dark, scale down
                            else if (score < 0)
                                score *= 1f - Mathf.Clamp01(activeGoggle.nightVision.nullification); // It's not really that dark, scale down massively
                        }
                        else if (activeScope?.nightVision != null)
                        {
                            if (score < -0.85f)
                                score *= 1f - Mathf.Clamp01(activeScope.nightVision.nullificationExtremeDark * fluctuation); // It's really dark, slightly scale down
                            else if (score < -0.65f)
                                score *= 1f - Mathf.Clamp01(activeScope.nightVision.nullificationDarker * fluctuation); // It's quite dark, scale down
                            else if (score < 0)
                                score *= 1f - Mathf.Clamp01(activeScope.nightVision.nullification); // It's not really that dark, scale down massively
                        }
                    }

                    if (inNVGView) // IR lights are not accounted in the score, process the score for each bot here
                    {
                        float compensation = 0f;
                        var lightState = player.LightAndLaserState;
                        if (lightState.IRLight)     compensation = Mathf.Max(compensation, Mathf.Clamp(0.4f - score, 0, 2) * lightState.deviceStateCache.irLight);
                        if (lightState.IRLaser)     compensation = Mathf.Max(compensation, Mathf.Clamp(0.2f - score, 0, 2) * lightState.deviceStateCache.irLaser);
                        if (lightState.IRLightSub)  compensation = Mathf.Max(compensation, Mathf.Clamp(0f - score, 0, 2) * lightState.deviceStateCacheSub.irLight);
                        if (lightState.IRLaserSub)  compensation = Mathf.Max(compensation, Mathf.Clamp(0f - score, 0, 2) * lightState.deviceStateCacheSub.irLaser);
                        score += compensation * Mathf.InverseLerp(0f, -1f, score);
                    }

                    factor = score * score * score; // -1 ~ 1 (POWER == 3), the graph is basically flat when the score is between ~0.3 and 0.3

                    if (factor < 0)
                        factor *= 1 + disFactor * Mathf.Clamp01(1.2f - pPoseFactor) * (canSeeLight ? 0.2f : 1f) * (canSeeLaser ? 0.9f : 1f); // Darkness will be far more effective from afar
                    else if (factor > 0)
                        factor /= 1 + Mathf.InverseLerp(10f, 100f, dis); // Highlight will be less effective from afar, 0.5x at 100m
                }

                if (debugInfo != null)
                {
                    if (shouldLogSeenCoef)
                    {
                        debugInfo.lastScore = score;
                        debugInfo.lastCalcTo0 = seenSec;
                        debugInfo.lastFactor1 = factor;
                    }
                    if (nearestAI)
                        debugInfo.nearestCaution = caution;
                }

                float foliageImpactScale = ThatsLitPlugin.FoliageImpactScale.Value;
                var playerFoliage = player.Foliage;
                if (disFactor > 0f && foliageImpactScale > 0f && playerFoliage?.Foliage != null && playerFoliage.FoliageCount > 0 && playerFoliage.FoliageScore > 0f)
                {
                    var foliageArr = playerFoliage.Foliage;
                    int foliageSampleCount = Math.Min(Math.Min(ThatsLitPlugin.FoliageSamples.Value, playerFoliage.FoliageCount), foliageArr.Length);
                    Vector2 bestMatchFoliageDir = Vector2.zero;
                    float bestMatchCos = -2f;
                    bool foundFoliage = false;
                    float toBotX = -eyeToPlayerBody.x;
                    float toBotZ = -eyeToPlayerBody.z;
                    bool toBotNonZero = eyeToPlayerBodyHorizMag > 1e-7f;
                    float toBotDirX = toBotNonZero ? toBotX / eyeToPlayerBodyHorizMag : 0f;
                    float toBotDirZ = toBotNonZero ? toBotZ / eyeToPlayerBodyHorizMag : 0f;
                    for (int i = 0; i < foliageSampleCount; i++)
                    {
                        var f = foliageArr[i];
                        if (f == default) break;
                        float fDirSqr = f.dir.x * f.dir.x + f.dir.y * f.dir.y;
                        float cos = (!toBotNonZero || fDirSqr < 1e-15f)
                            ? 1f
                            : (toBotDirX * f.dir.x + toBotDirZ * f.dir.y) / Mathf.Sqrt(fDirSqr);
                        if (cos > bestMatchCos)
                        {
                            bestMatchCos = cos;
                            bestMatchFoliageDir = f.dir;
                            foundFoliage = true;
                        }
                    }
                    var foliageImpact = playerFoliage.FoliageScore;
                    foliageImpact *= 1 + Mathf.InverseLerp(0f, -1f, factor);
                    if (foundFoliage && bestMatchFoliageDir != Vector2.zero)
                    {
                        if (bestMatchCos <= 0f)
                        {
                            foliageImpact = 0f;
                        }
                        else
                        {
                            float bestMatchDeg = Mathf.Acos(Mathf.Clamp(bestMatchCos, -1f, 1f)) * Mathf.Rad2Deg;
                            foliageImpact *= Mathf.InverseLerp(90f, 0f, bestMatchDeg);
                        }
                    }
                    // Maybe randomly lose vision for foliages
                    float foliageBlindChance = Mathf.Clamp01(
                                                    disFactor // Mainly works for far away enemies
                                                    * foliageImpact
                                                    * foliageImpactScale
                                                    * Mathf.Clamp01(2f - pPoseFactor)); // Lower chance for higher poses
                    // 60m, standing, fs0.5 => 0.125 / 110m => 0.5
                    foliageBlindChance *= 0.5f + 0.5f * visionAngleDelta90Clamped; // 50% effective when looking straight at the player
                    if (UnityEngine.Random.Range(0f, 1.01f) < foliageBlindChance) // Among bushes, from afar, always at least 5% to be uneffective
                    {
                        seenSec += rand2;
                        seenSec *= 1 + disFactor + rand4 * (5f + caution);
                    }
                }

                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo1 = seenSec;
                }
                // CBQ Factors =====
                // The closer it is, the higher the factors
                var cqb6mTo1m = Mathf.InverseLerp(5f, 0f, dis - 1f); // 6+ -> 0, 1f -> 1
                var cqb16mTo1m = Mathf.InverseLerp(15f, 0f, dis - 1f); // 16+ -> 0, 1f -> 1                                                               // Fix for blind bots who are already touching us

                var cqb11mTo1mSquared = Mathf.InverseLerp(10f, 0, dis - 1f); // 11 -> 1
                cqb11mTo1mSquared *= cqb11mTo1mSquared; // 6m -> 25%, 1m -> 100%

                // Scale down cqb factors for AIs facing away
                // not scaled down when ~15deg
                float cqbAngleScale = Mathf.InverseLerp(100f, 15f, visionAngleDelta);
                cqb6mTo1m *= cqbAngleScale;
                cqb16mTo1m *= cqbAngleScale;
                cqb11mTo1mSquared *= cqbAngleScale;

                var xyFacingFactor = 0f;
                var layingVerticaltInVisionFactor = 0f;
                var detailScore = 0f;
                var detailScoreRaw = 0f;
                if (!inThermalView && player.TerrainDetails != null && gameworld != null)
                {
                    var terrainScore = gameworld.CalculateDetailScore(player.TerrainDetails, -eyeToPlayerBody, dis, visionAngleDeltaVerticalSigned);
                    if (terrainScore.prone > 0.1f || terrainScore.regular > 0.1f)
                    {
                        if (isInPronePose) // Handles cases where the player is laying on slopes and being very visible even with grasses
                        {
                            if (playerParts.TryGetValue(BodyPartType.leftLeg, out var playerLeftLeg) && playerLeftLeg != null
                             && playerParts.TryGetValue(BodyPartType.rightLeg, out var playerRightLeg) && playerRightLeg != null
                             && playerParts.TryGetValue(BodyPartType.head, out var playerHead) && playerHead != null)
                            {
                                Vector3 playerLegPos = (playerLeftLeg.Position + playerRightLeg.Position) / 2f;
                                var playerLegToHead = playerHead.Position - playerLegPos;
                                var playerLegToHeadFlattened = new Vector2(playerLegToHead.x, playerLegToHead.z);
                                var playerLegToBotEye = botHeadPos - playerLegPos;
                                var playerLegToBotEyeFlatted = new Vector2(playerLegToBotEye.x, playerLegToBotEye.z);
                                var facingAngleDelta = Vector2.Angle(playerLegToHeadFlattened, playerLegToBotEyeFlatted); // Close to 90 when the player is facing right or left in the vision
                                if (facingAngleDelta >= 90) xyFacingFactor = (180f - facingAngleDelta) / 90f;
                                else if (facingAngleDelta <= 90) xyFacingFactor = (facingAngleDelta) / 90f;
#if DEBUG_DETAILS
                                if (debugInfo != null && nearestAI) debugInfo.lastRotateAngle = facingAngleDelta;
#endif
                                xyFacingFactor = 1f - xyFacingFactor; // 0 ~ 1

                                // Calculate how flat it is in the vision
                                var normal = Vector3.Cross(BotTransform.up, -playerLegToBotEye);
                                var playerLegToHeadAlongVision = Vector3.ProjectOnPlane(playerLegToHead, normal);
                                layingVerticaltInVisionFactor = Vector3.SignedAngle(playerLegToBotEye, playerLegToHeadAlongVision, normal); // When the angle is 90, it means the player looks straight up in the vision, vice versa for -90.
#if DEBUG_DETAILS
                                if (debugInfo != null && nearestAI)
                                {
                                    if (layingVerticaltInVisionFactor >= 90f) debugInfo.lastTiltAngle = (180f - layingVerticaltInVisionFactor);
                                    else if (layingVerticaltInVisionFactor <= 0)  debugInfo.lastTiltAngle = layingVerticaltInVisionFactor;
                                }
#endif

                                if (layingVerticaltInVisionFactor >= 90f) layingVerticaltInVisionFactor = (180f - layingVerticaltInVisionFactor) / 15f; // the player is laying head up feet down in the vision...   "-> /"
                                else if (layingVerticaltInVisionFactor <= 0 && layingVerticaltInVisionFactor >= -90f) layingVerticaltInVisionFactor = layingVerticaltInVisionFactor / -15f; // "-> /"
                                else layingVerticaltInVisionFactor = 0; // other cases grasses should take effect

                                detailScore = terrainScore.prone * Mathf.Clamp01(1f - layingVerticaltInVisionFactor * xyFacingFactor);
                            }
                            else
                            {
                                detailScore = terrainScore.prone;
                            }
                        }
                        else
                        {
                            detailScore = Utility.GetPoseWeightedRegularTerrainScore(pPoseFactor, terrainScore);
                            detailScore *= (1f - cqb11mTo1mSquared) * Mathf.InverseLerp(-25f, 5, visionAngleDeltaVerticalSigned); // nerf when high pose or < 10m or looking down
                        }

                        detailScore = Mathf.Min(detailScore, 2.5f - pPoseFactor); // Cap extreme grasses for high poses

                        detailScoreRaw = detailScore;
                        detailScore *= 1f + disFactor / 2f; // At 110m+, 1.5x effective
                        if (canSeeLight) detailScore /= 2f - disFactor; // Flashlights impact less from afar
                        if (canSeeLaser) detailScore *= 0.8f + 0.2f * disFactor; // Flashlights impact less from afar

                        switch (caution)
                        {
                            case 0:
                                detailScore /= 1.5f;
                                detailScore *= 1f - cqb16mTo1m * Mathf.Clamp01((5f - visionAngleDeltaVerticalSigned) / 30f); // nerf starting from looking 5deg up to down (scaled by down to -25deg) and scaled by dis 15 ~ 0
                                break;
                            case 1:
                                detailScore /= 1.25f;
                                detailScore *= 1f - cqb16mTo1m * Mathf.Clamp01((5f - visionAngleDeltaVerticalSigned) / 40f); // nerf starting from looking 5deg up to down (scaled by down to -40deg) and scaled by dis 15 ~ 0
                                break;
                            case 2:
                            case 3:
                            case 4:
                                detailScore *= 1f - cqb11mTo1mSquared * Mathf.Clamp01((5f - visionAngleDeltaVerticalSigned) / 40f);
                                break;
                            case 5:
                            case 6:
                            case 7:
                            case 8:
                            case 9:
                                detailScore *= 1.2f;
                                detailScore *= 1f - cqb6mTo1m * Mathf.Clamp01((5f - visionAngleDeltaVerticalSigned) / 50f); // nerf starting from looking 5deg up to down (scaled by down to -50deg) and scaled by dis 5 ~ 0
                                break;
                        }

                        // Applying terrain detail stealth
                        // 0.1% chance does not work (very low because bots can track after spotting)
                        if (UnityEngine.Random.Range(0f, 1.001f) < Mathf.Clamp01(detailScore))
                        {
                            float detailImpact;
                            detailImpact = 19f * Mathf.Clamp01(notSeenRecentAndNear + 0.25f * Mathf.Clamp01(detailScore - 1f)) * (0.05f + disFactorSmooth); // The closer it is the more the player need to move to gain bonus from grasses, if has been seen;

                            // After spotted, the palyer could be tracked and lose all detail impact
                            // If the score is extra high and is proning, gives a change to get away  (the score is not capped to 1 even when crouching)
                            if (detailScore > 1 && isInPronePose)
                            {
                                detailImpact += (2f + rand5 * 3f) * (1f - disFactorSmooth) * (2f - visionAngleDelta90Clamped);
                                deNullification = 0.5f;
                            }
                            seenSec *= 1 + detailImpact;

                            if (debugInfo != null && nearestAI)
                            {
                                debugInfo.lastTriggeredDetailCoverDirNearest = -eyeToPlayerBody;
                            }
                        }
                    }
                    if (debugInfo != null && nearestAI)
                    {
                        debugInfo.lastFinalDetailScoreNearest = detailScore;
                        debugInfo.lastDisFactorNearest = disFactor;
                    }
                }

                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo2 = seenSec;
                }
                // BUSH RAT ----------------------------------------------------------------------------------------------------------------
                /// Overlook when the bot has no idea the player is nearby and the player is sitting inside a bush
                FoliageInfo? nearestOpt = playerFoliage?.Nearest;
                if (ThatsLitPlugin.EnabledBushRatting.Value
                 && !inThermalView && nearestOpt.HasValue && botImpactType != BotImpactType.BOSS
                 && (!__instance.HaveSeen || lastSeenPosDelta > 30f + rand1 * 20f || sinceSeen > 150f + 150f*rand3 && lastSeenPosDelta > 10f + 10f*rand2))
                {
                    float angleFactor = 0, foliageDisFactor = 0, poseScale = 0, enemyDisFactor = 0, yDeltaFactor = 1;
                    bool bushRat = true;

                    FoliageInfo nearestFoliage = nearestOpt.Value;
                    switch (nearestFoliage.name)
                    {
                        case "filbert_big01":
                            angleFactor             = 1; // works even if looking right at
                            foliageDisFactor        = Mathf.InverseLerp(1.5f, 0.8f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 2.5f, dis);
                            poseScale               = Mathf.InverseLerp(1f, 0.45f, pPoseFactor);
                            yDeltaFactor            = Mathf.InverseLerp(-60f, 0f, visionAngleDeltaVerticalSigned);
                            break;
                        case "filbert_big02":
                            angleFactor             = 0.4f + 0.6f * Mathf.InverseLerp(0, 20, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.6f, 0.1f, nearestFoliage.dis); // 0.3 -> 100%, 0.55 -> 0%
                            enemyDisFactor          = Mathf.InverseLerp(0, 10f, dis);
                            poseScale               = isInPronePose ? 0.7f : 1f; //
                            break;
                        case "filbert_big03":
                            angleFactor             = 0.4f + 0.6f * Mathf.InverseLerp(0, 30, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.45f, 0.2f, nearestFoliage.dis); // 0.3 -> 100%, 0.55 -> 0%
                            enemyDisFactor          = Mathf.InverseLerp(0, 15f, dis);
                            poseScale               = isInPronePose ? 0 : 0.1f + 0.9f * Mathf.InverseLerp(0.45f, 1f, pPoseFactor); // standing is better with this tall one
                            break;
                        case "filbert_01":
                            angleFactor             = 1;
                            foliageDisFactor        = Mathf.InverseLerp(0.6f, 0.25f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 12f, dis); // 100% at 2.5m+
                            poseScale               = Mathf.InverseLerp(0.75f, 0.3f, pPoseFactor);
                            break;
                        case "filbert_small01":
                            angleFactor             = 0.2f + 0.8f * Mathf.InverseLerp(0f, 35f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.3f, 0.15f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 10f, dis);
                            poseScale               = !isInPronePose && pPoseFactor <= 0.46f ? 1f : 0;
                            break;
                        case "filbert_small02":
                            angleFactor             = 0.2f + 0.8f * Mathf.InverseLerp(0f, 25f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.3f, 0.15f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 8f, dis);
                            poseScale               = !isInPronePose && pPoseFactor <= 0.46f ? 1f : 0;
                            break;
                        case "filbert_small03":
                            angleFactor             = 0.2f + 0.8f * Mathf.InverseLerp(0f, 40f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(1f, 0.25f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 10f, dis);
                            poseScale               = !isInPronePose && pPoseFactor <= 0.46f ? 1f : 0;
                            break;
                        case "filbert_dry03":
                            angleFactor             = 0.4f + 0.6f * Mathf.InverseLerp(0f, 30f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.8f, 0.5f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 30f, dis);
                            poseScale               = isInPronePose ? 0 : 0.1f + Mathf.InverseLerp(0.45f, 1f, pPoseFactor) * 0.9f;
                            break;
                        case "fibert_hedge01":
                            angleFactor             = Mathf.InverseLerp(0f, 40f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.2f, 0.1f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.Clamp01(dis / 30f);
                            poseScale               = !isInPronePose && pPoseFactor <= 0.46f ? 1f : 0; // Too narrow for proning
                            break;
                        case "fibert_hedge02":
                            angleFactor             = 0.2f + 0.8f * Mathf.InverseLerp(0f, 40f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.3f, 0.1f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 20f, dis);
                            poseScale               = !isInPronePose && pPoseFactor <= 0.46f ? 1f : 0; // Too narrow for proning
                            break;
                        case "privet_hedge":
                        case "privet_hedge_2":
                            angleFactor             = Mathf.InverseLerp(30f, 90f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(1f, 0f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 50f, dis);
                            poseScale               = isInPronePose ? 1f : 0f; // Prone only
                            break;
                        case "bush_dry01":
                            angleFactor             = 0.2f + 0.8f * Mathf.InverseLerp(0f, 35f, visionAngleDelta);
                            foliageDisFactor        = Mathf.InverseLerp(0.3f, 0.15f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 25f, dis);
                            poseScale               = !isInPronePose && pPoseFactor <= 0.46f ? 1f : 0;
                            break;
                        case "bush_dry02":
                            angleFactor             = 1;
                            foliageDisFactor        = Mathf.InverseLerp(1.5f, 1f, nearestFoliage.dis);
                            enemyDisFactor          = Mathf.InverseLerp(0f, 15f, dis);
                            poseScale               = Mathf.InverseLerp(0.55f, 0.45f, pPoseFactor);
                            yDeltaFactor            = Mathf.InverseLerp(60f, 0f, -visionAngleDeltaVerticalSigned); // +60deg => 1, -60deg (looking down) => 0 (this flat bush is not effective against AIs up high)
                            break;
                        case "bush_dry03":
                            angleFactor = 0.4f + 0.6f * Mathf.Clamp01(visionAngleDelta / 20f);
                            foliageDisFactor = 1f - Mathf.Clamp01((nearestFoliage.dis - 0.5f) / 0.3f); // 0.3 -> 100%, 0.55 -> 0%
                            enemyDisFactor = Mathf.Clamp01(dis / 20f);
                            poseScale = isInPronePose ? 0.6f : 1 - Mathf.Clamp01((pPoseFactor - 0.45f) / 0.55f); // 100% at crouch
                            break;
                        case "tree02":
                            yDeltaFactor = 0.7f + 0.5f * Mathf.Clamp01((-visionAngleDeltaVerticalSigned - 10) / 40f); // bonus against bots up high
                            angleFactor = 0.2f + 0.8f * Mathf.Clamp01(visionAngleDelta / 45f); // 0deg -> 0, 75 deg -> 1
                            foliageDisFactor = 1f - Mathf.Clamp01((nearestFoliage.dis - 0.5f) / 0.2f); // 0.3 -> 100%, 0.55 -> 0%
                            enemyDisFactor = Mathf.Clamp01(dis * yDeltaFactor / 20f);
                            poseScale = isInPronePose ? 0 : 0.1f + Mathf.InverseLerp(0.45f, 1f, pPoseFactor) * 0.9f; // standing is better with this tall one
                            break;
                        case "pine01":
                            yDeltaFactor = 0.7f + 0.5f * Mathf.Clamp01((-visionAngleDeltaVerticalSigned - 10) / 40f); // bonus against bots up high
                            angleFactor = 0.2f + 0.8f * Mathf.Clamp01(visionAngleDelta / 30f); // 0deg -> 0, 75 deg -> 1
                            foliageDisFactor = Mathf.InverseLerp(1.0f, 0.35f, nearestFoliage.dis);
                            enemyDisFactor = Mathf.InverseLerp(5f, 25f, dis * yDeltaFactor);
                            poseScale = isInPronePose ? 0 : 0.5f + 0.5f * Mathf.InverseLerp(0.45f, 1f, pPoseFactor); // standing is better with this tall one
                            break;
                        case "pine05":
                            angleFactor = 1; // 0deg -> 0, 75 deg -> 1
                            foliageDisFactor = 1f - Mathf.Clamp01((nearestFoliage.dis - 0.5f) / 0.45f); // 0.3 -> 100%, 0.55 -> 0%
                            enemyDisFactor = Mathf.Clamp01(dis / 20f);
                            poseScale = isInPronePose ? 0 : 0.5f + Mathf.InverseLerp(0.45f, 1f, pPoseFactor) * 0.5f; // standing is better with this tall one
                            yDeltaFactor = Mathf.Clamp01((-visionAngleDeltaVerticalSigned - 15) / 45f); // only against bots up high
                            break;
                        case "fern01":
                            angleFactor = 0.2f + 0.8f * Mathf.Clamp01(visionAngleDelta / 25f); // 0deg -> 0, 75 deg -> 1
                            foliageDisFactor = 1f - Mathf.Clamp01((nearestFoliage.dis - 0.1f) / 0.2f); // 0.3 -> 100%, 0.55 -> 0%
                            enemyDisFactor = Mathf.Clamp01(dis / 30f);
                            poseScale = isInPronePose ? 1f : (1f - pPoseFactor) / 5f; // very low
                            break;
                        default:
                            bushRat = false;
                            break;
                    }
                    var bushRatFactor = Mathf.Clamp01(angleFactor * foliageDisFactor * enemyDisFactor * poseScale * yDeltaFactor);
                    if (gameworld != null && gameworld.IsWinter) bushRatFactor /= 1.15f;
                    if (debugInfo != null && nearestAI)
                    {
                        debugInfo.lastBushRat = bushRatFactor;
                    }
                    if (botImpactType == BotImpactType.FOLLOWER || canSeeLight || (canSeeLaser && rand3 < 0.2f))
                        bushRatFactor /= 2f;
                    if (bushRat && bushRatFactor > 0.01f)
                    {
                        if (debugInfo != null && nearestAI)
                            debugInfo.IsBushRatting = bushRat;
                        seenSec = Mathf.Max(seenSec, dis);
                        switch (caution)
                        {
                            case 0:
                            case 1:
                                if (rand2 > 0.01f)
                                    seenSec *= 1 + 4 * bushRatFactor * UnityEngine.Random.Range(0.2f, 0.4f);
                                cqb6mTo1m *= 1f - bushRatFactor * 0.5f;
                                cqb11mTo1mSquared *= 1f - bushRatFactor * 0.5f;
                                break;
                            case 2:
                            case 3:
                            case 4:
                                if (rand3 > 0.005f)
                                    seenSec *= 1 + 8 * bushRatFactor * UnityEngine.Random.Range(0.3f, 0.65f);
                                cqb6mTo1m *= 1f - bushRatFactor * 0.8f;
                                cqb11mTo1mSquared *= 1f - bushRatFactor * 0.8f;
                                break;
                            case 5:
                            case 6:
                            case 7:
                            case 8:
                            case 9:
                                if (rand1 > 0.001f)
                                    seenSec *= 1 + 6 * bushRatFactor * UnityEngine.Random.Range(0.5f, 1.0f);
                                cqb6mTo1m *= 1f - bushRatFactor;
                                cqb11mTo1mSquared *= 1f - bushRatFactor;
                                break;
                        }
                    }
                }
                // BUSH RAT ----------------------------------------------------------------------------------------------------------------

                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo3 = seenSec;
                }

                /// -0.7 -> 0, -0.8 -> 0.33, -0.9 -> 0.66, -1 -> 1
                var extremeDarkFactor = Mathf.InverseLerp(-0.7f, -1f, score);
                extremeDarkFactor *= extremeDarkFactor;

                if (!hasFreshLitScore && ThatsLitPlugin.AlternativeReactionFluctuation.Value)
                {
                    // https://www.desmos.com/calculator/jbghqfxwha
                    float cautionFactor = (caution / 9f - 0.5f) * (0.05f + 0.5f * rand4 * rand4); // -0.5(faster)~0.5(slower) squared curve distribution
                    seenSec += cautionFactor;
                    seenSec *= 1f + cautionFactor / 2f; // Factor in bot class
                    if (seenSec < 0f) seenSec = 0f;
                }
                else if (hasFreshLitScore && ThatsLitPlugin.EnabledLighting.Value && Mathf.Abs(score) >= 0.05f) // Skip works
                {
                    factor = Mathf.Clamp(factor, -0.975f, 0.975f);

                    // Absoulute offset
                    // f-0.1 => -0.005~-0.01, factor: -0.2 => -0.02~-0.04, factor: -0.5 => -0.125~-0.25, factor: -1 => 0 ~ -0.5 (1m), -0.5 ~ -1 (10m)
                    var secondsOffset = -1f * (factor * factor) * Mathf.Sign(factor) * (UnityEngine.Random.Range(0.5f, 1f) - 0.5f * cqb11mTo1mSquared); // 1 => -1x, -1 => 1x
                    secondsOffset += (original * (10f + rand1 * 20f) * (0.1f + 0.9f * sinceSeenFactorSqr * seenPosDeltaFactorSqr) * extremeDarkFactor) / pPoseFactor; // Makes night factory makes sense (filtered by extremeDarkFactor)
                    secondsOffset *= botImpactType == BotImpactType.DEFAULT? 1f : 0.5f;
                    secondsOffset *= secondsOffset > 0 ? ThatsLitPlugin.DarknessImpactScale : ThatsLitPlugin.BrightnessImpactScale;
                    seenSec += secondsOffset;
                    if (seenSec < 0) seenSec = 0;


                    // The scaling here allows the player to stay in the dark without being seen
                    // The reason why scaling is needed is because SeenCoef will change dramatically depends on vision angles
                    // Absolute offset alone won't work for different vision angles
                    if (factor < 0)
                    {
                        float combinedCqb10x5To1 = 0.5f * cqb11mTo1mSquared * (0.7f + 0.3f * rand2 * pPoseFactor);
                        combinedCqb10x5To1 += 0.5f * cqb6mTo1m;
                        combinedCqb10x5To1 *= 0.9f + 0.4f * pSpeedFactor; // Buff bot CQB reaction when the player is moving fast
                        combinedCqb10x5To1 = Mathf.Clamp01(combinedCqb10x5To1);

                        // cqb factors are already scaled down by vision angle

                        var attentionCancelChanceScaleByExDark = 0.2f * rand5 * Mathf.InverseLerp(-0.8f, -1f, score);

                        // === Roll a forced stealth boost ===
                        // negative because factor is negative
                        float forceStealthChance = factor * Mathf.Clamp01(1f - combinedCqb10x5To1);
                        // 60% nullified by bot attention (if not cancelled by extreme darkness)
                        forceStealthChance *= 0.4f + 0.6f * Mathf.Clamp01(notSeenRecentAndNear + attentionCancelChanceScaleByExDark);
                        if (ThatsLitPlugin.DarknessImpactScale > 0f)
                        {
                            if (UnityEngine.Random.Range(-1f, 0f) > forceStealthChance)
                            {
                                seenSec *= 1f + 99f * ThatsLitPlugin.DarknessImpactScale;
                            }
                            else
                            {
                                var scale = factor * factor * 0.5f + 0.5f * Mathf.Abs(factor * factor * factor);
                                scale *= 3f;
                                scale *= ThatsLitPlugin.DarknessImpactScale;
                                scale *= 1f - combinedCqb10x5To1;
                                // -1 => 3
                                // -0.5 => 0.5625
                                // -0.2 => 0.072

                                scale *= 0.7f + 0.3f * notSeenRecentAndNear;
                                seenSec *= 1f + scale;
                            }
                        }

                    }
                    else if (factor > 0)
                    {
                        if (rand5 < factor * factor) seenSec *= Mathf.Max(0.1f, 1f - 0.5f * ThatsLitPlugin.BrightnessImpactScale);
                        else seenSec /= 1f + factor / 4f * ThatsLitPlugin.BrightnessImpactScale;
                    }
                }

                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo4 = seenSec;
                }
                var ownerMover = owner.Mover;
                // Vanilla is multiplying the final SeenCoef with 1E-05
                // Probably to guarantee the continuance of the bot attention
                // However this includes situations that the player has moved at least a bit and the bot is running/facing side/away
                // This part, in a very conservative way, tries to randomly delay the reaction
                if (__instance.HaveSeen
                    && lookSettings != null
                    && sinceSeen < lookSettings.SEC_REPEATED_SEEN
                    && lastSeenPosDeltaSqr < lookSettings.DIST_SQRT_REPEATED_SEEN
                    && seenSec < 0.5f)
                {
                    seenSec += (0.5f - seenSec)
                                * (rand1 * Mathf.Clamp01(visionAngleDelta / 90f)) // Scale-capped by horizontal vision angle delta
                                * (rand3 * Mathf.Clamp01(lastSeenPosDelta / 5f)) // Scale-capped by player position delta to last
                                * (ownerMover?.Sprinting == true ? 1f : 0.75f);
                }

                if (ThatsLitPlugin.EnableMovementImpact.Value)
                {
                    if (ownerMover?.Sprinting == true)
                        seenSec *= 1 + (rand2 / (3f - caution * 0.1f)) * Mathf.InverseLerp(30f, 75f, visionAngleDelta); // When facing away (30~75deg), sprinting bots takes up to 33% longer to spot the player
                    else if (ownerMover != null && !ownerMover.IsMoving)
                    {
                        float delta = seenSec * (rand4 / (5f + caution * 0.1f)); // When not moving, bots takes up to 20% shorter to spot the player
                        seenSec -= delta;
                    }

                    if (pSpeedFactor > 0.01f)
                    {
                        float delta = seenSec * (rand2 / (5f + caution * 0.1f)) * pSpeedFactor * (1f - extremeDarkFactor) * Mathf.Clamp01(pPoseFactor); // When the score is -0.7+, bots takes up to 20% shorter to spot the player according to player movement speed (when not proning);
                        seenSec -= delta;
                    }
                }

                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo5 = seenSec;
                }
                // ===== Visible Parts
                // Simulate the situation where part of a player is seen but the bot failed to recognize it due to the lack of full view
                var visibleParts = 6f; // Starts at 6 in case all parts are not alawys checked
                var upperVisible = 4;
                Dictionary<BodyPartType, EnemyPartVision> allPartsVision = null;
                // The parts' LOS state is from the previous look tick (GetVisibilityChangeSpeedK runs before CalculatePartVisibility).
                // Only read it when a consumer exists: Body Parts Recognition, or the flashlight reaction's upperVisible gate.
                if (ThatsLitPlugin.EnableBodyPartsRecognition.Value
                 || (ThatsLitPlugin.EnableExtraFlashLightReaction.Value && canSeeLight && playerFC != null))
                {
                    allPartsVision = _allPartsVisionRef(__instance);
                    float occludedParts = 0f;
                    int occludedUpper = 0;
                    int partsWithLos = 0;
                    var activeParts = __instance.AllActiveParts;
                    if (allPartsVision != null && activeParts != null)
                    {
                        if ((object)activeParts is List<BodyPartType> activeList)
                        {
                            int count = activeList.Count;
                            for (int i = 0; i < count; i++)
                                AccumulatePartVision(allPartsVision, activeList[i], ref occludedParts, ref occludedUpper, ref partsWithLos);
                        }
                        else if ((object)activeParts is BodyPartType[] activeArray)
                        {
                            for (int i = 0; i < activeArray.Length; i++)
                                AccumulatePartVision(allPartsVision, activeArray[i], ref occludedParts, ref occludedUpper, ref partsWithLos);
                        }
                        else
                        {
                            foreach (BodyPartType partType in activeParts)
                                AccumulatePartVision(allPartsVision, partType, ref occludedParts, ref occludedUpper, ref partsWithLos);
                        }
                    }
                    // No part had LOS on the previous tick => this is the first tick entering LOS and the per-part LOS data
                    // is stale (all false). Don't penalize it as "fully occluded".
                    if (partsWithLos > 0)
                    {
                        visibleParts -= occludedParts;
                        upperVisible -= occludedUpper;
                    }
                }
                if (ThatsLitPlugin.EnableBodyPartsRecognition.Value)
                {
                    var invisiblePartsFactor = Mathf.InverseLerp(6f, 1f, visibleParts);
                    invisiblePartsFactor *= invisiblePartsFactor;
                    if (debugInfo != null && nearestAI)
                    {
                        debugInfo.lastVisiblePartsFactor = invisiblePartsFactor;
                    }
                    invisiblePartsFactor *= Mathf.InverseLerp(0f, 45f - caution, visionAngleDelta) * notSeenRecentAndNear * Mathf.InverseLerp(0f, 10f, zoomedDis);
                    if (botImpactType != BotImpactType.DEFAULT)
                        invisiblePartsFactor /= 2f;
                    seenSec += (0.04f * rand2) * invisiblePartsFactor;
                    seenSec *= 1f + (0.15f + 0.85f * rand1) * invisiblePartsFactor * 9f;
                }

                float lastSeenGoalEnemyTime = now - (owner.Memory?.GoalEnemy?.TimeLastSeen ?? 0f);
                if (ThatsLitPlugin.EnableSimFreeLook.Value && lastSeenGoalEnemyTime > 2f)
                {
                    // Simulated Free Look
                    float sin = 0.75f * Mathf.Sin(now / ((float)(1f + caution))) + 0.25f * Mathf.Sin(now);
                    int focusLUTIndex = (int)((now + sin * 0.5f) / (float)(3f + caution / 5f));
                    focusLUTIndex = ((focusLUTIndex % 61) + 61) % 61;
                    var lutLookup1 = focusLUTs[caution][focusLUTIndex];
                    lutLookup1 += (20f - caution) * sin;
                    lutLookup1 = Mathf.Clamp(lutLookup1, -90f, 90f);
                    var lutLookup2 = focusLUTs[(caution + focusLUTIndex) % 10][focusLUTIndex];
                    lutLookup2 = Mathf.Abs(lutLookup2 / 2f);
                    lutLookup2 = Mathf.Clamp(lutLookup2, 0, 45f);
                    Vector3 simFreeLookDir = Quaternion.AngleAxis(lutLookup1, Vector3.up) * botVisionDir;
                    Vector3 rightAxis = Vector3.Cross(Vector3.up, simFreeLookDir);
                    if (rightAxis.sqrMagnitude > 1e-6f)
                        simFreeLookDir = Quaternion.AngleAxis(-lutLookup2, rightAxis.normalized) * simFreeLookDir;
                    if (botFC?.IsAiming == true)
                    {
                        simFreeLookDir = new Vector3(
                            Mathf.Lerp(simFreeLookDir.x, botVisionDir.x, 0.5f),
                            Mathf.Lerp(simFreeLookDir.y, botVisionDir.y, 0.5f),
                            Mathf.Lerp(simFreeLookDir.z, botVisionDir.z, 0.5f));
                    }
                    if (activeGoggle != null)
                    {
                        simFreeLookDir = new Vector3(
                            Mathf.Lerp(simFreeLookDir.x, botVisionDir.x, 0.5f),
                            Mathf.Lerp(simFreeLookDir.y, botVisionDir.y, 0.5f),
                            Mathf.Lerp(simFreeLookDir.z, botVisionDir.z, 0.5f));
                    }
                    var simFocusDeltaFactor = Mathf.InverseLerp(0, 120f, Vector3.Angle(eyeToPlayerBody, simFreeLookDir));
                    simFocusDeltaFactor -= 0.5f;
                    seenSec *= 1f + (0.3f + rand1 * 0.2f) * notSeenRecentAndNear * simFocusDeltaFactor * Mathf.InverseLerp(2f, 6f, lastSeenGoalEnemyTime);
                    if (debugInfo != null && nearestAI)
                    {
                        debugInfo.lastNearestFocusAngleX = lutLookup1;
                        debugInfo.lastNearestFocusAngleY = lutLookup2;
                    }
                }

                seenSec = Mathf.Lerp(seenSec, original, botImpactType == BotImpactType.DEFAULT? 0f : 0.5f);


                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo6 = seenSec;
                }

                if (seenSec > original) // That's Lit delaying the bot
                {
                    // In ~0.2s after being seen, stealth is nullfied (fading between 0.1~0.2)
                    // To prevent interruption of ongoing fight
                    float nullification = 1f - sinceSeen / 0.2f; // 0.1s => 50%, 0.2s => 0%
                    nullification *= rand5;
                    nullification -= deNullification; // Allow features to interrupt the nullification
                    seenSec = Mathf.Lerp(seenSec, original, Mathf.Clamp01(nullification)); // just seen (0s) => original, 0.1s => modified

                    // Cutoff from directly facing at shooting player
                    seenSec *= 1f - 0.5f * facingShotFactor * Mathf.InverseLerp(-0.45f, 0.45f, factor);

                    if (playerFC?.IsStationaryWeapon == true)
                    {
                        seenSec *= 1f - 0.3f * rand4 * Mathf.InverseLerp(30f, 5f, zoomedDis);
                    }
                }
                // This probably will let bots stay unaffected until losing the visual.1s => modified
                if (ThatsLitPlugin.EnableExtraFlashLightReaction.Value && canSeeLight && upperVisible >= 3 && playerFC != null)
                {
                    Vector3 weaponDir = playerFC.WeaponDirection;
                    float wCoFacingAngle = Vector3.Angle(-eyeToPlayerBody, weaponDir);
                    // If player flashlights directly shining against the bot (>= 3 upper parts visible)
                    if (wCoFacingAngle < 7.5f) // Shining against the bot
                    {
                        seenSec *= 1 - 0.75f * Mathf.InverseLerp(7.5f, 0f, wCoFacingAngle) * Mathf.InverseLerp(40f, 7.5f, zoomedDis);
                        // if (debugInfo != null)
                        // {
                        //     debugInfo.flashLightHint++;
                        // }
                    }
                    else if (nearestAI && dis < 15f) // Shining toward somewhere else but close enough
                    {
                        seenSec *= 1 - rand4 * 0.4f * Mathf.InverseLerp(15, 1f, dis) * Mathf.InverseLerp(90f, 0f, Vector3.Angle(-weaponDir, botVisionDir));
                        if (debugInfo != null)
                        {
                            debugInfo.flashLightHint++;
                        }
                    }
                }

                // Anti sniper
                if (eyeToPlayerBody.y > 5f && insideTime < 1f && zoomedDis < 250f && player.OverheadHaxRatingFactor < 1f)
                {
                    if (visionAngleDeltaHorizontal < 0f)
                        visionAngleDeltaHorizontal = Vector2.Angle(new Vector2(botVisionDir.x, botVisionDir.z), new Vector2(eyeToPlayerBody.x, eyeToPlayerBody.z));
                    if (visionAngleDeltaHorizontal < 15f)
                    {
                        float botVelSqr = botPlayer.Velocity.sqrMagnitude;
                        if (botVelSqr < 1f)
                        {
                            float botVelFactor = botVelSqr > 0f ? 1f - Mathf.Sqrt(botVelSqr) : 1f;
                            float sniperHintChance = pPoseFactor * 0.2f
                                * Mathf.InverseLerp(1f, 0f, player.OverheadHaxRatingFactor)
                                * Mathf.InverseLerp(1f, 0f, insideTime)
                                * Mathf.InverseLerp(250f, 25f, zoomedDis)
                                * Mathf.InverseLerp(15f, 1f, visionAngleDeltaHorizontal)
                                * botVelFactor
                                * Mathf.InverseLerp(5f, 30f, eyeToPlayerBody.y);
                            if (rand3 < sniperHintChance)
                            {
                                seenSec = Mathf.Min(seenSec, 1f);
                                if (debugInfo != null)
                                {
                                    debugInfo.sniperHintOffset = eyeToPlayerBody;
                                    debugInfo.sniperHintChance = sniperHintChance;
                                }
                            }
                        }
                    }
                }

                if (shouldLogSeenCoef)
                {
                    debugInfo.lastCalcTo7 = seenSec;
                }
                // if (nearestAI
                //  && canSeeLight
                //  && upperVisible >= 3
                //  && dis < 15f
                //  && score < 0.25f
                //  && Vector3.Angle(botVisionDir, player.flashLightHit.normal) > 90f
                //  && Vector3.Angle(botVisionDir, player.flashLightHit.point - __instance.Owner.MyHead.position) < 90f
                //  && !Physics.Raycast(__instance.Owner.MyHead.position, player.flashLightHit.point, (player.flashLightHit.point - __instance.Owner.MyHead.position).magnitude - 0.05f, ThatsLitPlayer.ambienceRaycastMask))
                // {
                //     seenSec = Mathf.Lerp(seenSec, 0.5f * original, rand5 * Mathf.InverseLerp(15, 2f, dis) * Mathf.InverseLerp(0.25f, -0.5f, score) );
                //     if (player.DebugInfo != null)
                //     {
                //         player.DebugInfo.flashLightHint++;
                //     }
                // }

                // Up to 50% penalty
                if (seenSec < 0.5f * original)
                {
                    seenSec = 0.5f * original;
                }

                seenSec = Mathf.Lerp(original, seenSec, seenSec < original ? ThatsLitPlugin.FinalImpactScaleFastening.Value : ThatsLitPlugin.FinalImpactScaleDelaying.Value);

                seenSec += ThatsLitPlugin.FinalOffset.Value;
                if (seenSec < 0.005f)
                    seenSec = 0.005f;
                if (float.IsPositiveInfinity(seenSec) || seenSec > 8888f)
                    seenSec = 8888f;

                // Back to the speed domain (use double to avoid float32 overflow to Infinity).
                // Per-part threshold emulation runs inside PartVisionThresholdPatch (EnemyPartVision.UpdateVisibility)
                // AFTER CheckLineOfSight has applied each part's _greenK, so parts never bleed VisibilityDuration
                // across each other and _greenK is applied exactly once.
                if (seenSec > 1e-5f && !float.IsNaN(seenSec) && !float.IsInfinity(seenSec))
                {
                    double kOut = 1.0 / ((double)seenSec * (double)vcs);
                    if (kOut > 0.0 && kOut <= float.MaxValue && !double.IsNaN(kOut) && !double.IsInfinity(kOut))
                    {
                        __result = (float)kOut;
                        _lastThresholdBot = owner;
                        _lastThresholdFrame = frameCount;
                        _lastThresholdVcs = vcs;
                        _lastThresholdParts = allPartsVision ?? _allPartsVisionRef(__instance);
                    }
                }

                if (debugInfo != null)
                {
                    if (shouldLogSeenCoef)
                    {
                        debugInfo.lastCalcTo8 = seenSec;
                        debugInfo.lastFactor2 = factor;
                        debugInfo.rawTerrainScoreSample = detailScoreRaw;
                    }
                    debugInfo.calced++;
                    debugInfo.calcedLastFrame++;
                }
            

            }
            finally
            {
                ThatsLitPlugin.swSeenCoef.Stop();
            }

        }

        private static void AccumulatePartVision(
            Dictionary<BodyPartType, EnemyPartVision> allPartsVision,
            BodyPartType partType,
            ref float occludedParts,
            ref int occludedUpper,
            ref int partsWithLos)
        {
            if (!allPartsVision.TryGetValue(partType, out var pv) || pv == null)
                return;
            if (pv.HasLineOfSight)
            {
                partsWithLos++;
                return;
            }
            switch (partType)
            {
                case BodyPartType.head:
                    occludedParts += 0.5f; // easier to recognize
                    occludedUpper++;
                    break;
                case BodyPartType.body:
                    occludedParts += 2.0f;
                    occludedUpper++;
                    break;
                case BodyPartType.leftArm:
                case BodyPartType.rightArm:
                    occludedParts += 1f;
                    occludedUpper++;
                    break;
                default:
                    occludedParts += 1f;
                    break;
            }
        }


        static readonly float[][] focusLUTs = new float[][] {
            new float[] { -27f, -9f, 6f, -42f, 24f, -87f, -12f, 3f, 33f, 30f, 51f, -66f, 12f, -90f, 72f, 87f, -54f, 42f, -15f, -33f, 18f, -30f, 90f, -81f, -3f, -57f, 36f, -45f, 48f, 69f, -51f, 27f, 0f, -6f, -36f, 81f, -84f, 54f, -78f, 84f, -63f, 39f, 60f, -21f, 9f, 57f, 21f, -69f, -75f, -24f, -18f, -39f, 78f, 45f, 15f, 75f, -60f, -48f, 63f, 66f, -72f, },
            new float[] { 9f, -87f, 42f, -63f, -54f, -84f, 0f, -39f, -36f, 54f, -69f, -66f, -27f, -33f, -51f, -60f, -90f, -9f, -15f, 75f, -75f, -12f, 66f, -78f, 60f, -6f, -45f, 69f, -3f, 24f, -81f, 63f, 15f, 84f, 27f, 21f, 72f, 81f, 45f, 30f, -57f, -18f, -72f, 87f, 90f, -21f, -30f, 57f, -42f, 18f, 78f, 39f, -48f, 3f, 48f, 33f, -24f, 6f, 36f, 12f, 51f, },
            new float[] { 54f, 3f, 6f, -21f, 30f, -75f, -48f, -12f, -81f, -54f, -15f, -9f, -39f, -45f, 18f, 69f, -78f, 9f, -33f, -51f, -69f, -24f, 72f, 33f, -84f, 66f, 21f, 0f, -3f, 36f, 90f, 39f, -63f, 81f, -72f, 84f, -36f, -42f, 63f, 15f, 24f, -57f, -30f, 12f, 48f, 60f, 57f, -87f, 27f, -90f, 51f, -6f, 45f, -66f, 78f, 75f, -60f, -18f, 87f, 42f, -27f, },
            new float[] { 39f, 51f, -84f, 12f, 9f, -42f, 42f, 30f, -81f, 27f, -51f, 69f, -78f, 78f, -21f, 24f, 15f, -9f, -27f, 63f, -60f, 72f, -48f, -57f, 48f, -75f, 36f, 66f, -33f, -66f, 57f, 6f, 21f, -36f, 81f, 90f, -30f, -39f, -45f, 3f, 84f, -24f, -6f, 60f, 45f, 87f, -72f, -90f, -54f, 18f, -15f, -87f, 0f, 33f, 75f, -63f, 54f, -18f, -3f, -12f, -69f, },
            new float[] { -51f, -63f, 48f, 18f, 9f, -54f, 33f, -60f, -3f, 36f, 30f, 51f, -33f, 21f, 12f, -45f, 0f, 57f, -24f, -21f, -87f, -69f, -36f, 69f, -81f, 3f, -30f, 27f, -72f, 60f, 81f, 78f, 75f, -6f, 45f, -42f, 42f, 54f, 63f, 84f, 90f, -27f, -66f, -48f, -78f, -15f, -75f, 15f, -57f, 87f, -90f, -12f, 6f, 72f, -84f, -18f, -9f, -39f, 66f, 24f, 39f, },
            new float[] { 21f, 84f, 9f, 60f, 78f, 45f, -57f, -81f, 57f, -3f, 3f, 0f, -42f, -75f, -24f, -39f, -36f, -9f, 30f, 75f, 63f, 66f, 48f, 18f, -72f, 87f, -54f, 51f, -51f, 15f, 39f, 36f, -66f, -78f, -12f, 69f, 42f, -15f, -48f, 27f, -30f, 6f, 90f, -90f, 24f, 33f, 12f, 81f, -63f, -21f, -87f, -45f, -84f, -27f, -18f, -60f, 72f, -6f, -69f, 54f, -33f, },
            new float[] { -42f, -45f, -24f, -90f, -87f, 33f, -66f, 15f, 42f, -12f, -18f, -15f, 90f, 48f, 45f, -63f, -78f, -57f, 63f, -36f, 84f, 39f, 36f, 75f, -30f, -54f, 3f, 78f, 60f, -39f, 24f, 30f, -21f, 27f, 57f, -81f, -69f, 66f, 54f, -51f, -75f, 0f, 21f, -72f, -27f, -60f, -6f, -3f, 12f, -9f, -33f, 87f, 69f, -48f, 6f, -84f, 72f, 51f, 81f, 9f, 18f, },
            new float[] { -90f, -66f, 42f, 36f, 24f, 9f, 6f, -18f, -6f, 75f, -15f, 87f, -48f, 54f, -69f, 84f, -21f, 78f, -81f, -30f, -9f, 48f, -24f, -27f, -60f, -42f, -72f, -36f, -78f, 45f, 90f, -54f, -84f, -51f, 57f, -57f, 12f, -33f, -87f, 30f, 33f, -3f, 60f, -39f, 3f, -12f, 0f, -45f, -75f, 81f, 66f, 69f, 72f, 21f, 51f, 39f, 15f, 27f, 18f, 63f, -63f, },
            new float[] { 33f, 87f, -51f, -18f, -84f, -42f, -39f, 3f, 30f, 39f, 42f, 21f, 66f, 36f, -48f, -12f, 27f, 81f, 57f, -90f, -30f, 60f, 63f, -36f, -60f, -72f, -69f, -54f, -45f, -75f, 24f, -24f, -9f, -33f, -57f, 0f, -15f, -6f, 69f, -78f, -21f, 6f, 54f, 75f, -81f, 45f, 9f, -87f, -66f, 84f, 90f, -3f, -63f, 72f, 51f, 12f, 15f, 48f, 78f, 18f, -27f, },
            new float[] { -63f, 60f, -39f, -78f, -60f, -15f, -48f, 84f, -3f, -30f, -33f, 54f, 30f, 9f, -12f, -66f, -18f, 33f, -69f, 87f, 36f, -6f, 66f, 48f, 78f, 72f, 45f, -27f, -87f, -45f, 81f, 90f, 18f, 57f, 75f, -36f, 15f, -84f, 12f, -42f, 39f, -9f, -75f, -81f, 51f, -21f, 21f, 69f, 3f, 27f, -54f, -90f, 24f, -51f, 42f, -24f, -57f, 63f, 0f, -72f, 6f, },        };
    }


    /// <summary>
    /// Applies EFT 0.15 (That's Lit 3.10) threshold spotting semantics per body part inside EnemyPartVision.UpdateVisibility,
    /// AFTER EnemyPartVision.CheckLineOfSight has multiplied visibilityChangeSpeedK by that part's _greenK.
    /// Zero-allocation: matches the BotOwner and frame set by SeenCoefPatch on the immediately preceding GetVisibilityChangeSpeedK call.
    /// </summary>
    public class PartVisionThresholdPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EnemyPartVision), nameof(EnemyPartVision.UpdateVisibility));
        }

        [PatchPrefix]
        public static void PatchPrefix(EnemyPartVision __instance, BotOwner owner, bool onSence, bool onSenceGreen, float deltaTime, ref float visibilityChangeSpeedK)
        {
            var lastBot = SeenCoefPatch._lastThresholdBot;
            if (ReferenceEquals(lastBot, null) || !ReferenceEquals(owner, lastBot))
                return;

            if (!(visibilityChangeSpeedK > 1e-6f) || float.IsNaN(visibilityChangeSpeedK) || float.IsInfinity(visibilityChangeSpeedK))
                return;

            if (deltaTime <= 1e-4f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
                return;

            if (ReferenceEquals(__instance, null) || !(__instance.HasLineOfSight || onSence || onSenceGreen))
                return;

            var thresholdParts = SeenCoefPatch._lastThresholdParts;
            if (thresholdParts == null)
                return;

            if (Time.frameCount != SeenCoefPatch._lastThresholdFrame)
                return;

            if (!ThatsLitPlugin.EnabledMod.Value || owner == null)
                return;

            bool belongsToTarget = false;
            foreach (var kvp in thresholdParts)
            {
                if (ReferenceEquals(kvp.Value, __instance))
                {
                    belongsToTarget = true;
                    break;
                }
            }
            if (!belongsToTarget)
                return;

            double vcs = SeenCoefPatch._lastThresholdVcs;
            if (!(vcs > 0.0)) vcs = 1.0;

            double partSeenSec = 1.0 / ((double)visibilityChangeSpeedK * vcs);
            if (double.IsNaN(partSeenSec) || double.IsInfinity(partSeenSec) || partSeenSec <= 1e-5)
                return;

            double partElapsed = (double)__instance.VisibilityDuration + (double)deltaTime;
            double target = partElapsed >= partSeenSec ? 1.01 : Math.Min(0.999, partElapsed / partSeenSec);
            double needed = Math.Max(target - (double)__instance.VisibilityLevel, 0.0);
            double kAdjusted = needed / ((double)deltaTime * vcs);
            if (kAdjusted >= 0.0 && kAdjusted <= float.MaxValue && !double.IsNaN(kAdjusted) && !double.IsInfinity(kAdjusted))
                visibilityChangeSpeedK = (float)kAdjusted;
        }

    }
}
