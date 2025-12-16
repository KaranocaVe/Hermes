namespace Hermes.Storage;

internal sealed record FrameRecord(long Offset, FrameType Type, uint TableId, ReadOnlyMemory<byte> Payload);

