using Comfort.Common;
using EFT;
using ThatsLit.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

using BaseCellClass = GPUInstancer.GPUInstancerCell;
using CellClass = GPUInstancer.GPUInstancerDetailCell;
using SpatialPartitionClass = GPUInstancer.GPUInstancerSpatialPartitioningData<GPUInstancer.GPUInstancerCell>;
using System.Reflection;
using GPUInstancer;
using HarmonyLib;
using System.Diagnostics;
using System.Text.RegularExpressions;
using EFT.Weather;

namespace ThatsLit
{
    public class ThatsLitGameworld : MonoBehaviour
    {
        private const float ThrottlerPruneInterval = 60f;
        private const float ThrottlerEntryTtl = 60f;
        private const int ThrottlerPruneMinCount = 64;
        private const int ThrottlerHardLimit = 512;
        private const float PlayerScanInterval = 0.25f;
        private float _nextPlayerScanTime = float.NegativeInfinity;
        private float _nextThrottlerPruneTime;
        private readonly List<string> _staleThrottlerKeys = new List<string>();

        private void Update()
        {
            if (!Singleton<GameWorld>.Instantiated) return;
            float now = Time.time;
            PruneSingleIdThrottlersIfNeeded(now);
            if (now < _nextPlayerScanTime) return;
            _nextPlayerScanTime = now + PlayerScanInterval;
            var players = GameWorld?.AllAlivePlayersList;
            if (players == null || AllThatsLitPlayers == null) return;
            for (int i = 0; i < players.Count; i++)
            {
                Player player = players[i];
                if (player == null || player.IsAI) continue;
                if (!AllThatsLitPlayers.ContainsKey(player))
                {
                    TrySetupPlayer(player);
                }
            }
        }

        private void PruneSingleIdThrottlersIfNeeded(float now)
        {
            if (singleIdThrottlers == null || singleIdThrottlers.Count <= ThrottlerPruneMinCount)
                return;
            if (now < _nextThrottlerPruneTime && singleIdThrottlers.Count <= ThrottlerHardLimit)
                return;
            _nextThrottlerPruneTime = now + ThrottlerPruneInterval;

            _staleThrottlerKeys.Clear();
            foreach (var kv in singleIdThrottlers)
            {
                var t = kv.Value;
                float latest = t.lastAddedDangerPoint;
                if (t.lastSideLook > latest) latest = t.lastSideLook;
                if (t.lastForceLook > latest) latest = t.lastForceLook;
                if (now - latest > ThrottlerEntryTtl)
                    _staleThrottlerKeys.Add(kv.Key);
            }
            for (int i = 0; i < _staleThrottlerKeys.Count; i++)
                singleIdThrottlers.Remove(_staleThrottlerKeys[i]);
            _staleThrottlerKeys.Clear();

            if (singleIdThrottlers.Count > ThrottlerHardLimit)
                singleIdThrottlers.Clear();
        }

        internal void TrySetupPlayer (Player player)
        {
            if (player == null || AllThatsLitPlayers == null || AllThatsLitPlayers.ContainsKey(player)) return;
            if (!ThatsLitAPI.InvokeShouldSetupPlayer(player)) return;
            var tlp = player.gameObject.GetComponent<ThatsLitPlayer>();
            if (tlp == null)
                tlp = player.gameObject.AddComponent<ThatsLitPlayer>();
            AllThatsLitPlayers.Add(player, tlp);
            tlp.Player = player;
            ThatsLitAPI.InvokeBeforePlayerSetup(tlp);
            tlp.Setup(this);
            if (player == GameWorld?.MainPlayer) MainThatsLitPlayer = tlp;
        }
        private void OnDestroy()
        {
            ThatsLitPlayer.DestroyCameraPrefab();
            try
            {
                if (AllThatsLitPlayers != null)
                {
                    foreach (var p in AllThatsLitPlayers.ToArray())
                    {
                        ComponentHelpers.DestroyComponent(p.Value);
                    }
                }
            }
            catch
            {
                Logger.LogError("Dispose Component Error");
            }

            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            AllThatsLitPlayers?.Clear();
            MainThatsLitPlayer = null;
            ScoreCalculator = null;
            activeRaidSettings = null;
            singleIdThrottlers?.Clear();
            _staleThrottlerKeys.Clear();
            _foliageSpatialGrid = null;
            _foliageGridAttempted = false;
            _foliageInstanceNames.Clear();
            _foliageNameCache.Clear();
            detailPrototypeCache.Clear();
            lastTerrainCollider = null;
            lastColliderTerrain = null;
            terrainProxies.Clear();
            terrainDetailManagers.Clear();
            terrainSpatialPartitions.Clear();
            Array.Clear(_neighborCache, 0, _neighborCache.Length);
            Array.Clear(_cellProne, 0, _cellProne.Length);
            Array.Clear(_cellRegular, 0, _cellRegular.Length);
            _nextPlayerScanTime = float.NegativeInfinity;
            ResetWeatherCache();

            bool wasActive = Singleton<ThatsLitGameworld>.Instance == this;
            if (wasActive)
                Singleton<ThatsLitGameworld>.Instance = null;
            if (wasActive)
                ThatsLitAPI.InvokeGameWorldDestroyed();
        }
        public GameWorld GameWorld => Singleton<GameWorld>.Instance;
        public ThatsLitPlayer MainThatsLitPlayer { get; internal set; }
        public Dictionary<IPlayer, ThatsLitPlayer> AllThatsLitPlayers { get; private set; }
        public ScoreCalculator ScoreCalculator { get; internal set; }
        public RaidSettings activeRaidSettings;
        /// <summary>Resolved location id (null in hideout / unknown). Prefer this over activeRaidSettings.LocationId.</summary>
        public string LocationId { get; private set; }
        public bool IsWinter { get; private set; }
        internal bool foliageUnavailable, terrainDetailsUnavailable;
        internal Dictionary<string, SingleIdThrottler> singleIdThrottlers;

        internal struct SingleIdThrottler
        {
            internal float lastAddedDangerPoint;
            internal float lastSideLook, lastForceLook;
        }

