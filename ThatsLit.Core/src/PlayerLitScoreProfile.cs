#define DEBUG_DETAILS
using System;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace ThatsLit
{
    public class PlayerLitScoreProfile : IDisposable
    {
        public bool IsProxy { get; set; }
        // True once frame0 holds a real score: sampled locally, or received for a proxy.
        internal bool HasScore;
        internal bool hasAnyPixelSample;
        internal float lastSampleTime = float.NegativeInfinity;
        internal int lastScoreCalculatedFrame = -1;
        internal float lastProxyUpdateTime = float.NegativeInfinity;
        internal bool HasFreshScore(float maxAge = 10f) => HasScore && (!IsProxy || (Time.time - lastProxyUpdateTime <= maxAge));
        internal float lum3s, lum1s, lum10s;
        public FrameStats frame0, frame1, frame2, frame3, frame4, frame5;
        internal float detailBonusSmooth;
        internal float litScoreFactor;
        internal float sunLightScore, moonLightScore;
        public ThatsLitPlayer Player { get; }
        public CountPixelsJob PixelCountingJob { get; set; }
        public JobHandle CountingJobHandle { get; set; }
        internal object ScoreCalcData { get; set; }

        public PlayerLitScoreProfile(ThatsLitPlayer player)
        {
            Player = player;
        }

        internal void UpdateLumTrackers (float avgLumMultiFrames, float dt)
        {
            lum1s = Mathf.Lerp(lum1s, avgLumMultiFrames, Mathf.Clamp01(dt));
            lum3s = Mathf.Lerp(lum3s, avgLumMultiFrames, Mathf.Clamp01(dt / 3f));
            lum10s = Mathf.Lerp(lum10s, avgLumMultiFrames, Mathf.Clamp01(dt / 10f));
        }

        internal float FindHighestAvgLumRecentFrame(bool includeThis, float thisframe)
        {
            float avgLum = includeThis ? thisframe : frame1.avgLum;
            if (frame1.avgLum > avgLum) avgLum = frame1.avgLum;
            if (frame2.avgLum > avgLum) avgLum = frame2.avgLum;
            if (frame3.avgLum > avgLum) avgLum = frame3.avgLum;
            if (frame4.avgLum > avgLum) avgLum = frame4.avgLum;
            if (frame5.avgLum > avgLum) avgLum = frame5.avgLum;
            return avgLum;
        }

        internal float FindLowestAvgLumRecentFrame(bool includeThis, float calculating)
        {
            float avgLum = includeThis ? calculating : frame1.avgLum;
            if (frame1.avgLum < avgLum) avgLum = frame1.avgLum;
            if (frame2.avgLum < avgLum) avgLum = frame2.avgLum;
            if (frame3.avgLum < avgLum) avgLum = frame3.avgLum;
            if (frame4.avgLum < avgLum) avgLum = frame4.avgLum;
            if (frame5.avgLum < avgLum) avgLum = frame5.avgLum;
            return avgLum;
        }

        internal float FindHighestMFAvgLumRecentFrame(bool includeThis, float thisframe)
        {
            float mfAvgLum = includeThis ? thisframe : frame1.avgLumMultiFrames;
            if (frame1.avgLumMultiFrames > mfAvgLum) mfAvgLum = frame1.avgLumMultiFrames;
            if (frame2.avgLumMultiFrames > mfAvgLum) mfAvgLum = frame2.avgLumMultiFrames;
            if (frame3.avgLumMultiFrames > mfAvgLum) mfAvgLum = frame3.avgLumMultiFrames;
            if (frame4.avgLumMultiFrames > mfAvgLum) mfAvgLum = frame4.avgLumMultiFrames;
            if (frame5.avgLumMultiFrames > mfAvgLum) mfAvgLum = frame5.avgLumMultiFrames;
            return mfAvgLum;
        }

        internal float FindLowestMFAvgLumRecentFrame(bool includeThis, float calculating)
        {
            float mfAvgLum = includeThis ? calculating : frame1.avgLumMultiFrames;
            if (frame1.avgLumMultiFrames < mfAvgLum) mfAvgLum = frame1.avgLumMultiFrames;
            if (frame2.avgLumMultiFrames < mfAvgLum) mfAvgLum = frame2.avgLumMultiFrames;
            if (frame3.avgLumMultiFrames < mfAvgLum) mfAvgLum = frame3.avgLumMultiFrames;
            if (frame4.avgLumMultiFrames < mfAvgLum) mfAvgLum = frame4.avgLumMultiFrames;
            if (frame5.avgLumMultiFrames < mfAvgLum) mfAvgLum = frame5.avgLumMultiFrames;
            return mfAvgLum;
        }

        internal float FindHighestScoreRecentFrame (bool includeThis, float calculating)
        {
            float score = includeThis ? calculating : frame1.score;
            if (frame1.score > score) score = frame1.score;
            if (frame2.score > score) score = frame2.score;
            if (frame3.score > score) score = frame3.score;
            if (frame4.score > score) score = frame4.score;
            if (frame5.score > score) score = frame5.score;
            return score;
        }

        internal float FindLowestScoreRecentFrame(bool includeThis, float calculating)
        {
            float score = includeThis ? calculating : frame1.score;
            if (frame1.score < score) score = frame1.score;
            if (frame2.score < score) score = frame2.score;
            if (frame3.score < score) score = frame3.score;
            if (frame4.score < score) score = frame4.score;
            if (frame5.score < score) score = frame5.score;
            return score;
        }

        // Persistent pixel counting buffers, allocated lazily once and reused every readback
        // (previously 3 TempJob NativeArrays were allocated + disposed per counted frame).
        internal NativeArray<int> persistentCounted;
        internal NativeArray<float> persistentLum;
        /// <summary>
        /// True between StartCountPixels and the next CompleteCountPixels. Frames without a newly scheduled count read as
        /// "nothing counted" (exactly what the former disposed-per-frame arrays produced: IsCreated == false).
        /// </summary>
        internal bool hasPendingCount;
        internal struct CachedPixelSample
        {
            public int shine, high, highMid, mid, midLow, low, dark, valid;
            public float lum, lumNonDark;
            public bool hasSample;
        }
        internal readonly CachedPixelSample[] cachedAngleSamples = new CachedPixelSample[6];
        internal int pendingCountAngleIndex;
        internal int lastCompletedAngleIndex;
        internal int cachedReadAngleIndex;
        internal bool useCachedPixelsOnSkip;

        internal void InvalidateAngleCache()
        {
            for (int i = 0; i < cachedAngleSamples.Length; i++)
                cachedAngleSamples[i].hasSample = false;
        }

        internal void ClearCachedAngleSamples()
        {
            for (int i = 0; i < cachedAngleSamples.Length; i++)
                cachedAngleSamples[i] = default;
            pendingCountAngleIndex = 0;
            lastCompletedAngleIndex = 0;
            cachedReadAngleIndex = 0;
            useCachedPixelsOnSkip = false;
        }
        /// <summary>
        /// Complete any in-flight count and (lazily) allocate the persistent buffers.
        /// CountPixelsJob.Execute() overwrites all slots once at completion, so no per-frame zero-clear copy is needed.
        /// </summary>
        internal void PrepareBuffers()
        {
            CountingJobHandle.Complete();
            if (!persistentCounted.IsCreated) persistentCounted = new NativeArray<int>(8, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (!persistentLum.IsCreated) persistentLum = new NativeArray<float>(2, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        /// <summary>
        /// Complete any in-flight job and release the persistent buffers. Safe to call repeatedly.
        /// </summary>
        internal void DisposeBuffers()
        {
            CountingJobHandle.Complete();
            hasPendingCount = false;
            hasAnyPixelSample = false;
            lastSampleTime = float.NegativeInfinity;
            lastScoreCalculatedFrame = -1;
            ClearCachedAngleSamples();
            if (persistentCounted.IsCreated) persistentCounted.Dispose();
            if (persistentLum.IsCreated) persistentLum.Dispose();
            persistentCounted = default;
            persistentLum = default;
            // The job struct holds copies of the (now freed) persistent arrays: drop them so nothing reads freed memory.
            var job = PixelCountingJob;
            job.tex = default; // Borrowed from ThatsLitPlayer; only that owner disposes it.
            job.counted = default;
            job.lum = default;
            PixelCountingJob = job;
        }

        public void Dispose()
        {
            CountingJobHandle.Complete();
            var job = PixelCountingJob;
            job.tex = default;
            PixelCountingJob = job;
            DisposeBuffers();
        }

        public struct CountPixelsJob : IJob
        {
            [ReadOnly] public NativeArray<Color32> tex;
            [WriteOnly] public NativeArray<int> counted; // pxS, pxH, pxHM, pxM, pxML, pxL, pxD, valid
            [WriteOnly] public NativeArray<float> lum; // lum, lumNonDark
            public float thS, thH, thHM, thM, thML, thL;

            public void Execute()
            {
                const float Inv765 = 1f / 765f;
                int pxS = 0, pxH = 0, pxHM = 0, pxM = 0, pxML = 0, pxL = 0, pxD = 0, valid = 0;
                float totalLum = 0f, totalLumNonDark = 0f;
                int len = tex.Length;
                for (int i = 0; i < len; i++)
                {
                    Color32 c = tex[i];
                    // Exact byte equivalent of (c == Color.white || c.a <= 0.5f) without the Color32 -> Color conversion:
                    // Color == is approximate (sqr diff < 1e-10) but 8-bit channels differ by >= 1/255, so only RGBA 255 matches.
                    if (c.a <= 127 || (c.r & c.g & c.b & c.a) == 255)
                        continue;

                    float pxLum = (c.r + c.g + c.b) * Inv765;
                    totalLum += pxLum;
                    if (pxLum < thL)
                    {
                        pxD++;
                    }
                    else
                    {
                        totalLumNonDark += pxLum;
                        if (pxLum >= thS) pxS++;
                        else if (pxLum >= thH) pxH++;
                        else if (pxLum >= thHM) pxHM++;
                        else if (pxLum >= thM) pxM++;
                        else if (pxLum >= thML) pxML++;
                        else if (pxLum >= thL) pxL++;
                    }

                    valid++;
                }

                counted[0] = pxS;
                counted[1] = pxH;
                counted[2] = pxHM;
                counted[3] = pxM;
                counted[4] = pxML;
                counted[5] = pxL;
                counted[6] = pxD;
                counted[7] = valid;
                lum[0] = totalLum;
                lum[1] = totalLumNonDark;
            }
        }
    }
}
