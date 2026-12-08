namespace ThatsLit
{
    public struct FrameStats
    {
        public int pxS, pxH, pxHM, pxM, pxML, pxL, pxD;
        public int brighterPixels, darkerPixels;
        public float lum, avgLum, avgLumMultiFrames;
        public float avgLumNonDark;
        public int pixels;
        public float score, ambienceScore, baseAmbienceScore;
        public float multiFrameLitScore;

        public float RatioShinePixels => pixels > 0 ? pxS / (float)pixels : 0f;
        public float RatioHighPixels => pixels > 0 ? pxH / (float)pixels : 0f;
        public float RatioHighMidPixels => pixels > 0 ? pxHM / (float)pixels : 0f;
        public float RatioMidPixels => pixels > 0 ? pxM / (float)pixels : 0f;
        public float RatioMidLowPixels => pixels > 0 ? pxML / (float)pixels : 0f;
        public float RatioLowPixels => pixels > 0 ? pxL / (float)pixels : 0f;
        public float RatioDarkPixels => pixels > 0 ? pxD / (float)pixels : 0f;
        public float RatioLowAndDarkPixels => pixels > 0 ? (pxL + pxD) / (float)pixels : 0f;
        public int BrighterPixels => pxS + pxH + pxHM + pxM / 2;
        public float cloudiness;

    }
}
