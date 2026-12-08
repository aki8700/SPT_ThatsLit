using System.Diagnostics;

namespace ThatsLit
{
    public sealed class ManagedStopWatch
    {
        private Stopwatch sw;
        private readonly string id;
        private bool hasWarnedRunning;

        public ManagedStopWatch(string id)
        {
            this.id = id;
        }

        public void MaybeResume()
        {
            if (ThatsLitPlugin.EnableBenchmark?.Value == true && ThatsLitPlugin.DebugInfo?.Value == true)
            {
                if (sw == null) sw = new Stopwatch();
                if (sw.IsRunning)
                {
                    if (!hasWarnedRunning)
                    {
                        hasWarnedRunning = true;
                        string message = $"[That's Lit] Benchmark stopwatch is not stopped! ({id})";
                        Utility.SafeWarningNotification(message);
                        Logger.LogWarning(message);
                    }
                    sw.Reset();
                }
                sw.Start();
            }
            else
            {
                sw = null;
                hasWarnedRunning = false;
            }
        }

        public void Stop()
        {
            sw?.Stop();
        }

        public float ConcludeMs()
        {
            if (sw == null) return 0f;

            float ms = (float)sw.Elapsed.TotalMilliseconds;
            sw.Reset();
            return ms;
        }
    }
}
