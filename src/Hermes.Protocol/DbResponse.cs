using Hermes.Core;

namespace Hermes.Protocol
{
    /// <summary>DbWorker -> 客户端的响应消息。</summary>
    public sealed record DbResponse(
        Guid RequestId,
        bool Success,
        DbError? Error = null,
        ExecuteSqlResult? ExecuteSql = null,
        string? Pong = null,
        string? Message = null);

    /// <summary>执行 SQL 的结果：影响行数 / 结果集 / 消息。</summary>
    public sealed record ExecuteSqlResult(int AffectedRows, QueryResult? ResultSet, string? Message = null);
}
