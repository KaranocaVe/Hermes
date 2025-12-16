using Hermes.Core;

namespace Hermes.Protocol;

public sealed record DbResponse(
    Guid RequestId,
    bool Success,
    DbError? Error = null,
    ExecuteSqlResult? ExecuteSql = null,
    string? Pong = null,
    string? Message = null);

public sealed record ExecuteSqlResult(int AffectedRows, QueryResult? ResultSet, string? Message = null);
