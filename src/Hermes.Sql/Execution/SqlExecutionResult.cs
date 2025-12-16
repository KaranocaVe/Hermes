using Hermes.Core;

namespace Hermes.Sql;

public sealed record SqlExecutionResult(int AffectedRows, QueryResult? ResultSet, string? Message = null);

