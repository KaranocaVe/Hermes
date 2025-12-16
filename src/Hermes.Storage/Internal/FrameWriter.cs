using System.Buffers.Binary;

namespace Hermes.Storage;

internal sealed class FrameWriter
{
    private readonly Stream _stream;

    public FrameWriter(Stream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    }

    public long AppendFrame(FrameType type, uint tableId, ReadOnlySpan<byte> payload)
    {
        var offset = _stream.Position;

        var headerLen = 1 + 4;
        var frameLen = checked((uint)(headerLen + payload.Length + 4));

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

        var crcData = new byte[headerLen + payload.Length];
        header.CopyTo(crcData.AsSpan(0, headerLen));
        if (!payload.IsEmpty)
        {
            payload.CopyTo(crcData.AsSpan(headerLen));
        }

        var crc = Crc32.Compute(crcData);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(crcBuf, crc);
        _stream.Write(crcBuf);

        return offset;
    }
}
