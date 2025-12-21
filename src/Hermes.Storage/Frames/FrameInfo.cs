namespace Hermes.Storage
{
    /// <summary>调试用：WAL 帧的元信息（偏移、类型、表、payload 长度）。</summary>
    public sealed record FrameInfo(long Offset, FrameType Type, uint TableId, int PayloadLength);
}
