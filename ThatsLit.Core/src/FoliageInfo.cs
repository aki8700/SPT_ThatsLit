// #define DEBUG_DETAILS
using System;
using UnityEngine;

namespace ThatsLit
{
    public struct FoliageInfo : IComparable<FoliageInfo>, IEquatable<FoliageInfo>
    {
        public string name;
        public Vector2 dir;
        public float dis;
        public FoliageInfo(string name, Vector2 dir, float dis) { this.name = name; this.dir = dir; this.dis = dis; }
        public int CompareTo(FoliageInfo other)
        {
            return dis.CompareTo(other.dis);
        }
        public bool Equals(FoliageInfo other)
        {
            return name == other.name && dis.Equals(other.dis) && dir.Equals(other.dir);
        }
        public static bool operator ==(FoliageInfo x, FoliageInfo y)
        {
            return x.Equals(y);
        }
        public static bool operator !=(FoliageInfo x, FoliageInfo y)
        {
            return !x.Equals(y);
        }
        public override bool Equals(object obj)
        {
            return obj is FoliageInfo other && Equals(other);
        }
        public override int GetHashCode() => (name, dir, dis).GetHashCode();
    }
}
