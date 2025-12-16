using Hermes.Core;

namespace Hermes.Storage;

public interface IDatabase : IDisposable
{
    IReadOnlyList<string> ListTables();

    bool TableExists(string tableName);

    TableSchema GetTableSchema(string tableName);

    IReadOnlyList<IndexSchema> ListIndexes(string tableName);

    void CreateTable(TableSchema schema);

    void CreateIndex(string tableName, string columnName, string? indexName = null, bool unique = false);

    int Upsert(string tableName, DbValue[] rowValues);

    int Update(string tableName, Func<DbValue[], bool>? predicate, IReadOnlyDictionary<string, DbValue> assignments);

    int Delete(string tableName, Func<DbValue[], bool>? predicate);

    bool TryGetByPk(string tableName, DbValue pk, out DbValue[] rowValues);

    IReadOnlyCollection<DbValue> FindPksByIndex(string tableName, string columnName, DbValue value);

    int UpdateByPks(string tableName, IReadOnlyCollection<DbValue> pks, Func<DbValue[], bool>? predicate, IReadOnlyDictionary<string, DbValue> assignments);

    int DeleteByPks(string tableName, IReadOnlyCollection<DbValue> pks, Func<DbValue[], bool>? predicate);

    QueryResult Select(
        string tableName,
        string[]? columns,
        Func<DbValue[], bool>? predicate,
        OrderByClause[]? orderBy,
        int? limit);

    QueryResult SelectByPks(
        string tableName,
        IReadOnlyCollection<DbValue> pks,
        string[]? columns,
        Func<DbValue[], bool>? predicate,
        OrderByClause[]? orderBy,
        int? limit);

    long Snapshot();

    long Vacuum();

    IEnumerable<FrameInfo> DumpFrames();
}
