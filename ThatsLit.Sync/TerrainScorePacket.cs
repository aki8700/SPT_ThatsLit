using System.Runtime.InteropServices;
using Fika.Core.Networking.LiteNetLib.Utils;

namespace ThatsLit.Sync
{
    /// <summary>
    /// Inline fixed-capacity (18) ushort buffer stored directly inside <see cref="TerrainScorePacket"/> so LiteNetLib
    /// deserialization allocates zero heap arrays per packet while preserving the exact 77-byte wire layout.
    /// </summary>
    public struct TerrainBucketBuffer
    {
        public ushort B0, B1, B2, B3, B4, B5, B6, B7, B8,
                      B9, B10, B11, B12, B13, B14, B15, B16, B17;

        public ushort this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return B0;
                    case 1: return B1;
                    case 2: return B2;
                    case 3: return B3;
                    case 4: return B4;
                    case 5: return B5;
                    case 6: return B6;
                    case 7: return B7;
                    case 8: return B8;
                    case 9: return B9;
                    case 10: return B10;
                    case 11: return B11;
                    case 12: return B12;
                    case 13: return B13;
                    case 14: return B14;
                    case 15: return B15;
                    case 16: return B16;
                    case 17: return B17;
                    default: return 0;
                }
            }
            set
            {
                switch (index)
                {
                    case 0: B0 = value; break;
                    case 1: B1 = value; break;
                    case 2: B2 = value; break;
                    case 3: B3 = value; break;
                    case 4: B4 = value; break;
                    case 5: B5 = value; break;
                    case 6: B6 = value; break;
                    case 7: B7 = value; break;
                    case 8: B8 = value; break;
                    case 9: B9 = value; break;
                    case 10: B10 = value; break;
                    case 11: B11 = value; break;
                    case 12: B12 = value; break;
                    case 13: B13 = value; break;
                    case 14: B14 = value; break;
                    case 15: B15 = value; break;
                    case 16: B16 = value; break;
                    case 17: B17 = value; break;
                }
            }
        }

        public void ReadFrom(NetDataReader reader)
        {
            B0 = reader.GetUShort();
            B1 = reader.GetUShort();
            B2 = reader.GetUShort();
            B3 = reader.GetUShort();
            B4 = reader.GetUShort();
            B5 = reader.GetUShort();
            B6 = reader.GetUShort();
            B7 = reader.GetUShort();
            B8 = reader.GetUShort();
            B9 = reader.GetUShort();
            B10 = reader.GetUShort();
            B11 = reader.GetUShort();
            B12 = reader.GetUShort();
            B13 = reader.GetUShort();
            B14 = reader.GetUShort();
            B15 = reader.GetUShort();
            B16 = reader.GetUShort();
            B17 = reader.GetUShort();
        }

        public readonly void WriteTo(NetDataWriter writer)
        {
            writer.PutUnmanaged(B0);
            writer.PutUnmanaged(B1);
            writer.PutUnmanaged(B2);
            writer.PutUnmanaged(B3);
            writer.PutUnmanaged(B4);
            writer.PutUnmanaged(B5);
            writer.PutUnmanaged(B6);
            writer.PutUnmanaged(B7);
            writer.PutUnmanaged(B8);
            writer.PutUnmanaged(B9);
            writer.PutUnmanaged(B10);
            writer.PutUnmanaged(B11);
            writer.PutUnmanaged(B12);
            writer.PutUnmanaged(B13);
            writer.PutUnmanaged(B14);
            writer.PutUnmanaged(B15);
            writer.PutUnmanaged(B16);
            writer.PutUnmanaged(B17);
        }

        public readonly bool IsAllValid()
        {
            return TerrainScorePacket.IsValidEncoded(B0)
                && TerrainScorePacket.IsValidEncoded(B1)
                && TerrainScorePacket.IsValidEncoded(B2)
                && TerrainScorePacket.IsValidEncoded(B3)
                && TerrainScorePacket.IsValidEncoded(B4)
                && TerrainScorePacket.IsValidEncoded(B5)
                && TerrainScorePacket.IsValidEncoded(B6)
                && TerrainScorePacket.IsValidEncoded(B7)
                && TerrainScorePacket.IsValidEncoded(B8)
                && TerrainScorePacket.IsValidEncoded(B9)
                && TerrainScorePacket.IsValidEncoded(B10)
                && TerrainScorePacket.IsValidEncoded(B11)
                && TerrainScorePacket.IsValidEncoded(B12)
                && TerrainScorePacket.IsValidEncoded(B13)
                && TerrainScorePacket.IsValidEncoded(B14)
                && TerrainScorePacket.IsValidEncoded(B15)
                && TerrainScorePacket.IsValidEncoded(B16)
                && TerrainScorePacket.IsValidEncoded(B17);
        }

        public readonly void DecodeTo(float[] dst)
        {
            dst[0] = TerrainScorePacket.Decode(B0);
            dst[1] = TerrainScorePacket.Decode(B1);
            dst[2] = TerrainScorePacket.Decode(B2);
            dst[3] = TerrainScorePacket.Decode(B3);
            dst[4] = TerrainScorePacket.Decode(B4);
            dst[5] = TerrainScorePacket.Decode(B5);
            dst[6] = TerrainScorePacket.Decode(B6);
            dst[7] = TerrainScorePacket.Decode(B7);
            dst[8] = TerrainScorePacket.Decode(B8);
            dst[9] = TerrainScorePacket.Decode(B9);
            dst[10] = TerrainScorePacket.Decode(B10);
            dst[11] = TerrainScorePacket.Decode(B11);
            dst[12] = TerrainScorePacket.Decode(B12);
            dst[13] = TerrainScorePacket.Decode(B13);
            dst[14] = TerrainScorePacket.Decode(B14);
            dst[15] = TerrainScorePacket.Decode(B15);
            dst[16] = TerrainScorePacket.Decode(B16);
            dst[17] = TerrainScorePacket.Decode(B17);
        }
    }

    /// <summary>
    /// Terrain detail (grass) bucket scores of one player, sampled by the owning client (which has GPUI detail data) and applied
    /// to that player's terrain proxy on the host (Fika Headless has none). Wire layout (77 bytes payload):
    ///   byte version | int netId | ushort prone[18] | ushort regular[18]
    /// Bucket order = ThatsLitGameworld.ActiveTerrainBuckets (5, 15, 1, 2, 3, 4, 6, 7, 8, 9, 11, 12, 13, 14, 16, 17, 18, 19).
    ///
    /// Quantization: IEEE 754 binary16 (half) bit patterns, round-to-nearest-even. TerrainDetailScore.prone/.regular are sums of
    /// per-cell grass scores (e.g. 0.06 * density per cell, x9/4 scaling, summed over every detail prototype): non-negative but
    /// not bounded by design, and SeenCoefPatch multiplies them by factors &lt; 1 before its 2.5 cap, so any linear 16-bit range
    /// could clip a value that still matters. Half covers 0 ~ 65504 (saturating, never Inf) with &lt;= 0.0488% relative error
    /// (abs. error &lt;= 0.00003 around the 0.1 gate, &lt;= 0.001 around the 2.45 cap), and encodes 0 exactly.
    /// </summary>
    public struct TerrainScorePacket : INetSerializable
    {
        public const byte CurrentVersion = 1;
        public const int BucketCount = 18;
        public const int PayloadSize = 1 + 4 + BucketCount * 2 * 2; // 77
        public const float MaxEncodable = 65504f;

        public byte version;
        public int netId;
        public TerrainBucketBuffer prone;
        public TerrainBucketBuffer regular;

        public void Deserialize(NetDataReader reader)
        {
            if (reader == null || reader.AvailableBytes < PayloadSize)
            {
                if (reader != null && reader.AvailableBytes > 0)
                    reader.SkipBytes(reader.AvailableBytes);
                this = default;
                return;
            }

            byte ver = reader.GetByte();
            if (ver != CurrentVersion)
            {
                if (reader.AvailableBytes > 0)
                    reader.SkipBytes(reader.AvailableBytes);
                this = default;
                version = ver;
                return;
            }

            version = ver;
            netId = reader.GetInt();
            prone.ReadFrom(reader);
            regular.ReadFrom(reader);
        }

        public void Serialize(NetDataWriter writer)
        {
            writer.PutUnmanaged(version);
            writer.PutUnmanaged(netId);
            prone.WriteTo(writer);
            regular.WriteTo(writer);
        }

        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)] public float f;
            [FieldOffset(0)] public uint u;
        }

        /// <summary>
        /// Non-negative float -> binary16 bits, round-to-nearest-even. NaN / negative / zero -> 0, >= 65504 -> 65504 (0x7BFF).
        /// </summary>
        public static ushort Encode(float value)
        {
            if (!(value > 0f)) return 0;
            if (value >= MaxEncodable) return 0x7BFF;

            FloatBits fb = default;
            fb.f = value;
            uint u = fb.u;
            int exp = (int)((u >> 23) & 0xFF) - 127 + 15;
            uint mant = u & 0x7FFFFFu;

            if (exp <= 0)
            {
                // Half subnormal: value = m * 2^-24
                if (exp < -10) return 0;
                mant |= 0x800000u;
                int shift = 14 - exp; // 14 ~ 24
                uint halfMant = mant >> shift;
                uint rem = mant & ((1u << shift) - 1u);
                uint halfway = 1u << (shift - 1);
                if (rem > halfway || (rem == halfway && (halfMant & 1u) != 0)) halfMant++; // may carry into the smallest normal: still correct
                return (ushort)halfMant;
            }

            uint h = ((uint)exp << 10) | (mant >> 13);
            uint r = mant & 0x1FFFu;
            if (r > 0x1000u || (r == 0x1000u && (h & 1u) != 0)) h++; // carry propagates into the exponent naturally
            if (h > 0x7BFFu) h = 0x7BFFu;
            return (ushort)h;
        }

        /// <summary>True for a finite, non-negative binary16 pattern (what <see cref="Encode"/> can produce).</summary>
        public static bool IsValidEncoded(ushort h)
        {
            return (h & 0x8000) == 0 && ((h >> 10) & 0x1F) != 0x1F;
        }

        /// <summary>Non-negative finite binary16 bits -> float (exact). Non-finite or negative patterns clamp to 0.</summary>
        public static float Decode(ushort h)
        {
            if ((h & 0x8000) != 0) return 0f;
            int exp = (h >> 10) & 0x1F;
            if (exp == 31) return 0f;
            int mant = h & 0x3FF;
            if (exp == 0) return mant * (1f / 16777216f); // subnormal: m * 2^-24 (exact)
            FloatBits fb = default;
            fb.u = ((uint)(exp - 15 + 127) << 23) | ((uint)mant << 13);
            return fb.f;
        }
    }
}
