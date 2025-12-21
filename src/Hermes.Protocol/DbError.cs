namespace Hermes.Protocol
{
    /// <summary>错误信息（用于跨进程返回结构化错误）。</summary>
    public sealed record DbError(string Code, string Message, string? Details = null);
}
