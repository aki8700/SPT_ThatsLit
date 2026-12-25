using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EFT.InventoryLogic;

namespace ThatsLit
{
    public static class ThatsLitCompat
    {
        public const int MIN_COMPATIBLE_PROTOCOL = 1;

        internal sealed class CompatSnapshot
        {
            public readonly Dictionary<string, ScopeTemplate> ScopeTemplates;
            public readonly Dictionary<string, Scope> Scopes;
            public readonly Dictionary<string, GoggleTemplate> GoggleTemplates;
            public readonly Dictionary<string, Goggle> Goggles;
            public readonly Dictionary<string, DeviceTemplate> DeviceTemplates;
            public readonly Dictionary<string, Device> Devices;
            public readonly Dictionary<string, Device> ExtraDevices;

            public readonly GoggleTemplate FallbackThermalT7;
            public readonly GoggleTemplate FallbackNvGpnvg;
            public readonly GoggleTemplate FallbackNvMonocular;
            public readonly GoggleTemplate FallbackNvGoggles;

            public CompatSnapshot(
                Dictionary<string, ScopeTemplate> scopeTemplates,
                Dictionary<string, Scope> scopes,
                Dictionary<string, GoggleTemplate> goggleTemplates,
                Dictionary<string, Goggle> goggles,
                Dictionary<string, DeviceTemplate> deviceTemplates,
                Dictionary<string, Device> devices,
                Dictionary<string, Device> extraDevices)
            {
                ScopeTemplates = scopeTemplates;
                Scopes = scopes;
                GoggleTemplates = goggleTemplates;
                Goggles = goggles;
                DeviceTemplates = deviceTemplates;
                Devices = devices;
                ExtraDevices = extraDevices;

                goggleTemplates.TryGetValue(FallbackThermalT7Name, out FallbackThermalT7);
                goggleTemplates.TryGetValue(FallbackNvGpnvgName, out FallbackNvGpnvg);
                goggleTemplates.TryGetValue(FallbackNvMonocularName, out FallbackNvMonocular);
                goggleTemplates.TryGetValue(FallbackNvGogglesName, out FallbackNvGoggles);
            }

            internal bool TryResolveExtraDevice(string id, out DeviceTemplate template)
            {
                if (ExtraDevices.Count > 0 && ExtraDevices.TryGetValue(id, out var extra))
                {
                    template = extra?.ResolveTemplate(DeviceTemplates);
                    if (template != null) return true;
                }
                template = null;
                return false;
            }

            internal bool TryResolveRegularDevice(string id, out DeviceTemplate template)
            {
                if (Devices.Count > 0 && Devices.TryGetValue(id, out var regular))
                {
                    template = regular?.ResolveTemplate(DeviceTemplates);
                    if (template != null) return true;
                }
                template = null;
                return false;
            }
        }

        private static CompatSnapshot _snapshot = new CompatSnapshot(
            new Dictionary<string, ScopeTemplate>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, Scope>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, GoggleTemplate>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, Goggle>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, DeviceTemplate>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase));

        private static bool _isLoaded;
        public static bool IsLoaded => Volatile.Read(ref _isLoaded);

        public static Dictionary<string, ScopeTemplate> ScopeTemplates    => Volatile.Read(ref _snapshot).ScopeTemplates;
        public static Dictionary<string, Scope> Scopes                    => Volatile.Read(ref _snapshot).Scopes;
        public static Dictionary<string, GoggleTemplate> GoggleTemplates  => Volatile.Read(ref _snapshot).GoggleTemplates;
        public static Dictionary<string, Goggle> Goggles                  => Volatile.Read(ref _snapshot).Goggles;
        public static Dictionary<string, DeviceTemplate> DeviceTemplates  => Volatile.Read(ref _snapshot).DeviceTemplates;
        public static Dictionary<string, Device> Devices                  => Volatile.Read(ref _snapshot).Devices;
        public static Dictionary<string, Device> ExtraDevices             => Volatile.Read(ref _snapshot).ExtraDevices;


