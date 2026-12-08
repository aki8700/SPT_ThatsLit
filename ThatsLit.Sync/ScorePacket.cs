using Fika.Core.Networking.LiteNetLib.Utils;

namespace ThatsLit.Sync
{
    public struct ScorePacket : INetSerializable
    {
        public const byte CurrentVersion = 2;
        public const int V1PayloadSize = 1 + 4 + 4 + 4; // 13
        public const int PayloadSize = V1PayloadSize + 4 + 4; // 21

        public byte version;
        public int netId;
        public float score, ambienceScore, litScoreFactor, baseAmbienceScore;

        public ScorePacket(int netId, float score, float ambScore, float litScoreFactor, float baseAmbienceScore) : this()
        {
            this.version = CurrentVersion;
            this.netId = netId;
            this.score = score;
            this.ambienceScore = ambScore;
            this.litScoreFactor = litScoreFactor;
            this.baseAmbienceScore = baseAmbienceScore;
        }

        public void Deserialize(NetDataReader reader)
        {
            if (reader == null || reader.AvailableBytes < V1PayloadSize)
            {
                if (reader != null && reader.AvailableBytes > 0)
                    reader.SkipBytes(reader.AvailableBytes);
                this = default;
                return;
            }

            byte ver = reader.GetByte();
            if (ver != 1 && ver != CurrentVersion)
            {
                if (reader.AvailableBytes > 0)
                    reader.SkipBytes(reader.AvailableBytes);
                this = default;
                version = ver;
                return;
            }

            if (ver == CurrentVersion)
            {
                if (reader.AvailableBytes < PayloadSize - 1)
                {
                    if (reader.AvailableBytes > 0)
                        reader.SkipBytes(reader.AvailableBytes);
                    this = default;
                    return;
                }

                version = ver;
                netId = reader.GetInt();
                score = reader.GetFloat();
                ambienceScore = reader.GetFloat();
                litScoreFactor = reader.GetFloat();
                baseAmbienceScore = reader.GetFloat();
            }
            else
            {
                version = ver;
                netId = reader.GetInt();
                score = reader.GetFloat();
                ambienceScore = reader.GetFloat();
                litScoreFactor = 0f;
                baseAmbienceScore = ambienceScore;
            }
        }

        public void Serialize(NetDataWriter writer)
        {
            writer.PutUnmanaged(version);
            writer.PutUnmanaged(netId);
            writer.PutUnmanaged(score);
            writer.PutUnmanaged(ambienceScore);
            writer.PutUnmanaged(litScoreFactor);
            writer.PutUnmanaged(baseAmbienceScore);
        }
    }
}
