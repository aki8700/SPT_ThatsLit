// #define DEBUG_DETAILS
using System;

namespace ThatsLit
{
    public struct CastedDetailInfo : IEquatable<CastedDetailInfo>
    {
        public bool casted;
        public string name;
        internal DetailKind kind;
        public int count;

        public bool Equals(CastedDetailInfo other)
        {
            return casted == other.casted
                && name == other.name
                && kind == other.kind
                && count == other.count;
        }

        public static bool operator ==(CastedDetailInfo x, CastedDetailInfo y)
        {
            return x.Equals(y);
        }

        public static bool operator !=(CastedDetailInfo x, CastedDetailInfo y)
        {
            return !x.Equals(y);
        }

        public override bool Equals(object obj)
        {
            return obj is CastedDetailInfo other && Equals(other);
        }

        public override int GetHashCode() => (casted, name, kind, count).GetHashCode();
    }
}