        void Awake ()
        {
            foliageLayerMask = LayerMask.GetMask("Foliage", "Grass", "PlayerSpiritAura");
            singleIdThrottlers = new();
            _nextPlayerScanTime = float.NegativeInfinity;
            _nextThrottlerPruneTime = Time.time + ThrottlerPruneInterval;
            ResetWeatherCache();

            Singleton<ThatsLitGameworld>.Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;

            // EFT 40743: no "No session!" throw. Headless/Fika may not expose a full client session here.
            TarkovApplication app = null;
            try { TarkovApplication.Exist(out app); } catch (Exception e) { Logger.LogWarning($"TarkovApplication lookup failed: {e.Message}"); }
            try { IsWinter = app?.Session?.Season == ESeason.Winter; } catch { IsWinter = false; }
            activeRaidSettings = app?._raidSettings;
            var gameWorld = Singleton<GameWorld>.Instance;
            bool isHideout = gameWorld is HideoutGameWorld;
            LocationId = isHideout ? null : (!string.IsNullOrEmpty(gameWorld?.LocationId) ? gameWorld.LocationId : activeRaidSettings?.LocationId);
            if (string.IsNullOrEmpty(LocationId)) LocationId = null;

            if (isHideout)
            {
                foliageUnavailable = true;
                terrainDetailsUnavailable = true;
            }
            else
            {
                switch (LocationId)
                {
                    case "factory4_night":
                    case "factory4_day":
                    case "laboratory":
                        foliageUnavailable = true;
                        terrainDetailsUnavailable = true;
                        break;
                    default:
                        foliageUnavailable = false;
                        terrainDetailsUnavailable = false;
                        break;
                }
            }

            AllThatsLitPlayers = new Dictionary<IPlayer, ThatsLitPlayer>();

            if (isHideout)
            {
                if (ThatsLitPlugin.EnableHideout.Value) ScoreCalculator = new HideoutScoreCalculator();
            }
            else
            {
                switch (LocationId)
                {
                    case "Lighthouse":
                        if (ThatsLitPlugin.EnableLighthouse.Value) ScoreCalculator = new LighthouseScoreCalculator();
                        break;
                    case "Woods":
                        if (ThatsLitPlugin.EnableWoods.Value) ScoreCalculator = new WoodsScoreCalculator();
                        break;
                    case "factory4_night":
                        if (ThatsLitPlugin.EnableFactoryNight.Value) ScoreCalculator = new NightFactoryScoreCalculator();
                        break;
                    case "factory4_day":
                        ScoreCalculator = null;
                        break;
                    case "bigmap": // Customs
                        if (ThatsLitPlugin.EnableCustoms.Value) ScoreCalculator = new CustomsScoreCalculator();
                        break;
                    case "RezervBase": // Reserve
                        if (ThatsLitPlugin.EnableReserve.Value) ScoreCalculator = new ReserveScoreCalculator();
                        break;
                    case "Interchange":
                        if (ThatsLitPlugin.EnableInterchange.Value) ScoreCalculator = new InterchangeScoreCalculator();
                        break;
                    case "TarkovStreets":
                        if (ThatsLitPlugin.EnableStreets.Value) ScoreCalculator = new StreetsScoreCalculator();
                        break;
                    case "Sandbox":
                    case "Sandbox_high":
                        if (ThatsLitPlugin.EnableGroundZero.Value) ScoreCalculator = new GroundZeroScoreCalculator();
                        break;
                    case "Shoreline":
                        if (ThatsLitPlugin.EnableShoreline.Value) ScoreCalculator = new ShorelineScoreCalculator();
                        break;
                    case "laboratory":
                        // if (ThatsLitPlugin.EnableLab.Value) ScoreCalculator = new LabScoreCalculator();
                        break;
                    default:
                        break;
                }
            }

            ThatsLitAPI.InvokeGameWorldSetup(this);
        }


        private const float WeatherCacheTtl = 0.2f;
        private float _weatherCacheExpireTime = float.NegativeInfinity;
        private float _cachedFog;
        private float _cachedRain;
        private float _cachedCloud;

        private void ResetWeatherCache()
        {
            _weatherCacheExpireTime = float.NegativeInfinity;
            _cachedFog = 0f;
            _cachedRain = 0f;
            _cachedCloud = 0f;
        }

        internal void GetWeatherStats(out float fog, out float rain, out float cloud)
        {
            float now = Time.time;
            if (now < _weatherCacheExpireTime)
            {
                fog = _cachedFog;
                rain = _cachedRain;
                cloud = _cachedCloud;
                return;
            }

            var wc = WeatherController.Instance;
            var curve = wc != null ? wc.WeatherCurve : null;
            if (curve == null)
            {
                _cachedFog = _cachedRain = _cachedCloud = 0f;
            }
            else
            {
                float f = curve.Fog;
                float r = curve.Rain;
                float c = curve.Cloudiness;
                _cachedFog = (float.IsNaN(f) || float.IsInfinity(f)) ? 0f : f;
                _cachedRain = (float.IsNaN(r) || float.IsInfinity(r)) ? 0f : r;
                _cachedCloud = (float.IsNaN(c) || float.IsInfinity(c)) ? 0f : c;
            }

            _weatherCacheExpireTime = now + WeatherCacheTtl;
            fog = _cachedFog;
            rain = _cachedRain;
            cloud = _cachedCloud;
        }
        private LayerMask foliageLayerMask;// PlayerSpiritAura is Visceral Bodies compat
        private FoliageSpatialGrid _foliageSpatialGrid;
        private bool _foliageGridAttempted;

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // Additive map subscenes can add static foliage colliders after initial scan; invalidate so next query rebuilds.
            _foliageSpatialGrid = null;
            _foliageGridAttempted = false;
            _nextPlayerScanTime = float.NegativeInfinity;
            ResetWeatherCache();
        }

        private void OnSceneUnloaded(Scene scene)
        {
            // Additive map subscenes can remove static foliage colliders; invalidate so next query rebuilds.
            _foliageSpatialGrid = null;
            _foliageGridAttempted = false;
            _foliageInstanceNames.Clear();
            terrainProxies.Clear();
            terrainDetailManagers.Clear();
            terrainSpatialPartitions.Clear();
            detailPrototypeCache.Clear();
            lastTerrainCollider = null;
            lastColliderTerrain = null;
            Array.Clear(_neighborCache, 0, _neighborCache.Length);
            Array.Clear(_cellProne, 0, _cellProne.Length);
            Array.Clear(_cellRegular, 0, _cellRegular.Length);
            _nextPlayerScanTime = float.NegativeInfinity;
            ResetWeatherCache();
        }

        // Same pattern/replacement as the former per-call static Regex.Replace; RegexOptions.Compiled does not change matching semantics.
        static readonly Regex foliageNameRegex = new Regex(@"(.+?)\s?(\(\d+\))?", RegexOptions.Compiled);
        // Per-world memo: the normalization is a pure function of the raw GameObject name (finite set per map).
        readonly Dictionary<string, string> _foliageNameCache = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<int, string> _foliageInstanceNames = new Dictionary<int, string>();
        string GetNormalizedFoliageName(string raw)
        {
            if (raw == null) return foliageNameRegex.Replace(raw, "$1"); // Preserve original behavior (ArgumentNullException); fnames are pre-filtered non-blank
            if (!_foliageNameCache.TryGetValue(raw, out var normalized))
            {
                normalized = foliageNameRegex.Replace(raw, "$1");
                _foliageNameCache[raw] = normalized;
            }
            return normalized;
        }

        string ResolveFoliageObjectName(GameObject foliageObject)
        {
            int foliageId = foliageObject.GetInstanceID();
            if (!_foliageInstanceNames.TryGetValue(foliageId, out var fname))
            {
                string raw = foliageObject.name;
                fname = string.IsNullOrWhiteSpace(raw) ? raw : GetNormalizedFoliageName(raw);
                _foliageInstanceNames[foliageId] = fname;
            }
            return fname;
        }

        private void EnsureFoliageSpatialGrid()
        {
            if (_foliageGridAttempted || foliageUnavailable || !ThatsLitPlugin.EnableFoliageSpatialGrid.Value)
                return;
            _foliageGridAttempted = true;
            try
            {
                var sw = Stopwatch.StartNew();
                _foliageSpatialGrid = FoliageSpatialGrid.Build(foliageLayerMask);
                sw.Stop();
                if (_foliageSpatialGrid != null)
                {
                    Logger.LogInfo($"Built FoliageSpatialGrid broadphase for {LocationId ?? "unknown"}: {_foliageSpatialGrid.EntryCount} static colliders in {_foliageSpatialGrid.CellCount} cells ({sw.ElapsedMilliseconds} ms).");
                }
            }
            catch (Exception ex)
            {
                _foliageSpatialGrid = null;
                Logger.LogWarning($"Failed to build FoliageSpatialGrid; falling back to Physics.OverlapSphereNonAlloc: {ex.Message}");
            }
        }

