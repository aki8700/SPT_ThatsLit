using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace ThatsLit.Patches.Vision
{
    public class BlindFirePatch : ModulePatch
    {
        public sealed class ScatterState
        {
            public Vector3 cachedUnitOffset;
            public float nextResampleTime;
            public Vector3 lastAppliedOffset;
            public Vector3 lastAppliedPoint;
            private int _applied;

            public void MarkApplied()
            {
                if (Interlocked.Exchange(ref _applied, 1) == 0)
                    Interlocked.Increment(ref _activeAppliedCount);
            }

            public bool TryClearApplied()
            {
                if (Interlocked.Exchange(ref _applied, 0) != 0)
                {
                    Interlocked.Decrement(ref _activeAppliedCount);
                    return true;
                }
                return false;
            }

            ~ScatterState()
            {
                TryClearApplied();
            }
        }

        private static readonly ConditionalWeakTable<BotAimingData, ScatterState> _scatterStates
            = new ConditionalWeakTable<BotAimingData, ScatterState>();
        private static int _activeAppliedCount;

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
        public static void Prefix(BotAimingData __instance, out ScatterState __state)
        {
            __state = null;
            if (__instance == null || Volatile.Read(ref _activeAppliedCount) <= 0)
                return;

            if (_scatterStates.TryGetValue(__instance, out var state))
            {
                __state = state;
                if (state.TryClearApplied())
                {
                    Vector3 prevOffset = state.lastAppliedOffset;
                    Vector3 prevPoint = state.lastAppliedPoint;
                    state.lastAppliedOffset = Vector3.zero;
                    state.lastAppliedPoint = Vector3.zero;

                    if (IsFinite(__instance._endTargetPoint)
                     && IsFinite(prevOffset)
                     && IsFinite(prevPoint)
                     && (__instance._endTargetPoint - prevPoint).sqrMagnitude <= 1e-6f)
                    {
                        __instance._endTargetPoint -= prevOffset;
                    }
                }
            }
        }

        [PatchPostfix]
        public static void Postfix(BotAimingData __instance, BotOwner ____owner, ScatterState __state)
        {
            if (!ThatsLitPlugin.EnabledMod.Value) return;
            if (!ThatsLitPlugin.ForceBlindFireScatter.Value) return;
            if (__instance == null || ____owner == null || ____owner.IsDead) return;

            Player botPlayer = ____owner.GetPlayer;
            if (botPlayer == null
             || (botPlayer.HandsController as Player.FirearmController)?.Blindfire != true)
                return;

            var role = ____owner.Profile?.Info?.Settings?.Role;
            if (ThatsLitPlugin.PMCOnlyMode.Value && !Utility.IsPMCSpawnType(role))
                return;
            if (!ThatsLitPlugin.IncludeBosses.Value && Utility.GetBotImpactType(role ?? WildSpawnType.assault) == BotImpactType.BOSS)
                return;

            ThatsLitPlugin.swBlindFireScatter.MaybeResume();
            try
            {
                Vector3 currentBase = __instance._endTargetPoint;
                Vector3 botPos = botPlayer.Position;
                if (!IsFinite(currentBase) || !IsFinite(botPos))
                    return;

                float dis = Vector3.Distance(currentBase, botPos);
                if (float.IsNaN(dis) || float.IsInfinity(dis) || dis <= 1e-4f)
                    return;

                var state = __state ?? _scatterStates.GetOrCreateValue(__instance);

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
                state.lastAppliedPoint = candidate;
                state.MarkApplied();
                __instance.UpdateLookDir();
            }
            finally
            {
                ThatsLitPlugin.swBlindFireScatter.Stop();
            }
        }
    }
}
