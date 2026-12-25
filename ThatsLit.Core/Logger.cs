using BepInEx.Logging;
using System;
using System.Threading;

namespace ThatsLit
{
    internal static class Logger
    {
        private static readonly Lazy<ManualLogSource> LogSource = new Lazy<ManualLogSource>(
            () => BepInEx.Logging.Logger.CreateLogSource("That's Lit"),
            LazyThreadSafetyMode.ExecutionAndPublication);

        public static void LogMessage(object data) => Log(LogLevel.Message, data);
        public static void LogInfo(object data) => Log(LogLevel.Info, data);
        public static void LogDebug(object data) => Log(LogLevel.Debug, data);
        public static void LogWarning(object data) => Log(LogLevel.Warning, data);
        public static void LogError(object data) => Log(LogLevel.Error, data);

        private static void Log(LogLevel level, object data)
        {
            LastLogData = data?.ToString() ?? string.Empty;
            LogSource.Value.Log(level, data ?? string.Empty);
        }

        private static object _lastLogData;
        public static object LastLogData
        {
            get => Volatile.Read(ref _lastLogData);
            private set => Volatile.Write(ref _lastLogData, value);
        }
    }
}
