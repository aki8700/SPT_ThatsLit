using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;

namespace ThatsLit.Patches.Vision
{
    public class EncounteringPatch : ModulePatch
    {
        private static readonly AccessTools.FieldRef<BotAimingData, int> _nextShotMissCountRef
            = TryCreateFieldRef<BotAimingData, int>("_nextShotMissCount");

        internal static readonly AccessTools.FieldRef<BotAimingData, float> NextAimingDelayRef
            = TryCreateFieldRef<BotAimingData, float>("_nextAimingDelay");

        private static readonly AccessTools.FieldRef<EnemyInfo, EnemyVision> _enemyVisionRef
            = TryCreateFieldRef<EnemyInfo, EnemyVision>("_enemyVision");
        private static readonly AccessTools.FieldRef<EnemyInfo, Dictionary<BodyPartType, EnemyPartVision>> _allPartsVisionRef
            = TryCreateFieldRef<EnemyInfo, Dictionary<BodyPartType, EnemyPartVision>>("_allPartsVision");

        private sealed class DelayedAimingMark
        {
            private int _active = 1;

            public DelayedAimingMark()
            {
                Interlocked.Increment(ref _delayedAimingCount);
            }

            public bool TryConsume()
            {
                if (Interlocked.Exchange(ref _active, 0) != 0)
                {
                    Interlocked.Decrement(ref _delayedAimingCount);
                    return true;
                }
                return false;
            }

            ~DelayedAimingMark()
            {
                TryConsume();
            }
        }

        private static readonly ConditionalWeakTable<BotAimingData, DelayedAimingMark> _delayedAimings
            = new ConditionalWeakTable<BotAimingData, DelayedAimingMark>();
        private static int _delayedAimingCount;

        private const int ThrottlerPruneThreshold = 256;
        private const float ThrottlerPruneIntervalSec = 60f;
        private const float ThrottlerStaleAgeSec = 60f;
        private static float _lastThrottlerPruneTime;
        private static readonly List<string> _staleThrottlerKeys = new List<string>(64);

