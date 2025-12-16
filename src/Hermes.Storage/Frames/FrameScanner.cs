using System.Buffers.Binary;

namespace Hermes.Storage;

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
        var offset = _stream.Position;
        if (_stream.Read(lenBuf) != 4)
        {
            return false;
        }

        var frameLen = BinaryPrimitives.ReadUInt32LittleEndian(lenBuf);
        if (frameLen < 1 + 4 + 4)
        {
            return false;
        }

        var remaining = (long)frameLen;
        if (_stream.Length - _stream.Position < remaining)
        {
            return false;
        }

        var header = new byte[1 + 4];
        if (_stream.Read(header, 0, header.Length) != header.Length)
        {
            return false;
        }

        remaining -= header.Length;
        var type = (FrameType)header[0];
        var tableId = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1, 4));

        var payloadLen = checked((int)(remaining - 4));
        if (payloadLen < 0)
        {
            return false;
        }

        var payload = new byte[payloadLen];
        if (_stream.Read(payload, 0, payload.Length) != payload.Length)
        {
            return false;
        }

        Span<byte> crcBuf = stackalloc byte[4];
        if (_stream.Read(crcBuf) != 4)
        {
            return false;
        }

        var expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(crcBuf);
        var crcData = new byte[header.Length + payload.Length];
        Buffer.BlockCopy(header, 0, crcData, 0, header.Length);
        Buffer.BlockCopy(payload, 0, crcData, header.Length, payload.Length);
        var actualCrc = Crc32.Compute(crcData);
        if (actualCrc != expectedCrc)
        {
            return false;
        }

        frame = new FrameRecord(offset, type, tableId, payload);
        return true;
    }

    public IEnumerable<FrameInfo> EnumerateFrameInfo(long startOffset)
    {
        _stream.Position = startOffset;
        while (TryReadNext(out var record) && record is not null)
        {
            yield return new FrameInfo(record.Offset, record.Type, record.TableId, record.Payload.Length);
        }
    }
}