        internal void UpdateFoliageScore(Vector3 bodyPos, PlayerFoliageProfile player)
        {
            if (player == null) return;

            float now = Time.time;
            if (now < player.LastCheckedTime + 0.45f)
                return;
            // Skip if basically standing still
            if ((bodyPos - player.LastCheckedPos).sqrMagnitude < 0.0025f)
                return;

            player.Reset(now, bodyPos);

            if (foliageUnavailable) return;

            bool useSpatialGrid = ThatsLitPlugin.EnableFoliageSpatialGrid.Value;
            if (useSpatialGrid && !_foliageGridAttempted)
            {
                EnsureFoliageSpatialGrid();
            }

            // O(1) conservative broadphase: if no static foliage collider's world AABB can intersect the 4m sphere,
            // skip Physics.OverlapSphereNonAlloc completely (FoliageScore = 0, FoliageCount = 0).
            // When any candidate is nearby, run the exact PhysX query so geometry, ordering, and scores match 100%.
            FoliageSpatialGrid grid = useSpatialGrid ? _foliageSpatialGrid : null;
            if (grid != null && !grid.HasPotentialOverlap(bodyPos, 4f))
            {
                player.IsFoliageSorted = true;
                player.FoliageCount = 0;
                return;
            }

            int castedCount = Physics.OverlapSphereNonAlloc(bodyPos, 4f, player.CastedFoliageColliders, foliageLayerMask);
            int validCount = 0;
            float foliageScore = 0f;
            bool singleSample = ThatsLitPlugin.FoliageSamples.Value == 1;
            var foliageArr = player.Foliage;
            int foliageLength = foliageArr != null ? foliageArr.Length : 0;
            float bestSqrDis = float.PositiveInfinity;
            bool hasBest = false;

            for (int i = 0; i < castedCount; i++)
            {
                Collider casted = player.CastedFoliageColliders[i];
                if (casted == null || casted is TerrainCollider) continue; // Somehow sometimes terrains can be casted
                Transform castedTransform = casted.transform;
                Transform rootTransform = castedTransform.root;
                if (rootTransform != null && rootTransform.gameObject.layer == 8) continue; // Somehow sometimes player spines are tagged PlayerSpiritAura, VB or vanilla?

                Vector3 bodyToFoliage = castedTransform.position - bodyPos;
                float sqrDis = bodyToFoliage.sqrMagnitude;
                if (sqrDis < 0.0625f) foliageScore += 1f;       // 0.25^2
                else if (sqrDis < 0.1225f) foliageScore += 0.9f; // 0.35^2
                else if (sqrDis < 0.25f) foliageScore += 0.8f;   // 0.50^2
                else if (sqrDis < 0.36f) foliageScore += 0.7f;   // 0.60^2
                else if (sqrDis < 0.49f) foliageScore += 0.5f;   // 0.70^2
                else if (sqrDis < 1f) foliageScore += 0.3f;      // 1.00^2
                else if (sqrDis < 4f) foliageScore += 0.2f;      // 2.00^2
                else foliageScore += 0.1f;

                if (foliageLength == 0) continue;
                float horizSqrDis = 0f;
                if (singleSample)
                {
                    horizSqrDis = bodyToFoliage.x * bodyToFoliage.x + bodyToFoliage.z * bodyToFoliage.z;
                    if (hasBest && horizSqrDis >= bestSqrDis) continue;
                }
                else if (validCount >= foliageLength)
                {
                    continue;
                }

                Transform parentTransform = castedTransform.parent;
                GameObject foliageObject = parentTransform != null ? parentTransform.gameObject : casted.gameObject;
                var fname = ResolveFoliageObjectName(foliageObject);
                if (string.IsNullOrWhiteSpace(fname)) continue;

                if (singleSample)
                {
                    bestSqrDis = horizSqrDis;
                    hasBest = true;
                    foliageArr[0] = new FoliageInfo(fname, new Vector2(bodyToFoliage.x, bodyToFoliage.z), 0f);
                    validCount = 1;
                    continue;
                }

                foliageArr[validCount] = new FoliageInfo(fname, new Vector2(bodyToFoliage.x, bodyToFoliage.z), 0f);
                validCount++;
            }

            for (int j = 0; j < validCount; j++)
            {
                var f = foliageArr[j];
                f.dis = f.dir.magnitude; // Use horizontal distance to replace casted 3D distance
                foliageArr[j] = f;
            }
            player.IsFoliageSorted = foliageLength <= 1 || validCount <= 1;

            switch (castedCount)
            {
                case 1:
                    foliageScore /= 3.3f;
                    break;
                case 2:
                    foliageScore /= 2.8f;
                    break;
                case 3:
                    foliageScore /= 2.3f;
                    break;
                case 4:
                    foliageScore /= 1.8f;
                    break;
                case 5:
                case 6:
                    foliageScore /= 1.2f;
                    break;
                case 11:
                case 12:
                case 13:
                    foliageScore /= 1.15f;
                    break;
                case 14:
                case 15:
                case 16:
                    foliageScore /= 1.25f;
                    break;
            }

            player.FoliageScore = foliageScore;
            player.FoliageCount = validCount;
        }

        internal int MaxDetailTypes { get; set; }

        /// <summary>
        /// The 18 <see cref="PlayerTerrainDetailsProfile.detailScoreCache"/> buckets that <see cref="CalculateDetailScore"/> can resolve to
        /// (bucket 0 is the unscaled center used only by <see cref="CalculateCenterDetailScore"/>, bucket 10 is unused).
        /// This order is the wire order of That's Lit Sync's TerrainScorePacket.
        /// </summary>
        internal static readonly int[] ActiveTerrainBuckets = { 5, 15, 1, 2, 3, 4, 6, 7, 8, 9, 11, 12, 13, 14, 16, 17, 18, 19 };
        internal const int ActiveTerrainBucketCount = 18;
        /// <summary>Remote (proxy) bucket scores older than this read as zero concealment (fail-open).</summary>
        internal const float TerrainProxyMaxAge = 3.5f;

        // Per-bucket 5x5 cell index sequences and scaling (+x = East, +y = North, player center = (2, 2)).
        static readonly int[][] bucketCells = BuildBucketCells();
        static readonly float[] bucketScaling = BuildBucketScaling();

        static int[][] BuildBucketCells()
        {
            var t = new int[20][];
            t[5] = Index3x3In5x5(0, 0);   // IterateDetailIndex3x3 (no direction / looking down from afar)
            t[15] = Index3x3In5x5(0, 0);  // IterateDetailIndex3x3 (looking down, < 10m, scaled 4/9)
            // Very close (< 10m) and looking slightly down (-20 ~ -10 deg); +x = E, +y = N
            t[10 + 8] = IndexCrossShape3x3In5x5Center(horizontal: true, N: true); // IterateDetailIndex2x3InversedTN
            t[10 + 9] = Index2x2In5x5(2, 2);                                       // IterateDetailIndex2x2NE
            t[10 + 6] = IndexCrossShape3x3In5x5Center(vertical: true, E: true);    // IterateDetailIndex2x3InversedTE
            t[10 + 3] = Index2x2In5x5(2, 1);                                       // IterateDetailIndex2x2SE
            t[10 + 2] = IndexCrossShape3x3In5x5Center(horizontal: true, S: true);  // IterateDetailIndex2x3InversedTS
            t[10 + 1] = Index2x2In5x5(1, 1);                                       // IterateDetailIndex2x2SW
            t[10 + 4] = IndexCrossShape3x3In5x5Center(vertical: true, W: true);    // IterateDetailIndex2x3InversedTW
            t[10 + 7] = Index2x2In5x5(1, 2);                                       // IterateDetailIndex2x2NW
            // Regular
            t[8] = Index3x3In5x5(0, 1);   // N
            t[9] = Index3x3In5x5(1, 1);   // NE
            t[6] = Index3x3In5x5(1, 0);   // E
            t[3] = Index3x3In5x5(1, -1);  // SE
            t[2] = Index3x3In5x5(0, -1);  // S
            t[1] = Index3x3In5x5(-1, -1); // SW
            t[4] = Index3x3In5x5(-1, 0);  // W
            t[7] = Index3x3In5x5(-1, 1);  // NW
            return t;
        }

