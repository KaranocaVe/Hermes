namespace Hermes.Sql;

public sealed class SqlParseException : Exception
{
    public SqlParseException(string message, SqlToken token, IReadOnlyCollection<SqlTokenKind>? expected = null)
        : base($"{message} (line {token.Line}, col {token.Column})")
    {
        Token = token;
        Expected = expected is null ? Array.Empty<SqlTokenKind>() : expected.ToArray();
    }

    public SqlToken Token { get; }

    public IReadOnlyCollection<SqlTokenKind> Expected { get; }
}

