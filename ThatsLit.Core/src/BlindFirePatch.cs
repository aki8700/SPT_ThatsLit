using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using UnityEngine;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace ThatsLit.Patches.Vision
{
    public class BlindFirePatch : ModulePatch
    {
        public sealed class ScatterState
        {
            public Vector3 cachedUnitOffset;
            public float nextResampleTime;
            public float lastTouchedTime;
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

        private const int PruneThreshold = 64;
        private const float StaleAgeSec = 60f;
        private static readonly object _scatterLock = new object();
        private static readonly Dictionary<IntPtr, ScatterState> _scatterStates
            = new Dictionary<IntPtr, ScatterState>(PruneThreshold);
        private static readonly List<IntPtr> _staleScatterKeys = new List<IntPtr>(PruneThreshold);
        private static float _lastScatterTime;
        private static int _activeAppliedCount;

        internal static void ResetRaidState()
        {
            lock (_scatterLock)
            {
                foreach (var state in _scatterStates.Values)
                    state.TryClearApplied();
                _scatterStates.Clear();
                _staleScatterKeys.Clear();
                _lastScatterTime = 0f;
            }
        }

        private static ScatterState GetOrCreateStateLocked(IntPtr ptr, float now)
        {
            if (now < _lastScatterTime)
            {
                foreach (var existing in _scatterStates.Values)
                    existing.TryClearApplied();
                _scatterStates.Clear();
            }
            _lastScatterTime = now;

            if (_scatterStates.Count > PruneThreshold)
            {
                _staleScatterKeys.Clear();
                foreach (var kv in _scatterStates)
                {
                    if (now - kv.Value.lastTouchedTime > StaleAgeSec)
                    {
                        kv.Value.TryClearApplied();
                        _staleScatterKeys.Add(kv.Key);
                    }
                }
                for (int i = 0; i < _staleScatterKeys.Count; i++)
                    _scatterStates.Remove(_staleScatterKeys[i]);
                _staleScatterKeys.Clear();
            }

            if (!_scatterStates.TryGetValue(ptr, out var state))
            {
                state = new ScatterState();
                _scatterStates[ptr] = state;
            }
            state.lastTouchedTime = now;
            return state;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        protected override MethodBase GetTargetMethod()
        {
            // SPT 5.0.0 (IL2CPP): UpdateEndTargetPoint has CallerCount(0) (tail-called/inlined at the end of CheckDistAndRecalc).
            // Patch CheckDistAndRecalc (CallerCount(1), not inlined, not SharedBody) which invokes UpdateEndTargetPoint.
            return AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.CheckDistAndRecalc));
        }

        [PatchPrefix]
        public static void Prefix(BotAimingData __instance, out ScatterState __state)
        {
            __state = null;
            if (__instance == null || Volatile.Read(ref _activeAppliedCount) <= 0)
                return;

            ScatterState state;
            lock (_scatterLock)
            {
                _scatterStates.TryGetValue(__instance.Pointer, out state);
            }
            if (state != null)
            {
                __state = state;
                state.lastTouchedTime = Time.time;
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
        public static void Postfix(BotAimingData __instance, ScatterState __state)
        {
            if (!ThatsLitPlugin.EnabledMod.Value) return;
            if (!ThatsLitPlugin.ForceBlindFireScatter.Value) return;
            BotOwner owner = __instance?._owner;
            if (__instance == null || owner == null || owner.IsDead) return;

            Player botPlayer = owner.GetPlayer;
            if (botPlayer == null
             || botPlayer.HandsController.TryCast<Player.FirearmController>()?.Blindfire != true)
                return;

            var role = owner.Profile?.Info?.Settings?.Role;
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

                float now = Time.time;
                ScatterState state = __state;
                if (state == null)
                {
                    lock (_scatterLock)
                    {
                        state = GetOrCreateStateLocked(__instance.Pointer, now);
                    }
                }
                else
                {
                    state.lastTouchedTime = now;
                }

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
