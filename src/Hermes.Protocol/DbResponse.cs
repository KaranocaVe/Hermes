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
        string? Message = null,
        string[]? Tables = null,
        TableSchema? TableSchema = null,
        DatabaseStatus? DatabaseStatus = null,
        WalFrameInfo[]? WalFrames = null);

    /// <summary>执行 SQL 的结果：影响行数 / 结果集 / 消息。</summary>
    public sealed record ExecuteSqlResult(int AffectedRows, QueryResult? ResultSet, string? Message = null);

    /// <summary>数据库状态（用于管理/诊断页面）。</summary>
    public sealed record DatabaseStatus(
        int ProcessId,
        DateTimeOffset StartedAtUtc,
        string DatabasePath,
        string LockPath,
        long SizeBytes,
        long LastSnapshotOffset,
        int TableCount);

    /// <summary>WAL 帧元信息（用于调试/诊断页面）。</summary>
    public sealed record WalFrameInfo(long Offset, string Type, uint TableId, int PayloadLength);
}
