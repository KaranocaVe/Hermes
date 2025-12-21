using Hermes.Core;

namespace Hermes.Storage
{
    /// <summary>
    /// HermesDB 的存储引擎 API。
    /// <para/>
    /// 默认实现 <see cref="FileDatabase"/> 是“单文件多表”的存储：追加写 WAL 帧 + 批提交（BatchBegin/BatchCommit），
    /// 用于保证崩溃恢复时不会出现“半条写入”。
    /// </summary>
    public interface IDatabase : IDisposable
    {
        /// <summary>列出数据库中所有表名。</summary>
        IReadOnlyList<string> ListTables();

        /// <summary>表是否存在。</summary>
        bool TableExists(string tableName);

        /// <summary>获取表的 schema。</summary>
        TableSchema GetTableSchema(string tableName);

        /// <summary>列出表上的索引（包括二级索引）。</summary>
        IReadOnlyList<IndexSchema> ListIndexes(string tableName);

        /// <summary>创建表。</summary>
        void CreateTable(TableSchema schema);

        /// <summary>在指定列上创建二级索引。</summary>
        void CreateIndex(string tableName, string columnName, string? indexName = null, bool unique = false);

        /// <summary>
        /// 插入或覆盖一行（按主键 Upsert）。返回影响行数。
        /// </summary>
        int Upsert(string tableName, DbValue[] rowValues);

        /// <summary>
        /// 更新满足 <paramref name="predicate"/> 的行，按 assignments 执行列赋值。返回影响行数。
        /// </summary>
        int Update(string tableName, Func<DbValue[], bool>? predicate, IReadOnlyDictionary<string, DbValue> assignments);

        /// <summary>删除满足 <paramref name="predicate"/> 的行。返回影响行数。</summary>
        int Delete(string tableName, Func<DbValue[], bool>? predicate);

        /// <summary>按主键查一行。</summary>
        bool TryGetByPk(string tableName, DbValue pk, out DbValue[] rowValues);

        /// <summary>通过二级索引做等值查询（<c>column = value</c>），返回命中的主键集合。</summary>
        IReadOnlyCollection<DbValue> FindPksByIndex(string tableName, string columnName, DbValue value);

        /// <summary>
        /// 只在给定的主键集合中进行更新（SQL 执行器的“走索引”计划会用到）。返回影响行数。
        /// </summary>
        int UpdateByPks(string tableName, IReadOnlyCollection<DbValue> pks, Func<DbValue[], bool>? predicate, IReadOnlyDictionary<string, DbValue> assignments);

        /// <summary>
        /// 只在给定的主键集合中进行删除（SQL 执行器的“走索引”计划会用到）。返回影响行数。
        /// </summary>
        int DeleteByPks(string tableName, IReadOnlyCollection<DbValue> pks, Func<DbValue[], bool>? predicate);

        /// <summary>
        /// 查询：支持投影（列选择）、过滤、排序、limit。
        /// </summary>
        QueryResult Select(
            string tableName,
            string[]? columns,
            Func<DbValue[], bool>? predicate,
            OrderByClause[]? orderBy,
            int? limit);

        /// <summary>
        /// 在已知的主键候选集合中查询：支持投影、过滤、排序、limit。
        /// </summary>
        QueryResult SelectByPks(
            string tableName,
            IReadOnlyCollection<DbValue> pks,
            string[]? columns,
            Func<DbValue[], bool>? predicate,
            OrderByClause[]? orderBy,
            int? limit);

        /// <summary>
        /// 写入全量快照到 WAL，并更新 Header 指向最新快照偏移（用于加速下次恢复）。
        /// </summary>
        long Snapshot();

        /// <summary>
        /// 进行 Vacuum：重写新文件（仅保留一个快照批次）并生成 <c>.bak</c> 备份，返回新快照偏移。
        /// </summary>
        long Vacuum();

        /// <summary>调试用：枚举 WAL 帧的元信息。</summary>
        IEnumerable<FrameInfo> DumpFrames();
    }
}
