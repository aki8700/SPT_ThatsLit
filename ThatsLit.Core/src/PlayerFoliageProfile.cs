// #define DEBUG_DETAILS
using System;
using UnityEngine;

namespace ThatsLit
{
    public class PlayerFoliageProfile
    {
        public FoliageInfo[] Foliage { get; internal set; }

        public PlayerFoliageProfile(FoliageInfo[] foliage, Collider[] castedFoliageColliders)
        {
            Foliage = foliage;
            CastedFoliageColliders = castedFoliageColliders;
            IsFoliageSorted = true;
        }

        public Collider[] CastedFoliageColliders { get; internal set; }
        public int FoliageCount { get; internal set; }
        public float FoliageScore { get; internal set; }
        public float LastCheckedTime { get; internal set; }
        public Vector3 LastCheckedPos { get; internal set; }
        public bool IsFoliageSorted { get; internal set; }

        internal void Reset(float time, Vector3 pos)
        {
            FoliageScore = 0f;
            FoliageCount = 0;
            IsFoliageSorted = true;
            LastCheckedTime = time;
            LastCheckedPos = pos;
            if (Foliage != null && Foliage.Length > 0)
                Array.Clear(Foliage, 0, Foliage.Length);
            if (CastedFoliageColliders != null && CastedFoliageColliders.Length > 0)
                Array.Clear(CastedFoliageColliders, 0, CastedFoliageColliders.Length);
        }

        public FoliageInfo? Nearest
        {
            get
            {
                if (Foliage == null || FoliageCount <= 0 || Foliage.Length == 0)
                    return null;

                int count = FoliageCount < Foliage.Length ? FoliageCount : Foliage.Length;
                if (IsFoliageSorted || count == 1)
                    return Foliage[0];

                FoliageInfo nearest = Foliage[0];
                for (int i = 1; i < count; i++)
                {
                    if (Foliage[i].CompareTo(nearest) < 0)
                        nearest = Foliage[i];
                }
                return nearest;
            }
        }
    }
}
