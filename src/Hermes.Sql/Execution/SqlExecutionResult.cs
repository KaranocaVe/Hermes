using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>SQL 执行结果：影响行数 / 结果集 / 消息。</summary>
    public sealed record SqlExecutionResult(int AffectedRows, QueryResult? ResultSet, string? Message = null);
}
