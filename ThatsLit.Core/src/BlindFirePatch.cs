using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace ThatsLit.Patches.Vision
{
    public class BlindFirePatch : ModulePatch
    {
        private sealed class ScatterState
        {
            public Vector3 cachedUnitOffset;
            public float nextResampleTime;
            public Vector3 lastAppliedOffset;
            public bool hasAppliedOffset;
        }

        public struct PrefixState
        {
            public Vector3 baseBefore;
            public Vector3 restoredOffset;
            public bool hadOffset;
        }

        private static readonly ConditionalWeakTable<BotAimingData, ScatterState> _scatterStates
            = new ConditionalWeakTable<BotAimingData, ScatterState>();

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        protected override MethodBase GetTargetMethod()
        {
            // EFT 40743: the obfuscated aiming class is now BotAimingData; the end point is stored in
            // _endTargetPoint by UpdateEndTargetPoint() (the getter is a plain field read now).
            return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.UpdateEndTargetPoint));
        }

        [PatchPrefix]
        public static void Prefix(BotAimingData __instance, out PrefixState __state)
        {
            __state = default;
            if (__instance == null)
                return;

            if (_scatterStates.TryGetValue(__instance, out var state) && state.hasAppliedOffset)
            {
                Vector3 prevOffset = state.lastAppliedOffset;
                state.hasAppliedOffset = false;
                state.lastAppliedOffset = Vector3.zero;

                if (IsFinite(__instance._endTargetPoint) && IsFinite(prevOffset))
                {
                    __instance._endTargetPoint -= prevOffset;
                    __state.restoredOffset = prevOffset;
                    __state.hadOffset = true;
                }
            }

            __state.baseBefore = __instance._endTargetPoint;
        }

        [PatchPostfix]
        public static void Postfix(BotAimingData __instance, BotOwner ____owner, PrefixState __state)
        {
            if (!ThatsLitPlugin.EnabledMod.Value) return;
            if (!ThatsLitPlugin.ForceBlindFireScatter.Value) return;
            if (__instance == null || ____owner == null || ____owner.IsDead) return;

            var role = ____owner.Profile?.Info?.Settings?.Role;
            if (ThatsLitPlugin.PMCOnlyMode.Value && !Utility.IsPMCSpawnType(role))
                return;
            if (!ThatsLitPlugin.IncludeBosses.Value && Utility.GetBotImpactType(role ?? WildSpawnType.assault) == BotImpactType.BOSS)
                return;

            ThatsLitPlugin.swBlindFireScatter.MaybeResume();
            try
            {
                Player botPlayer = ____owner.GetPlayer;
                if (botPlayer == null
                 || (botPlayer.HandsController as Player.FirearmController)?.Blindfire != true)
                    return;

                Vector3 currentBase = __instance._endTargetPoint;
                Vector3 botPos = botPlayer.Position;
                if (!IsFinite(currentBase) || !IsFinite(botPos))
                    return;

                var state = _scatterStates.GetOrCreateValue(__instance);

                // If UpdateEndTargetPoint did not recompute _endTargetPoint, restore the previously
                // applied scatter offset without resampling or drifting.
                if (currentBase == __state.baseBefore)
                {
                    if (__state.hadOffset)
                    {
                        Vector3 restored = currentBase + __state.restoredOffset;
                        if (IsFinite(restored) && (restored - botPos).sqrMagnitude >= 1e-4f)
                        {
                            __instance._endTargetPoint = restored;
                            state.lastAppliedOffset = __state.restoredOffset;
                            state.hasAppliedOffset = true;
                        }
                    }
                    return;
                }

                float dis = Vector3.Distance(currentBase, botPos);
                if (float.IsNaN(dis) || float.IsInfinity(dis) || dis <= 1e-4f)
                    return;

                float now = Time.time;
                if (now >= state.nextResampleTime)
                {
                    state.cachedUnitOffset = UnityEngine.Random.insideUnitSphere;
                    state.nextResampleTime = now + UnityEngine.Random.Range(0.25f, 0.45f);
                }

                float scatterRadius = Mathf.Lerp(0.35f, 5f, Mathf.InverseLerp(3f, 200f, dis));
                scatterRadius = Mathf.Min(scatterRadius, dis * 0.45f);

                Vector3 offset = state.cachedUnitOffset * scatterRadius;
                Vector3 candidate = currentBase + offset;
                if (!IsFinite(candidate) || (candidate - botPos).sqrMagnitude < 1e-4f)
                    return;

                __instance._endTargetPoint = candidate;
                state.lastAppliedOffset = offset;
                state.hasAppliedOffset = true;
                __instance.UpdateLookDir();
            }
            finally
            {
                ThatsLitPlugin.swBlindFireScatter.Stop();
            }
        }
    }
}
