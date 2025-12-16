namespace Hermes.Protocol;

public sealed record DbError(string Code, string Message, string? Details = null);

