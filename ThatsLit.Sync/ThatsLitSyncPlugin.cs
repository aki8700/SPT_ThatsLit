using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.InteropTypes;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.UI;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using UnityEngine;
using static ThatsLit.Sync.AssemblyInfo;

namespace ThatsLit.Sync
{
    public static class AssemblyInfo
    {
        public const string Title = ModName;
        public const string Description = "Optional Fika 3.0 / Headless 2.0 sync plugin for That's Lit";
        public const string Configuration = SPTVersion;
        public const string Company = "";
        public const string Product = ModName;
        public const string Copyright = "Copyright © 2024 BA";
        public const string Trademark = "";
        public const string Culture = "";

        public const int TarkovVersion = 48982;
        public const string EscapeFromTarkov = "EscapeFromTarkov.exe";
        public const string ModName = "aki8700-ThatsLitSync";
        public const string ModVersion = "1.500.0";
        public const string SPTGUID = "com.sptushonka.core";
        public const string SPTVersion = "5.0.0";
    }

    [BepInPlugin("bastudio.thatslit.sync", ModName, ModVersion)]
    [BepInDependency(SPTGUID, SPTVersion)]
    [BepInDependency("bastudio.thatslit", ModVersion)]
    [BepInDependency("com.fika.core", "3.0.0")]
    [BepInDependency("com.fika.headless", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInProcess(EscapeFromTarkov)]
    [DefaultExecutionOrder(100)]
    public class ThatsLitSyncPlugin : BasePlugin
    {
        internal static ThatsLitSyncPlugin Instance { get; private set; }
        public static Dictionary<int, Player> ActivePlayers = new Dictionary<int, Player>();
        public static ConfigEntry<bool> ShowInfo;
        public static ConfigEntry<bool> DebugLog;
        public static ConfigEntry<bool> LogPackets;

        // ===== Brightness score sync =====
        private const float ScoreMinInterval = 0.1f;
        private const float ScoreHeartbeat = 1.5f;
        private const float ServerScoreRelayMinInterval = 0.05f;
        private const float ServerRelayBurstCapacity = 2f;

        private bool isInitialized;
        private IFikaNetworkManager networkManager;
        private FikaServer serverManager;
        private FikaClient clientManager;
        private IFikaGame activeFikaGame;
        private bool raidEnded;
        private bool warnedScoreVersionMismatch;
        private bool warnedTerrainVersionMismatch;
        private float lastScore;
        private float lastAmbienceScore;
        private float lastLitScoreFactor;
        private float lastBaseAmbienceScore;
        private float lastSent = float.NegativeInfinity;

        // ===== Terrain (grass) score sync =====
        // Minimum interval between terrain uploads (the local sample itself runs every ~0.41s while moving).
        private const float TerrainMinInterval = 0.4f;
        // Re-send unchanged values this often (~0.83s effective against Core's 0.41s cadence), well inside the host's 3.5s
        // staleness window (ThatsLitGameworld.TerrainProxyMaxAge), so even two consecutive lost Sequenced packets never drop
        // a stationary (prone-in-grass) player's concealment to zero.
        private const float TerrainHeartbeat = 0.8f;
        // When all 18 buckets are zero (indoors / paved surfaces), initial send + 2 heartbeats survives 2 consecutive drops;
        // after that, silence is equivalent to host staleness (which also returns 0).
        private const int ZeroTerrainConfirmCount = 2;
        private const float ServerTerrainRelayMinInterval = 0.25f;
        private float lastTerrainSent = float.NegativeInfinity;
        // Compile-time guard: fails to build (division by zero) if Core's bucket count and the packet layout ever diverge.
        private const int TerrainBucketCountGuard = 1 / (ThatsLitAPI.TerrainBucketCount == TerrainScorePacket.BucketCount ? 1 : 0);
        private bool hasLastTerrain;
        private int zeroTerrainConfirmSent;
        private TerrainBucketBuffer lastTerrainProne;
        private TerrainBucketBuffer lastTerrainRegular;
        private TerrainBucketBuffer sendTerrainProne;
        private TerrainBucketBuffer sendTerrainRegular;
        private readonly float[] terrainScratchProne = new float[TerrainScorePacket.BucketCount];
        private readonly float[] terrainScratchRegular = new float[TerrainScorePacket.BucketCount];
        private readonly Dictionary<int, ThatsLitPlayer> activeThatsLitPlayers = new Dictionary<int, ThatsLitPlayer>();
        private readonly Dictionary<NetPeer, PeerSyncState> peerStates = new Dictionary<NetPeer, PeerSyncState>();
        private readonly Dictionary<int, NetPeer> netIdToPeer = new Dictionary<int, NetPeer>();
        private readonly List<NetPeer> stalePeers = new List<NetPeer>();
        private readonly List<int> stalePlayerIds = new List<int>();
        private readonly List<ThatsLitPlayer> staleGuiPlayers = new List<ThatsLitPlayer>();
        private readonly HashSet<ThatsLitPlayer> seenGuiPlayers = new HashSet<ThatsLitPlayer>();
        private readonly Dictionary<ThatsLitPlayer, CachedPlayerGuiLabel> guiLabelCache = new Dictionary<ThatsLitPlayer, CachedPlayerGuiLabel>();
        private float nextActivePlayersPruneTime;

        private sealed class PeerSyncState
        {
            public float ScoreTokens;
            public float ScoreLastUpdateTime;
            public float TerrainTokens;
            public float TerrainLastUpdateTime;
            public bool HasBoundNetId;
            public int BoundNetId;
            public Player CachedPlayer;
            public ThatsLitPlayer CachedThatsLitPlayer;
        }

        private sealed class CachedPlayerGuiLabel
        {
            public bool WasProxy;
            public string Nickname;
            public string Label;
        }

        private static bool SameObject(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a is Il2CppObjectBase ia && b is Il2CppObjectBase ib)
                return ia.Pointer == ib.Pointer;
            return false;
        }

        public override void Load()
        {
            Instance = this;
            if (!ThatsLitPlugin.IsInitialized || ThatsLitPlugin.EnabledLighting == null)
            {
                Log.LogWarning("That's Lit Core is not initialized; skipping That's Lit Sync initialization.");
                return;
            }

            isInitialized = true;
            AddComponent<ThatsLitSyncBehaviour>();

            ShowInfo = Config.Bind("Main", "Show Info", true, "Display synced brightness meters for remote players in the That's Lit HUD.");
            LogPackets = Config.Bind("Main", "LogPackets", false, "Log sent, relayed, and received sync packets to the BepInEx log.");
            DebugLog = Config.Bind("Main", "DebugLog", false, "Log player proxy setup and sync lifecycle debug messages.");

            FikaEventDispatcher.SubscribeEvent<FikaGameCreatedEvent>(OnFikaGameCreated);
            FikaEventDispatcher.SubscribeEvent<FikaGameEndedEvent>(OnFikaGameEnded);
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnFikaNetworkManagerCreated);
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnFikaNetworkManagerDestroyed);
            FikaEventDispatcher.SubscribeEvent<PeerDisconnectedEvent>(OnPeerDisconnected);

