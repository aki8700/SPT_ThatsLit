#define DEBUG_DETAILS
using System;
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

        /// <summary>
        /// True between CountPixels and the next CompleteCountPixels. Frames without a new sample read as
        /// "nothing counted".
        /// </summary>
        internal bool hasPendingCount;
        internal CachedPixelSample pendingSample;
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
        /// Clear any pending pixel count and cached angle samples. Safe to call repeatedly.
        /// </summary>
        internal void DisposeBuffers()
        {
            hasPendingCount = false;
            hasAnyPixelSample = false;
            pendingSample = default;
            lastSampleTime = float.NegativeInfinity;
            lastScoreCalculatedFrame = -1;
            ClearCachedAngleSamples();
        }

        public void Dispose()
        {
            DisposeBuffers();
        }
    }
}