        private static AccessTools.FieldRef<TOwner, TField> TryCreateFieldRef<TOwner, TField>(string fieldName)
        {
            try
            {
                if (AccessTools.Field(typeof(TOwner), fieldName) == null)
                {
                    ThatsLit.Logger.LogWarning($"[That's Lit] {typeof(TOwner).Name}.{fieldName} field not found; related hook disabled.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TOwner, TField>(fieldName);
            }
            catch (Exception ex)
            {
                ThatsLit.Logger.LogWarning($"[That's Lit] Failed to bind {typeof(TOwner).Name}.{fieldName}: {ex.Message}");
                return null;
            }
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static void PruneSingleIdThrottlersIfNeeded(Dictionary<string, ThatsLitGameworld.SingleIdThrottler> throttlers, float now)
        {
            if (throttlers == null || throttlers.Count <= ThrottlerPruneThreshold)
                return;
            if (now - _lastThrottlerPruneTime < ThrottlerPruneIntervalSec)
                return;

            _lastThrottlerPruneTime = now;
            _staleThrottlerKeys.Clear();
            foreach (var kv in throttlers)
            {
                var t = kv.Value;
                if (now - t.lastAddedDangerPoint > ThrottlerStaleAgeSec
                 && now - t.lastSideLook > ThrottlerStaleAgeSec
                 && now - t.lastForceLook > ThrottlerStaleAgeSec)
                {
                    _staleThrottlerKeys.Add(kv.Key);
                }
            }

            for (int i = 0; i < _staleThrottlerKeys.Count; i++)
                throttlers.Remove(_staleThrottlerKeys[i]);
            _staleThrottlerKeys.Clear();
        }

        private static void MarkDelayedAiming(BotAimingData aiming)
        {
            if (aiming == null)
                return;
            if (!_delayedAimings.TryGetValue(aiming, out _))
                _delayedAimings.GetValue(aiming, _ => new DelayedAimingMark());
        }

        internal static bool ConsumeDelayedAimingMark(BotAimingData aiming)
        {
            if (aiming == null || Volatile.Read(ref _delayedAimingCount) <= 0)
                return false;

            if (!_delayedAimings.TryGetValue(aiming, out var mark))
                return false;

            _delayedAimings.Remove(aiming);
            return mark.TryConsume();
        }

        /// <summary>
        /// When SetVisible(true) is cancelled from inside EnemyInfo.CheckLookEnemy, the caller still reads _enemyVision afterwards:
        /// SetVisibleType(_enemyVision.VisibleType) and, if _enemyVision.Visible, PersonalLastSeenTime/Pos and a ReportAiData with
        /// the exact position (-> BotsGroup.ReportAboutEnemy). Clear the aggregate vision so nothing is reported, and drop the
        /// parts below the "visible" threshold so the very next look tick doesn't instantly re-trigger SetVisible(true).
        /// </summary>
        private static void SuppressCancelledVision(EnemyInfo enemyInfo)
        {
            var ev = _enemyVisionRef != null ? _enemyVisionRef(enemyInfo) : null;
            if (ev != null)
            {
                ev.VisibleType = EEnemyPartVisibleType.NotVisible; // setter also sets Visible = false
                ev.CanShoot = false;
            }
            enemyInfo.SetCanShoot(false);

            var parts = _allPartsVisionRef != null ? _allPartsVisionRef(enemyInfo) : null;
            if (parts == null) return;
            foreach (var pv in parts.Values)
            {
                if (pv == null) continue;
                pv.Visible = false;
                pv.VisibleType = EEnemyPartVisibleType.NotVisible;
                if (pv.VisibilityLevel > 0.6f) pv.VisibilityLevel = 0.6f;
                if (pv.VisibilityDuration > 0.25f) pv.VisibilityDuration = 0.25f;
            }
        }

        private static void EnsureNextShotMissAtLeast(IBotAiming aim, int minMiss)
        {
            if (aim == null || minMiss <= 0)
                return;
            if (aim is BotAimingData bad && _nextShotMissCountRef != null && _nextShotMissCountRef(bad) >= minMiss)
                return;
            aim.NextShotMiss(minMiss);
        }

        private static void EnsureNextAimingDelayAtLeast(IBotAiming aim, float minDelay)
        {
            if (aim == null || float.IsNaN(minDelay) || float.IsInfinity(minDelay) || minDelay <= 0f)
                return;
            if (aim is BotAimingData bad)
            {
                if (NextAimingDelayRef != null && NextAimingDelayRef(bad) >= minDelay)
                    return;
                aim.SetNextAimingDelay(minDelay);
                if (ThatsLitPlugin.SAINLoaded && SainAimingDelayResetPatch.IsEnabled)
                    MarkDelayedAiming(bad);
                return;
            }
            aim.SetNextAimingDelay(minDelay);
        }

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.SetVisible));
        }

        public struct State
        {
            public bool triggered;
            public bool unexpected;
            public bool botSprinting;
            public float visionDeviation;
        }

