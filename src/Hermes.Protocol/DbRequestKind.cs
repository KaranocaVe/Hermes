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
        Shutdown = 3,

        /// <summary>列出数据库中所有表名。</summary>
        ListTables = 10,
        /// <summary>获取指定表的 schema（列/主键/索引）。</summary>
        GetTableSchema = 11,
        /// <summary>获取数据库状态（文件大小/快照偏移/表数量等）。</summary>
        GetDatabaseStatus = 12,
        /// <summary>调试：枚举 WAL 帧元信息。</summary>
        DumpWalFrames = 13
    }
}
