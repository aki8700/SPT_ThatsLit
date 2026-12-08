#define DEBUG_DETAILS
using System;
using System.Diagnostics;

namespace ThatsLit
{
    public struct ManagedStopWatch
    {
        Stopwatch sw;
        string id;
        bool hasWarnedRunning;

        public ManagedStopWatch(string id) : this()
        {
            this.id = id;
        }

        public void MaybeResume ()
        {
            if (ThatsLitPlugin.EnableBenchmark?.Value == true && ThatsLitPlugin.DebugInfo?.Value == true)
            {
                if (sw == null) sw = new System.Diagnostics.Stopwatch();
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

        public void Stop ()
        {
            sw?.Stop();
        }

        public float ConcludeMs ()
        {
            if (sw == null) return 0;

            var ms = sw.ElapsedMilliseconds;
            sw.Reset();
            return ms;
        }

        // !! THIS SOMEHOW DOES NOT WORK
        // It's disposed immediately despite IL does not looks like so
        // public struct RunningScope : IDisposable
        // {
        //     public ManagedStopWatch Host { get; }
        //     public RunningScope(ManagedStopWatch host)
        //     {
        //         Host = host;
        //         Host.MaybeResume();
        //     }

        //     public void Dispose()
        //     {
        //         Host.Stop();
        //     }
        // }
    }
}
