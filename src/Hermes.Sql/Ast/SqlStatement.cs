using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>SQL 语句 AST 基类。</summary>
    public abstract record SqlStatement;

    /// <summary>CREATE TABLE 语句。</summary>
    public sealed record CreateTableStatement(string TableName, SqlColumnDefinition[] Columns, string PrimaryKey, bool IfNotExists = false) : SqlStatement;

    /// <summary>CREATE INDEX / CREATE UNIQUE INDEX 语句。</summary>
    public sealed record CreateIndexStatement(string TableName, string ColumnName, string? IndexName, bool Unique, bool IfNotExists = false) : SqlStatement;

    /// <summary>INSERT 语句。</summary>
    public sealed record InsertStatement(string TableName, string[] Columns, SqlExpression[] Values) : SqlStatement;

    /// <summary>UPDATE 语句。</summary>
    public sealed record UpdateStatement(string TableName, SqlAssignment[] Assignments, SqlExpression? Where) : SqlStatement;

    /// <summary>DELETE 语句。</summary>
    public sealed record DeleteStatement(string TableName, SqlExpression? Where) : SqlStatement;

    /// <summary>SELECT 语句（支持 WHERE / ORDER BY / LIMIT）。</summary>
    public sealed record SelectStatement(
        string TableName,
        string[]? Columns,
        SqlExpression? Where,
        OrderByClause[] OrderBy,
        int? Limit) : SqlStatement;

    /// <summary>VACUUM 语句（文件压缩）。</summary>
    public sealed record VacuumStatement() : SqlStatement;

    /// <summary>SNAPSHOT 语句（写入全量快照）。</summary>
    public sealed record SnapshotStatement() : SqlStatement;

    /// <summary>列定义（用于 CREATE TABLE）。</summary>
    public sealed record SqlColumnDefinition(string Name, ColumnType Type, bool Nullable);

    /// <summary>赋值（用于 UPDATE SET）。</summary>
    public sealed record SqlAssignment(string Column, SqlExpression Value);
}
