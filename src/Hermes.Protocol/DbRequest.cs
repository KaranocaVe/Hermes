namespace Hermes.Protocol
{
    /// <summary>客户端 -> DbWorker 的请求消息。</summary>
    public sealed record DbRequest(
        Guid RequestId,
        DbRequestKind Kind,
        string? Sql = null,
        string? TableName = null,
        int? Limit = null);
}
