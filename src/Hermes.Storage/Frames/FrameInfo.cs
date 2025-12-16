namespace Hermes.Storage;

public sealed record FrameInfo(long Offset, FrameType Type, uint TableId, int PayloadLength);

