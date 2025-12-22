using Hermes.Core;
using Hermes.Protocol;

namespace Hermes.Server.Db
{
    /// <summary>对 DbWorker 的高层访问封装（便于重试/错误映射/测试替身）。</summary>
    public interface IHermesDbSession
    {
        Task<string> PingAsync(CancellationToken cancellationToken = default);

        Task<ExecuteSqlResult> ExecuteSqlAsync(string sql, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken cancellationToken = default);

        Task<TableSchema> GetTableSchemaAsync(string tableName, CancellationToken cancellationToken = default);

        Task<DatabaseStatus> GetDatabaseStatusAsync(CancellationToken cancellationToken = default);

        Task<IReadOnlyList<WalFrameInfo>> DumpWalFramesAsync(int limit = 200, CancellationToken cancellationToken = default);
    }
}
