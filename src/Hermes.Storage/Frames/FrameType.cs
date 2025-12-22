namespace Hermes.Storage
{
    /// <summary>WAL 帧类型。</summary>
    public enum FrameType : byte
    {
        /// <summary>批开始（简易事务边界）。</summary>
        BatchBegin = 1,
        /// <summary>批提交（简易事务边界）。</summary>
        BatchCommit = 2,

        /// <summary>创建表（写入 schema）。</summary>
        CreateTable = 10,
        /// <summary>创建索引（写入索引定义）。</summary>
        CreateIndex = 11,
        /// <summary>Upsert 一行（整行覆盖）。</summary>
        UpsertRow = 12,
        /// <summary>按主键删除一行。</summary>
        DeleteRow = 13,
        /// <summary>全库快照。</summary>
        Snapshot = 14,
        /// <summary>清空表数据（保留 schema 与索引定义）。</summary>
        TruncateTable = 15
    }
}
