namespace Hermes.Protocol;

public sealed record DbRequest(Guid RequestId, DbRequestKind Kind, string? Sql = null);

