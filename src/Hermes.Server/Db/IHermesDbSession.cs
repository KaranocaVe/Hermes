using Hermes.Protocol;

namespace Hermes.Server.Db
{
    /// <summary>对 DbWorker 的高层访问封装（便于重试/错误映射/测试替身）。</summary>
    public interface IHermesDbSession
    {
        Task<string> PingAsync(CancellationToken cancellationToken = default);

        Task<ExecuteSqlResult> ExecuteSqlAsync(string sql, CancellationToken cancellationToken = default);
    }
}
