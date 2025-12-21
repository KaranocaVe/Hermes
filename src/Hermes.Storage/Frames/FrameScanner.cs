using System.Buffers.Binary;

namespace Hermes.Storage
{
    /// <summary>
    /// WAL 帧的顺序扫描器。
    /// <para/>
    /// 一旦遇到不完整/CRC 校验失败的帧就返回 <c>false</c>，让调用方把尾部当作“崩溃导致的半写入”并停止恢复
    /// （追加写日志常见的崩溃安全策略）。
    /// </summary>
    internal sealed class FrameScanner
    {
        private readonly Stream _stream;

        public FrameScanner(Stream stream)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        }

        public bool TryReadNext(out FrameRecord? frame)
        {
            frame = null;

            Span<byte> lenBuf = stackalloc byte[4];
            long offset = _stream.Position;
            if (_stream.Read(lenBuf) != 4)
            {
                return false;
            }

            uint frameLen = BinaryPrimitives.ReadUInt32LittleEndian(lenBuf);
            if (frameLen < 1 + 4 + 4)
            {
                return false;
            }

            long remaining = (long)frameLen;
            if (_stream.Length - _stream.Position < remaining)
            {
                // 文件尾部长度不足 => 半写入。
                return false;
            }

            byte[] header = new byte[1 + 4];
            if (_stream.Read(header, 0, header.Length) != header.Length)
            {
                return false;
            }

            remaining -= header.Length;
            FrameType type = (FrameType)header[0];
            uint tableId = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1, 4));

            int payloadLen = checked((int)(remaining - 4));
            if (payloadLen < 0)
            {
                return false;
            }

            byte[] payload = new byte[payloadLen];
            if (_stream.Read(payload, 0, payload.Length) != payload.Length)
            {
                return false;
            }

            Span<byte> crcBuf = stackalloc byte[4];
            if (_stream.Read(crcBuf) != 4)
            {
                return false;
            }

            uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(crcBuf);
            byte[] crcData = new byte[header.Length + payload.Length];
            Buffer.BlockCopy(header, 0, crcData, 0, header.Length);
            Buffer.BlockCopy(payload, 0, crcData, header.Length, payload.Length);
            uint actualCrc = Crc32.Compute(crcData);
            if (actualCrc != expectedCrc)
            {
                // CRC 不匹配 => 尾部损坏或半写入。
                return false;
            }

            frame = new FrameRecord(offset, type, tableId, payload);
            return true;
        }

        public IEnumerable<FrameInfo> EnumerateFrameInfo(long startOffset)
        {
            _stream.Position = startOffset;
            while (TryReadNext(out FrameRecord? record) && record is not null)
            {
                yield return new FrameInfo(record.Offset, record.Type, record.TableId, record.Payload.Length);
            }
        }
    }
}
