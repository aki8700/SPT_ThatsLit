using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace ThatsLit
{
    public static class ThatsLitAPI
    {
        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool TryGetThatsLitPlayer(Player player, out ThatsLitPlayer tlp)
        {
            tlp = null;
            if (player == null) return false;
            var world = Singleton<ThatsLitGameworld>.Instance;
            if (world == null || world.AllThatsLitPlayers == null) return false;
            return world.AllThatsLitPlayers.TryGetValue(player, out tlp) && tlp != null;
        }

        private static void SafeInvoke(Action handler, string eventName)
        {
            if (handler == null) return;
            foreach (var d in handler.GetInvocationList())
            {
                if (!(d is Action callback)) continue;
                try
                {
                    callback();
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[That's Lit] {eventName} subscriber threw an exception: {ex}");
                }
            }
        }

        private static void SafeInvoke<T>(Action<T> handler, T arg, string eventName)
        {
            if (handler == null) return;
            foreach (var d in handler.GetInvocationList())
            {
                if (!(d is Action<T> callback)) continue;
                try
                {
                    callback(arg);
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[That's Lit] {eventName} subscriber threw an exception: {ex}");
                }
            }
        }

        private static void SafeInvoke<T1, T2, T3>(Action<T1, T2, T3> handler, T1 arg1, T2 arg2, T3 arg3, string eventName)
        {
            if (handler == null) return;
            foreach (var d in handler.GetInvocationList())
            {
                if (!(d is Action<T1, T2, T3> callback)) continue;
                try
                {
                    callback(arg1, arg2, arg3);
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[That's Lit] {eventName} subscriber threw an exception: {ex}");
                }
            }
        }

        public static bool IsBrightnessProxyDirect (ThatsLitPlayer player)
        {
            if (player == null) return false;
            return player.PlayerLitScoreProfile?.IsProxy ?? false;
        }
        public static bool IsBrightnessProxy (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return false;
            return tlp.PlayerLitScoreProfile?.IsProxy ?? false;
        }

        public static void ToggleBrightnessProxyDirect (ThatsLitPlayer player, bool toggle)
        {
            if (player == null) return;
            if (!toggle && player.PlayerLitScoreProfile == null)
            {
                if (player.IsBrightnessProxyRequested)
                    player.ToggleBrightnessProxy(false);
                return;
            }
            if (player.PlayerLitScoreProfile == null)
                player.PlayerLitScoreProfile = new PlayerLitScoreProfile(player);
            if (player.PlayerLitScoreProfile.IsProxy == toggle && player.IsBrightnessProxyRequested == toggle)
                return;
            player.ToggleBrightnessProxy(toggle);
        }

        public static void ToggleBrightnessProxy (Player player, bool toggle)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return;

            ToggleBrightnessProxyDirect(tlp, toggle);
        }

        public static void ResetProxyBrightnessScoreDirect (ThatsLitPlayer player)
        {
            if (player == null) return;
            var profile = player.PlayerLitScoreProfile;
            if (profile?.IsProxy != true) return;
            profile.HasScore = false;
            profile.hasAnyPixelSample = false;
            profile.lastProxyUpdateTime = float.NegativeInfinity;
            profile.frame0 = default;
            profile.litScoreFactor = 0f;
        }

        public static void ResetProxyBrightnessScore (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return;

            ResetProxyBrightnessScoreDirect(tlp);
        }
        public static Action<ThatsLitPlayer> OnBeforePlayerSetupDirect;
        public static void TrySetProxyBrightnessScoreDirect(ThatsLitPlayer player, float score, float ambienceScore)
        {
            if (player == null) return;
            if (!IsFinite(score) || !IsFinite(ambienceScore)) return;
            if (player.IsBrightnessProxyRequested && player.PlayerLitScoreProfile == null)
                ToggleBrightnessProxyDirect(player, true);
            var profile = player.PlayerLitScoreProfile;
            if (profile?.IsProxy != true) return;

            profile.frame0.multiFrameLitScore = Mathf.Clamp(score, -1f, 1f);
            profile.frame0.ambienceScore = Mathf.Clamp(ambienceScore, -2f, 2f);
            profile.HasScore = true;
            profile.lastProxyUpdateTime = Time.time;
        }
        public static bool TrySetProxyBrightnessStateDirect(ThatsLitPlayer player, float score, float ambienceScore, float litScoreFactor, float baseAmbienceScore)
        {
            if (player == null) return false;
            if (!IsFinite(score) || !IsFinite(ambienceScore) || !IsFinite(litScoreFactor) || !IsFinite(baseAmbienceScore))
                return false;
            if (player.IsBrightnessProxyRequested && player.PlayerLitScoreProfile == null)
                ToggleBrightnessProxyDirect(player, true);
            var profile = player.PlayerLitScoreProfile;
            if (profile?.IsProxy != true) return false;

            profile.frame0.multiFrameLitScore = Mathf.Clamp(score, -1f, 1f);
            profile.frame0.ambienceScore = Mathf.Clamp(ambienceScore, -2f, 2f);
            profile.HasScore = true;
            profile.frame0.baseAmbienceScore = Mathf.Clamp(baseAmbienceScore, -2f, 2f);
            profile.litScoreFactor = Mathf.Clamp01(litScoreFactor);
            profile.lastProxyUpdateTime = Time.time;
            return true;
        }
        public static Action<Player> OnBeforePlayerSetup;
        public static void TrySetProxyBrightnessScore(Player player, float score, float ambienceScore)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return;

            TrySetProxyBrightnessScoreDirect(tlp, score, ambienceScore);
        }
        public static bool TrySetProxyBrightnessState(Player player, float score, float ambienceScore, float litScoreFactor, float baseAmbienceScore)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return false;

            return TrySetProxyBrightnessStateDirect(tlp, score, ambienceScore, litScoreFactor, baseAmbienceScore);
        }
        public static float GetLitScoreFactorDirect(ThatsLitPlayer player)
        {
            if (player == null) return 0f;
            return player.PlayerLitScoreProfile?.litScoreFactor ?? 0f;
        }
        public static float GetBaseAmbienceScoreDirect(ThatsLitPlayer player)
        {
            if (player == null) return 0f;
            return player.PlayerLitScoreProfile?.frame0.baseAmbienceScore ?? 0f;
        }

        public static float GetBrightnessScore (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return 0;

            return GetBrightnessScoreDirect(tlp);
        }

        public static float GetAmbienceBrightnessScore (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return 0;

            return GetAmbienceBrightnessScoreDirect(tlp);
        }

        public static float GetBrightnessScoreDirect (ThatsLitPlayer player)
        {
            if (player == null) return 0;
            return player.PlayerLitScoreProfile?.frame0.multiFrameLitScore ?? 0;
        }

        public static float GetAmbienceBrightnessScoreDirect (ThatsLitPlayer player)
        {
            if (player == null) return 0;
            return player.PlayerLitScoreProfile?.frame0.ambienceScore ?? 0;
        }

        public static float GetFoliageScore (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return 0;

            return GetFoliageScoreDirect(tlp);
        }

        public static float GetFoliageScoreDirect (ThatsLitPlayer player)
        {
            if (player == null) return 0;
            return player.Foliage?.FoliageScore ?? 0;
        }
        public static Func<Player, bool> ShouldSetupPlayer;
        internal static bool InvokeShouldSetupPlayer(Player player)
        {
            var handler = ShouldSetupPlayer;
            if (handler == null)
                return true;

            foreach (var d in handler.GetInvocationList())
            {
                if (!(d is Func<Player, bool> callback))
                    continue;
                try
                {
                    if (!callback(player))
                        return false;
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[That's Lit] ShouldSetupPlayer subscriber threw an exception: {ex}");
                }
            }
            return true;
        }
        public static Action<ThatsLitGameworld> OnGameWorldSetup;
        public static Action OnGameWorldDestroyed;
        public static Action OnMainPlayerGUI;
        public static Action<ThatsLitPlayer, float, float> OnPlayerBrightnessScoreCalculatedDirect;
        public static Action<Player, float, float> OnPlayerBrightnessScoreCalculated;
        public static Action<ThatsLitPlayer> OnPlayerSurroundingTerrainSampledDirect;
        public static Action<Player> OnPlayerSurroundingTerrainSampled;

        internal static void InvokeGameWorldSetup(ThatsLitGameworld world)
        {
            SafeInvoke(OnGameWorldSetup, world, nameof(OnGameWorldSetup));
        }

        internal static void InvokeGameWorldDestroyed()
        {
            SafeInvoke(OnGameWorldDestroyed, nameof(OnGameWorldDestroyed));
        }

        internal static void InvokeBeforePlayerSetup(ThatsLitPlayer player)
        {
            if (player == null) return;
            if (player.Player != null)
                SafeInvoke(OnBeforePlayerSetup, player.Player, nameof(OnBeforePlayerSetup));
            SafeInvoke(OnBeforePlayerSetupDirect, player, nameof(OnBeforePlayerSetupDirect));
        }

        internal static void InvokeMainPlayerGUI(ThatsLitPlayer player)
        {
            SafeInvoke(OnMainPlayerGUI, nameof(OnMainPlayerGUI));
        }

        internal static void InvokePlayerBrightnessScoreCalculated(ThatsLitPlayer player, float score, float ambienceScore)
        {
            if (player == null) return;
            SafeInvoke(OnPlayerBrightnessScoreCalculatedDirect, player, score, ambienceScore, nameof(OnPlayerBrightnessScoreCalculatedDirect));
            if (player.Player != null)
                SafeInvoke(OnPlayerBrightnessScoreCalculated, player.Player, score, ambienceScore, nameof(OnPlayerBrightnessScoreCalculated));
        }

        internal static void InvokePlayerSurroundingTerrainSampled(ThatsLitPlayer player)
        {
            if (player == null) return;
            SafeInvoke(OnPlayerSurroundingTerrainSampledDirect, player, nameof(OnPlayerSurroundingTerrainSampledDirect));
            if (player.Player != null)
                SafeInvoke(OnPlayerSurroundingTerrainSampled, player.Player, nameof(OnPlayerSurroundingTerrainSampled));
        }

        // ===== Terrain detail (grass) proxy: lets That's Lit Sync feed remotely sampled grass scores to hosts that
        // cannot sample GPUI detail maps themselves (Fika Headless). =====

        /// <summary>Number of terrain score buckets exchanged by <see cref="SampleAllTerrainBucketsDirect"/> / <see cref="TrySetProxyTerrainScoresDirect"/>.</summary>
        public const int TerrainBucketCount = ThatsLitGameworld.ActiveTerrainBucketCount;

        public static bool IsTerrainProxyDirect (ThatsLitPlayer player)
        {
            if (player == null) return false;
            return player.TerrainDetails?.IsProxy ?? false;
        }

        /// <summary>
        /// Request (or stop) receiving terrain detail scores for this player instead of sampling them locally.
        /// The proxy profile is created even in batchmode (headless) as soon as the game world is set up.
        /// </summary>
        public static void ToggleTerrainProxyDirect (ThatsLitPlayer player, bool toggle)
        {
            if (player == null) return;
            if (player.IsTerrainProxyRequested == toggle && (!toggle || player.TerrainDetails?.IsProxy == true))
                return;
            player.ToggleTerrainProxy(toggle);
        }

        public static void ToggleTerrainProxy (Player player, bool toggle)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return;
            ToggleTerrainProxyDirect(tlp, toggle);
        }

        public static void ResetProxyTerrainScoreDirect (ThatsLitPlayer player)
        {
            if (player == null) return;
            var terrain = player.TerrainDetails;
            if (terrain?.IsProxy != true) return;
            terrain.ResetProxyScore();
        }

        public static void ResetProxyTerrainScore (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return;
            ResetProxyTerrainScoreDirect(tlp);
        }

        /// <summary>
        /// Sample the <see cref="TerrainBucketCount"/> terrain score buckets of a locally sampled player (wire order) into the arrays.
        /// Returns false if the player has no local terrain sample (module disabled / unavailable map / proxy).
        /// </summary>
        public static bool SampleAllTerrainBucketsDirect (ThatsLitPlayer player, float[] outProne, float[] outRegular)
        {
            if (player == null || player.TerrainDetails == null) return false;
            var world = Singleton<ThatsLitGameworld>.Instance;
            if (world == null) return false;
            return world.SampleAllTerrainBuckets(player.TerrainDetails, outProne, outRegular);
        }

        /// <summary>
        /// Apply remotely sampled terrain bucket scores (wire order) to a terrain proxy. Returns false if the player is not a terrain proxy
        /// (or the grass module is disabled / unavailable here).
        /// </summary>
        public static bool TrySetProxyTerrainScoresDirect (ThatsLitPlayer player, float[] prone, float[] regular)
        {
            if (player == null) return false;
            if (player.IsTerrainProxyRequested && player.TerrainDetails == null)
                player.EnsureTerrainProxyProfile();
            if (player.TerrainDetails?.IsProxy != true) return false;
            return ThatsLitGameworld.SetProxyTerrainBuckets(player.TerrainDetails, prone, regular);
        }

        public static bool TrySetProxyTerrainScores (Player player, float[] prone, float[] regular)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return false;
            return TrySetProxyTerrainScoresDirect(tlp, prone, regular);
        }

        public static int GetTerrainDetailCount3x3Direct (ThatsLitPlayer player)
        {
            if (player == null) return 0;
            return player.TerrainDetails?.RecentDetailCount3x3 ?? 0;
        }
        public static int GetTerrainDetailCount5x5Direct (ThatsLitPlayer player)
        {
            if (player == null) return 0;
            return player.TerrainDetails?.RecentDetailCount5x5 ?? 0;
        }
        public static int GetTerrainDetailCount3x3 (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return 0;

            return GetTerrainDetailCount3x3Direct(tlp);
        }
        public static int GetTerrainDetailCount5x5 (Player player)
        {
            if (!TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return 0;

            return GetTerrainDetailCount5x5Direct(tlp);
        }
        public static float GetTerrainDetailScoreCenter3x3Direct (ThatsLitPlayer player)
        {
            var world = Singleton<ThatsLitGameworld>.Instance;
            if (player == null || player.TerrainDetails == null || player.Player == null || world == null || world.AllThatsLitPlayers == null)
                return 0f;
            var score = world.CalculateDetailScore(player.TerrainDetails, Vector3.zero, 0, 0);
            if (player.Player.IsInPronePose)
                return score.prone;

            var pf = Utility.GetPoseFactor(player.Player.PoseLevel, (player.Player.Physical != null && player.Player.Physical.MaxPoseLevel > 0f ? player.Player.Physical.MaxPoseLevel : 1f), player.Player.IsInPronePose);
            return Utility.GetPoseWeightedRegularTerrainScore(pf, score);
        }
        public static LightAndLaserState GetLightAndLaserStateDirect (ThatsLitPlayer player)
        {
            return player != null ? player.LightAndLaserState : default;
        }
        public static bool AnyVisibleLight (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyVisibleLight;
            return false;
        }
        public static bool AnyVisibleLaser (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyVisibleLaser;
            return false;
        }
        public static bool AnyIRLight (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyIRLight;
            return false;
        }
        public static bool AnyIRLaser (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyIRLaser;
            return false;
        }
        public static bool AnyVisibleMain (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyVisibleMain;
            return false;
        }
        public static bool AnyVisibleSub (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyVisibleSub;
            return false;
        }
        public static bool AnyIRMain (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyIRMain;
            return false;
        }
        public static bool AnyIRSub (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.AnyIRSub;
            return false;
        }
        public static float GetMainVisibleLight (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCache.light;
            return 0;
        }
        public static float GetMainVisibleLaser (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCache.laser;
            return 0;
        }
        public static float GetMainIRLight (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCache.irLight;
            return 0;
        }
        public static float GetMainIRLaser (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCache.irLaser;
            return 0;
        }
        public static float GetSheathedVisibleLight (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCacheSub.light;
            return 0;
        }
        public static float GetSheathedVisibleLaser (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCacheSub.laser;
            return 0;
        }
        public static float GetSheathedIRLight (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCacheSub.irLight;
            return 0;
        }
        public static float GetSheathedIRLaser (Player player)
        {
            if (TryGetThatsLitPlayer(player, out ThatsLitPlayer tlp))
                return tlp.LightAndLaserState.deviceStateCacheSub.irLaser;
            return 0;
        }
    }

}