            ThatsLitAPI.OnGameWorldDestroyed += OnGameWorldDestroyed;
            ThatsLitAPI.ShouldSetupPlayer += ShouldSetupPlayer;
            ThatsLitAPI.OnBeforePlayerSetupDirect += OnBeforePlayerSetupDirect;
            ThatsLitAPI.OnPlayerBrightnessScoreCalculatedDirect += OnPlayerBrightnessScoreCalculatedDirect;
            ThatsLitAPI.OnPlayerSurroundingTerrainSampledDirect += OnPlayerSurroundingTerrainSampledDirect;
            ThatsLitAPI.OnMainPlayerGUI += OnMainPlayerGUI;
        }

        internal void UnloadRuntime()
        {
            if (!isInitialized)
                return;

            isInitialized = false;

            FikaEventDispatcher.UnsubscribeEvent<FikaGameCreatedEvent>(OnFikaGameCreated);
            FikaEventDispatcher.UnsubscribeEvent<FikaGameEndedEvent>(OnFikaGameEnded);
            FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerCreatedEvent>(OnFikaNetworkManagerCreated);
            FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnFikaNetworkManagerDestroyed);
            FikaEventDispatcher.UnsubscribeEvent<PeerDisconnectedEvent>(OnPeerDisconnected);

            ThatsLitAPI.OnGameWorldDestroyed -= OnGameWorldDestroyed;
            ThatsLitAPI.ShouldSetupPlayer -= ShouldSetupPlayer;
            ThatsLitAPI.OnBeforePlayerSetupDirect -= OnBeforePlayerSetupDirect;
            ThatsLitAPI.OnPlayerBrightnessScoreCalculatedDirect -= OnPlayerBrightnessScoreCalculatedDirect;
            ThatsLitAPI.OnPlayerSurroundingTerrainSampledDirect -= OnPlayerSurroundingTerrainSampledDirect;
            ThatsLitAPI.OnMainPlayerGUI -= OnMainPlayerGUI;

            UnregisterNetworkManager();
            ClearRaidState();
        }

        private bool ShouldSetupPlayer(Player player)
        {
            if (player == null || player.IsAI)
                return false;

            var fikaPlayer = player.TryCast<FikaPlayer>();
            if (fikaPlayer != null &&
                (raidEnded || fikaPlayer.IsObservedAI || fikaPlayer.TryCast<FikaBot>() != null))
            {
                return false;
            }

            if (player.IsYourPlayer)
                return !FikaBackendUtils.IsHeadless && !Application.isBatchMode;

            // Fika reserves NetId 1 for the host. The dedicated HeadlessGame has no local player.
            var observedPlayer = player.TryCast<ObservedPlayer>();
            return observedPlayer != null &&
                (!FikaBackendUtils.IsHeadlessGame || observedPlayer.NetId != 1);
        }

        private void OnBeforePlayerSetupDirect(ThatsLitPlayer player)
        {
            var fikaPlayer = player.Player.TryCast<FikaPlayer>();
            if (fikaPlayer == null || !ShouldSetupPlayer(fikaPlayer))
                return;

            if (!fikaPlayer.IsYourPlayer)
            {
                ThatsLitAPI.ToggleBrightnessProxyDirect(player, true);
                // Grass scores come from the owning client too (Fika Headless has no GPUI detail data to sample).
                ThatsLitAPI.ToggleTerrainProxyDirect(player, true);
                if (serverManager != null)
                {
                    // Force immediate broadcast of host's current state to the newly joined / reconnected peer.
                    lastSent = float.NegativeInfinity;
                    ResetTerrainSendState();
                }
            }

            PruneDestroyedActivePlayers();
            ActivePlayers[fikaPlayer.NetId] = fikaPlayer;
            activeThatsLitPlayers[fikaPlayer.NetId] = player;

            if (DebugLog.Value)
                Log.LogInfo($"Player {fikaPlayer.Profile?.Nickname ?? string.Empty} #{fikaPlayer.NetId} set up (proxy: {!fikaPlayer.IsYourPlayer}, terrain proxy: {ThatsLitAPI.IsTerrainProxyDirect(player)}).");
        }

        private void OnMainPlayerGUI()
        {
            if (!ShowInfo.Value)
                return;

            var world = ThatsLitGameworld.Instance;
            if (world?.AllThatsLitPlayers == null || world.AllThatsLitPlayers.Count <= 1)
                return;

            bool isLayout = Event.current == null || Event.current.type == EventType.Layout;

            GUILayout.Label("  [That's Lit Sync]");
            if (ThatsLitPlugin.EnabledLighting != null && !ThatsLitPlugin.EnabledLighting.Value)
                GUILayout.Label("  !Brightness Module OFF!");

            if (isLayout)
                seenGuiPlayers.Clear();

            foreach (var player in world.AllThatsLitPlayers.Values)
            {
                if (player == null || player.Player.TryCast<ObservedPlayer>() == null)
                    continue;

                if (isLayout)
                    seenGuiPlayers.Add(player);

                bool isNew = !guiLabelCache.TryGetValue(player, out var cached);
                if (isNew)
                {
                    cached = new CachedPlayerGuiLabel();
                    guiLabelCache[player] = cached;
                }

                if (isLayout || isNew)
                {
                    bool isProxy = ThatsLitAPI.IsBrightnessProxyDirect(player);
                    string nickname = player.Player.Profile?.Nickname ?? string.Empty;
                    if (cached.Label == null || cached.WasProxy != isProxy || !string.Equals(cached.Nickname, nickname, StringComparison.Ordinal))
                    {
                        cached.WasProxy = isProxy;
                        cached.Nickname = nickname;
                        cached.Label = isProxy ? $"  {nickname}" : $"  {nickname} !Non-Proxy!";
                    }
                }

                GUILayout.Label(cached.Label);
                Utility.GUILayoutDrawAsymetricMeter((int)(ThatsLitAPI.GetBrightnessScoreDirect(player) / 0.0999f));
            }

            if (isLayout && guiLabelCache.Count > seenGuiPlayers.Count)
            {
                staleGuiPlayers.Clear();
                foreach (var cachedPlayer in guiLabelCache.Keys)
                {
                    if (cachedPlayer == null || !seenGuiPlayers.Contains(cachedPlayer))
                        staleGuiPlayers.Add(cachedPlayer);
                }
                for (int i = 0; i < staleGuiPlayers.Count; i++)
                    guiLabelCache.Remove(staleGuiPlayers[i]);
                staleGuiPlayers.Clear();
            }
        }

        private void OnGameWorldDestroyed()
        {
            ClearRaidState();
        }

        private void OnFikaGameCreated(FikaGameCreatedEvent ev)
        {
            activeFikaGame = ev?.Game;
            raidEnded = false;

            if (ThatsLitPlugin.EnabledLighting != null && ThatsLitPlugin.EnabledLighting.Value)
                return;

            const string message = "That's Lit brightness is disabled locally.";
            Log.LogWarning(message);
            if (!FikaBackendUtils.IsHeadless && !Application.isBatchMode)
            {
                NotificationManager.DisplayWarningNotification(message);
                ConsoleScreen.Log(message);
            }
        }

        private void OnFikaGameEnded(FikaGameEndedEvent ev)
        {
            activeFikaGame = null;
            raidEnded = true;
            ClearRaidState();
        }

        private void ClearRaidState()
        {
            ActivePlayers.Clear();
            activeThatsLitPlayers.Clear();
            guiLabelCache.Clear();
            peerStates.Clear();
            netIdToPeer.Clear();
            stalePeers.Clear();
            seenGuiPlayers.Clear();
            staleGuiPlayers.Clear();
            warnedScoreVersionMismatch = false;
            warnedTerrainVersionMismatch = false;
            lastSent = float.NegativeInfinity;
            ResetTerrainSendState();
        }

        internal void Tick()
        {
            if (!isInitialized || raidEnded)
                return;

            if (ActivePlayers.Count == 0 && peerStates.Count == 0)
                return;

            float now = Time.unscaledTime;
            if (now >= nextActivePlayersPruneTime)
            {
                nextActivePlayersPruneTime = now + 5f;
                PruneDestroyedActivePlayers();
                PruneDisconnectedPeerStates();
            }
        }

        private void PruneDestroyedActivePlayers()
        {
            if (ActivePlayers.Count == 0)
                return;

            stalePlayerIds.Clear();
            foreach (var kvp in ActivePlayers)
            {
                if (kvp.Value == null)
                    stalePlayerIds.Add(kvp.Key);
            }
            for (int i = 0; i < stalePlayerIds.Count; i++)
            {
                int id = stalePlayerIds[i];
                ActivePlayers.Remove(id);
                activeThatsLitPlayers.Remove(id);
            }
        }

        private void PruneDisconnectedPeerStates()
        {
            if (peerStates.Count == 0)
                return;

            stalePeers.Clear();
            foreach (var peer in peerStates.Keys)
            {
                if (peer == null || peer.ConnectionState != ConnectionState.Connected)
                    stalePeers.Add(peer);
            }
            for (int i = 0; i < stalePeers.Count; i++)
            {
                var peer = stalePeers[i];
                peerStates.TryGetValue(peer, out var state);
                peerStates.Remove(peer);
                CleanupDisconnectedPeer(peer, state);
            }
            stalePeers.Clear();
        }

        private void CleanupDisconnectedPeer(NetPeer peer, PeerSyncState state)
        {
            var peerPlayer = peer?.Player;
            bool hasNetId = false;
            int disconnectedNetId = 0;
            if (peerPlayer != null)
            {
                disconnectedNetId = peerPlayer.NetId;
                hasNetId = true;
            }
            else if (state != null && state.HasBoundNetId)
            {
                disconnectedNetId = state.BoundNetId;
                hasNetId = true;
            }

            if (!hasNetId)
                return;

            if (netIdToPeer.TryGetValue(disconnectedNetId, out var currentPeer))
            {
                if (!ReferenceEquals(currentPeer, peer))
                    return;
                netIdToPeer.Remove(disconnectedNetId);
            }

            ActivePlayers.TryGetValue(disconnectedNetId, out var trackedPlayer);
            Player expectedPlayer = peerPlayer != null ? (Player)peerPlayer : state?.CachedPlayer;
            // SameObject: a destroyed Player compares == null, but its IL2CPP pointer still identifies whose entry this is.
            bool trackedBelongsToPeer = ReferenceEquals(trackedPlayer, null) || ReferenceEquals(expectedPlayer, null) || SameObject(trackedPlayer, expectedPlayer);
            if (trackedBelongsToPeer)
            {
                ActivePlayers.Remove(disconnectedNetId);
                activeThatsLitPlayers.Remove(disconnectedNetId);
            }
            Player resetTarget = expectedPlayer != null
                ? expectedPlayer
                : (trackedBelongsToPeer ? trackedPlayer : null);
            ResetProxyPlayerState(resetTarget);
        }

        private void ResetTerrainSendState()
        {
            lastTerrainSent = float.NegativeInfinity;
            hasLastTerrain = false;
            zeroTerrainConfirmSent = 0;
        }

        private static void ResetProxyPlayerState(Player player)
        {
            if (player == null)
                return;

            // Clear both brightness and terrain proxy scores immediately so disconnected players
            // cannot retain stale dark/grass concealment. Both API calls are no-ops for non-proxies.
            ThatsLitAPI.ResetProxyBrightnessScore(player);
            ThatsLitAPI.ResetProxyTerrainScore(player);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private PeerSyncState GetOrCreatePeerState(NetPeer peer, float now)
        {
            if (!peerStates.TryGetValue(peer, out var state))
            {
                state = new PeerSyncState
                {
                    ScoreTokens = ServerRelayBurstCapacity,
                    ScoreLastUpdateTime = now,
                    TerrainTokens = ServerRelayBurstCapacity,
                    TerrainLastUpdateTime = now,
                };
                peerStates[peer] = state;
            }
            return state;
        }

        private static bool TryConsumeToken(ref float tokens, ref float lastUpdateTime, float now, float refillInterval)
        {
            float elapsed = now - lastUpdateTime;
            if (elapsed > 0f)
            {
                tokens = Mathf.Min(ServerRelayBurstCapacity, tokens + elapsed / refillInterval);
                lastUpdateTime = now;
            }

            if (tokens < 1f)
                return false;

            tokens -= 1f;
            return true;
        }

        private void OnFikaNetworkManagerCreated(FikaNetworkManagerCreatedEvent ev)
        {
            RegisterNetworkManager(ev.Manager);
        }

        private void RegisterNetworkManager(IFikaNetworkManager manager)
        {
            if (SameObject(networkManager, manager))
                return;

            UnregisterNetworkManager();
            var il2cppManager = manager as Il2CppObjectBase;
            var server = il2cppManager?.TryCast<FikaServer>() ?? manager as FikaServer;
            if (server != null)
            {
                server.RegisterPacket<ScorePacket, NetPeer>(HandlePacketServer);
                server.RegisterPacket<TerrainScorePacket, NetPeer>(HandleTerrainPacketServer);
                serverManager = server;
            }
            else
            {
                var client = il2cppManager?.TryCast<FikaClient>() ?? manager as FikaClient;
                if (client != null)
                {
                    client.RegisterPacket<ScorePacket>(HandlePacketClient);
                    client.RegisterPacket<TerrainScorePacket>(HandleTerrainPacketClient);
                    clientManager = client;
                }
                else
                {
                    return;
                }
            }

            networkManager = manager;
        }

        private void OnFikaNetworkManagerDestroyed(FikaNetworkManagerDestroyedEvent ev)
        {
            if (SameObject(networkManager, ev.Manager))
                UnregisterNetworkManager();
        }

        private void UnregisterNetworkManager()
        {
            networkManager?.UnregisterPacket<ScorePacket>();
            networkManager?.UnregisterPacket<TerrainScorePacket>();
            networkManager = null;
            serverManager = null;
            clientManager = null;
            peerStates.Clear();
            netIdToPeer.Clear();
            stalePeers.Clear();
            lastSent = float.NegativeInfinity;
            ResetTerrainSendState();
        }

        private void OnPeerDisconnected(PeerDisconnectedEvent ev)
        {
            var peer = ev?.Peer;
            if (peer != null)
            {
                peerStates.TryGetValue(peer, out var state);
                peerStates.Remove(peer);
                CleanupDisconnectedPeer(peer, state);
            }

            PruneDestroyedActivePlayers();
            if (ev != null && SameObject(networkManager, ev.NetworkManager) && clientManager != null)
            {
                lastSent = float.NegativeInfinity;
                ResetTerrainSendState();
            }
        }

        private bool TryResolveRemotePlayer(int netId, NetPeer senderPeer, PeerSyncState peerState, out ThatsLitPlayer tlp)
        {
            if (senderPeer == null)
            {
                if (activeThatsLitPlayers.TryGetValue(netId, out tlp))
                {
                    if (tlp != null && tlp.Player != null)
                        return !tlp.Player.IsYourPlayer;
                    activeThatsLitPlayers.Remove(netId);
                }

                if (!ActivePlayers.TryGetValue(netId, out var clientPlayer))
                {
                    tlp = null;
                    return false;
                }

                if (clientPlayer == null)
                {
                    ActivePlayers.Remove(netId);
                    tlp = null;
                    return false;
                }

                if (clientPlayer.IsYourPlayer)
                {
                    tlp = null;
                    return false;
                }

                var clientAllPlayers = ThatsLitGameworld.Instance?.AllThatsLitPlayers;
                if (clientAllPlayers != null && clientAllPlayers.TryGetValue(clientPlayer, out tlp) && tlp != null)
                {
                    activeThatsLitPlayers[netId] = tlp;
                    return true;
                }

                tlp = null;
                return false;
            }

            var peerPlayer = senderPeer.Player;

            // Steady-state fast path: zero extra dictionary lookups when peer binding & Unity objects are still valid.
            if (peerState != null &&
                peerState.HasBoundNetId &&
                peerState.BoundNetId == netId &&
                peerState.CachedPlayer != null &&
                peerState.CachedThatsLitPlayer != null &&
                !peerState.CachedPlayer.IsYourPlayer)
            {
                if (peerPlayer != null)
                {
                    if (SameObject(peerPlayer, peerState.CachedPlayer) && peerPlayer.NetId == netId)
                    {
                        tlp = peerState.CachedThatsLitPlayer;
                        return true;
                    }
                }
                else if (netIdToPeer.TryGetValue(netId, out var cachedOwner) && ReferenceEquals(cachedOwner, senderPeer))
                {
                    tlp = peerState.CachedThatsLitPlayer;
                    return true;
                }
            }

            Player player;
            tlp = null;
            var allPlayers = ThatsLitGameworld.Instance?.AllThatsLitPlayers;

            if (peerPlayer != null)
            {
                if (peerPlayer.NetId != netId)
                    return false;

                if (!ActivePlayers.TryGetValue(netId, out player) || player == null)
                {
                    ActivePlayers.Remove(netId);
                    activeThatsLitPlayers.Remove(netId);
                    var fp = peerPlayer.TryCast<FikaPlayer>();
                    if (fp != null &&
                        ShouldSetupPlayer(fp) &&
                        allPlayers != null &&
                        allPlayers.TryGetValue(fp, out tlp) &&
                        tlp != null)
                    {
                        ActivePlayers[netId] = fp;
                        activeThatsLitPlayers[netId] = tlp;
                        if (!fp.IsYourPlayer)
                        {
                            ThatsLitAPI.ToggleBrightnessProxyDirect(tlp, true);
                            ThatsLitAPI.ToggleTerrainProxyDirect(tlp, true);
                        }
                        player = fp;
                        if (DebugLog.Value)
                            Log.LogInfo($"Recovered active remote player {fp.Profile?.Nickname ?? string.Empty} #{fp.NetId} after reconnect.");
                    }
                    else
                    {
                        tlp = null;
                        return false;
                    }
                }

                if (player == null || player.IsYourPlayer || !SameObject(peerPlayer, player))
                {
                    tlp = null;
                    return false;
                }
            }
            else
            {
                if (peerState != null && peerState.HasBoundNetId && peerState.BoundNetId != netId)
                    return false;

                if (netIdToPeer.TryGetValue(netId, out var ownerPeer) &&
                    !ReferenceEquals(ownerPeer, senderPeer) &&
                    ownerPeer != null &&
                    ownerPeer.ConnectionState == ConnectionState.Connected)
                {
                    return false;
                }

                if (!ActivePlayers.TryGetValue(netId, out player) || player == null)
                {
                    ActivePlayers.Remove(netId);
                    activeThatsLitPlayers.Remove(netId);
                    player = null;
                    if (allPlayers != null)
                    {
                        foreach (var kvp in allPlayers)
                        {
                            var observed = kvp.Key.TryCast<ObservedPlayer>();
                            if (observed != null &&
                                kvp.Value != null &&
                                observed.NetId == netId &&
                                !observed.IsYourPlayer &&
                                ShouldSetupPlayer(observed))
                            {
                                ActivePlayers[netId] = observed;
                                activeThatsLitPlayers[netId] = kvp.Value;
                                ThatsLitAPI.ToggleBrightnessProxyDirect(kvp.Value, true);
                                ThatsLitAPI.ToggleTerrainProxyDirect(kvp.Value, true);
                                player = observed;
                                tlp = kvp.Value;
                                if (DebugLog.Value)
                                    Log.LogInfo($"Recovered active remote player {observed.Profile?.Nickname ?? string.Empty} #{observed.NetId} after reconnect.");
                                break;
                            }
                        }
                    }
                }

                if (player == null || player.IsYourPlayer || player.TryCast<ObservedPlayer>() == null || !ShouldSetupPlayer(player))
                {
                    tlp = null;
                    return false;
                }
            }

            if (tlp == null)
            {
                if (!activeThatsLitPlayers.TryGetValue(netId, out tlp) || tlp == null)
                {
                    if (allPlayers == null || !allPlayers.TryGetValue(player, out tlp) || tlp == null)
                    {
                        tlp = null;
                        return false;
                    }
                    activeThatsLitPlayers[netId] = tlp;
                }
            }

            if (peerState != null)
            {
                if (peerState.HasBoundNetId && peerState.BoundNetId != netId)
                {
                    if (netIdToPeer.TryGetValue(peerState.BoundNetId, out var previousOwner) && ReferenceEquals(previousOwner, senderPeer))
                        netIdToPeer.Remove(peerState.BoundNetId);
                }

                peerState.HasBoundNetId = true;
                peerState.BoundNetId = netId;
                peerState.CachedPlayer = player;
                peerState.CachedThatsLitPlayer = tlp;
            }

            netIdToPeer[netId] = senderPeer;
            return true;
        }

        private static bool IsValidPacket(in ScorePacket packet)
        {
            if (packet.version != ScorePacket.CurrentVersion)
                return false;
            if (!IsFinite(packet.score) || packet.score < -5f || packet.score > 5f)
                return false;
            if (!IsFinite(packet.ambienceScore) || packet.ambienceScore < -5f || packet.ambienceScore > 5f)
                return false;
            if (!IsFinite(packet.litScoreFactor) || packet.litScoreFactor < 0f || packet.litScoreFactor > 10f)
                return false;
            if (!IsFinite(packet.baseAmbienceScore) || packet.baseAmbienceScore < -5f || packet.baseAmbienceScore > 5f)
                return false;
            return true;
        }

        private bool TryApplyRemoteScore(in ScorePacket packet, NetPeer senderPeer = null, PeerSyncState peerState = null)
        {
            if (raidEnded)
                return false;

            if (packet.version != ScorePacket.CurrentVersion)
            {
                if (packet.version != 0 && !warnedScoreVersionMismatch)
                {
                    warnedScoreVersionMismatch = true;
                    Log.LogWarning($"Dropping ScorePacket with mismatched protocol version {packet.version} (expected {ScorePacket.CurrentVersion}). Ensure all clients and host run the same That's Lit Sync version.");
                }
                return false;
            }

            if (!IsValidPacket(in packet) || !TryResolveRemotePlayer(packet.netId, senderPeer, peerState, out var tlp))
                return false;

            return ThatsLitAPI.TrySetProxyBrightnessStateDirect(tlp, packet.score, packet.ambienceScore, packet.litScoreFactor, packet.baseAmbienceScore);
        }

        private void HandlePacketServer(ScorePacket packet, NetPeer peer)
        {
            var server = serverManager;
            if (server == null || !server.Started || peer == null)
                return;

            float now = Time.unscaledTime;
            var peerState = GetOrCreatePeerState(peer, now);
            if (!TryConsumeToken(ref peerState.ScoreTokens, ref peerState.ScoreLastUpdateTime, now, ServerScoreRelayMinInterval))
                return;

            if (!TryApplyRemoteScore(in packet, peer, peerState))
                return;

            server.SendData(ref packet, DeliveryMethod.Sequenced, peer);
            if (LogPackets.Value)
                Log.LogInfo($"Relayed #{packet.netId} {packet.score:F2}/{packet.ambienceScore:F2}/{packet.litScoreFactor:F2}/{packet.baseAmbienceScore:F2} at f{Time.frameCount}.");
        }

        private void HandlePacketClient(ScorePacket packet)
        {
            if (TryApplyRemoteScore(in packet) && LogPackets.Value)
                Log.LogInfo($"Received #{packet.netId} {packet.score:F2}/{packet.ambienceScore:F2}/{packet.litScoreFactor:F2}/{packet.baseAmbienceScore:F2} at f{Time.frameCount}.");
        }

        private void OnPlayerBrightnessScoreCalculatedDirect(ThatsLitPlayer player, float score, float ambienceScore)
        {
            var fikaPlayer = player.Player.TryCast<FikaPlayer>();
            if (raidEnded || FikaBackendUtils.IsHeadless || Application.isBatchMode ||
                fikaPlayer == null || !fikaPlayer.IsYourPlayer)
            {
                return;
            }

            float now = Time.time;
            if (now - lastSent < ScoreMinInterval)
                return;

            if (activeFikaGame?.GameController?.GameInstance?.Status != GameStatus.Started)
                return;

            FikaServer server = serverManager;
            FikaClient client = clientManager;
            bool canSendServer = server != null && server.Started && !FikaBackendUtils.IsSinglePlayer;
            bool canSendClient = !canSendServer && client != null &&
                                 client.ServerConnection?.ConnectionState == ConnectionState.Connected;
            if (!canSendServer && !canSendClient)
                return;

            float litScoreFactor = ThatsLitAPI.GetLitScoreFactorDirect(player);
            float baseAmbienceScore = ThatsLitAPI.GetBaseAmbienceScoreDirect(player);
            var packet = new ScorePacket(fikaPlayer.NetId, score, ambienceScore, litScoreFactor, baseAmbienceScore);
            if (!IsValidPacket(in packet))
                return;

            var threshold = Mathf.Abs(score) > 0.65f ? 0.015f : 0.035f;
            float delta = Mathf.Abs(lastScore - score)
                        + Mathf.Abs(lastAmbienceScore - ambienceScore)
                        + Mathf.Abs(lastLitScoreFactor - litScoreFactor)
                        + Mathf.Abs(lastBaseAmbienceScore - baseAmbienceScore);
            if (delta <= threshold && now - lastSent < ScoreHeartbeat)
            {
                return;
            }

            if (canSendServer)
            {
                server.SendData(ref packet, DeliveryMethod.Sequenced);
                if (LogPackets.Value)
                    Log.LogInfo($"Broadcast #{packet.netId} {score:F2}/{ambienceScore:F2}/{litScoreFactor:F2}/{baseAmbienceScore:F2} at f{Time.frameCount}.");
            }
            else
            {
                client.SendData(ref packet, DeliveryMethod.Sequenced);
                if (LogPackets.Value)
                    Log.LogInfo($"Uploaded #{packet.netId} {score:F2}/{ambienceScore:F2}/{litScoreFactor:F2}/{baseAmbienceScore:F2} at f{Time.frameCount}.");
            }

            lastSent = now;
            lastScore = score;
            lastAmbienceScore = ambienceScore;
            lastLitScoreFactor = litScoreFactor;
            lastBaseAmbienceScore = baseAmbienceScore;
        }

        // ===== Terrain (grass) score sync =====

        private static bool IsValidTerrainPacket(in TerrainScorePacket packet)
        {
            if (packet.version != TerrainScorePacket.CurrentVersion)
                return false;
            return packet.prone.IsAllValid() && packet.regular.IsAllValid();
        }

        private bool TryApplyRemoteTerrain(in TerrainScorePacket packet, NetPeer senderPeer = null, PeerSyncState peerState = null)
        {
            if (raidEnded)
                return false;

            if (packet.version != TerrainScorePacket.CurrentVersion)
            {
                if (packet.version != 0 && !warnedTerrainVersionMismatch)
                {
                    warnedTerrainVersionMismatch = true;
                    Log.LogWarning($"Dropping TerrainScorePacket with mismatched protocol version {packet.version} (expected {TerrainScorePacket.CurrentVersion}). Ensure all clients and host run the same That's Lit Sync version.");
                }
                return false;
            }

            if (!IsValidTerrainPacket(in packet) || !TryResolveRemotePlayer(packet.netId, senderPeer, peerState, out var tlp))
                return false;

            packet.prone.DecodeTo(terrainScratchProne);
            packet.regular.DecodeTo(terrainScratchRegular);
            return ThatsLitAPI.TrySetProxyTerrainScoresDirect(tlp, terrainScratchProne, terrainScratchRegular);
        }

        private void HandleTerrainPacketServer(TerrainScorePacket packet, NetPeer peer)
        {
            var server = serverManager;
            if (server == null || !server.Started || peer == null)
                return;

            float now = Time.unscaledTime;
            var peerState = GetOrCreatePeerState(peer, now);
            if (!TryConsumeToken(ref peerState.TerrainTokens, ref peerState.TerrainLastUpdateTime, now, ServerTerrainRelayMinInterval))
                return;

            if (!TryApplyRemoteTerrain(in packet, peer, peerState))
                return;

            // Terrain scores are only consumed by AI vision on the host; do not relay to other clients.
            if (LogPackets.Value)
                Log.LogInfo($"Applied terrain #{packet.netId} (5: {TerrainScorePacket.Decode(packet.prone.B0):F3}/{TerrainScorePacket.Decode(packet.regular.B0):F3}) at f{Time.frameCount}.");
        }

        private void HandleTerrainPacketClient(TerrainScorePacket packet)
        {
            if (TryApplyRemoteTerrain(in packet) && LogPackets.Value)
                Log.LogInfo($"Received terrain #{packet.netId} (5: {TerrainScorePacket.Decode(packet.prone.B0):F3}/{TerrainScorePacket.Decode(packet.regular.B0):F3}) at f{Time.frameCount}.");
        }

        private void OnPlayerSurroundingTerrainSampledDirect(ThatsLitPlayer player)
        {
            var fikaPlayer = player.Player.TryCast<FikaPlayer>();
            if (raidEnded || FikaBackendUtils.IsHeadless || Application.isBatchMode ||
                fikaPlayer == null || !fikaPlayer.IsYourPlayer)
            {
                return;
            }

            // The sampled event can fire every frame while standing still: rate-limit before doing any work.
            float now = Time.time;
            if (now - lastTerrainSent < TerrainMinInterval)
                return;

            if (activeFikaGame?.GameController?.GameInstance?.Status != GameStatus.Started)
                return;

            // Only clients upload terrain scores to the host (host evaluates its own local player directly).
            FikaClient client = clientManager;
            if (client == null || client.ServerConnection?.ConnectionState != ConnectionState.Connected)
                return;

            if (!ThatsLitAPI.SampleAllTerrainBucketsDirect(player, terrainScratchProne, terrainScratchRegular))
                return;

            bool changed = !hasLastTerrain;
            bool anyNonZero = false;
            for (int i = 0; i < TerrainScorePacket.BucketCount; i++)
            {
                ushort p = TerrainScorePacket.Encode(terrainScratchProne[i]);
                ushort r = TerrainScorePacket.Encode(terrainScratchRegular[i]);
                sendTerrainProne[i] = p;
                sendTerrainRegular[i] = r;
                if ((p | r) != 0)
                    anyNonZero = true;
                if (p != lastTerrainProne[i] || r != lastTerrainRegular[i])
                    changed = true;
            }
            if (!changed)
            {
                if (!anyNonZero && zeroTerrainConfirmSent >= ZeroTerrainConfirmCount)
                    return;
                if (now - lastTerrainSent < TerrainHeartbeat)
                    return;
            }

            var packet = new TerrainScorePacket
            {
                version = TerrainScorePacket.CurrentVersion,
                netId = fikaPlayer.NetId,
                prone = sendTerrainProne,
                regular = sendTerrainRegular,
            };

            client.SendData(ref packet, DeliveryMethod.Sequenced);

            lastTerrainSent = now;
            hasLastTerrain = true;
            lastTerrainProne = sendTerrainProne;
            lastTerrainRegular = sendTerrainRegular;
            zeroTerrainConfirmSent = anyNonZero ? 0 : (changed ? 0 : zeroTerrainConfirmSent + 1);
            if (LogPackets.Value)
                Log.LogInfo($"Uploaded terrain #{packet.netId} (5: {terrainScratchProne[0]:F3}/{terrainScratchRegular[0]:F3}, changed: {changed}) at f{Time.frameCount}.");
        }
    }
}
