using System.Buffers.Binary;

namespace Hermes.Storage
{
    /// <summary>
    /// WAL 帧写入器：负责把（类型、表号、payload）追加写入到数据库文件末尾，并附带 CRC32 校验。
    /// <para/>
    /// 帧格式：
    /// <code>
    /// FrameLen(u32) | FrameType(u8) | TableId(u32) | Payload(...) | Crc32(u32)
    /// </code>
    /// 其中 CRC 覆盖 <c>FrameType + TableId + Payload</c>（不包含 FrameLen）。
    /// </summary>
    internal sealed class FrameWriter
    {
        private readonly Stream _stream;

        public FrameWriter(Stream stream)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        }

        public long AppendFrame(FrameType type, uint tableId, ReadOnlySpan<byte> payload)
        {
            long offset = _stream.Position;

            int headerLen = 1 + 4;
            uint frameLen = checked((uint)(headerLen + payload.Length + 4));

            Span<byte> lenBuf = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, frameLen);
            _stream.Write(lenBuf);

            Span<byte> header = stackalloc byte[headerLen];
            header[0] = (byte)type;
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(1, 4), tableId);
            _stream.Write(header);
            if (!payload.IsEmpty)
            {
                _stream.Write(payload);
            }

            // CRC 只覆盖 header(type+tableId) + payload，便于读取时做完整性校验并在尾部损坏时停止恢复。
            byte[] crcData = new byte[headerLen + payload.Length];
            header.CopyTo(crcData.AsSpan(0, headerLen));
            if (!payload.IsEmpty)
            {
                payload.CopyTo(crcData.AsSpan(headerLen));
            }

            uint crc = Crc32.Compute(crcData);
            Span<byte> crcBuf = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(crcBuf, crc);
            _stream.Write(crcBuf);

            return offset;
        }
    }
}
