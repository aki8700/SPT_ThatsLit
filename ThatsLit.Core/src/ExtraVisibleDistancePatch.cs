#define DEBUG_DETAILS
using SPT.Reflection.Patching;
using HarmonyLib;
using System.Reflection;
using UnityEngine;
using Comfort.Common;
using System.Collections.Generic;
using EFT.InventoryLogic;
using EFT.HealthSystem;
using System;
using EFT;


namespace ThatsLit
{
    public class ExtraVisibleDistancePatch : ModulePatch
    {
        private static int _cachedFogFrame = -1;
        private static float _cachedFogFactor;

        private static float GetFogFactor()
        {
            int frame = Time.frameCount;
            if (_cachedFogFrame == frame)
                return _cachedFogFactor;

            var weather = EFT.Weather.WeatherController.Instance;
            float fog = (weather != null && weather.WeatherCurve != null) ? weather.WeatherCurve.Fog : 0f;
            float factor = (float.IsNaN(fog) || float.IsInfinity(fog)) ? 0f : Mathf.InverseLerp(0f, 0.35f, fog);
            _cachedFogFactor = factor;
            _cachedFogFrame = frame;
            return factor;
        }

        protected override MethodBase GetTargetMethod()
        {
            // EFT 40743: CheckVisibility(part, ref addVisibility) is gone. The extra sensor distance is now
            // computed once per enemy per look tick by GetAdditionalSensorDistance and added to VisibleDist
            // in EnemyPartVision.CheckLineOfSight (VisibleDist + addSensorDistance < magnitude => no LOS).
            return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetAdditionalSensorDistance));
        }

        [PatchPostfix]
        // SAIN's patches are SPT ModulePatches whose Harmony id is the patch class name, so "me.sol.sain" alone never matched.
        [HarmonyAfter("me.sol.sain", "VisionDistancePatch")]
        public static void PatchPostfix(EnemyInfo __instance, ref float __result)
        {
            if (__instance?.Owner?.LookSensor == null) return;
            // Effective sensor distance as used by EnemyPartVision.CheckLineOfSight (VisibleDist + addSensorDistance).
            // Vanilla returns 1 (or ENEMY_LIGHT_ADD); SAIN (VisionDistancePatch) adds visionDist - VisibleDist, so when SAIN
            // rejects the enemy (outside its vision cone: modifier 0) the effective distance becomes exactly 1.
            // Never resurrect a distance SAIN has rejected.
            if (__instance.Person == null || __instance.Person.IsAI) return;
            float vd = __instance.Owner.LookSensor.VisibleDist;
            var look = __instance.Owner.Settings?.FileSettings?.Look;
            var aiData = __instance.Person.AIData;
            float vanillaBase = (aiData != null && aiData.UsingLight && look != null && vd < look.ENEMY_LIGHT_START_DIST)
                ? look.ENEMY_LIGHT_ADD
                : 1f;
            // Separate EFT's vanilla base (1 or ENEMY_LIGHT_ADD) so SAIN's -VisibleDist rejection is still caught when a flashlight is active.
            float sainEffective = vd + (__result - vanillaBase);
            if (!(sainEffective > 0.5f) || float.IsInfinity(sainEffective)) return;
            float effectiveDist = vd + __result;
            if (float.IsNaN(effectiveDist) || float.IsInfinity(effectiveDist)) return;

            ThatsLitPlugin.swExtraVisDis.MaybeResume();
            try
            {
                if (!ThatsLitPlugin.EnabledMod.Value
                 || ThatsLitPlugin.ExtraVisionDistanceScale.Value == 0
                 || (ThatsLitPlugin.PMCOnlyMode.Value && !Utility.IsPMCSpawnType(__instance.Owner?.Profile?.Info?.Settings?.Role)))
                {
                    return;
                }

                WildSpawnType spawnType = __instance.Owner?.Profile?.Info?.Settings?.Role ?? WildSpawnType.assault;
                BotImpactType botImpactType = Utility.GetBotImpactType(spawnType);
                if ((botImpactType == BotImpactType.BOSS && !ThatsLitPlugin.IncludeBosses.Value)
                 || Utility.IsExcludedSpawnType(spawnType))
                {
                    return;
                }

                float addVisibility = 0f;
                ThatsLitPlayer player = null;
                Singleton<ThatsLitGameworld>.Instance?.AllThatsLitPlayers?.TryGetValue(__instance.Person, out player);
                if (player == null)
                {
                    return;
                }


                bool isNearest = false;
                if (player.lastNearest == __instance.Owner)
                {
                    isNearest = true;
                    if (player.DebugInfo != null)
                    {
                        player.DebugInfo.lastDisComp = 0f;
                        player.DebugInfo.lastDisCompThermal = 0f;
                        player.DebugInfo.lastDisCompNVG = 0f;
                        player.DebugInfo.lastDisCompDay = 0f;
                    }
                }

                bool thermalActive = false, nvgActive = false;
                float thermalRange = 0;

                var botNVG = __instance.Owner?.NightVision;
                if (botNVG?.UsingNow == true) // goggles
                {
                    NightVisionComponent.EMask? mask = botNVG.NightVisionItem?.Template?.Mask;
                    thermalActive = mask == EFT.InventoryLogic.NightVisionComponent.EMask.Thermal;
                    nvgActive = mask != null && mask != EFT.InventoryLogic.NightVisionComponent.EMask.Thermal;
                    if (thermalActive)
                        thermalRange = ThatsLitCompat.FindGoggle(botNVG.NightVisionItem)?.thermal?.effectiveDistance ?? 200f;
                }
                else
                {
                    var botPlayer = __instance.Owner.GetPlayer;
                    var pwa = botPlayer != null ? botPlayer.ProceduralWeaponAnimation : null;
                    EFT.InventoryLogic.SightComponent sightMod = pwa != null ? pwa.CurrentAimingMod : null;
                    if (sightMod != null)
                    {
                        var scope = ThatsLitCompat.FindScope(sightMod);
                        if (scope?.thermal != null)
                        {
                            thermalActive = true;
                            thermalRange = scope.thermal.effectiveDistance;
                        }
                        else if (scope?.nightVision != null)
                            nvgActive = true;
                    }
                }

                if (thermalActive && player.Player?.ActiveHealthController?.HasStimulatorBuff(EStimulatorBuffType.BodyTemperature) == true)
                {
                    thermalActive = false;
                }

                // Compensate from the effective (SAIN-scaled) distance, not the raw LookSensor distance: otherwise SAIN's scaling
                // is counted twice, and SAIN's +1000 "always visible" naturally yields compensation <= 0 here.
                float originalDist = effectiveDist;
                if (thermalActive)
                {
                    float compensation = thermalRange - originalDist;
                    if (compensation > 0) addVisibility += UnityEngine.Random.Range(0.5f, 1f) * compensation * ThatsLitPlugin.ExtraVisionDistanceScale.Value;
                    if (isNearest && player.DebugInfo != null)
                        player.DebugInfo.lastDisCompThermal = Mathf.Max(0f, compensation);
                }
                else if (ThatsLitPlugin.EnabledLighting.Value && look != null)
                {
                    float compensation = look.MIDDLE_DIST - originalDist;
                    if (compensation > 0f && player.PlayerLitScoreProfile?.HasFreshScore() == true)
                    {
                        FrameStats frame0 = player.PlayerLitScoreProfile.frame0;
                        if (nvgActive && frame0.ambienceScore < 0) // Base + Sun/Moon < 0
                        {
                            float fogFactor = GetFogFactor();
                            var lightState = player.LightAndLaserState;
                            bool hasIRLight = lightState.IRLight || lightState.IRLightSub;
                            bool hasIRLaser = lightState.IRLaser || lightState.IRLaserSub;
                            float scale = hasIRLight ? 3.5f : (hasIRLaser ? 3f : 2.5f);
                            scale = Mathf.Lerp(1f, scale, Mathf.Clamp01(frame0.ambienceScore / -1f)); // The darker the ambience, the more effective the NVG is

                            bool anyIR = hasIRLight || hasIRLaser;
                            float nvgVis = Mathf.Max(player.PlayerLitScoreProfile.litScoreFactor, anyIR ? 1f : 0.35f);

                            compensation *= 1f - fogFactor;
                            compensation *= scale;
                            compensation *= nvgVis * ThatsLitPlugin.ExtraVisionDistanceScale.Value;
                            compensation = Mathf.Min(compensation, 100f);
                            addVisibility += compensation * UnityEngine.Random.Range(0.25f, 1f); // 0.25x~1x of extra capped at 100m
                            if (isNearest && player.DebugInfo != null)
                                player.DebugInfo.lastDisCompNVG = Mathf.Max(0f, compensation);
                        }
                        else if (!nvgActive && frame0.ambienceScore > 0) // Base + Sun/Moon > 0
                        {
                            float fogFactor = GetFogFactor();
                            compensation *= 1f - fogFactor;
                            compensation *= (1f + frame0.ambienceScore / 5f) * ThatsLitPlugin.ExtraVisionDistanceScale.Value;
                            addVisibility += compensation * UnityEngine.Random.Range(0.2f, 1f);
                            if (isNearest && player.DebugInfo != null)
                                player.DebugInfo.lastDisCompDay = Mathf.Max(0f, compensation);
                        }
                        else if (!nvgActive)
                        {
                            float litDiff = frame0.multiFrameLitScore - frame0.baseAmbienceScore; // The visibility provided by sun/moon + lightings
                            if (litDiff > 0f)
                            {
                                float fogFactor = GetFogFactor();
                                litDiff = Mathf.InverseLerp(0f, 2f, litDiff);
                                litDiff *= 1f - fogFactor;

                                compensation *= litDiff * ThatsLitPlugin.ExtraVisionDistanceScale.Value;
                                addVisibility += compensation;
                                if (isNearest && player.DebugInfo != null)
                                    player.DebugInfo.lastDisComp = Mathf.Max(0f, compensation);
                            }
                        }
                    }
                }

                if (addVisibility > 0f && !float.IsNaN(addVisibility) && !float.IsInfinity(addVisibility))
                    __result += addVisibility;
            }
            finally
            {
                ThatsLitPlugin.swExtraVisDis.Stop();
            }
        }
    }
}
