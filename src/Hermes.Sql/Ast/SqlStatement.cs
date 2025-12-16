using Hermes.Core;

namespace Hermes.Sql;

public abstract record SqlStatement;

public sealed record CreateTableStatement(string TableName, SqlColumnDefinition[] Columns, string PrimaryKey) : SqlStatement;

public sealed record CreateIndexStatement(string TableName, string ColumnName, string? IndexName, bool Unique) : SqlStatement;

public sealed record InsertStatement(string TableName, string[] Columns, SqlExpression[] Values) : SqlStatement;

public sealed record UpdateStatement(string TableName, SqlAssignment[] Assignments, SqlExpression? Where) : SqlStatement;

public sealed record DeleteStatement(string TableName, SqlExpression? Where) : SqlStatement;

public sealed record SelectStatement(
    string TableName,
    string[]? Columns,
    SqlExpression? Where,
    OrderByClause[] OrderBy,
    int? Limit) : SqlStatement;

public sealed record VacuumStatement() : SqlStatement;

public sealed record SnapshotStatement() : SqlStatement;

public sealed record SqlColumnDefinition(string Name, ColumnType Type, bool Nullable);

public sealed record SqlAssignment(string Column, SqlExpression Value);