        static float[] BuildBucketScaling()
        {
            var s = new float[20];
            for (int i = 0; i < s.Length; i++) s[i] = 1f;
            s[15] = 4f/9f;
            for (int i = 11; i <= 19; i++)
                if (i != 15) s[i] = 9f/4f;
            return s;
        }

        /// xOffset and yOffset decides the center of the 3x3
        static int[] Index3x3In5x5(int xOffset, int yOffset)
        {
            return new int[]
            {
                5 * (1 + yOffset) + 1 + xOffset,
                5 * (1 + yOffset) + 2 + xOffset,
                5 * (1 + yOffset) + 3 + xOffset,

                5 * (2 + yOffset) + 1 + xOffset,
                5 * (2 + yOffset) + 2 + xOffset,
                5 * (2 + yOffset) + 3 + xOffset,

                5 * (3 + yOffset) + 1 + xOffset,
                5 * (3 + yOffset) + 2 + xOffset,
                5 * (3 + yOffset) + 3 + xOffset,
            };
        }

        /// xOffset and yOffset decides the SW corner (min x, min y) of the 2x2
        static int[] Index2x2In5x5(int xOffset, int yOffset)
        {
            if (xOffset < 0 || xOffset > 3 || yOffset < 0 || yOffset > 3) throw new Exception("[That's Lit] Terrain detail grid access out of Bound");
            return new int[]
            {
                5 * yOffset + xOffset,
                5 * yOffset + xOffset + 1,

                5 * (yOffset + 1) + xOffset,
                5 * (yOffset + 1) + xOffset + 1,
            };
        }

        static int[] IndexCrossShape3x3In5x5Center(bool horizontal = false, bool vertical = false, bool N = false, bool E = false, bool S = false, bool W = false)
        {
            var list = new List<int>(5);
            // 5 * 1 + 1;
            if (vertical || S) list.Add(5 * 1 + 2);
            // 5 * 1 + 3;

            if (horizontal || W) list.Add(5 * 2 + 1);
            if (horizontal || vertical) list.Add(5 * 2 + 2);
            if (horizontal || E) list.Add(5 * 2 + 3);

            // 5 * 3 + 1;
            if (vertical || N) list.Add(5 * 3 + 2);
            // 5 * 3 + 3;
            return list.ToArray();
        }

        /// <summary>
        /// Resolve the detailScoreCache bucket for the specified enemy dir, dis, vertical vision angle.
        /// Uses clockwise-positive bearing from North (+Z): N=0, E=+90, S=±180, W=-90.
        /// Returns -1 for non-finite (NaN) inputs.
        /// </summary>
        static int ResolveDetailBucket(Vector3 enemyDirection, float dis, float verticalAxisAngle)
        {
            if (enemyDirection == Vector3.zero) // This should never happens for actual enemies
                return 5;
            if (verticalAxisAngle < -20f) // Looking down and ignore distance and direction
                return dis >= 10 ? 5 : 15; // 15: scaled down mid 3x3

            bool isCloseSlightlyDown = dis < 10f && verticalAxisAngle < -10f;
            var rawFlat = new Vector2(enemyDirection.x, enemyDirection.z);
            if (rawFlat.sqrMagnitude < 1e-8f)
                return isCloseSlightlyDown ? 15 : 5;

            var dirFlat = rawFlat.normalized;
            var angle = -Vector2.SignedAngle(Vector2.up, dirFlat);
            if (isCloseSlightlyDown) // Very close and not looking down
            {
                if (angle >= -22.5f && angle <= 22.5f) return 10 + 8;
                else if (angle >= 22.5f && angle <= 67.5f) return 10 + 9;
                else if (angle >= 67.5f && angle <= 112.5f) return 10 + 6;
                else if (angle >= 112.5f && angle <= 157.5f) return 10 + 3;
                else if (angle >= 157.5f && angle <= 180f || angle >= -180f && angle <= -157.5f) return 10 + 2;
                else if (angle >= -157.5f && angle <= -112.5f) return 10 + 1;
                else if (angle >= -112.5f && angle <= -67.5f) return 10 + 4;
                else if (angle >= -67.5f && angle <= -22.5f) return 10 + 7;
                return -1;
            }
            else
            {
                if (angle >= -22.5f && angle <= 22.5f) return 8;
                else if (angle >= 22.5f && angle <= 67.5f) return 9;
                else if (angle >= 67.5f && angle <= 112.5f) return 6;
                else if (angle >= 112.5f && angle <= 157.5f) return 3;
                else if (angle >= 157.5f && angle <= 180f || angle >= -180f && angle <= -157.5f) return 2;
                else if (angle >= -157.5f && angle <= -112.5f) return 1;
                else if (angle >= -112.5f && angle <= -67.5f) return 4;
                else if (angle >= -67.5f && angle <= -22.5f) return 7;
                return -1;
            }
        }

        /// <summary>
        /// Calculate new or retrieve cached score for the specified enemy dir, dis, vertical vision angle
        /// </summary>
        public TerrainDetailScore CalculateDetailScore(PlayerTerrainDetailsProfile player, Vector3 enemyDirection, float dis, float verticalAxisAngle)
        {
            if (player == null) return default;

            // Remote scores (That's Lit Sync): no local detail maps, only the received buckets. Fail-open when stale.
            if (player.IsProxy)
            {
                int proxyDir = ResolveDetailBucket(enemyDirection, dis, verticalAxisAngle);
                if (proxyDir < 0 || Time.time - player.lastProxyUpdateTime > TerrainProxyMaxAge) return default;
                var proxyCache = player.detailScoreCache[proxyDir];
                return proxyCache.cached ? proxyCache : default;
            }

            if (player.Details5x5 == null) return default; // Could be resizing?

            int dir = ResolveDetailBucket(enemyDirection, dis, verticalAxisAngle);
            if (dir < 0) return default;
            return CalculateDetailBucket(player, dir);
        }

        /// <summary>
        /// Score of one bucket from the local 5x5 detail sample (cached in detailScoreCache until the next sample).
        /// </summary>
        TerrainDetailScore CalculateDetailBucket(PlayerTerrainDetailsProfile player, int dir)
        {
            if (player?.Details5x5 == null || player.DetailTypeStride <= 0) return default;
            TerrainDetailScore cache = player.detailScoreCache[dir];
            if (cache.cached) return cache;

            int[] cells = bucketCells[dir];
            float scaling = bucketScaling[dir];
            for (int c = 0; c < cells.Length; c++)
            {
                int pos = cells[c];
                for (int i = 0; i < player.DetailTypeStride; i++)
                {
                    var info = player.Details5x5[pos * player.DetailTypeStride + i];
                    if (!info.casted) continue;
                    Utility.CalculateDetailScore(info.kind, info.count, out var s1, out var s2);
                    Utility.LogUnknownDetail(info.kind, info.name, info.count);
                    s1 *= scaling;
                    s2 *= scaling;
                    cache.prone += s1;
                    cache.regular += s2;
                }
            }

            cache.cached = true;
            player.detailScoreCache[dir] = cache;
            return cache;
        }

