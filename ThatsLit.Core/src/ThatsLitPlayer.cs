using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.EnvironmentEffect;
using EFT.UI;
using EFT.Weather;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ThatsLit
{
    // TODO:
    // # Experiment: Full body lit check
    // Assign player thorax to layer N and set ShadowCastingMode on
    // un-cull N for all Lights
    // Cull N for FPS cam
    // Un-Cull N for TL cam
    // ! Could breaks Vision check?
    public class ThatsLitPlayer : MonoBehaviour
    {
        public ThatsLitPlayer(IntPtr ptr) : base(ptr) { }

        public const int DEBUG_INTERVAL = 19;
        public static bool IsDebugSampleFrame { get => ThatsLitPlugin.DebugInfo.Value && Time.frameCount % DEBUG_INTERVAL == 0; }
        readonly int RESOLUTION = 32 * ThatsLitPlugin.ResLevel.Value;
        public const int POWER = 3;
        public CustomRenderTexture rt;
        Texture slowRT;
        public Camera cam, envCam;
        public RawImage display;
        public PlayerDebugInfo DebugInfo { get; internal set; }
        public LightAndLaserState LightAndLaserState { get; internal set; }
        float setupTime;
        float lastCheckedLights = float.NegativeInfinity;
        public RaidSettings ActiveRaidSettings => gameworld?.activeRaidSettings;
        public Player Player { get; internal set; }
        public float fog, rain, cloud;
        CommandBuffer _readbackCmd;
        float _readbackSubmittedTime;
        const float InitialIndoorSpawnOffsetSeconds = 10f;
        internal float lastOutside;
        /// <summary>
        /// 0~10
        /// </summary>
        internal float ambienceShadownRating;
        /// <summary>
        /// Used in ScoreCalculator
        /// </summary>
        internal float AmbienceShadowFactor => Mathf.Pow(ambienceShadownRating / 10f, 2); 
        internal float bunkerTimeClamped;
        internal float lastInBunkerTime, lastOutBunkerTime;
        internal Vector3 lastInBunderPos;
        internal PlayerTerrainDetailsProfile TerrainDetails;
        float terrainScoreHintProne, terrainScoreHintRegular;
        internal PlayerFoliageProfile Foliage;
        internal PlayerLitScoreProfile PlayerLitScoreProfile { get; set;}
        internal Vector3 lastShotVector;
        internal float lastShotTime;
        float lastBrightnessScoreNotificationTime = float.NegativeInfinity;
        internal static readonly LayerMask ambienceRaycastMask = (1 << LayerMask.NameToLayer("Terrain")) | (1 << LayerMask.NameToLayer("HighPolyCollider")) | (1 << LayerMask.NameToLayer("Grass")) | (1 << LayerMask.NameToLayer("Foliage"));
        // CheckEffectDelegate (reflection + CreateDelegate on Player.ActiveHealthController) was removed:
        // Fika ObservedPlayer has no ActiveHealthController, which made CreateDelegate throw ArgumentException.
        // Use Player?.ActiveHealthController?.HasStimulatorBuff(...) directly instead.
        static int prefabCreatedFrame = -1;
        internal RaycastHit flashLightHit;
        internal BotOwner lastNearest;
        ThatsLitGameworld gameworld;
        static Camera prefab;
        private static bool prefabVolumetricLightRenderer;
        int cameraThrottleFrequency = 1;
        int _camAngleIndex;
        int _renderedAngleIndex;
        int _pendingReadbackAngle;
        bool _hasUnreadRender;
        float _lastCamRenderTime = -1000f;
        float _lastWakeShotTime = -1f;
        float _nextDebugCopyTime;
        Vector3 _lastCamRenderPos;
        Vector3 _lastCamRenderForward;
        float _lastCamRenderPose;
        bool _lastCamRenderProne;
        LightAndLaserState _lastCamRenderLights;
        float _lastCamRenderShadow;
        int _camWakeSweepRemaining = 6;
        int _camWarmupRemaining = 6;

        static readonly WaitForSeconds[] PeekWaits = new WaitForSeconds[]
        {
            new WaitForSeconds(1.0f),
            new WaitForSeconds(1.5f),
            new WaitForSeconds(2.0f),
            new WaitForSeconds(2.5f),
            new WaitForSeconds(3.0f),
            new WaitForSeconds(3.5f),
            new WaitForSeconds(4.0f),
        };

        void ResetCameraCacheState()
        {
            _camAngleIndex = 0;
            _renderedAngleIndex = 0;
            _pendingReadbackAngle = 0;
            _hasUnreadRender = false;
            _lastCamRenderTime = -1000f;
            _lastWakeShotTime = -1f;
            _nextDebugCopyTime = 0f;
            _lastCamRenderForward = Vector3.zero;
            _camWakeSweepRemaining = 6;
            _camWarmupRemaining = 6;
            PlayerLitScoreProfile?.ClearCachedAngleSamples();
        }

        static bool DeviceModeEqual(ThatsLitCompat.DeviceMode a, ThatsLitCompat.DeviceMode b)
        {
            return Mathf.Approximately(a.light, b.light)
                && Mathf.Approximately(a.laser, b.laser)
                && Mathf.Approximately(a.irLight, b.irLight)
                && Mathf.Approximately(a.irLaser, b.irLaser);
        }

        static bool LightsEqual(LightAndLaserState a, LightAndLaserState b)
        {
            return a.storage == b.storage
                && DeviceModeEqual(a.deviceStateCache, b.deviceStateCache)
                && DeviceModeEqual(a.deviceStateCacheSub, b.deviceStateCacheSub);
        }
        public static bool CanLoad ()
        {
            // Headless (batchmode) never renders: no camera prefab is needed, and remote ObservedPlayers
            // must still be set up so foliage / proxy brightness (from That's Lit Sync) apply to bots.
            if (Application.isBatchMode) return true;
            return TryEnsureCameraPrefab();
        }

        internal static bool TryEnsureCameraPrefab ()
        {
            if (Application.isBatchMode) return false;

            bool wantVolumetric = ThatsLitPlugin.VolumetricLightRenderer.Value;
            if (prefab != null && prefabVolumetricLightRenderer != wantVolumetric)
            {
                UnityEngine.Object.Destroy(prefab.gameObject);
                prefab = null;
                prefabCreatedFrame = -1;
            }

            // Wait one frame after cloning so MonoBehaviour.Destroy(c) completes before instantiating per-player cameras.
            if (prefab != null) return Time.frameCount > prefabCreatedFrame;

            Camera opticCamera = EFT.CameraControl.CameraManager.Instance?.OpticCameraManager?.Camera;
            if (opticCamera == null) return false;

            bool wasActive = opticCamera.gameObject.activeSelf;
            opticCamera.gameObject.SetActive(false);
            Camera newPrefab = null;
            try
            {
                try
                {
                    newPrefab = GameObject.Instantiate<Camera>(opticCamera);
                }
                finally
                {
                    opticCamera.gameObject.SetActive(wasActive);
                }

                newPrefab.gameObject.name = "That's Lit Camera (Prefab)";
                newPrefab.enabled = false;
                newPrefab.targetTexture = null;
                UnityEngine.Object.DontDestroyOnLoad(newPrefab.gameObject);
                foreach (var c in newPrefab.gameObject.GetComponents<MonoBehaviour>())
                {
                    var volumetricLightRenderer = c.TryCast<VolumetricLightRenderer>();
                    if (volumetricLightRenderer != null)
                    {
                        if (wantVolumetric)
                            volumetricLightRenderer.IsOptic = false;
                        else
                        {
                            volumetricLightRenderer.enabled = false;
                            MonoBehaviour.Destroy(c);
                        }
                    }
                    else
                    {
                        MonoBehaviour.Destroy(c);
                    }
                }
                newPrefab.clearFlags = CameraClearFlags.SolidColor;
                newPrefab.backgroundColor = new Color (0, 0, 0, 0);

                newPrefab.nearClipPlane = 0.001f;
                newPrefab.farClipPlane = 3.5f;

                newPrefab.cullingMask = LayersMaskController.PlayerMask;
                newPrefab.fieldOfView = 44;
                newPrefab.useOcclusionCulling = false;
                newPrefab.allowMSAA = false;
                newPrefab.allowDynamicResolution = false;
            }
            catch
            {
                if (newPrefab != null)
                    UnityEngine.Object.Destroy(newPrefab.gameObject);
                throw;
            }

            prefab = newPrefab;
            prefabVolumetricLightRenderer = wantVolumetric;
            prefabCreatedFrame = Time.frameCount;
            Logger.LogInfo($"[That's Lit] Camera prefab created at frame {prefabCreatedFrame}.");
            return false; // wait for next frame so destroyed components are removed
        }

        // The prefab survives scene loads (DontDestroyOnLoad); drop it at raid end so the next raid clones its own optic camera.
        internal static void DestroyCameraPrefab ()
        {
            if (prefab != null) UnityEngine.Object.Destroy(prefab.gameObject);
            prefab = null;
            prefabCreatedFrame = -1;
        }

        internal void Setup (ThatsLitGameworld gameworld)
        {
            setupTime = Time.time;
            bool spawnedInside = Player?.AIData != null && Player.AIData.IsInside;
            lastOutside = spawnedInside ? Time.time - InitialIndoorSpawnOffsetSeconds : Time.time;
            if (Player != null && Player.IsYourPlayer)
                DebugInfo = new PlayerDebugInfo();

            this.gameworld = gameworld;
            MaybeEnableBrightness();
        }

        internal void MaybeEnableBrightness ()
        {
            if (Player == null
             || !ThatsLitPlugin.EnabledLighting.Value
             || gameworld?.ScoreCalculator == null // Disabled on the map?
             || Application.isBatchMode // No rendering on headless; scores arrive as proxy values (ThatsLitAPI.ToggleBrightnessProxyDirect)
             || IsBrightnessProxyRequested
             || (PlayerLitScoreProfile != null && PlayerLitScoreProfile.IsProxy))
                return;

            Transform parentTransform = null;
            if (cam == null)
            {
                parentTransform = Player.Transform?.Original;
                if (parentTransform == null) return;
                if (!TryEnsureCameraPrefab()) return;
            }

            if (PlayerLitScoreProfile == null) PlayerLitScoreProfile = new PlayerLitScoreProfile(this);

            if (rt == null)
            {
                // rt = new RenderTexture(RESOLUTION, RESOLUTION, 0, RenderTextureFormat.ARGB32);
                rt = new CustomRenderTexture(RESOLUTION, RESOLUTION, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                rt.depth = 0;
                rt.doubleBuffered = false;
                rt.updateMode = CustomRenderTextureUpdateMode.OnDemand;
                rt.useMipMap = false;
                rt.filterMode = FilterMode.Point;
                rt.Create();
            }

            if (cam == null)
            {
                cam = GameObject.Instantiate<Camera>(prefab);
                cam.gameObject.name = "That's Lit Camera";
                cam.transform.SetParent(parentTransform);
                cam.targetTexture = rt;
                cam.gameObject.SetActive(true);
            }
            else
            {
                cam.targetTexture = rt;
                cam.enabled = true;
            }
            ResetCameraCacheState();


            if (Player.IsYourPlayer && !_debugTextureSubscribed)
            {
                ThatsLitPlugin.DebugTexture.SettingChanged += HandleDebugTextureSettingChanged;
                _debugTextureSubscribed = true;
            }
            if (!ThatsLitPlugin.DebugTexture.Value)
            {
                if (display) display.enabled = false;
                return;
            }
            if (MonoBehaviourSingleton<GameUI>.Instance == null) return;
            if (Player.IsYourPlayer)
            {
                if (slowRT == null) slowRT = new Texture2D(RESOLUTION, RESOLUTION, TextureFormat.RGBA32, false);
                if (display == null)
                {
                    display = new GameObject().AddComponent<RawImage>();
                    display.transform.SetParent(MonoBehaviourSingleton<GameUI>.Instance.RectTransform());
                    display.RectTransform().sizeDelta = new Vector2(160, 160);
                    display.texture = slowRT;
                    display.RectTransform().anchoredPosition = new Vector2(-720, -360);
                }
                else display.enabled = true;
            }
        }

        internal bool IsBrightnessProxyRequested { get; private set; }
        // Tracks the DebugTexture.SettingChanged subscription so DisableBrightness() (called every frame while the mod is
        // disabled) does not allocate a new delegate per frame for a no-op unsubscribe.
        bool _debugTextureSubscribed;
        internal void DisableBrightness ()
        {
            _readbackGeneration++;
            _readbackInFlight = false;
            ResetCameraCacheState();
            if (cam) cam.enabled = false;
            if (display) display.enabled = false;
            if (PlayerLitScoreProfile != null)
            {
                PlayerLitScoreProfile.HasScore = false;
                PlayerLitScoreProfile.hasAnyPixelSample = false;
            }
            if (!IsBrightnessProxyRequested)
            {
                PlayerLitScoreProfile?.DisposeBuffers();
                PlayerLitScoreProfile = null;
            }
            if (_debugTextureSubscribed)
            {
                ThatsLitPlugin.DebugTexture.SettingChanged -= HandleDebugTextureSettingChanged;
                _debugTextureSubscribed = false;
            }
        }
        internal void ToggleBrightnessProxy (bool toggle)
        {
            IsBrightnessProxyRequested = toggle;
            if (!toggle && PlayerLitScoreProfile == null)
            {
                if (cam) cam.enabled = false;
                if (display) display.enabled = false;
                if (!Application.isBatchMode && ThatsLitPlugin.EnabledLighting.Value)
                    MaybeEnableBrightness();
                return;
            }
            if (PlayerLitScoreProfile == null) PlayerLitScoreProfile = new PlayerLitScoreProfile(this);
            if (cam) cam.enabled = !toggle;
            if (display) display.enabled = !toggle && ThatsLitPlugin.DebugTexture.Value;
            PlayerLitScoreProfile.IsProxy = toggle;
            PlayerLitScoreProfile.HasScore = false;
            PlayerLitScoreProfile.hasAnyPixelSample = false;
            PlayerLitScoreProfile.lastProxyUpdateTime = float.NegativeInfinity;
            if (toggle)
            {
                _readbackGeneration++;
                _readbackInFlight = false;
                ResetCameraCacheState();
                PlayerLitScoreProfile.DisposeBuffers(); // A proxy never counts pixels locally
                PlayerLitScoreProfile.frame0 = default;
                PlayerLitScoreProfile.litScoreFactor = 0f;
            }
            else if (Application.isBatchMode || !ThatsLitPlugin.EnabledLighting.Value || gameworld?.ScoreCalculator == null)
            {
                if (cam) cam.enabled = false;
                if (display) display.enabled = false;
                PlayerLitScoreProfile.DisposeBuffers();
                PlayerLitScoreProfile = null;
            }
            else
            {
                MaybeEnableBrightness();
            }
        }

        /// <summary>
        /// Requested by That's Lit Sync for remote humans: terrain detail (grass) scores are received from the owning client
        /// instead of being sampled locally (Fika Headless has no GPUI detail data). See <see cref="ThatsLitAPI.ToggleTerrainProxyDirect"/>.
        /// </summary>
        internal bool IsTerrainProxyRequested { get; private set; }
        internal void ToggleTerrainProxy (bool toggle)
        {
            IsTerrainProxyRequested = toggle;
            if (toggle)
            {
                if (TerrainDetails != null && !TerrainDetails.IsProxy)
                    TerrainDetails = null; // Drop any locally sampled profile; a fresh proxy profile is created below / on demand
                EnsureTerrainProxyProfile();
            }
            else if (TerrainDetails != null && TerrainDetails.IsProxy)
            {
                TerrainDetails = null; // Back to local sampling (re-created by Update when available)
            }
        }

        /// <summary>
        /// Create the proxy terrain profile if requested and the grass module is usable on this map. Works in batchmode.
        /// </summary>
        internal bool EnsureTerrainProxyProfile ()
        {
            if (!IsTerrainProxyRequested) return false;
            if (TerrainDetails != null) return TerrainDetails.IsProxy;
            if (!ThatsLitPlugin.EnabledGrasses.Value || gameworld == null)
                return false;
            if (gameworld.terrainDetailsUnavailable && !Application.isBatchMode)
                return false;
            TerrainDetails = new PlayerTerrainDetailsProfile() { IsProxy = true };
            return true;
        }

        private void Update()
        {
            if (Player == null || gameworld == null) return;
            if (Player.HealthController?.IsAlive == false)
            {
                MonoBehaviour.Destroy(this);
                return;
            }
            
            if (!ThatsLitPlugin.EnabledMod.Value)
            {
                DisableBrightness();
                return;
            }

            #region BENCHMARK
            ThatsLitPlugin.swUpdate.MaybeResume();
            #endregion

            try
            {
                if (Player.MainParts == null || !Player.MainParts.TryGetValue(BodyPartType.body, out var bodyPart) || bodyPart == null)
                {
                    return;
                }
                Vector3 bodyPos = bodyPart.Position;
                if (!ThatsLitPlugin.EnabledGrasses.Value || (gameworld.terrainDetailsUnavailable && !IsTerrainProxyRequested)) TerrainDetails = null;
                if (!ThatsLitPlugin.EnabledFoliage.Value) Foliage = null;
                if (!ThatsLitPlugin.EnableEquipmentCheck.Value) LightAndLaserState = default;

                if (Player.AIData == null || !Player.AIData.IsInside)
                    lastOutside = Time.time;

                bool inBunker = EnvironmentManager.Instance?.InBunker == true;
                if (inBunker && lastOutBunkerTime >= lastInBunkerTime)
                {
                    lastInBunkerTime = Time.time;
                    lastInBunderPos = bodyPos;
                }

                if (!inBunker && lastOutBunkerTime < lastInBunkerTime)
                {
                    lastOutBunkerTime = Time.time;
                }

                if (lastOutBunkerTime < lastInBunkerTime && bodyPos.SqrDistance(lastInBunderPos) > 2.25f)
                     bunkerTimeClamped += Time.deltaTime;
                else bunkerTimeClamped -= Time.deltaTime * 5;

                bunkerTimeClamped = Mathf.Clamp(bunkerTimeClamped, 0, 10);

                ThatsLitPlugin.swTerrain.MaybeResume();
                try
                {
                    if (IsTerrainProxyRequested)
                    {
                        // Remote scores only (also on headless/batchmode): never sampled locally, never nulled here.
                        if (TerrainDetails == null) EnsureTerrainProxyProfile();
                    }
                    else if (ThatsLitPlugin.EnabledGrasses.Value
                        && !gameworld.terrainDetailsUnavailable
                        && TerrainDetails == null
                        && !Application.isBatchMode)
                    {
                        TerrainDetails = new PlayerTerrainDetailsProfile();
                    }

                    if (TerrainDetails != null
                    && !TerrainDetails.IsProxy
                    && Time.time >= TerrainDetails.NextInitRetryTime
                    && (Time.time > TerrainDetails.LastCheckedTime + 0.41f
                        || ((bodyPos - TerrainDetails.LastCheckedPos).sqrMagnitude >= 0.01f
                            && Time.time > TerrainDetails.LastSampledTime + 0.41f)))
                    {
                        gameworld.CheckTerrainDetails(bodyPos, TerrainDetails);
                        if (gameworld.terrainDetailsUnavailable && !IsTerrainProxyRequested) TerrainDetails = null;
                        if (TerrainDetails != null && TerrainDetails.HasValidSample)
                        {
                            ThatsLitAPI.InvokePlayerSurroundingTerrainSampled(this);
                            if (ThatsLitPlugin.TerrainInfo.Value)
                            {
                                var score = gameworld.CalculateDetailScore(TerrainDetails, Vector3.zero, 0, 0);
                                terrainScoreHintProne = score.prone;
                                var pf = Utility.GetPoseFactor(Player.PoseLevel, (Player.Physical != null && Player.Physical.MaxPoseLevel > 0f ? Player.Physical.MaxPoseLevel : 1f), Player.IsInPronePose);
                                terrainScoreHintRegular = Utility.GetPoseWeightedRegularTerrainScore(pf, score);
                            }
                        }
                        else
                        {
                            terrainScoreHintProne = terrainScoreHintRegular = 0f;
                        }
                    }
                }
                finally
                {
                    ThatsLitPlugin.swTerrain.Stop();
                }

                ThatsLitPlugin.swFoliage.MaybeResume();
                try
                {
                    // Foliage only uses Physics.OverlapSphereNonAlloc (no GPU), so it also runs on headless.
                    if (ThatsLitPlugin.EnabledFoliage.Value
                     && !gameworld.foliageUnavailable
                     && Foliage == null)
                    {
                        Foliage = new PlayerFoliageProfile(new FoliageInfo[16], new Collider[16]);
                    }
                    if (Foliage != null)
                    {
                        if (!Foliage.IsFoliageSorted)
                            Foliage.IsFoliageSorted = SlicedBubbleSort(Foliage.Foliage, Foliage.FoliageCount * 2, Foliage.FoliageCount);
                        gameworld.UpdateFoliageScore(bodyPos, Foliage);
                    }
                }
                finally
                {
                    ThatsLitPlugin.swFoliage.Stop();
                }

                if (ThatsLitPlugin.EnableEquipmentCheck.Value
                 && Time.time > lastCheckedLights + 0.41f)
                {
                    lastCheckedLights = Time.time;
                    var state = LightAndLaserState;
                    (state.deviceStateCache, state.deviceStateCacheSub) = Utility.DetermineShiningEquipments(Player);
                    state.VisibleLight = state.deviceStateCache.light > 0;
                    state.VisibleLaser = state.deviceStateCache.laser > 0;
                    state.IRLight = state.deviceStateCache.irLight > 0;
                    state.IRLaser = state.deviceStateCache.irLaser > 0;
                    state.VisibleLightSub = state.deviceStateCacheSub.light > 0;
                    state.VisibleLaserSub = state.deviceStateCacheSub.laser > 0;
                    state.IRLightSub = state.deviceStateCacheSub.irLight > 0;
                    state.IRLaserSub = state.deviceStateCacheSub.irLaser > 0;
                    LightAndLaserState = state;
                }

                CastFlashlight();

                overheadHaxRating = UpdateOverheadHaxCastRating(bodyPos, overheadHaxRating);

                if (!Application.isBatchMode
                 && ThatsLitPlugin.EnabledLighting.Value
                 && gameworld.ScoreCalculator != null
                 && !IsBrightnessProxyRequested
                 && (PlayerLitScoreProfile == null || (!PlayerLitScoreProfile.IsProxy && (cam == null || rt == null))))
                {
                    MaybeEnableBrightness();
                    return;
                }
                else if (PlayerLitScoreProfile != null && !PlayerLitScoreProfile.IsProxy && !ThatsLitPlugin.EnabledLighting.Value)
                {
                    DisableBrightness();
                    return;
                }

                if (PlayerLitScoreProfile == null || PlayerLitScoreProfile.IsProxy || gameworld?.ScoreCalculator == null
                 || cam == null || rt == null || Application.isBatchMode) // a non-proxy profile without a camera/RT (e.g. headless) has nothing to render
                {
                    return;
                }

                // ! Consdier this the box of all Brightness required statements
                // Remember that proxies also have a PlayerLitScoreProfile

                // 1. Always read back the previously rendered frame before deciding whether to render again.
                if (_readbackInFlight && (Time.unscaledTime - _readbackSubmittedTime) > 1.0f)
                    _readbackInFlight = false;
                bool readbackDone = !_readbackInFlight;
                if (readbackDone && _hasUnreadRender)
                {
                    _hasUnreadRender = false;
                    if (ThatsLitPlugin.DebugTexture.Value
                        && display != null
                        && display.enabled
                        && slowRT != null
                        && Time.time >= _nextDebugCopyTime)
                    {
                        Graphics.CopyTexture(rt, slowRT);
                        _nextDebugCopyTime = Time.time + 0.5f;
                    }
                    if (!NativeAsyncGpuReadback.IsAvailable)
                    {
                        if (!_loggedReadbackUnavailable)
                        {
                            _loggedReadbackUnavailable = true;
                            Logger.LogError("[That's Lit] Native AsyncGPUReadback icall is unavailable; GPU brightness readback is disabled.");
                        }
                        return;
                    }
                    if (_readbackCallback == null)
                        _readbackCallback = (Action<AsyncGPUReadbackRequest>)OnReadbackComplete;
                    if (_readbackCmd == null)
                    {
                        _readbackCmd = new CommandBuffer();
                        _readbackCmd.name = "ThatsLit.Readback";
                    }
                    _pendingReadbackGen = _readbackGeneration;
                    _pendingReadbackAngle = _renderedAngleIndex;
                    _readbackInFlight = true;
                    _readbackSubmittedTime = Time.unscaledTime;
                    try
                    {
                        NativeAsyncGpuReadback.RequestRgba32(_readbackCmd, rt, 0, _readbackCallback);
                    }
                    catch
                    {
                        _readbackInFlight = false;
                        throw;
                    }
                }

                // 2. Dynamic 6-angle camera scheduling: reuse cached 6-angle pixel counts on skipped frames
                //    so darkness/indoor CPU culling drops dramatically with zero stealth fidelity loss.
                bool useThrottling = ThatsLitPlugin.EnabledCameraThrottling.Value;
                bool shouldRender = false;
                Transform playerTransform = Player.Transform?.Original;
                Vector3 currentForward = Vector3.forward;

                if (ThatsLitPlugin.EnabledLighting.Value)
                {
                    bool readbackSlotFree = !_hasUnreadRender && !_readbackInFlight;
                    if (!useThrottling)
                    {
                        shouldRender = readbackSlotFree;
                    }
                    else
                    {
                        currentForward = playerTransform != null ? playerTransform.forward : Vector3.forward;
                        float movedSqr = (bodyPos - _lastCamRenderPos).sqrMagnitude;
                        bool moved = movedSqr > 0.0225f; // > 0.15m
                        bool largeMove = movedSqr > 0.25f; // > 0.5m
                        bool poseChanged = Player.IsInPronePose != _lastCamRenderProne
                            || Mathf.Abs(Player.PoseLevel - _lastCamRenderPose) > 0.05f;
                        bool turned = Vector3.Dot(currentForward, _lastCamRenderForward) < 0.96f;
                        bool lightsChanged = !LightsEqual(LightAndLaserState, _lastCamRenderLights);
                        bool newShot = lastShotTime > 0f && lastShotTime != _lastWakeShotTime;
                        bool shadowChanged = Mathf.Abs(ambienceShadownRating - _lastCamRenderShadow) > 0.5f;

                        bool anyWake = moved || poseChanged || turned || lightsChanged || newShot || shadowChanged;
                        if (anyWake)
                        {
                            _camWakeSweepRemaining = 6;
                            if (lightsChanged || largeMove || poseChanged)
                            {
                                PlayerLitScoreProfile.InvalidateAngleCache();
                            }
                        }

                        if (readbackSlotFree)
                        {
                            int maxHz = ThatsLitPlugin.CameraMaxRateHz.Value;
                            int rawIdleHz = Mathf.Max(1, ThatsLitPlugin.CameraIdleRateHz.Value);
                            int idleHz = maxHz > 0 ? Mathf.Min(rawIdleHz, maxHz) : rawIdleHz;
                            float minInterval = maxHz > 0 ? 1f / maxHz : 0f;

                            float brightFactor = Mathf.InverseLerp(-0.1f, 0.35f, PlayerLitScoreProfile.frame0.ambienceScore);
                            float interval;
                            if (_camWarmupRemaining > 0 || _camWakeSweepRemaining > 0)
                            {
                                // Complete the full 6-angle warmup or wake sweep at CameraMaxRateHz without bright-daylight stalls.
                                interval = minInterval;
                            }
                            else if (brightFactor >= 0.99f)
                            {
                                interval = Mathf.Max(minInterval, 1.0f);
                            }
                            else
                            {
                                float idleInterval = 1f / idleHz;
                                interval = Mathf.Lerp(idleInterval, Mathf.Max(idleInterval, 1.0f), brightFactor * brightFactor);
                            }

                            cameraThrottleFrequency = interval <= 0f ? 1 : Mathf.Max(1, Mathf.RoundToInt(interval / Mathf.Max(Time.deltaTime, 0.001f)));
                            if (Time.time >= _lastCamRenderTime + interval)
                            {
                                shouldRender = true;
                            }
                        }
                    }
                }

                if (shouldRender && playerTransform == null)
                {
                    shouldRender = false;
                }

                PlayerLitScoreProfile.useCachedPixelsOnSkip = useThrottling && ThatsLitPlugin.EnabledLighting.Value;
                if (cam.enabled != shouldRender)
                    cam.enabled = shouldRender;

                if (shouldRender)
                {
                    Vector3 playerPos = playerTransform.position;
                    var camHeight = Player.IsInPronePose ? 0.45f : 2.2f * (0.6f + 0.4f * Player.PoseLevel);
                    var targetHeight = Player.IsInPronePose ? 0.2f : 0.7f;
                    var horizontalScale = Player.IsInPronePose ? 1.2f : 0.8f;
                    int angle = _camAngleIndex;
                    _renderedAngleIndex = angle;
                    _camAngleIndex = (angle + 1) % 6;
                    _hasUnreadRender = true;

                    _lastCamRenderTime = Time.time;
                    _lastCamRenderPos = bodyPos;
                    _lastCamRenderForward = useThrottling ? currentForward : playerTransform.forward;
                    _lastCamRenderPose = Player.PoseLevel;
                    _lastCamRenderProne = Player.IsInPronePose;
                    _lastCamRenderLights = LightAndLaserState;
                    _lastCamRenderShadow = ambienceShadownRating;
                    if (lastShotTime > 0f) _lastWakeShotTime = lastShotTime;
                    if (_camWarmupRemaining > 0) _camWarmupRemaining--;
                    if (_camWakeSweepRemaining > 0) _camWakeSweepRemaining--;

                    switch (angle)
                    {
                        case 0:
                            {
                                if (Player.IsInPronePose)
                                {
                                    cam.transform.localPosition = new Vector3(0, 2, 0);
                                    cam.transform.LookAt(playerPos);
                                }
                                else
                                {
                                    cam.transform.localPosition = new Vector3(0, camHeight, 0);
                                    cam.transform.LookAt(playerPos);
                                }
                                break;
                            }
                        case 1:
                            {
                                cam.transform.localPosition = new Vector3(horizontalScale, camHeight, horizontalScale);
                                cam.transform.LookAt(playerPos + Vector3.up * targetHeight);
                                break;
                            }
                        case 2:
                            {
                                cam.transform.localPosition = new Vector3(horizontalScale, camHeight, -horizontalScale);
                                cam.transform.LookAt(playerPos + Vector3.up * targetHeight);
                                break;
                            }
                        case 3:
                            {
                                if (Player.IsInPronePose)
                                {
                                    cam.transform.localPosition = new Vector3(0, 2f, 0);
                                    cam.transform.LookAt(playerPos);
                                }
                                else
                                {
                                    cam.transform.localPosition = new Vector3(0, -0.5f, 0.35f);
                                    cam.transform.LookAt(playerPos + Vector3.up * 1f);
                                }
                                break;
                            }
                        case 4:
                            {
                                cam.transform.localPosition = new Vector3(-horizontalScale, camHeight, -horizontalScale);
                                cam.transform.LookAt(playerPos + Vector3.up * targetHeight);
                                break;
                            }
                        case 5:
                            {
                                cam.transform.localPosition = new Vector3(-horizontalScale, camHeight, horizontalScale);
                                cam.transform.LookAt(playerPos + Vector3.up * targetHeight);
                                break;
                            }
                    }

                }
                
                // Ambient shadow
                // Not required for proxies
                // Only the body part sampled this frame (Time.frameCount % 5) is read; the other 4 lookups were unused.
                int ambienceSlice = Time.frameCount % 5;
                BodyPartType ambiencePart = ambienceSlice switch
                {
                    0 => BodyPartType.head,
                    1 => BodyPartType.leftLeg,
                    2 => BodyPartType.rightLeg,
                    3 => BodyPartType.leftArm,
                    _ => BodyPartType.rightArm,
                };
                if (TOD_Sky.Instance != null
                 && Player.MainParts != null
                 && Player.MainParts.TryGetValue(ambiencePart, out var ambienceBodyPart)
                 && ambienceBodyPart != null)
                {
                    Vector3 ambiencePartPos = ambienceBodyPart.Position;
                    Ray ray = default;
                    float? sunlightFactor = gameworld.ScoreCalculator?.CalculateSunLightTimeFactor(gameworld.LocationId, Utility.GetInGameDayTime());
                    if (sunlightFactor == null)
                        sunlightFactor = TOD_Sky.Instance.IsDay ? 1f : 0f;
                    Vector3 ambienceDir = sunlightFactor > 0.05f ? TOD_Sky.Instance.LocalSunDirection : TOD_Sky.Instance.LightDirection;

                    ray = new Ray(ambiencePartPos, ambienceDir);

                    var casted1 = RaycastIgnoreGlass(ray, 2000, ambienceRaycastMask, out var highPolyHit); // Anything high poly that is not glass

                    // if (Time.frameCount % 213 == 0)
                    //     EFT.UI.ConsoleScreen.Log($"---");
                    // Fuck GZ buildings (low poly)
                    bool casted2 = false;

                    // if (!casted1) casted2 = RaycastIgnoreGlass(ray, 1250, ambienceRaycastMask_lowPriority, out var lowPolyHit, out var _, 0, 3) && lastPenetrated.distance < lowPolyHit.distance; // high/low poly any non-glass that is further than 0 or casted glass
                    if (casted1 || casted2)
                    {
                        ambienceShadownRating += 10f * Time.deltaTime;
                    }
                    else ambienceShadownRating -= 25f * Time.deltaTime;
                    ambienceShadownRating = Mathf.Clamp(ambienceShadownRating, 0, 10f);
                }

                // if (ThatsLitPlugin.DebugTexture.Value && envCam)
                // {
                //     envCam.transform.localPosition = envCamOffset;
                //     switch (camPos)
                //     {
                //         case 0:
                //             {
                //                 envCam.transform.LookAt(bodyPos + Vector3.left * 25);
                //                 break;
                //             }
                //         case 1:
                //             {
                //                 envCam.transform.LookAt(bodyPos + Vector3.right * 25);
                //                 break;
                //             }
                //         case 2:
                //             {
                //                 envCam.transform.localPosition = envCamOffset;
                //                 envCam.transform.LookAt(bodyPos + Vector3.down * 10);
                //                 break;
                //             }
                //         case 3:
                //             {
                //                 envCam.transform.LookAt(bodyPos + Vector3.back * 25);
                //                 break;
                //             }
                //         case 4:
                //             {
                //                 envCam.transform.LookAt(bodyPos + Vector3.right * 25);
                //                 break;
                //             }
                //     }
                // }
            }
            finally
            {
                ThatsLitPlugin.swUpdate.Stop();
            }
        }

        void FixedUpdate ()
        {
            ThatsLitPlugin.swFUpdate.MaybeResume();
            try
            {
                if (!ThatsLitPlugin.EnableNearestBotSteering.Value
                 || Player == null
                 || Player.HealthController?.IsAlive == false
                 || gameworld == null
                 || !ThatsLitPlugin.EnabledMod.Value)
                {
                    return;
                }

                if (lastNearest == null || lastNearest.IsDead)
                {
                    return;
                }
                Player nearestBotPlayer = lastNearest.GetPlayer;
                if (nearestBotPlayer != null
                 && nearestBotPlayer.isActiveAndEnabled
                 && nearestBotPlayer.MainParts != null
                 && nearestBotPlayer.MainParts.TryGetValue(BodyPartType.head, out var botHeadPart)
                 && botHeadPart != null
                 && lastNearest.Steering != null
                 && lastNearest.Mover != null)
                {
                    var nearestBotGoalEnemy = lastNearest.Memory?.GoalEnemy;

                    ThatsLitGameworld.SingleIdThrottler throttler;
                    gameworld.singleIdThrottlers.TryGetValue(lastNearest.ProfileId, out throttler);

                    if (Utility.SameIl2CppObject(nearestBotGoalEnemy?.Person, Player)
                     && nearestBotGoalEnemy?.HaveSeen == true
                     && Time.time - throttler.lastForceLook > 1f
                     && lastNearest.Mover.IsMoving == true && nearestBotPlayer.IsSprintEnabled == false
                    //  && lastNearest.Steering.SteeringMode == EBotSteering.ToMovingDirection
                     && Vector3.Distance(Player.Position, lastNearest.Position) < 5f
                     && RollPerTickAt50Hz(
                         0.6f * Mathf.InverseLerp(15f, 5f, Time.time - nearestBotGoalEnemy.TimeLastSeenReal) + 0.5f * Mathf.InverseLerp(7.5f, 1f, Vector3.Distance(Player.Position, nearestBotGoalEnemy.EnemyLastPositionReal)),
                         Time.fixedDeltaTime))
                    {
                        lastNearest.Steering.LookToPoint(Player.Position);
                        if (DebugInfo != null)
                            DebugInfo.forceLooks++;
                        
                        throttler.lastForceLook = Time.time;
                        gameworld.singleIdThrottlers[lastNearest.ProfileId] = throttler;
                        return;
                    }

                    if (Utility.SameIl2CppObject(nearestBotGoalEnemy?.Person, Player)
                     && nearestBotGoalEnemy?.HaveSeen == true
                     && Time.time - nearestBotGoalEnemy.TimeLastSeen < 10f
                     && lastNearest.Mover.IsMoving == true && !nearestBotPlayer.IsSprintEnabled
                     && Time.time - lastOutside > 1f
                     && Time.time - throttler.lastForceLook > 1f
                     && RollPerTickAt50Hz(0.05f * Mathf.InverseLerp(5f, 1f, nearestBotGoalEnemy.Distance), Time.fixedDeltaTime))
                    {
                        lastNearest.Steering?.LookToPoint(Player.Position);
                        if (DebugInfo != null)
                            DebugInfo.forceLooks++;

                        throttler.lastForceLook = Time.time;
                        gameworld.singleIdThrottlers[lastNearest.ProfileId] = throttler;
                        return;
                    }

                    if (!nearestBotPlayer.IsSprintEnabled
                     && lastNearest.isActiveAndEnabled
                    //  && lastNearest.Steering.SteeringMode == EBotSteering.ToMovingDirection
                     && !(nearestBotGoalEnemy != null && Time.time - nearestBotGoalEnemy.TimeLastSeenReal < 10f)
                     && Time.time - throttler.lastSideLook > 10f)
                    {
                        lastNearest.StartCoroutine(MakeBotPeekSide(lastNearest));
                        if (DebugInfo != null)
                            DebugInfo.sideLooks++;
                        
                        throttler.lastSideLook = Time.time;
                        gameworld.singleIdThrottlers[lastNearest.ProfileId] = throttler;
                        return;
                    }

                    Vector3 botHeadPos = botHeadPart.Position;
                    if (flashLightHit.collider != null
                     && Time.time - throttler.lastForceLook > 1f
                     && (Utility.SameIl2CppObject(nearestBotGoalEnemy?.Person, Player) || nearestBotGoalEnemy == null)
                    //  && lastNearest.Steering.SteeringMode == EBotSteering.ToMovingDirection
                     && Vector3.Angle(lastNearest.LookDirection, flashLightHit.normal) > 90f
                     && Vector3.Angle(lastNearest.LookDirection, flashLightHit.point - botHeadPos) < 90f
                     && Vector3.Angle(lastNearest.LookDirection, Player.Position - botHeadPos) > 30f
                     && RollPerTickAt50Hz(0.05f * Mathf.InverseLerp(20f, 2f, Vector3.Distance(lastNearest.Position, Player.Position)), Time.fixedDeltaTime))
                    {
                        lastNearest.Steering?.LookToPoint(Player.Position);
                        if (DebugInfo != null)
                            DebugInfo.forceLooks++;
                        
                        throttler.lastForceLook = Time.time;
                        gameworld.singleIdThrottlers[lastNearest.ProfileId] = throttler;
                        return;
                    }
                }
            }
            finally
            {
                ThatsLitPlugin.swFUpdate.Stop();
            }
        }

        // The original look chances were rolled once per 50 Hz physics tick (0.05 per tick is ~92% per second).
        // Scale by dt so that per-second rate holds at any physics rate.
        private static bool RollPerTickAt50Hz(float pTick, float dt)
        {
            if (pTick <= 0f || dt <= 0f) return false;
            if (pTick >= 1f) return true;
            return UnityEngine.Random.value < 1f - Mathf.Pow(1f - pTick, dt * 50f);
        }

        IEnumerator MakeBotPeekSide (BotOwner bot)
        {
            if (bot == null || bot.IsDead || !bot.isActiveAndEnabled) yield break;
            Vector3 lookDirection = bot.LookDirection;
            Vector3 dir = lookDirection.RotateAroundPivot(Vector3.up, Quaternion.Euler(0f, UnityEngine.Random.Range(-180f, 180f), 0f));
            bot.Steering?.LookToDirection(dir);
            yield return PeekWaits[UnityEngine.Random.Range(0, PeekWaits.Length)];
            if (bot == null || bot.IsDead || !bot.isActiveAndEnabled) yield break;
            var goal = bot.Memory?.GoalEnemy;
            if (goal != null && (goal.IsVisible || (goal.HaveSeen && Time.time - goal.TimeLastSeenReal < 5f))) yield break;
            bot.Steering?.LookToMovingDirection();
        }

        private float UpdateOverheadHaxCastRating(Vector3 bodyPos, float currentRating)
        {
            float step = Mathf.Min(Time.deltaTime * 60f, 3f);
            if (OverheadHaxCast(bodyPos, out var haxHit))
            {
                currentRating += step * (Mathf.InverseLerp(10f, 1f, haxHit.distance) - 0.01f);
            }
            else
            {
                currentRating -= step * 1.75f;
            }
            return Mathf.Clamp(currentRating, 0f, 10f);
        }

        private float UpdateSurroundingCastRating(Vector3 bodyPos, float currentRating)
        {
            if (SurroundingCast(bodyPos, out var hit))
            {
                currentRating += Time.timeScale * (Mathf.InverseLerp(5f, 1f, hit.distance) - 0.01f);
            }
            else
            {
                currentRating -= Time.timeScale * 1.75f;
            }
            return Mathf.Clamp(currentRating, 0f, 10f);
        }

        void LateUpdate()
        {
            if (Player == null || gameworld == null || !ThatsLitPlugin.EnabledMod.Value) return;
            gameworld.GetWeatherStats(out fog, out rain, out cloud);
            if (PlayerLitScoreProfile == null) return;
            if (!PlayerLitScoreProfile.IsProxy && (!ThatsLitPlugin.EnabledLighting.Value || cam == null || Application.isBatchMode))
                return;

            //if (debugTex != null && Time.frameCount % 61 == 0) Graphics.CopyTexture(tex, debugTex);
            // if (envDebugTex != null && Time.frameCount % 61 == 0) Graphics.CopyTexture(envTex, envDebugTex);

            ThatsLitPlugin.swScoreCalc.MaybeResume();
            try
            {
                gameworld.ScoreCalculator?.CalculateMultiFrameScore(cloud, fog, rain, gameworld, PlayerLitScoreProfile, Utility.GetInGameDayTime(), gameworld.LocationId);
            }
            finally
            {
                ThatsLitPlugin.swScoreCalc.Stop();
            }

            if (!PlayerLitScoreProfile.IsProxy)
            {
                if (gameworld.ScoreCalculator != null && PlayerLitScoreProfile.hasAnyPixelSample)
                {
                    PlayerLitScoreProfile.HasScore = true;
                    if (PlayerLitScoreProfile.lastScoreCalculatedFrame == Time.frameCount
                        || Time.time > lastBrightnessScoreNotificationTime + 0.5f)
                    {
                        ThatsLitAPI.InvokePlayerBrightnessScoreCalculated(this, PlayerLitScoreProfile.frame0.multiFrameLitScore, PlayerLitScoreProfile.frame0.ambienceScore);
                        lastBrightnessScoreNotificationTime = Time.time;
                    }
                }
                else
                {
                    PlayerLitScoreProfile.HasScore = false;
                }
            }


        }
        Il2CppSystem.Action<AsyncGPUReadbackRequest> _readbackCallback;
        bool _destroyed;
        bool _readbackInFlight;
        bool _loggedReadbackUnavailable;
        static bool _loggedFirstReadbackSuccess;
        int _readbackGeneration;
        int _pendingReadbackGen;
        void OnReadbackComplete (AsyncGPUReadbackRequest req)
        {
            if (_pendingReadbackGen == _readbackGeneration)
                _readbackInFlight = false;

            // Stale callbacks (component destroyed, brightness disabled, re-enabled, or switched to proxy while the readback was in flight)
            // are dropped so an old frame can never feed a new profile.
            if (_destroyed || req.hasError || _pendingReadbackGen != _readbackGeneration)
            {
                return;
            }
            var profile = PlayerLitScoreProfile;
            if (profile == null || profile.IsProxy)
            {
                return;
            }

            ThatsLitPlugin.swScoreCalc.MaybeResume();
            try
            {
                IntPtr dataPtr = req.GetDataRaw(0);
                int dataSize = req.layerDataSize;
                int pixelCount = dataSize / 4; // TextureFormat.RGBA32 -> 4 bytes per Color32
                if (dataPtr == IntPtr.Zero || pixelCount <= 0)
                    return;
                if (!_loggedFirstReadbackSuccess)
                {
                    _loggedFirstReadbackSuccess = true;
                    Logger.LogMessage($"[That's Lit] First GPU readback succeeded: {req.width}x{req.height}, layerDataSize={dataSize}, pixels={pixelCount}, rtFormat={rt?.format}, graphicsFormat={rt?.graphicsFormat}, backend={NativeAsyncGpuReadback.SelectedBackend}");
                }
                profile.pendingCountAngleIndex = _pendingReadbackAngle;
                unsafe
                {
                    gameworld?.ScoreCalculator?.PreCalculate(profile, new ReadOnlySpan<Color32>((void*)dataPtr, pixelCount), Utility.GetInGameDayTime());
                }
            }
            finally
            {
                ThatsLitPlugin.swScoreCalc.Stop();
            }
        }

        internal float overheadHaxRating;
        internal float OverheadHaxRatingFactor => overheadHaxRating / 10f;
        // The 24 overhead cast directions, indexed by Time.frameCount % 24 (slice = i % 6, expansion = i / 6),
        // computed once with the exact same Quaternion formula as before.
        static readonly Vector3[] overheadCastDirs = BuildOverheadCastDirs();
        static Vector3[] BuildOverheadCastDirs ()
        {
            var dirs = new Vector3[24];
            for (int i = 0; i < 24; i++)
            {
                Vector3 cast = new Vector3(0, 1, 0);
                int slice = i % 6;
                int expansion = i / 6;
                cast = Quaternion.Euler((expansion + 1) * 10, 0, 0) * cast;
                cast = Quaternion.Euler(0, slice * -60f, 0) * cast;
                dirs[i] = cast;
            }
            return dirs;
        }
        private bool OverheadHaxCast (Vector3 from, out RaycastHit hit)
        {
            Vector3 cast = overheadCastDirs[Time.frameCount % 24];

            var ray = new Ray(from, cast);
            return RaycastIgnoreGlass(ray, 30, ambienceRaycastMask, out hit);
        }

        private bool SurroundingCast (Vector3 from, out RaycastHit hit)
        {
            Vector3 cast = new Vector3(1, 0, 0);
            int slice = Time.frameCount % 60;
            cast = Quaternion.Euler(0, slice * 6, 0) * cast;
            
            var ray = new Ray(from, cast);
            return Physics.Raycast(ray, out hit, 5, ambienceRaycastMask);
        }

        /// <summary>
        /// Detect where the active flashlight is hitting.
        /// </summary>
        private void CastFlashlight ()
        {
            flashLightHit = default;
            if (!LightAndLaserState.VisibleLight)
            {
                return;
            }
            bool needForSteering = ThatsLitPlugin.EnableNearestBotSteering.Value && lastNearest != null && !lastNearest.IsDead;
            bool needForDebug = ThatsLitPlugin.DebugInfo.Value && DebugInfo != null;
            if (!needForSteering && !needForDebug)
            {
                return;
            }
            var fc = Player.HandsController.TryCast<Player.FirearmController>();
            if (fc != null)
            {
                var ray = new Ray(fc.FireportPosition, fc.WeaponDirection + UnityEngine.Random.insideUnitSphere / 7.5f);
                Physics.Raycast(ray, out flashLightHit, 20, ambienceRaycastMask);
            }
        }

        const int RaycastHitBufferSize = 32;
        static readonly RaycastHit[] _raycastHitBuffer = new RaycastHit[RaycastHitBufferSize];
        readonly Dictionary<int, bool> _glassColliderCache = new Dictionary<int, bool>(64);

        private bool IsGlassCollider(Collider hitCollider)
        {
            if (hitCollider == null || hitCollider.TryCast<TerrainCollider>() != null) return false;
            int colliderId = hitCollider.GetInstanceID();
            if (!_glassColliderCache.TryGetValue(colliderId, out bool isGlass))
            {
                hitCollider.TryGetComponent<BallisticCollider>(out var c);
                if (c == null) c = hitCollider.transform?.parent?.GetComponent<BallisticCollider>();
                isGlass = c != null && (c.TypeOfMaterial == MaterialType.Glass || c.TypeOfMaterial == MaterialType.GlassShattered);
                if (_glassColliderCache.Count > 2048) _glassColliderCache.Clear();
                _glassColliderCache[colliderId] = isGlass;
            }
            return isGlass;
        }

        private bool RaycastIgnoreGlass(Ray ray, float distance, LayerMask mask, out RaycastHit hit)
        {
            hit = default;
            if (distance <= 0f) return false;

            if (!Physics.Raycast(ray, out var firstHit, distance, mask)) return false;
            if (!IsGlassCollider(firstHit.collider))
            {
                hit = firstHit;
                return true;
            }

            int hitCount = Physics.RaycastNonAlloc(ray, _raycastHitBuffer, distance, mask);
            if (hitCount == 0) return false;

            RaycastHit[] hits = _raycastHitBuffer;
            if (hitCount == _raycastHitBuffer.Length)
            {
                // RaycastNonAlloc returns hits in arbitrary order and truncates at buffer length,
                // so a closer non-glass hit may have been omitted. Fall back to RaycastAll only on saturation.
                hits = Physics.RaycastAll(ray, distance, mask);
                hitCount = hits.Length;
                if (hitCount == 0) return false;
            }

            bool found = false;
            float bestDistance = float.PositiveInfinity;
            RaycastHit bestHit = default;
            for (int i = 0; i < hitCount; i++)
            {
                var current = hits[i];
                if (current.distance >= bestDistance) continue;
                if (!IsGlassCollider(current.collider))
                {
                    bestDistance = current.distance;
                    bestHit = current;
                    found = true;
                }
            }

            if (found)
            {
                hit = bestHit;
                return true;
            }
            return false;
        }

        /// <summary>
        /// This get called every frame. It performs bubble sort on the "foliage" array by the element's dis (float).
        /// The sort is sliced by frame, and only "step" steps are performed every frame.
        /// if any swap is performed in steps, set the local sorted bool to false;
        /// </summary>
        /// <param name="step">Steps to perform this frame</param>
        private bool SlicedBubbleSort<T>(T[] subject, int step, int valid) where T : IComparable<T>
        {
            if (valid <= 1 || step <= 0) return true;
            int right = Mathf.Min(valid, subject.Length) - 1;
            if (right <= 0) return true;
            while (step > 0)
            {
                bool sorted = true;
                for (int i = 0; i < right; i++)
                {
                    if (subject[i].CompareTo(subject[i + 1]) > 0)
                    {
                        var temp = subject[i];
                        subject[i] = subject[i + 1];
                        subject[i + 1] = temp;
                        sorted = false;
                    }
                    if (--step == 0) return sorted && i == right - 1;
                }
                if (sorted) return true;
            }
            return false;
        }

        private void HandleDebugTextureSettingChanged(object sender, EventArgs e)
        {
            if (_destroyed
             || !ThatsLitPlugin.DebugTexture.Value
             || !ThatsLitPlugin.EnabledMod.Value
             || !ThatsLitPlugin.EnabledLighting.Value
             || Application.isBatchMode
             || IsBrightnessProxyRequested
             || Player == null
             || !Player.IsYourPlayer
             || PlayerLitScoreProfile == null
             || PlayerLitScoreProfile.IsProxy)
            {
                if (display) display.enabled = false;
                return;
            }
            if (MonoBehaviourSingleton<GameUI>.Instance == null) return;
            if (slowRT == null)
                slowRT = new Texture2D(RESOLUTION, RESOLUTION, TextureFormat.RGBA32, false);
            if (display == null)
            {
                display = new GameObject().AddComponent<RawImage>();
                display.transform.SetParent(MonoBehaviourSingleton<GameUI>.Instance.RectTransform());
                display.RectTransform().sizeDelta = new Vector2(160, 160);
                display.texture = slowRT;
                display.RectTransform().anchoredPosition = new Vector2(-720, -360);
            }
            
            display.enabled = true;
        }

        private void OnDisable()
        {
            _readbackGeneration++;
            _readbackInFlight = false;
            ResetCameraCacheState();
            if (cam) cam.enabled = false;
            if (display) display.enabled = false;
            if (PlayerLitScoreProfile != null)
            {
                PlayerLitScoreProfile.hasPendingCount = false;
                PlayerLitScoreProfile.HasScore = false;
                PlayerLitScoreProfile.hasAnyPixelSample = false;
            }
        }

        private void OnDestroy()
        {
            _destroyed = true;
            _readbackGeneration++;
            _glassColliderCache.Clear();
            if (_readbackInFlight)
                AsyncGPUReadback.WaitAllRequests();
            _readbackInFlight = false;
            if (_readbackCmd != null)
            {
                if (_readbackCmd.m_Ptr != IntPtr.Zero)
                    _readbackCmd.Dispose();
                _readbackCmd = null;
            }
            // Always release the persistent pixel-count buffers (a proxy-requested profile survives DisableBrightness()).
            PlayerLitScoreProfile?.DisposeBuffers();
            DisableBrightness();
            PlayerLitScoreProfile = null;
            if (display)
            {
                display.texture = null;
                GameObject.Destroy(display.gameObject);
                display = null;
            }
            if (cam)
            {
                cam.targetTexture = null;
                GameObject.Destroy(cam.gameObject);
                cam = null;
            }
            if (rt) { rt.Release(); UnityEngine.Object.Destroy(rt); rt = null; }
            if (slowRT) { UnityEngine.Object.Destroy(slowRT); slowRT = null; }
            if (gameworld != null && Utility.SameIl2CppObject(gameworld.MainThatsLitPlayer, this)) gameworld.MainThatsLitPlayer = null;
            if (gameworld?.AllThatsLitPlayers != null && !ReferenceEquals(Player, null)) gameworld.AllThatsLitPlayers.Remove(Player);
        }
        float litFactorSample, ambScoreSample;
        static float benchmarkSampleSeenCoef, benchmarkSampleEncountering, benchmarkSampleExtraVisDis, benchmarkSampleScoreCalculator, benchmarkSampleUpdate, benchmarkSampleFUpdate, benchmarkSampleFoliageCheck, benchmarkSampleTerrainCheck, benchmarkSampleGUI, benchmarkSampleBlindFire;
        int guiFrame;
        int _lastFontSizeOverride = -1;
        float _nextDebugGuiTime;
        bool _refreshDebugGui;
        string infoCache1, infoCache2, infoCacheBenchmark, _debugTerrainDetailsCache;
        StringBuilder _debugTerrainSb;

        void OnGUIInfo ()
        {
            if (ThatsLitPlugin.ScoreInfo.Value
             || ThatsLitPlugin.WeatherInfo.Value
             || ThatsLitPlugin.EquipmentInfo.Value
             || ThatsLitPlugin.TerrainInfo.Value
             || ThatsLitPlugin.FoliageInfo.Value)
            {
                switch (ThatsLitPlugin.InfoOffset.Value)
                {
                    case 1:
                        GUILayout.Label("\n\n\n\n", style);
                        break;
                    case 2:
                        GUILayout.Label("\n\n\n\n\n\n\n\n", style);
                        break;
                    case 3:
                        GUILayout.Label("\n\n\n\n\n\n\n\n\n\n\n\n", style);
                        break;
                    case 4:
                        GUILayout.Label("\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n", style);
                        break;
                    case 5:
                        GUILayout.Label("\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n", style);
                        break;
                    case 6:
                        GUILayout.Label("\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n", style);
                        break;
                    case 7:
                        GUILayout.Label("\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n", style);
                        break;
                }
            }
            if (ThatsLitPlugin.ScoreInfo.Value
             && gameworld?.ScoreCalculator != null
             && Time.time < setupTime + 10)
                GUILayout.Label("  [That's Lit] The HUD can be configured in plugin settings.", style);

            if (ThatsLitPlugin.ScoreInfo.Value && PlayerLitScoreProfile != null)
            {
                Utility.GUILayoutDrawAsymetricMeter((int)(PlayerLitScoreProfile.frame0.multiFrameLitScore / 0.0999f), false, style);
                Utility.GUILayoutDrawAsymetricMeter((int)(Mathf.Pow(PlayerLitScoreProfile.frame0.multiFrameLitScore, POWER) / 0.0999f), false, style);
            }

            if (ThatsLitPlugin.EquipmentInfo.Value && LightAndLaserState.storage != 0)
                GUILayout.Label(LightAndLaserState.Format(), style);

            if (ThatsLitPlugin.FoliageInfo.Value
             && Foliage != null
             && Foliage.FoliageScore > 0)
                Utility.GUILayoutFoliageMeter((int)(Foliage.FoliageScore / 0.0999f), false, style);
            if (ThatsLitPlugin.TerrainInfo.Value && TerrainDetails != null && terrainScoreHintProne > 0.0998f)
                if (Player.IsInPronePose)
                    Utility.GUILayoutTerrainMeter((int)(terrainScoreHintProne / 0.0999f), false, style);
                else
                    Utility.GUILayoutTerrainMeter((int)(terrainScoreHintRegular / 0.0999f), false, style);

            if (ThatsLitPlugin.WeatherInfo.Value && PlayerLitScoreProfile != null)
            {
                if (cloud <= -1.1f)
                    GUILayout.Label("  CLEAR ☀☀☀", style);
                else if (cloud <= -0.7f)
                    GUILayout.Label("  CLEAR ☀☀", style);
                else if (cloud <= -0.25f)
                    GUILayout.Label("  CLEAR ☀", style);
                else if (cloud >= 1.1f)
                    GUILayout.Label("  CLOUDY ☁☁☁", style);
                else if (cloud >= 0.7f)
                    GUILayout.Label("  CLOUDY ☁☁", style);
                else if (cloud >= 0.25f)
                    GUILayout.Label("  CLOUDY ☁", style);
            }
        }

        GUIStyle style;

        private void OnGUI()
        {
            if (!ThatsLitPlugin.EnabledMod.Value || Player == null || !Player.IsYourPlayer)
                return;

            int fontSizeOverride = ThatsLitPlugin.InfoFontSizeOverride.Value;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft
                };
                _lastFontSizeOverride = -1;
            }
            if (_lastFontSizeOverride != fontSizeOverride)
            {
                _lastFontSizeOverride = fontSizeOverride;
                style.fontSize = fontSizeOverride != 0 ? fontSizeOverride : GUI.skin.label.fontSize;
            }

            bool layoutCall = guiFrame < Time.frameCount;
            _refreshDebugGui = layoutCall && Time.unscaledTime >= _nextDebugGuiTime;
            if (_refreshDebugGui)
                _nextDebugGuiTime = Time.unscaledTime + 0.1f;

            ThatsLitPlugin.swGUI.MaybeResume();
            try
            {
                if (PlayerLitScoreProfile == null && (!ThatsLitPlugin.EnabledLighting.Value || gameworld?.ScoreCalculator == null))
                {
                    if (Time.time - setupTime < 30f && !ThatsLitPlugin.HideMapTip.Value)
                        GUILayout.Label("  [That's Lit] Brightness module is disabled in configs or not supported on this map.", style);
                }

                var poseFactor = Player.PoseLevel / (Player.Physical != null && Player.Physical.MaxPoseLevel > 0f ? Player.Physical.MaxPoseLevel : 1f) * 0.6f + 0.4f; // crouch: 0.4f
                if (Player.IsInPronePose)
                    poseFactor -= 0.4f; // prone: 0
                poseFactor += 0.05f; // base -> prone -> 0.05f, crouch -> 0.45f

                OnGUIInfo();
                ThatsLitAPI.InvokeMainPlayerGUI(this);

                if (!ThatsLitPlugin.DebugInfo.Value || DebugInfo == null)
                {
                    return;
                }

                // Skip non-interactive debug GUILayout labels on input/other events while preserving Layout + Repaint pairing.
                if (Event.current != null && Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint)
                {
                    return;
                }

                float fog = WeatherController.Instance?.WeatherCurve?.Fog ?? 0;
                float rain = WeatherController.Instance?.WeatherCurve?.Rain ?? 0;
                float cloud = WeatherController.Instance?.WeatherCurve?.Cloudiness ?? 0;
                
                if (_refreshDebugGui || infoCache1 == null)
                    infoCache1 = $"  IMPACT: {DebugInfo.lastCalcFrom:0.000} -> {DebugInfo.lastCalcTo0:0.000} -> {DebugInfo.lastCalcTo1:0.000} -> {DebugInfo.lastCalcTo2:0.000} -> {DebugInfo.lastCalcTo3:0.000} -> {DebugInfo.lastCalcTo4:0.000} -> {DebugInfo.lastCalcTo5:0.000} -> {DebugInfo.lastCalcTo6:0.000} -> {DebugInfo.lastCalcTo7:0.000} -> {DebugInfo.lastCalcTo8:0.000}\n ({DebugInfo.lastFactor2:0.000} <- {DebugInfo.lastFactor1:0.000} <- {DebugInfo.lastScore:0.000}) AMB: {ambScoreSample:0.00} LIT: {litFactorSample:0.00} (SAMPLE)\n  AFFECTED: {DebugInfo.calced} (+{DebugInfo.calcedLastFrame})\n  ENCOUNTER: {DebugInfo.encounter}  V.HINT: { DebugInfo.vagueHint }  V.CANCEL: { DebugInfo.vagueHintCancel }  SIG.D: { DebugInfo.signalDanger }\n  LAST SHOT: { lastShotVector } { Time.time - lastShotTime:0.0}s { DebugInfo.lastEncounterShotAngleDelta }deg  -{ DebugInfo.lastEncounteringShotCutoff }x\n  LAST_PARTS: { DebugInfo.lastVisiblePartsFactor} (x9)  G.OVL: { DebugInfo.lastGlobalOverlookChance:P1}\n  V.DIS.COMP: { DebugInfo.lastDisCompThermal }(T)  { DebugInfo.lastDisCompNVG }(NVG)  { DebugInfo.lastDisCompDay }(Day)  { DebugInfo.lastDisComp }  Focus: { DebugInfo.lastNearestFocusAngleX:0.0}degX/{ DebugInfo.lastNearestFocusAngleY:0.0}degY\n  TERRAIN: { terrainScoreHintProne :0.000}/{ terrainScoreHintRegular :0.000}  3x3/5x5: { TerrainDetails?.RecentDetailCount3x3 }/{ TerrainDetails?.RecentDetailCount5x5 } (score-{ PlayerLitScoreProfile?.detailBonusSmooth:0.00})  FOLIAGE: {Foliage?.FoliageScore:0.000} ({Foliage?.FoliageCount}) (H{Foliage?.Nearest?.dis:0.00} to {Foliage?.Nearest?.name}) RAT: { DebugInfo.lastBushRat:0.00}\n  FOG: {fog:0.000} / RAIN: {rain:0.000} / CLOUD: {cloud:0.000} / TIME: {Utility.GetInGameDayTime():0.000} / WINTER: {gameworld?.IsWinter}\n  POSE: {poseFactor} SPEED: { Player.Velocity.magnitude :0.000}  INSIDE: { Time.time - lastOutside:0.000}  AMB: { ambienceShadownRating:0.000}  OVH: { overheadHaxRating:0.000}  BNKR: { bunkerTimeClamped:0.000}\n  {DebugInfo.nearestOffset}  Caution: { DebugInfo.nearestCaution } SNP: {DebugInfo.sniperHintOffset} ({DebugInfo.sniperHintChance:P1})  FL: {flashLightHit.point:000.0}  HINT:{DebugInfo.flashLightHint}\n  F.L:{DebugInfo.forceLooks}  S.L:{DebugInfo.sideLooks}\n Throttle: { cam == null || !cam.enabled } { cameraThrottleFrequency }";
                GUILayout.Label(infoCache1, style);
                // GUILayout.Label(string.Format(" FOG: {0:0.000} / RAIN: {1:0.000} / CLOUD: {2:0.000} / TIME: {3:0.000} / WINTER: {4}", WeatherController.Instance?.WeatherCurve?.Fog ?? 0, WeatherController.Instance?.WeatherCurve?.Rain ?? 0, WeatherController.Instance?.WeatherCurve?.Cloudiness ?? 0, GetInGameDayTime(), isWinterCache));
                
                OnGUIScoreCalc(style);

                if (IsDebugSampleFrame)
                {
                    litFactorSample = PlayerLitScoreProfile?.litScoreFactor ?? 0;
                    ambScoreSample = PlayerLitScoreProfile?.frame0.ambienceScore ?? 0;
                }
                if (Time.frameCount % DEBUG_INTERVAL == 1 && ThatsLitPlugin.EnableBenchmark.Value && layoutCall) // The trap here is OnGUI is called multiple times per frame, make sure to reset the stopwatches only once
                {
                    ConcludeBenchmarks();
                }

                if (ThatsLitPlugin.EnableBenchmark.Value)
                {
                    if (_refreshDebugGui || infoCacheBenchmark == null)
                        infoCacheBenchmark = $"  Update:         {benchmarkSampleUpdate,8:0.0000}\n  FUpdate:         {benchmarkSampleFUpdate,8:0.0000}\n  Foliage:        {benchmarkSampleFoliageCheck,8:0.0000}\n  Terrain:        {benchmarkSampleTerrainCheck,8:0.0000}\n  SeenCoef:       {benchmarkSampleSeenCoef,8:0.0000}\n  Encountering:   {benchmarkSampleEncountering,8:0.0000}\n  ExtraVisDis:    {benchmarkSampleExtraVisDis,8:0.0000}\n  ScoreCalculator:{benchmarkSampleScoreCalculator,8:0.0000}\n  Info(+Debug):    {benchmarkSampleGUI,8:0.0000}\n  BlindFire:    {benchmarkSampleBlindFire,8:0.0000} ms";
                    GUILayout.Label(infoCacheBenchmark, style);
                    if (Time.frameCount % 6000 == 0)
                        if (layoutCall) EFT.UI.ConsoleScreen.Log(infoCacheBenchmark);
                }

                gameworld?.ScoreCalculator?.OnGUI(PlayerLitScoreProfile, layoutCall);

                if (ThatsLitPlugin.DebugTerrain.Value && TerrainDetails?.Details5x5 != null && TerrainDetails.DetailTypeStride > 0)
                {
                    if (_refreshDebugGui || infoCache2 == null)
                    {
                        infoCache2 = $"  DETAIL (SAMPLE): {DebugInfo?.lastFinalDetailScoreNearest:+0.00;-0.00;+0.00} ({DebugInfo?.lastDisFactorNearest:0.000}df) 3x3: { TerrainDetails.RecentDetailCount3x3}\n  {Utility.DetermineDir(DebugInfo?.lastTriggeredDetailCoverDirNearest ?? Vector3.zero)} {DebugInfo?.lastNearest:0.00}m {DebugInfo?.lastTiltAngle} {DebugInfo?.lastRotateAngle}";
                        int startIdx = TerrainDetails.GetDetailInfoIndex(2, 2, 0, TerrainDetails.DetailTypeStride);
                        int endIdx = Mathf.Min(TerrainDetails.GetDetailInfoIndex(3, 2, 0, TerrainDetails.DetailTypeStride), TerrainDetails.Details5x5.Length);
                        if (_debugTerrainSb == null) _debugTerrainSb = new StringBuilder(256);
                        _debugTerrainSb.Clear();
                        for (int i = startIdx; i < endIdx; i++) // List the underfoot
                        {
                            if (TerrainDetails.Details5x5[i].casted)
                            {
                                if (_debugTerrainSb.Length > 0) _debugTerrainSb.Append('\n');
                                _debugTerrainSb.Append("  ").Append(TerrainDetails.Details5x5[i].count).Append(" Detail#").Append(i).Append('(').Append(TerrainDetails.Details5x5[i].name).Append(')');
                            }
                        }
                        _debugTerrainDetailsCache = _debugTerrainSb.ToString();
                    }
                    GUILayout.Label(infoCache2, style);
                    if (!string.IsNullOrEmpty(_debugTerrainDetailsCache))
                        GUILayout.Label(_debugTerrainDetailsCache, style);
                    Utility.GUILayoutDrawAsymetricMeter((int)(DebugInfo.lastFinalDetailScoreNearest / 0.0999f), false, style);
                }
            }
            finally
            {
                ThatsLitPlugin.swGUI.Stop();
                guiFrame = Time.frameCount;
            }
        }
        string infoCache;
        internal virtual void OnGUIScoreCalc (GUIStyle style)
        {
            if (PlayerLitScoreProfile == null || DebugInfo == null) return;
            if (PlayerLitScoreProfile.IsProxy)
            {
                GUILayout.Label("  [PROXY]", style);
                return;
            }
            if (ThatsLitPlayer.IsDebugSampleFrame)
            {
                DebugInfo.shinePixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioShinePixels + PlayerLitScoreProfile.frame1.RatioShinePixels + PlayerLitScoreProfile.frame2.RatioShinePixels + PlayerLitScoreProfile.frame3.RatioShinePixels + PlayerLitScoreProfile.frame4.RatioShinePixels + PlayerLitScoreProfile.frame5.RatioShinePixels) / 6f;
                DebugInfo.highLightPixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioHighPixels + PlayerLitScoreProfile.frame1.RatioHighPixels + PlayerLitScoreProfile.frame2.RatioHighPixels + PlayerLitScoreProfile.frame3.RatioHighPixels + PlayerLitScoreProfile.frame4.RatioHighPixels + PlayerLitScoreProfile.frame5.RatioHighPixels) / 6f;
                DebugInfo.highMidLightPixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioHighMidPixels + PlayerLitScoreProfile.frame1.RatioHighMidPixels + PlayerLitScoreProfile.frame2.RatioHighMidPixels + PlayerLitScoreProfile.frame3.RatioHighMidPixels + PlayerLitScoreProfile.frame4.RatioHighMidPixels + PlayerLitScoreProfile.frame5.RatioHighMidPixels) / 6f;
                DebugInfo.midLightPixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioMidPixels + PlayerLitScoreProfile.frame1.RatioMidPixels + PlayerLitScoreProfile.frame2.RatioMidPixels + PlayerLitScoreProfile.frame3.RatioMidPixels + PlayerLitScoreProfile.frame4.RatioMidPixels + PlayerLitScoreProfile.frame5.RatioMidPixels) / 6f;
                DebugInfo.midLowLightPixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioMidLowPixels + PlayerLitScoreProfile.frame1.RatioMidLowPixels + PlayerLitScoreProfile.frame2.RatioMidLowPixels + PlayerLitScoreProfile.frame3.RatioMidLowPixels + PlayerLitScoreProfile.frame4.RatioMidLowPixels + PlayerLitScoreProfile.frame5.RatioMidLowPixels) / 6f;
                DebugInfo.lowLightPixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioLowPixels + PlayerLitScoreProfile.frame1.RatioLowPixels + PlayerLitScoreProfile.frame2.RatioLowPixels + PlayerLitScoreProfile.frame3.RatioLowPixels + PlayerLitScoreProfile.frame4.RatioLowPixels + PlayerLitScoreProfile.frame5.RatioLowPixels) / 6f;
                DebugInfo.darkPixelsRatioSample = (PlayerLitScoreProfile.frame0.RatioDarkPixels + PlayerLitScoreProfile.frame1.RatioDarkPixels + PlayerLitScoreProfile.frame2.RatioDarkPixels + PlayerLitScoreProfile.frame3.RatioDarkPixels + PlayerLitScoreProfile.frame4.RatioDarkPixels + PlayerLitScoreProfile.frame5.RatioDarkPixels) / 6f;
            }
            if (_refreshDebugGui || infoCache == null) infoCache = $"  PIXELS: {DebugInfo.shinePixelsRatioSample * 100:000}% - {DebugInfo.highLightPixelsRatioSample * 100:000}% - {DebugInfo.highMidLightPixelsRatioSample * 100:000}% - { DebugInfo.midLightPixelsRatioSample * 100:000}% - {DebugInfo.midLowLightPixelsRatioSample * 100:000}% - {DebugInfo.lowLightPixelsRatioSample * 100:000}% | {DebugInfo.darkPixelsRatioSample * 100:000}% (AVG Sample)\n  AvgLum: {PlayerLitScoreProfile.frame0.avgLum:0.000}  AvgLumMF: {PlayerLitScoreProfile.frame0.avgLumMultiFrames:0.000} / {gameworld?.ScoreCalculator?.GetMinAmbianceLum():0.000} ~ {gameworld?.ScoreCalculator?.GetMaxAmbianceLum():0.000} ({gameworld?.ScoreCalculator?.GetAmbianceLumRange():0.000})\n   Sun: {PlayerLitScoreProfile.sunLightScore:0.000}/{gameworld?.ScoreCalculator?.GetMaxSunlightScore():0.000}, Moon: {PlayerLitScoreProfile.moonLightScore:0.000}/{gameworld?.ScoreCalculator?.GetMaxMoonlightScore():0.000}\n  SCORE : {DebugInfo.scoreRawBase:＋0.00;－0.00;+0.00} -> {DebugInfo.scoreRaw0:＋0.00;－0.00;+0.00} -> {DebugInfo.scoreRaw1:＋0.00;－0.00;+0.00} -> {DebugInfo.scoreRaw2:＋0.00;－0.00;+0.00} -> {DebugInfo.scoreRaw3:＋0.00;－0.00;+0.00} -> {DebugInfo.scoreRaw4:＋0.00;－0.00;+0.00} (SAMPLE)";            
            GUILayout.Label(infoCache, style);

            Utility.GUILayoutDrawAsymetricMeter((int)(PlayerLitScoreProfile.frame0.score / 0.0999f), false, style);
        }

        private void ConcludeBenchmarks()
        {
            benchmarkSampleSeenCoef         = ThatsLitPlugin.swSeenCoef.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleEncountering     = ThatsLitPlugin.swEncountering.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleExtraVisDis      = ThatsLitPlugin.swExtraVisDis.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleScoreCalculator  = ThatsLitPlugin.swScoreCalc.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleUpdate           = ThatsLitPlugin.swUpdate.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleFUpdate           = ThatsLitPlugin.swFUpdate.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleGUI              = ThatsLitPlugin.swGUI.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleFoliageCheck     = ThatsLitPlugin.swFoliage.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleTerrainCheck     = ThatsLitPlugin.swTerrain.ConcludeMs() / (float) DEBUG_INTERVAL;
            benchmarkSampleBlindFire              = ThatsLitPlugin.swBlindFireScatter.ConcludeMs() / (float) DEBUG_INTERVAL;
        }
    }
}
