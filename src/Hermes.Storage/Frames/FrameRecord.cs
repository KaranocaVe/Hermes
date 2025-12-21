namespace Hermes.Storage
{
    /// <summary>
    /// 内部使用的 WAL 帧记录（读取/恢复时用）。
    /// Offset 为该帧在文件中的起始偏移（指向 FrameLen）。
    /// </summary>
    internal sealed record FrameRecord(long Offset, FrameType Type, uint TableId, ReadOnlyMemory<byte> Payload);
}