        /// <summary>
        /// Sample all <see cref="ActiveTerrainBuckets"/> of a locally sampled (non-proxy) profile, in wire order.
        /// Buckets that cannot be computed yet (no 5x5 sample) are reported as 0.
        /// </summary>
        internal bool SampleAllTerrainBuckets(PlayerTerrainDetailsProfile player, float[] outProne, float[] outRegular)
        {
            if (player == null || player.IsProxy || !player.HasValidSample
             || outProne == null || outRegular == null
             || outProne.Length < ActiveTerrainBucketCount || outRegular.Length < ActiveTerrainBucketCount)
                return false;

            for (int b = 0; b < ActiveTerrainBucketCount; b++)
            {
                TerrainDetailScore score = player.Details5x5 == null ? default : CalculateDetailBucket(player, ActiveTerrainBuckets[b]);
                outProne[b] = score.prone;
                outRegular[b] = score.regular;
            }
            return true;
        }

        /// <summary>
        /// Store remotely sampled bucket scores (wire order) into a proxy profile.
        /// </summary>
        internal static bool SetProxyTerrainBuckets(PlayerTerrainDetailsProfile player, float[] prone, float[] regular)
        {
            if (player == null || !player.IsProxy
             || prone == null || regular == null
             || prone.Length < ActiveTerrainBucketCount || regular.Length < ActiveTerrainBucketCount)
                return false;

            for (int b = 0; b < ActiveTerrainBucketCount; b++)
            {
                float p = prone[b], r = regular[b];
                if (float.IsNaN(p) || float.IsInfinity(p) || p < 0f) p = 0f;
                if (float.IsNaN(r) || float.IsInfinity(r) || r < 0f) r = 0f;
                player.detailScoreCache[ActiveTerrainBuckets[b]] = new TerrainDetailScore(true, p, r);
            }
            player.lastProxyUpdateTime = Time.time;
            return true;
        }

        public TerrainDetailScore CalculateCenterDetailScore(PlayerTerrainDetailsProfile player, bool unscaled = false)
        {
            TerrainDetailScore cache = default;
            if (player == null || player.DetailTypeStride <= 0) return cache;

            if (!TryGetCache(0, out cache))
            {
                if (player.Details5x5 == null) return cache; // Could be resizing?

                for (int i = 0; i < player.DetailTypeStride; i++)
                {
                    var info = player.Details5x5[(2 * 5 + 2) * player.DetailTypeStride + i];
                    if (!info.casted) continue;
                    Utility.CalculateDetailScore(info.kind, info.count, out var s1, out var s2);
                    Utility.LogUnknownDetail(info.kind, info.name, info.count);
                    cache.prone += s1;
                    cache.regular += s2;
                }

                cache.cached = true;
                player.detailScoreCache[0] = cache;
            }

            if (!unscaled)
            {
                cache.prone *= 9f;
                cache.regular *= 9f;
            }
            return cache;

            bool TryGetCache(int index, out TerrainDetailScore cachedScore)
            {
                cachedScore = player.detailScoreCache[index];
                return cachedScore.cached;
            }
        }

        static readonly FieldInfo _spDataField = AccessTools.Field(typeof(GPUInstancerDetailManager), "spData");
        static readonly FieldInfo _initializingInstancesField = AccessTools.Field(typeof(GPUInstancerTerrainManager), "initalizingInstances");
        static readonly AccessTools.FieldRef<GPUInstancerDetailManager, SpatialPartitionClass> _spDataRef = CreateFieldRef<GPUInstancerDetailManager, SpatialPartitionClass>("spData");
        static readonly AccessTools.FieldRef<GPUInstancerTerrainManager, bool> _initializingInstancesRef = CreateFieldRef<GPUInstancerTerrainManager, bool>("initalizingInstances");

        static AccessTools.FieldRef<TInstance, TField> CreateFieldRef<TInstance, TField>(string fieldName)
        {
            try
            {
                return AccessTools.FieldRefAccess<TInstance, TField>(fieldName);
            }
            catch
            {
                return null;
            }
        }

        static bool IsInitializingInstances(GPUInstancerTerrainManager manager)
        {
            if (_initializingInstancesRef != null)
                return _initializingInstancesRef(manager);
            return _initializingInstancesField != null && (bool)_initializingInstancesField.GetValue(manager);
        }

        static SpatialPartitionClass GetSpatialPartitionData(GPUInstancerDetailManager manager)
        {
            if (_spDataRef != null)
                return _spDataRef(manager);
            return _spDataField?.GetValue(manager) as SpatialPartitionClass;
        }

        static readonly int DetailKindSlotCount = ComputeDetailKindSlotCount();

        static int ComputeDetailKindSlotCount()
        {
            int max = 0;
            foreach (DetailKind k in Enum.GetValues(typeof(DetailKind)))
            {
                int v = (int)k;
                if (v > max) max = v;
            }
            return max + 1;
        }

        readonly struct DetailPrototypeCacheEntry
        {
            internal readonly string[] names;
            internal readonly DetailKind[] kinds;
            internal readonly Dictionary<string, int> nameToIndex;
            internal readonly int[] kindToFirstIndex;

            internal DetailPrototypeCacheEntry(string[] names, DetailKind[] kinds, Dictionary<string, int> nameToIndex, int[] kindToFirstIndex)
            {
                this.names = names;
                this.kinds = kinds;
                this.nameToIndex = nameToIndex;
                this.kindToFirstIndex = kindToFirstIndex;
            }
        }

        static readonly DetailPrototypeCacheEntry EmptyDetailPrototypes = new DetailPrototypeCacheEntry(
            Array.Empty<string>(),
            Array.Empty<DetailKind>(),
            null,
            Array.Empty<int>());

        private const int NeighborLeft = 0;
        private const int NeighborRight = 1;
        private const int NeighborTop = 2;
        private const int NeighborBottom = 3;
        private const int NeighborTopRight = 4;
        private const int NeighborTopLeft = 5;
        private const int NeighborBottomRight = 6;
        private const int NeighborBottomLeft = 7;

        readonly Terrain[] _neighborCache = new Terrain[8];
        readonly float[] _cellProne = new float[25];
        readonly float[] _cellRegular = new float[25];
        readonly Dictionary<Terrain, GPUInstancerTerrainProxy> terrainProxies = new Dictionary<Terrain, GPUInstancerTerrainProxy>();
        readonly Dictionary<Terrain, GPUInstancerDetailManager> terrainDetailManagers = new Dictionary<Terrain, GPUInstancerDetailManager>();
        readonly Dictionary<Terrain, SpatialPartitionClass> terrainSpatialPartitions = new Dictionary<Terrain, SpatialPartitionClass>();
        Collider lastTerrainCollider;
        Terrain lastColliderTerrain;
        readonly Dictionary<GPUInstancerDetailManager, DetailPrototypeCacheEntry> detailPrototypeCache = new Dictionary<GPUInstancerDetailManager, DetailPrototypeCacheEntry>();

        private void PopulateNeighborCache(Terrain terrain)
        {
            Terrain left = terrain.leftNeighbor;
            Terrain right = terrain.rightNeighbor;
            Terrain top = terrain.topNeighbor;
            Terrain bottom = terrain.bottomNeighbor;

            _neighborCache[NeighborLeft] = left;
            _neighborCache[NeighborRight] = right;
            _neighborCache[NeighborTop] = top;
            _neighborCache[NeighborBottom] = bottom;

            Terrain topRight = top != null ? top.rightNeighbor : null;
            if (topRight == null && right != null)
                topRight = right.topNeighbor;
            _neighborCache[NeighborTopRight] = topRight;

            Terrain topLeft = top != null ? top.leftNeighbor : null;
            if (topLeft == null && left != null)
                topLeft = left.topNeighbor;
            _neighborCache[NeighborTopLeft] = topLeft;

            Terrain bottomRight = bottom != null ? bottom.rightNeighbor : null;
            if (bottomRight == null && right != null)
                bottomRight = right.bottomNeighbor;
            _neighborCache[NeighborBottomRight] = bottomRight;

            Terrain bottomLeft = bottom != null ? bottom.leftNeighbor : null;
            if (bottomLeft == null && left != null)
                bottomLeft = left.bottomNeighbor;
            _neighborCache[NeighborBottomLeft] = bottomLeft;
        }