        // SAIN does not currently patch EnemyInfo.SetVisible; keep "me.sol.sain" and Priority.Low for compatibility.
        [HarmonyAfter("me.sol.sain")]
        [HarmonyPriority(Priority.Low)]
        [PatchPrefix]
        public static bool PatchPrefix(EnemyInfo __instance, bool value, ref State __state)
        {
            __state = default;

            if (!value)
                return true; // SKIP. Only works when the player is set to be visible to the bot.
            if (!ThatsLitPlugin.EnabledMod.Value || !ThatsLitPlugin.EnabledEncountering.Value)
                return true;
            if (__instance == null || __instance.IsVisible)
                return true; // SKIP. Only works when the bot hasn't seen the player. IsVisible means the player is already seen.

            var person = __instance.Person;
            var owner = __instance.Owner;
            if (person == null || owner == null)
                return true;

            var gameworld = Singleton<ThatsLitGameworld>.Instance;
            ThatsLitPlayer player = null;
            if (gameworld?.AllThatsLitPlayers == null
             || !gameworld.AllThatsLitPlayers.TryGetValue(person, out player)
             || player == null)
                return true;

            if (owner.IsDead || person.HealthController?.IsAlive != true)
                return true;

            var role = owner.Profile?.Info?.Settings?.Role;
            if (ThatsLitPlugin.PMCOnlyMode.Value && !Utility.IsPMCSpawnType(role))
                return true;

            BotImpactType botImpactType = Utility.GetBotImpactType(role ?? WildSpawnType.assault);
            if (botImpactType == BotImpactType.BOSS && !ThatsLitPlugin.IncludeBosses.Value)
                return true;

            ThatsLitPlugin.swEncountering.MaybeResume();
            try
            {
                var botPlayer = owner.GetPlayer;
                if (botPlayer == null)
                    return true;

                var ownerMainParts = owner.MainParts;
                var personMainParts = person.MainParts;
                if (ownerMainParts == null
                 || !ownerMainParts.TryGetValue(BodyPartType.head, out var botHead)
                 || botHead == null
                 || personMainParts == null
                 || !personMainParts.TryGetValue(BodyPartType.body, out var playerBody)
                 || playerBody == null)
                    return true;

                Vector3 botLookDir = botPlayer.LookDirection;
                Vector3 botEyeToPlayerBody = playerBody.Position - botHead.Position;
                float eyeToBodySqrMag = botEyeToPlayerBody.sqrMagnitude;
                if (!IsFinite(botLookDir)
                 || float.IsNaN(eyeToBodySqrMag)
                 || float.IsInfinity(eyeToBodySqrMag)
                 || eyeToBodySqrMag <= 1e-6f)
                    return true;

                float distance = Mathf.Sqrt(eyeToBodySqrMag);
                float visionDeviation = Vector3.Angle(botLookDir, botEyeToPlayerBody);

                float visionDeviationToLast = 180f;
                if (__instance.HaveSeen)
                {
                    Vector3 botEyeToLastSeenPos = __instance.EnemyLastPositionReal - botHead.Position;
                    float eyeToLastSqrMag = botEyeToLastSeenPos.sqrMagnitude;
                    if (!float.IsNaN(eyeToLastSqrMag) && !float.IsInfinity(eyeToLastSqrMag) && eyeToLastSqrMag > 1e-6f)
                        visionDeviationToLast = Vector3.Angle(botEyeToPlayerBody, botEyeToLastSeenPos);
                }

                float sinceLastSeen = __instance.HaveSeen
                    ? Mathf.Max(0f, Time.time - __instance.PersonalSeenTime)
                    : 1000f;

                Vector3 knownPosVec = person.Position - __instance.EnemyLastPosition;
                float knownPosSqrMag = knownPosVec.sqrMagnitude;
                float knownPosDelta = (!float.IsNaN(knownPosSqrMag) && !float.IsInfinity(knownPosSqrMag))
                    ? Mathf.Sqrt(knownPosSqrMag)
                    : 0f;

                float GetSurpriseChanceInFront()
                {
                    // Handle situations where the player is shooting from afar
                    // Prevent bots constantly getting vague hints even if facing the shooting player
                    float cutoff = 0f;
                    if (player.lastShotVector != Vector3.zero && Time.time - player.lastShotTime < 0.5f)
                    {
                        float shotAngleDelta = Vector3.Angle(-botEyeToPlayerBody, player.lastShotVector);
                        if (player.DebugInfo != null)
                            player.DebugInfo.lastEncounterShotAngleDelta = shotAngleDelta;

                        cutoff = Mathf.InverseLerp(0.5f, 0f, Time.time - player.lastShotTime);
                        cutoff *= Mathf.InverseLerp(15f, 0f, shotAngleDelta);
                        if (player.DebugInfo != null)
                            player.DebugInfo.lastEncounteringShotCutoff = cutoff;
                    }

                    float surpriseTimeRand = UnityEngine.Random.Range(0f, 1f);
                    float surpriseCutoffRand = UnityEngine.Random.Range(0f, 1f);
                    // Assuming surprise attack by the player, even not facing away
                    return (0.5f * Mathf.InverseLerp(30f + 15f * surpriseTimeRand, 100f, sinceLastSeen) + 0.5f * Mathf.InverseLerp(0f, 60f, visionDeviationToLast))
                         * Mathf.InverseLerp(10f, 110f, distance)
                         * Mathf.InverseLerp(0f, 15f, visionDeviation)
                         * (1f - cutoff * (0.5f + 0.5f * surpriseCutoffRand));
                }

                // Vague hint instead, if the bot is facing away
                if (botImpactType != BotImpactType.BOSS)
                {
                    float vagueHintAngleFactor = Mathf.InverseLerp(0f, 3.5f, distance) * Mathf.InverseLerp(70f, 100f, visionDeviation); // When facing away, replace with vague hint
                    vagueHintAngleFactor *= 1f + Mathf.InverseLerp(10f, 25f, botEyeToPlayerBody.y);
                    if (UnityEngine.Random.Range(0f, 1f) < vagueHintAngleFactor
                     || UnityEngine.Random.Range(0f, 1f) < GetSurpriseChanceInFront())
                    {
                        if (player.DebugInfo != null)
                            player.DebugInfo.vagueHint++;
                        var vagueSource = UnityEngine.Random.insideUnitSphere * Mathf.Lerp(2f, 50f, Mathf.InverseLerp(0f, 100f, distance)); // 2m~50m deviation
                        if (vagueSource.y < 0f)
                            vagueSource.y = 0f; // Don't go underground
                        vagueSource += playerBody.Position;

                        string profileId = owner.ProfileId;
                        if (owner.Memory != null
                         && owner.Covers != null
                         && gameworld?.singleIdThrottlers != null
                         && !string.IsNullOrEmpty(profileId))
                        {
                            float now = Time.time;
                            bool exists = gameworld.singleIdThrottlers.TryGetValue(profileId, out var throttler);
                            if (!exists || now - throttler.lastAddedDangerPoint > 1f)
                            {
                                if (player.DebugInfo != null)
                                    player.DebugInfo.signalDanger++;
                                owner.DangerPointsData?.AddPointOfDanger(new PlaceForCheck(vagueSource, PlaceForCheckType.simple), true);
                                throttler.lastAddedDangerPoint = now;
                                gameworld.singleIdThrottlers[profileId] = throttler;
                                PruneSingleIdThrottlersIfNeeded(gameworld.singleIdThrottlers, now);
                            }
                        }

                        if (owner.BotsGroup?.CoverPointMaster != null
                         && owner.Memory?.BotCurrentCoverInfo != null)
                        {
                            owner.Memory.Spotted(false, vagueSource);
                            SuppressCancelledVision(__instance);
                            return false; // Cancel visibility (SetVisible does not only get called for direct vision... ex: for group members)
                        }
                        else if (player.DebugInfo != null)
                        {
                            player.DebugInfo.vagueHintCancel++;
                        }
                    }
                }

                if (player.DebugInfo != null)
                    player.DebugInfo.encounter++;

                float delayThresholdJitter = UnityEngine.Random.Range(-1f, 1f);
                float delayAimChance = 0.5f * Mathf.InverseLerp(0f, 9f + delayThresholdJitter * 5f, sinceLastSeen)
                                     + 0.5f * Mathf.InverseLerp(0f, 5f, knownPosDelta);
                if (owner.Memory?.GoalEnemy?.Person == player.Player as IPlayer)
                    delayAimChance *= 0.65f;

                float playerVelocityMag = player.Player != null ? player.Player.Velocity.magnitude : 0f;
                float delayAimRoll = UnityEngine.Random.Range(0f, 1f);
                if (delayAimRoll - 0.2f * Mathf.InverseLerp(0f, 5f, playerVelocityMag) < delayAimChance) // Busting into sight / out of cover
                {
                    float unexpectedRoll = UnityEngine.Random.Range(0f, 1f);
                    __state = new State()
                    {
                        triggered = true,
                        unexpected = owner.Memory?.GoalEnemy != __instance && sinceLastSeen > unexpectedRoll * 10f, // Bots can start search without visual so last seen time solely alone is unreliable
                        botSprinting = owner.Mover?.Sprinting ?? false,
                        visionDeviation = visionDeviation
                    };
                }

                return true;
            }
            finally
            {
                ThatsLitPlugin.swEncountering.Stop();
            }
        }

