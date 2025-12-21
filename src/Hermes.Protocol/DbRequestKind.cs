namespace Hermes.Protocol
{
    /// <summary>DbWorker 支持的请求类型。</summary>
    public enum DbRequestKind
    {
        /// <summary>执行 SQL 脚本。</summary>
        ExecuteSql = 1,
        /// <summary>心跳/连通性测试。</summary>
        Ping = 2,
        /// <summary>请求 DbWorker 优雅退出。</summary>
        Shutdown = 3
    }
}