        private void PopulateDetailScoreBuckets(PlayerTerrainDetailsProfile player)
        {
            var scoreCache = player.detailScoreCache;
            if (scoreCache == null || scoreCache.Length < 20)
                return;

            if (player.RecentDetailCount5x5 == 0)
            {
                var zero = new TerrainDetailScore(true, 0f, 0f);
                scoreCache[0] = zero;
                for (int b = 0; b < ActiveTerrainBucketCount; b++)
                    scoreCache[ActiveTerrainBuckets[b]] = zero;
                return;
            }

            scoreCache[0] = new TerrainDetailScore(true, _cellProne[12], _cellRegular[12]);

            for (int b = 0; b < ActiveTerrainBucketCount; b++)
            {
                int dir = ActiveTerrainBuckets[b];
                if (dir == 15)
                {
                    // Bucket 15 shares bucket 5's cells (center 3x3) with 4/9 scaling; bucket 5 precedes 15 in ActiveTerrainBuckets.
                    var center3x3 = scoreCache[5];
                    const float scale15 = 4f / 9f;
                    scoreCache[15] = new TerrainDetailScore(true, center3x3.prone * scale15, center3x3.regular * scale15);
                    continue;
                }

                int[] cells = bucketCells[dir];
                float scaling = bucketScaling[dir];
                float prone = 0f;
                float regular = 0f;
                for (int c = 0; c < cells.Length; c++)
                {
                    int pos = cells[c];
                    prone += _cellProne[pos];
                    regular += _cellRegular[pos];
                }
                scoreCache[dir] = new TerrainDetailScore(true, prone * scaling, regular * scaling);
            }
        }

        DetailPrototypeCacheEntry GetDetailPrototypes(GPUInstancerDetailManager manager)
        {
            if (manager?.prototypeList == null)
                return EmptyDetailPrototypes;

            int count = manager.prototypeList.Count;
            if (!detailPrototypeCache.TryGetValue(manager, out var cached) || cached.names.Length != count)
            {
                var names = new string[count];
                var kinds = new DetailKind[count];
                var nameToIndex = new Dictionary<string, int>(count, StringComparer.Ordinal);
                var kindToFirstIndex = new int[DetailKindSlotCount];
                for (int k = 0; k < kindToFirstIndex.Length; k++)
                    kindToFirstIndex[k] = -1;

                for (int i = 0; i < count; i++)
                {
                    string name = manager.prototypeList[i] != null ? manager.prototypeList[i].name : null;
                    DetailKind kind = Utility.ClassifyDetailName(name);
                    names[i] = name;
                    kinds[i] = kind;
                    if (!string.IsNullOrEmpty(name) && !nameToIndex.ContainsKey(name))
                        nameToIndex[name] = i;
                    int kindSlot = (int)kind;
                    if ((uint)kindSlot < (uint)kindToFirstIndex.Length && kindToFirstIndex[kindSlot] < 0)
                        kindToFirstIndex[kindSlot] = i;
                }

                cached = new DetailPrototypeCacheEntry(names, kinds, nameToIndex, kindToFirstIndex);
                detailPrototypeCache[manager] = cached;
            }
            return cached;
        }

