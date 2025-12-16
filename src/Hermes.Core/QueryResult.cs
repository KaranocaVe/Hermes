namespace Hermes.Core;

public sealed record QueryResult(string[] Columns, DbValue[][] Rows);