        // CalcGoalForBot could change the goalEnemy to the player in SetVisible()
        // SAIN does not currently patch EnemyInfo.SetVisible; keep "me.sol.sain" and Priority.Low for compatibility.
        [PatchPostfix]
        [HarmonyAfter("me.sol.sain")]
        [HarmonyPriority(Priority.Low)]
        public static void PatchPostfix(EnemyInfo __instance, State __state)
        {
            if (!ThatsLitPlugin.EnabledMod.Value || !ThatsLitPlugin.EnabledEncountering.Value)
                return;
            if (!__state.triggered || __instance?.Owner == null || __instance.Owner.IsDead || __instance.Owner.Memory?.GoalEnemy != __instance)
                return; // Not triggering the patch OR the bot is engaging others

            var aim = __instance.Owner.AimingManager?.CurrentAiming;
            if (aim == null)
                return;

            ThatsLitPlugin.swEncountering.MaybeResume();
            try
            {
                var caution = __instance.Owner.Id % 10;
                BotImpactType botImpactType = Utility.GetBotImpactType(__instance.Owner.Profile?.Info?.Settings?.Role ?? WildSpawnType.assault);
                float rand = UnityEngine.Random.Range(0f, 1f);
                rand *= rand;
                float rand2 = UnityEngine.Random.Range(0f, 1f);
                rand2 *= rand2;
                if (__state.botSprinting)
                {
                    // Force a ~0.45s delay
                    EnsureNextAimingDelayAtLeast(
                        aim,
                        (caution * 0.01f + rand * (0.25f + caution * 0.01f))
                        * (__state.unexpected ? 1f : 0.5f)
                        * (caution * 0.01f + Mathf.InverseLerp(0f, 25f, __state.visionDeviation))
                        * (botImpactType == BotImpactType.BOSS ? 0.25f : botImpactType == BotImpactType.FOLLOWER ? 0.5f : 1f));

                    // ~30% chance to force a miss
                    if (rand2 < 0.225f * (__state.unexpected ? 1f : 0.5f) * Mathf.InverseLerp(0f, 30f, __state.visionDeviation) + 0.2f * Mathf.InverseLerp(0f, 5f, __instance.Person?.Velocity.magnitude ?? 0f))
                        EnsureNextShotMissAtLeast(aim, 1);
                }
                else if (__state.unexpected)
                {
                    // Force a ~0.15s delay
                    EnsureNextAimingDelayAtLeast(
                        aim,
                        rand * (0.18f + caution * 0.01f)
                        * Mathf.InverseLerp(0f, 25f, __state.visionDeviation)
                        * (botImpactType == BotImpactType.BOSS ? 0.25f : botImpactType == BotImpactType.FOLLOWER ? 0.5f : 1f));

                    // ~40% chance to force a miss
                    if (rand2 < 0.225f * Mathf.InverseLerp(0f, 40f, __state.visionDeviation) + 0.2f * Mathf.InverseLerp(0f, 5f, __instance.Person?.Velocity.magnitude ?? 0f))
                        EnsureNextShotMissAtLeast(aim, 1);
                }
            }
            finally
            {
                ThatsLitPlugin.swEncountering.Stop();
            }
        }
    }

    internal class SainAimingDelayResetPatch : ModulePatch
    {
        internal static bool CanEnable => EncounteringPatch.NextAimingDelayRef != null;
        internal static bool IsEnabled { get; set; }

        private static readonly AccessTools.FieldRef<BotAimingData, float> _nextAimingDelayRef
            = EncounteringPatch.NextAimingDelayRef;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotAimingData), "CalcTimeShoot");
        }

        [PatchPostfix]
        // SAIN's patches are SPT ModulePatches whose Harmony id is the patch class name, so "me.sol.sain" alone never matched.
        [HarmonyAfter("me.sol.sain", "AimTimePatch")]
        [HarmonyPriority(Priority.Low)]
        public static void PatchPostfix(BotAimingData __instance)
        {
            if (!ThatsLitPlugin.SAINLoaded || __instance == null || _nextAimingDelayRef == null)
                return;
            if (!EncounteringPatch.ConsumeDelayedAimingMark(__instance))
                return;

            _nextAimingDelayRef(__instance) = 0f;
        }
    }
}