        // Item category the game uses for night vision and thermal scopes.
        private const string SpecialScopeParentId       = "55818aeb4bdc2ddc698b456a";
        private const string FallbackThermalT7Name      = "vanilla_thermal_t7";
        private const string FallbackNvGpnvgName        = "vanilla_nv_gpnvg";
        private const string FallbackNvMonocularName    = "vanilla_nv_monocular";
        private const string FallbackNvGogglesName      = "vanilla_nv_goggles";
        private const string UnlistedThermalDetail      = "goggles, using vanilla_thermal_t7";
        private const string UnlistedAnvisDetail        = "goggles, using vanilla_nv_gpnvg";
        private const string UnlistedOldMonocularDetail = "goggles, using vanilla_nv_monocular";
        private const string UnlistedBinocularDetail    = "goggles, using vanilla_nv_goggles";
        private static readonly ConcurrentDictionary<string, byte> reportedUnlisted = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        internal static CompatSnapshot CaptureSnapshot() => Volatile.Read(ref _snapshot);

        /// <summary>
        /// Looks up a device ID against a single atomic snapshot, checking ExtraDevices before Devices.
        /// </summary>
        internal static bool TryResolveDevice(string id, out Device device, out bool isExtra)
        {
            device = null;
            isExtra = false;
            if (string.IsNullOrWhiteSpace(id)) return false;

            var snap = Volatile.Read(ref _snapshot);
            if (snap.ExtraDevices.Count > 0 && snap.ExtraDevices.TryGetValue(id, out var extra) && extra?.ResolveTemplate(snap.DeviceTemplates) != null)
            {
                device = extra;
                isExtra = true;
                return true;
            }
            if (snap.Devices.Count > 0 && snap.Devices.TryGetValue(id, out var regular) && regular?.ResolveTemplate(snap.DeviceTemplates) != null)
            {
                device = regular;
                isExtra = false;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Goggles without an entry get a generic vanilla template chosen by the game's own mask type.
        /// </summary>
        internal static GoggleTemplate FindGoggle (NightVisionComponent goggle)
        {
            Item item = goggle?.Item;
            string templateId = item?.StringTemplateId;
            if (string.IsNullOrWhiteSpace(templateId)) return null;

            var snap = Volatile.Read(ref _snapshot);
            if (snap.Goggles.Count > 0 && snap.Goggles.TryGetValue(templateId, out var listed))
            {
                var resolved = listed?.ResolveTemplate(snap.GoggleTemplates);
                if (resolved != null) return resolved;
            }

            if (goggle.Template == null) return null;

            string fallbackName;
            string detail;
            GoggleTemplate template;
            switch (goggle.Template.Mask)
            {
                case NightVisionComponent.EMask.Thermal:
                    fallbackName = FallbackThermalT7Name;
                    detail = UnlistedThermalDetail;
                    template = snap.FallbackThermalT7;
                    break;
                case NightVisionComponent.EMask.Anvis:
                    fallbackName = FallbackNvGpnvgName;
                    detail = UnlistedAnvisDetail;
                    template = snap.FallbackNvGpnvg;
                    break;
                case NightVisionComponent.EMask.OldMonocular:
                    fallbackName = FallbackNvMonocularName;
                    detail = UnlistedOldMonocularDetail;
                    template = snap.FallbackNvMonocular;
                    break;
                default:
                    fallbackName = FallbackNvGogglesName;
                    detail = UnlistedBinocularDetail;
                    template = snap.FallbackNvGoggles;
                    break;
            }
            ReportUnlisted(item, templateId, detail);
            if (template == null)
                snap.GoggleTemplates.TryGetValue(fallbackName, out template);
            return template;
        }

        /// <summary>
        /// Night vision and thermal scopes can't be told apart from item data, so unlisted ones are only reported.
        /// </summary>
        internal static ScopeTemplate FindScope (SightComponent sight)
        {
            Item item = sight?.Item;
            string templateId = item?.StringTemplateId;
            if (string.IsNullOrWhiteSpace(templateId)) return null;

            var snap = Volatile.Read(ref _snapshot);
            if (snap.Scopes.Count > 0 && snap.Scopes.TryGetValue(templateId, out var listed))
                return listed?.ResolveTemplate(snap.ScopeTemplates);

            if (item.Template?.ParentId.ToString() == SpecialScopeParentId)
                ReportUnlisted(item, templateId, "special scope, no night vision or thermal effect");
            return null;
        }

        /// <summary>
        /// Logs each unlisted item once per compat snapshot. Thread-safe.
        /// Skips logging until the initial compat load has completed to avoid false positives.
        /// </summary>
        internal static void ReportUnlisted (Item item, string detail)
        {
            if (!IsLoaded || item == null) return;
            string templateId = item.StringTemplateId;
            if (string.IsNullOrWhiteSpace(templateId)) return;
            ReportUnlisted(item, templateId, detail);
        }

        private static void ReportUnlisted (Item item, string templateId, string detail)
        {
            if (!IsLoaded || reportedUnlisted.ContainsKey(templateId)) return;
            if (reportedUnlisted.TryAdd(templateId, 0))
                Logger.LogWarning($"[That's Lit] No thatslitcompat entry for {item.Template?._name ?? "unknown"} ({templateId}): {detail}.");
        }

        private static IEnumerable<string> EnumerateCompatFilesSafe(string rootDir)
        {
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir))
                yield break;

            var dirs = new Stack<string>();
            dirs.Push(rootDir);

            while (dirs.Count > 0)
            {
                string currentDir = dirs.Pop();

                string[] files = null;
                try
                {
                    files = Directory.GetFiles(currentDir, "*thatslitcompat.json", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[That's Lit] Failed to enumerate compat files in { currentDir }: { ex.Message }");
                }

                if (files != null)
                {
                    for (int i = 0; i < files.Length; i++)
                        yield return files[i];
                }

                string[] subDirs = null;
                try
                {
                    subDirs = Directory.GetDirectories(currentDir);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[That's Lit] Failed to enumerate subdirectories in { currentDir }: { ex.Message }");
                }

                if (subDirs != null)
                {
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        try
                        {
                            if ((File.GetAttributes(subDirs[i]) & FileAttributes.ReparsePoint) != 0)
                                continue;
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        dirs.Push(subDirs[i]);
                    }
                }
            }
        }

        private static readonly object loadLock = new object();
        static Task running;
        public static Task LoadCompatFiles ()
        {
            lock (loadLock)
            {
                if (running != null && !running.IsCompleted) return running;

                bool debugCompat = ThatsLitPlugin.DebugCompat?.Value == true;

                var task = Task.Run(() => {
                    var scopeTemplates   = new Dictionary<string, ScopeTemplate>(StringComparer.OrdinalIgnoreCase);
                    var scopes           = new Dictionary<string, Scope>(StringComparer.OrdinalIgnoreCase);
                    var goggleTemplates  = new Dictionary<string, GoggleTemplate>(StringComparer.OrdinalIgnoreCase);
                    var goggles          = new Dictionary<string, Goggle>(StringComparer.OrdinalIgnoreCase);
                    var deviceTemplates  = new Dictionary<string, DeviceTemplate>(StringComparer.OrdinalIgnoreCase);
                    var devices          = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
                    var extraDevices     = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);

                    List<CompatFile> loaded = new List<CompatFile>();
                    foreach (var path in EnumerateCompatFilesSafe(BepInEx.Paths.PluginPath))
                    {
                        CompatFile file;
                        try
                        {
                            file = JsonSerializer.Deserialize<CompatFile>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        }
                        catch (Exception ex)
                        {
                            Logger.LogWarning($"[That's Lit] Failed to load thatslitcompat file: { path } ({ ex.Message })");
                            continue;
                        }

                        if (file == null)
                        {
                            Logger.LogWarning($"[That's Lit] Invalid thatslitcompat file: { path }");
                            continue;
                        }
                        if (file.protocol < MIN_COMPATIBLE_PROTOCOL)
                        {
                            Logger.LogWarning($"[That's Lit] Incompatible outdated thatslitcompat file: { path }, minimum compatible protocol: { MIN_COMPATIBLE_PROTOCOL }");
                            continue;
                        }
                        file.FilePath = path;
                        loaded.Add(file);
                    }
                    loaded.Sort();

                    // Pass 1: load all templates across all compat files so cross-file references are order-independent
                    foreach (var f in loaded)
                    {
                        if (debugCompat)
                            Logger.LogWarning($"[That's Lit Debug] Loading compat file: { f.FilePath }");

                        if (f.scopeTemplates != null)
                        foreach (var c in f.scopeTemplates)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.name)) continue;
                            scopeTemplates[c.name] = c;
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Scope Template: { c.name }");
                        }

                        if (f.goggleTemplates != null)
                        foreach (var c in f.goggleTemplates)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.name)) continue;
                            goggleTemplates[c.name] = c;
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Goggle Template: { c.name }");
                        }

                        if (f.deviceTemplates != null)
                        foreach (var c in f.deviceTemplates)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.name)) continue;
                            if (c.modes == null || c.modes.Length == 0)
                            {
                                Logger.LogError($"[That's Lit] Device Template: { c.name } have 0 mode defined");
                                // continue; // keep it for references
                            }
                            deviceTemplates[c.name] = c;
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Device Template: { c.name }");
                        }
                    }

                    // Pass 2: validate and register items against the completed template dictionaries
                    foreach (var f in loaded)
                    {
                        if (f.scopes != null)
                        foreach (var c in f.scopes)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.id)) continue;
                            var templateInstance = c.ResolveTemplate(scopeTemplates);
                            if (templateInstance == null)
                            {
                                Logger.LogError($"[That's Lit] Scope: { c.id } template is invalid: { c.template }");
                                continue;
                            }
                            scopes[c.id] = c;
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Scope: { c.id }");
                        }

                        if (f.goggles != null)
                        foreach (var c in f.goggles)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.id)) continue;
                            var templateInstance = c.ResolveTemplate(goggleTemplates);
                            if (templateInstance == null)
                            {
                                Logger.LogError($"[That's Lit] Goggle: { c.id } template is invalid: { c.template }");
                                continue;
                            }
                            goggles[c.id] = c;
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Goggle: { c.id }");
                        }

                        if (f.devices != null)
                        foreach (var c in f.devices)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.id)) continue;
                            var templateInstance = c.ResolveTemplate(deviceTemplates);
                            if (templateInstance == null)
                            {
                                Logger.LogError($"[That's Lit] Device: { c.id } template is invalid: { c.template }");
                                continue;
                            }
                            if (templateInstance.modes == null || templateInstance.modes.Length == 0)
                            {
                                Logger.LogError($"[That's Lit] Device: { c.id } have 0 mode defined");
                                continue;
                            }

                            devices[c.id] = c;
                            extraDevices.Remove(c.id);
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Device: { c.id }");
                        }

                        if (f.extraDevices != null)
                        foreach (var c in f.extraDevices)
                        {
                            if (c == null || string.IsNullOrWhiteSpace(c.id)) continue;
                            var templateInstance = c.ResolveTemplate(deviceTemplates);
                            if (templateInstance == null)
                            {
                                Logger.LogError($"[That's Lit] Device: { c.id } template is invalid: { c.template }");
                                continue;
                            }
                            if (templateInstance.modes == null || templateInstance.modes.Length == 0)
                            {
                                Logger.LogError($"[That's Lit] Device: { c.id } have 0 mode defined");
                                continue;
                            }
                            extraDevices[c.id] = c;
                            devices.Remove(c.id);
                            if (debugCompat)
                                Logger.LogWarning($"[That's Lit Debug] Extra Device: { c.id }");
                        }
                    }

                    Volatile.Write(ref _snapshot, new CompatSnapshot(
                        scopeTemplates,
                        scopes,
                        goggleTemplates,
                        goggles,
                        deviceTemplates,
                        devices,
                        extraDevices));
                    Volatile.Write(ref _isLoaded, true);
                    reportedUnlisted.Clear();
                }).ContinueWith(t => {
                    if (t.IsFaulted && t.Exception != null) Logger.LogError(t.Exception.Flatten());
                });

                running = task;
                return task;
            }
        }

        [System.Serializable]
        public class Device
        {
            public string id { get; set; }
            public string template { get; set; }
            private DeviceTemplate templateInstance;
            internal DeviceTemplate ResolveTemplate(Dictionary<string, DeviceTemplate> templates)
            {
                var cached = Volatile.Read(ref templateInstance);
                if (cached == null && !string.IsNullOrWhiteSpace(template) && templates != null)
                {
                    if (templates.TryGetValue(template, out cached))
                        Volatile.Write(ref templateInstance, cached);
                }
                return cached;
            }
            public DeviceTemplate TemplateInstance => ResolveTemplate(ThatsLitCompat.DeviceTemplates);
        }

        [System.Serializable]
        public class DeviceTemplate
        {
            public string name { get; set; }
            public DeviceMode[] modes { get; set; }
            public DeviceMode SafeGetMode (int mode, bool fallbackLast = true)
            {
                if (modes == null || modes.Length == 0) return default;
                if (mode < 0) return default;
                if (mode >= modes.Length)
                    return fallbackLast ? modes[modes.Length - 1] : default;
                return modes[mode];
            }
        }

        [System.Serializable]
        public class Goggle
        {
            public string id { get; set; }
            public string template { get; set; }
            private GoggleTemplate templateInstance;
            internal GoggleTemplate ResolveTemplate(Dictionary<string, GoggleTemplate> templates)
            {
                var cached = Volatile.Read(ref templateInstance);
                if (cached == null && !string.IsNullOrWhiteSpace(template) && templates != null)
                {
                    if (templates.TryGetValue(template, out cached))
                        Volatile.Write(ref templateInstance, cached);
                }
                return cached;
            }
            public GoggleTemplate TemplateInstance => ResolveTemplate(ThatsLitCompat.GoggleTemplates);
        }

        [System.Serializable]
        public class GoggleTemplate
        {
            public string name { get; set; }
            public NightVision nightVision { get; set; }
            public Thermal thermal { get; set; }
        }

        [System.Serializable]
        public struct DeviceMode
        {
            public float light { get; set; }
            public float laser { get; set; }
            public float irLight { get; set; }
            public float irLaser { get; set; }
            public static DeviceMode MergeMax (DeviceMode a, DeviceMode b)
            {
                a.light = a.light > b.light ? a.light : b.light;
                a.laser = a.laser > b.laser ? a.laser : b.laser;
                a.irLight = a.irLight > b.irLight ? a.irLight : b.irLight;
                a.irLaser = a.irLaser > b.irLaser ? a.irLaser : b.irLaser;
                return a;
            }
        }

        [System.Serializable]
        public class NightVision
        {
            public int horizontalFOV { get; set; }
            public int verticalFOV { get; set; }
            public float nullification { get; set; }
            public float nullificationDarker { get; set; }
            public float nullificationExtremeDark { get; set; }
        }

        [System.Serializable]
        public class CompatFile: IComparable<CompatFile>
        {
            public int protocol { get; set; }
            public string FilePath { get; internal set; }
            public int priority { get; set; } = 999;
            public ScopeTemplate[] scopeTemplates { get; set; }
            public Scope[] scopes { get; set; }
            public GoggleTemplate[] goggleTemplates { get; set; }
            public Goggle[] goggles { get; set; }
            public DeviceTemplate[] deviceTemplates { get; set; }
            public Device[] devices { get; set; }
            public Device[] extraDevices { get; set; }

            public int CompareTo(CompatFile other)
            {
                if (other == null) return 1;
                int cmp = priority.CompareTo(other.priority);
                return cmp != 0 ? cmp : string.CompareOrdinal(FilePath, other.FilePath);
            }
        }

        [System.Serializable]
        public class Scope
        {

            public string id { get; set; }
            public string template { get; set; }
            private ScopeTemplate templateInstance;
            internal ScopeTemplate ResolveTemplate(Dictionary<string, ScopeTemplate> templates)
            {
                var cached = Volatile.Read(ref templateInstance);
                if (cached == null && !string.IsNullOrWhiteSpace(template) && templates != null)
                {
                    if (templates.TryGetValue(template, out cached))
                        Volatile.Write(ref templateInstance, cached);
                }
                return cached;
            }
            public ScopeTemplate TemplateInstance => ResolveTemplate(ThatsLitCompat.ScopeTemplates);
        }

        [System.Serializable]
        public class ScopeTemplate
        {
            public string name { get; set; }
            public NightVision nightVision { get; set; }
            public Thermal thermal { get; set; }
        }

        [System.Serializable]
        public class Thermal
        {
            public int effectiveDistance { get; set; }
            public int horizontalFOV { get; set; }
            public int verticalFOV { get; set; }
        }


    }
}
