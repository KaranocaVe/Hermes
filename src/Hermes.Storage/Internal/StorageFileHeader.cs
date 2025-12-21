using System.Buffers.Binary;
using System.Text;

namespace Hermes.Storage
{
    /// <summary>
    /// 数据库文件头（固定 64 字节）。
    /// <para/>
    /// 用途：
    /// <list type="bullet">
    /// <item><description>校验文件是否为 HermesDB（Magic = <c>HDB1</c>）。</description></item>
    /// <item><description>记录最新快照偏移（用于加速恢复）。</description></item>
    /// <item><description>附带 CRC32 防止 header 被破坏。</description></item>
    /// </list>
    /// <para/>
    /// 布局（little-endian）：
    /// <code>
    /// 0..3   Magic "HDB1"
    /// 4..5   Version(u16)
    /// 6..7   HeaderSize(u16) = 64
    /// 8..15  CreatedAtUnixMs(i64)
    /// 16..23 LastSnapshotOffset(i64)
    /// 60..63 HeaderCrc32(u32)  // 覆盖 0..59
    /// </code>
    /// </summary>
    internal sealed class StorageFileHeader
    {
        public const int HeaderSize = 64;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("HDB1");

        public ushort Version { get; init; } = 1;

        public long CreatedAtUnixMs { get; init; }

        public long LastSnapshotOffset { get; set; }

        public static StorageFileHeader CreateNew()
        {
            return new StorageFileHeader
            {
                Version = 1,
                CreatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                LastSnapshotOffset = 0
            };
        }

        public static StorageFileHeader Read(Stream stream)
        {
            Span<byte> buf = stackalloc byte[HeaderSize];
            stream.Position = 0;
            if (stream.Read(buf) != HeaderSize)
            {
                throw new InvalidDataException("Invalid DB header size.");
            }

            if (!buf[..4].SequenceEqual(Magic))
            {
                throw new InvalidDataException("Invalid DB magic.");
            }

            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(4, 2));
            ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(6, 2));
            if (headerSize != HeaderSize)
            {
                throw new InvalidDataException($"Unsupported header size {headerSize}.");
            }

            long createdAt = BinaryPrimitives.ReadInt64LittleEndian(buf.Slice(8, 8));
            long lastSnapshot = BinaryPrimitives.ReadInt64LittleEndian(buf.Slice(16, 8));
            uint storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(HeaderSize - 4, 4));
            uint computedCrc = Crc32.Compute(buf[..(HeaderSize - 4)]);
            if (storedCrc != computedCrc)
            {
                throw new InvalidDataException("Header CRC mismatch.");
            }

            return new StorageFileHeader
            {
                Version = version,
                CreatedAtUnixMs = createdAt,
                LastSnapshotOffset = lastSnapshot
            };
        }

        public void Write(Stream stream)
        {
            Span<byte> buf = stackalloc byte[HeaderSize];
            Magic.CopyTo(buf);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(4, 2), Version);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(6, 2), HeaderSize);
            BinaryPrimitives.WriteInt64LittleEndian(buf.Slice(8, 8), CreatedAtUnixMs);
            BinaryPrimitives.WriteInt64LittleEndian(buf.Slice(16, 8), LastSnapshotOffset);

            uint crc = Crc32.Compute(buf[..(HeaderSize - 4)]);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.Slice(HeaderSize - 4, 4), crc);

            stream.Position = 0;
            stream.Write(buf);
            stream.Flush();
        }
    }
}