        static bool HasActiveDetailManager()
        {
            var list = GPUInstancerDetailManager.activeManagerList;
            if (list == null || list.Count == 0)
                return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is GPUInstancerDetailManager dm && dm != null && dm.enabled)
                    return true;
            }
            return false;
        }

        static void ClearTerrainDetailSample(PlayerTerrainDetailsProfile player, Vector3 position, bool markValidSample)
        {
            Array.Clear(player.detailScoreCache, 0, player.detailScoreCache.Length);
            if (player.Details5x5 != null)
                Array.Clear(player.Details5x5, 0, player.Details5x5.Length);
            player.RecentDetailCount3x3 = 0;
            player.RecentDetailCount5x5 = 0;
            player.LastCheckedTime = Time.time;
            player.LastCheckedPos = position;
            if (markValidSample)
                player.LastSampledTime = Time.time;
            player.HasValidSample = markValidSample;
        }

        bool TryGetTerrainDetailPartition(Terrain terrain, out GPUInstancerDetailManager manager, out SpatialPartitionClass spData, out bool isInitializing)
        {
            manager = null;
            spData = null;
            isInitializing = false;
            if (!terrain || terrain.terrainData == null || terrain.terrainData.size.x <= 0f || terrain.terrainData.size.z <= 0f)
                return false;

            if (!terrainProxies.TryGetValue(terrain, out var proxy) || !proxy)
            {
                proxy = terrain.GetComponent<GPUInstancerTerrainProxy>();
                if (proxy)
                    terrainProxies[terrain] = proxy;
                else
                    terrainProxies.Remove(terrain);
            }

            bool hadCachedManager = terrainDetailManagers.TryGetValue(terrain, out var cachedManager);
            var currentManager = proxy ? proxy.detailManager : null;
            if (!currentManager)
            {
                if (hadCachedManager && !ReferenceEquals(cachedManager, null))
                    detailPrototypeCache.Remove(cachedManager);
                terrainDetailManagers.Remove(terrain);
                terrainSpatialPartitions.Remove(terrain);
                return false;
            }

            if (!hadCachedManager || !ReferenceEquals(cachedManager, currentManager))
            {
                if (hadCachedManager && !ReferenceEquals(cachedManager, null))
                    detailPrototypeCache.Remove(cachedManager);
                terrainSpatialPartitions.Remove(terrain);
                terrainDetailManagers[terrain] = currentManager;
            }
            manager = currentManager;

            if (!manager.enabled)
            {
                terrainSpatialPartitions.Remove(terrain);
                detailPrototypeCache.Remove(manager);
                isInitializing = false;
                return false;
            }

            if (IsInitializingInstances(manager) || !manager.isInitialized)
            {
                terrainSpatialPartitions.Remove(terrain);
                detailPrototypeCache.Remove(manager);
                isInitializing = true;
                return false;
            }

            if (!terrainSpatialPartitions.TryGetValue(terrain, out spData) || spData == null)
            {
                spData = GetSpatialPartitionData(manager);
                if (spData == null || spData.cellRowAndCollumnCountPerTerrain <= 0)
                {
                    terrainSpatialPartitions.Remove(terrain);
                    isInitializing = true;
                    return false;
                }
                terrainSpatialPartitions[terrain] = spData;
            }

            return true;
        }

        static int SampleDetailFromPartition(SpatialPartitionClass spData, int resolution, int layer, int px, int py, ref int cachedCellX, ref int cachedCellY, ref CellClass cachedCell)
        {
            if (spData == null || resolution <= 0 || px < 0 || px >= resolution || py < 0 || py >= resolution)
                return 0;

            int cellCount = spData.cellRowAndCollumnCountPerTerrain;
            if (cellCount <= 0)
                return 0;

            int resolutionPerCell = resolution / cellCount;
            if (resolutionPerCell <= 0)
                return 0;

            int cellX = Mathf.Min(px / resolutionPerCell, cellCount - 1);
            int cellY = Mathf.Min(py / resolutionPerCell, cellCount - 1);
            if (cellX < 0 || cellX >= cellCount || cellY < 0 || cellY >= cellCount)
                return 0;

            CellClass cell;
            if (cellX == cachedCellX && cellY == cachedCellY)
            {
                cell = cachedCell;
            }
            else
            {
                cachedCellX = cellX;
                cachedCellY = cellY;
                cachedCell = spData.GetCell(BaseCellClass.CalculateHash(cellX, 0, cellY), out BaseCellClass abstractCell)
                    ? abstractCell as CellClass
                    : null;
                cell = cachedCell;
            }

            var detailMapData = cell?.detailMapData;
            if (detailMapData == null || (uint)layer >= (uint)detailMapData.Count)
                return 0;

            int[] layerData = detailMapData[layer];
            if (layerData == null)
                return 0;

            int inCellX = px - cellX * resolutionPerCell;
            int inCellY = py - cellY * resolutionPerCell;
            if ((uint)inCellX >= (uint)resolutionPerCell || (uint)inCellY >= (uint)resolutionPerCell)
                return 0;
            int idx = inCellX + inCellY * resolutionPerCell;
            if ((uint)idx >= (uint)layerData.Length)
                return 0;

            return layerData[idx];
        }

        static int ScaleNeighborCoord(int pos, int currentRes, int neighborRes)
        {
            if (neighborRes == currentRes)
            {
                if (pos < 0) return neighborRes + pos;
                if (pos >= currentRes) return pos - currentRes;
                return pos;
            }
            if (pos < 0)
                return neighborRes + (int)Math.Floor((double)pos * neighborRes / currentRes);
            if (pos >= currentRes)
                return (int)((long)(pos - currentRes) * neighborRes / currentRes);
            return (int)((long)pos * neighborRes / currentRes);
        }

        int SampleNeighborDetail(Terrain neighbor, string prototypeName, DetailKind prototypeKind, int posX, int posY, int currentResolution)
        {
            if (!neighbor || currentResolution <= 0 || !TryGetTerrainDetailPartition(neighbor, out var neighborMgr, out var neighborSpData, out _))
                return 0;

            var protoList = neighborMgr.prototypeList;
            if (protoList == null || protoList.Count == 0)
                return 0;

            var neighborPrototypes = GetDetailPrototypes(neighborMgr);
            int neighborLayer = -1;
            if (!string.IsNullOrEmpty(prototypeName)
                && neighborPrototypes.nameToIndex != null
                && neighborPrototypes.nameToIndex.TryGetValue(prototypeName, out int matchedByName))
            {
                neighborLayer = matchedByName;
            }
            else if (prototypeKind != DetailKind.Unknown)
            {
                int kindSlot = (int)prototypeKind;
                if ((uint)kindSlot < (uint)neighborPrototypes.kindToFirstIndex.Length)
                    neighborLayer = neighborPrototypes.kindToFirstIndex[kindSlot];
            }
            if (neighborLayer < 0 || (uint)neighborLayer >= (uint)protoList.Count)
                return 0;

            var proto = protoList[neighborLayer] as GPUInstancerDetailPrototype;
            if (proto == null)
                return 0;

            int neighborRes = proto.detailResolution;
            if (neighborRes <= 0)
                return 0;

            int nx = ScaleNeighborCoord(posX, currentResolution, neighborRes);
            int ny = ScaleNeighborCoord(posY, currentResolution, neighborRes);

            int dummyCellX = -1, dummyCellY = -1;
            CellClass dummyCell = null;
            return SampleDetailFromPartition(neighborSpData, neighborRes, neighborLayer, nx, ny, ref dummyCellX, ref dummyCellY, ref dummyCell);
        }

        internal void CheckTerrainDetails(Vector3 position, PlayerTerrainDetailsProfile player)
        {
            // Proxy profiles only hold remotely sampled buckets: never re-sample (or clear) them locally,
            // and never let them flip terrainDetailsUnavailable on headless (which has no GPUI detail managers).
            if (player != null && player.IsProxy)
                return;

            if (!terrainDetailsUnavailable && Application.isBatchMode)
            {
                terrainDetailsUnavailable = true;
                Logger.LogInfo($"Batch mode detected, disabling detail check...");
                return;
            }

            if (player == null || terrainDetailsUnavailable)
                return;

            if (player.HasValidSample && (position - player.LastCheckedPos).sqrMagnitude < 0.01f)
            {
                player.LastCheckedTime = Time.time;
                return;
            }

            if (Time.time < player.NextInitRetryTime)
            {
                player.LastCheckedTime = Time.time;
                return;
            }

            if (!HasActiveDetailManager())
            {
                if (player.HasValidSample)
                    ClearTerrainDetailSample(player, position, markValidSample: false);
                else
                    player.LastCheckedTime = Time.time;
                player.NextInitRetryTime = Time.time + 0.5f;
                return;
            }

            var ray = new Ray(position, Vector3.down);
            if (!Physics.Raycast(ray, out var hit, 100, LayersMaskController.TerrainMask))
            {
                ClearTerrainDetailSample(player, position, markValidSample: true);
                return;
            }

            if (lastTerrainCollider != hit.collider || !lastColliderTerrain)
            {
                lastTerrainCollider = hit.collider;
                lastColliderTerrain = hit.collider != null ? hit.collider.GetComponent<Terrain>() : null;
            }
            var terrain = lastColliderTerrain;

            // Non-Terrain colliders or Terrains without GPUI detail proxies have no grass cover: clear stale scores.
            if (!terrain)
            {
                ClearTerrainDetailSample(player, position, markValidSample: true);
                return;
            }

            // While the terrain detail manager / spatial partitioning data is still initializing,
            // keep HasValidSample=false and do NOT lock LastCheckedPos so a stationary player retries
            // without broadcasting fake all-zero terrain scores. Rate-limit retries to 0.5s.
            if (!TryGetTerrainDetailPartition(terrain, out var manager, out var spData, out bool isInitializing))
            {
                if (isInitializing)
                {
                    if (player.HasValidSample)
                        ClearTerrainDetailSample(player, position, markValidSample: false);
                    else
                        player.LastCheckedTime = Time.time;
                    player.NextInitRetryTime = Time.time + 0.5f;
                    return;
                }
                ClearTerrainDetailSample(player, position, markValidSample: true);
                return;
            }

            ClearTerrainDetailSample(player, position, markValidSample: true);

            Vector3 hitRelativePos = hit.point - (terrain.transform.position + terrain.terrainData.bounds.min);
            var currentLocationOnTerrainmap = new Vector2(hitRelativePos.x / terrain.terrainData.size.x, hitRelativePos.z / terrain.terrainData.size.z);

            if (player.Details5x5 == null) // Initialize
            {
                var activeManagers = GPUInstancerDetailManager.activeManagerList;
                if (activeManagers != null)
                {
                    for (int m = 0; m < activeManagers.Count; m++)
                    {
                        var mgr = activeManagers[m];
                        if (mgr?.prototypeList != null && MaxDetailTypes < mgr.prototypeList.Count)
                        {
                            MaxDetailTypes = mgr.prototypeList.Count + 2;
                        }
                    }
                }
                player.Details5x5 = new CastedDetailInfo[MaxDetailTypes * 5 * 5];
                player.DetailTypeStride = MaxDetailTypes;
                Logger.LogInfo($"Set MaxDetailTypes to {MaxDetailTypes}");
            }

            if (manager.prototypeList == null)
                return;

            if (MaxDetailTypes < manager.prototypeList.Count)
            {
                MaxDetailTypes = manager.prototypeList.Count + 2;
                player.Details5x5 = new CastedDetailInfo[MaxDetailTypes * 5 * 5];
                player.DetailTypeStride = MaxDetailTypes;
            }
            else if (player.Details5x5.Length < MaxDetailTypes * 5 * 5)
            {
                player.Details5x5 = new CastedDetailInfo[MaxDetailTypes * 5 * 5];
                player.DetailTypeStride = MaxDetailTypes;
            }

            var prototypes = GetDetailPrototypes(manager);
            var details5x5 = player.Details5x5;
            int stride = player.DetailTypeStride;
            int cellCount = spData.cellRowAndCollumnCountPerTerrain;
            int cachedCellX = -1, cachedCellY = -1;
            CellClass cachedCell = null;
            int recent3x3 = 0;
            int recent5x5 = 0;
            bool neighborsPopulated = false;

            Array.Clear(_cellProne, 0, _cellProne.Length);
            Array.Clear(_cellRegular, 0, _cellRegular.Length);

            try
            {
                var protoList = manager.prototypeList;
                int protoCount = protoList.Count;
                for (int d = 0; d < protoCount; d++)
                {
                    GPUInstancerDetailPrototype gPUInstancerDetailPrototype = protoList[d] as GPUInstancerDetailPrototype;
                    if (gPUInstancerDetailPrototype == null) continue;
                    int resolution = gPUInstancerDetailPrototype.detailResolution;
                    if (resolution <= 0) continue;
                    // Object.name allocates a new managed string per call: fetch it once per prototype instead of once per cell.
                    string prototypeName = prototypes.names[d];
                    DetailKind prototypeKind = prototypes.kinds[d];
                    int centerX = Mathf.Clamp((int)(currentLocationOnTerrainmap.x * resolution), 0, resolution - 1);
                    int centerY = Mathf.Clamp((int)(currentLocationOnTerrainmap.y * resolution), 0, resolution - 1);
                    int minX = centerX - 2;
                    int maxX = minX + 4;
                    int minY = centerY - 2;
                    int maxY = minY + 4;

                    bool inBounds = minX >= 0 && maxX < resolution && minY >= 0 && maxY < resolution;

                    // Fast path: entire 5x5 window lies within a single GPUI spatial cell (y-outer / x-inner for row-major locality).
                    if (inBounds && cellCount > 0)
                    {
                        int resolutionPerCell = resolution / cellCount;
                        if (resolutionPerCell > 0)
                        {
                            int minCellX = Mathf.Min(minX / resolutionPerCell, cellCount - 1);
                            int maxCellX = Mathf.Min(maxX / resolutionPerCell, cellCount - 1);
                            int minCellY = Mathf.Min(minY / resolutionPerCell, cellCount - 1);
                            int maxCellY = Mathf.Min(maxY / resolutionPerCell, cellCount - 1);

                            if (minCellX == maxCellX && minCellY == maxCellY)
                            {
                                CellClass cell;
                                if (minCellX == cachedCellX && minCellY == cachedCellY)
                                {
                                    cell = cachedCell;
                                }
                                else
                                {
                                    cachedCellX = minCellX;
                                    cachedCellY = minCellY;
                                    cachedCell = spData.GetCell(BaseCellClass.CalculateHash(minCellX, 0, minCellY), out BaseCellClass abstractCell)
                                        ? abstractCell as CellClass
                                        : null;
                                    cell = cachedCell;
                                }

                                var detailMapData = cell?.detailMapData;
                                int[] layerData = (detailMapData != null && (uint)d < (uint)detailMapData.Count)
                                    ? detailMapData[d]
                                    : null;

                                if (layerData == null)
                                {
                                    var zeroInfo = new CastedDetailInfo
                                    {
                                        casted = true,
                                        name = prototypeName,
                                        kind = prototypeKind,
                                        count = 0,
                                    };
                                    for (int cellIdx = 0; cellIdx < 25; cellIdx++)
                                        details5x5[cellIdx * stride + d] = zeroInfo;
                                    continue;
                                }

                                int baseInCellX = minX - minCellX * resolutionPerCell;
                                int baseInCellY = minY - minCellY * resolutionPerCell;
                                if (baseInCellX >= 0 && baseInCellX + 4 < resolutionPerCell
                                    && baseInCellY >= 0 && baseInCellY + 4 < resolutionPerCell
                                    && (long)(baseInCellY + 4) * resolutionPerCell + (baseInCellX + 4) < layerData.Length)
                                {
                                    for (int y = 0; y < 5; y++)
                                    {
                                        int rowOffset = (baseInCellY + y) * resolutionPerCell + baseInCellX;
                                        int cellRow = y * 5;
                                        bool yIn3x3 = y >= 1 && y <= 3;
                                        for (int x = 0; x < 5; x++)
                                        {
                                            int count = layerData[rowOffset + x];
                                            int cellIdx = cellRow + x;
                                            details5x5[cellIdx * stride + d] = new CastedDetailInfo
                                            {
                                                casted = true,
                                                name = prototypeName,
                                                kind = prototypeKind,
                                                count = count,
                                            };

                                            if (count > 0)
                                            {
                                                Utility.CalculateDetailScore(prototypeKind, count, out float s1, out float s2);
                                                Utility.LogUnknownDetail(prototypeKind, prototypeName, count);
                                                _cellProne[cellIdx] += s1;
                                                _cellRegular[cellIdx] += s2;
                                                if (yIn3x3 && x >= 1 && x <= 3) recent3x3 += count;
                                                recent5x5 += count;
                                            }
                                        }
                                    }
                                    continue;
                                }
                            }
                        }
                    }

                    if (!inBounds && !neighborsPopulated)
                    {
                        PopulateNeighborCache(terrain);
                        neighborsPopulated = true;
                    }

                    // General path (crosses GPUI cell boundary or terrain edge); y-outer / x-inner for cache locality.
                    for (int y = 0; y < 5; y++)
                    {
                        int posY = minY + y;
                        int cellRow = y * 5;
                        bool yIn3x3 = y >= 1 && y <= 3;
                        for (int x = 0; x < 5; x++)
                        {
                            int posX = minX + x;
                            int count = 0;

                            if (inBounds || (posX >= 0 && posX < resolution && posY >= 0 && posY < resolution))
                            {
                                count = SampleDetailFromPartition(spData, resolution, d, posX, posY, ref cachedCellX, ref cachedCellY, ref cachedCell);
                            }
                            else if (posX < 0 && posY >= 0 && posY < resolution)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborLeft], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posX >= resolution && posY >= 0 && posY < resolution)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborRight], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posY >= resolution && posX >= 0 && posX < resolution)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborTop], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posY < 0 && posX >= 0 && posX < resolution)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborBottom], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posY >= resolution && posX >= resolution)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborTopRight], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posY >= resolution && posX < 0)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborTopLeft], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posY < 0 && posX >= resolution)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborBottomRight], prototypeName, prototypeKind, posX, posY, resolution);
                            }
                            else if (posY < 0 && posX < 0)
                            {
                                count = SampleNeighborDetail(_neighborCache[NeighborBottomLeft], prototypeName, prototypeKind, posX, posY, resolution);
                            }

                            int cellIdx = cellRow + x;
                            details5x5[cellIdx * stride + d] = new CastedDetailInfo
                            {
                                casted = true,
                                name = prototypeName,
                                kind = prototypeKind,
                                count = count,
                            };

                            if (count > 0)
                            {
                                Utility.CalculateDetailScore(prototypeKind, count, out float s1, out float s2);
                                Utility.LogUnknownDetail(prototypeKind, prototypeName, count);
                                _cellProne[cellIdx] += s1;
                                _cellRegular[cellIdx] += s2;
                                if (yIn3x3 && x >= 1 && x <= 3) recent3x3 += count;
                                recent5x5 += count;
                            }
                        }
                    }
                }
            }
            finally
            {
                if (neighborsPopulated)
                    Array.Clear(_neighborCache, 0, _neighborCache.Length);
            }

            player.RecentDetailCount3x3 = recent3x3;
            player.RecentDetailCount5x5 = recent5x5;
            PopulateDetailScoreBuckets(player);
        }
    }

}
