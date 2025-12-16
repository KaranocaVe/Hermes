namespace Hermes.Sql;

internal sealed record Symbol(string Name, bool IsTerminal, SqlTokenKind TerminalKind = SqlTokenKind.Eof)
{
    public static Symbol T(SqlTokenKind kind) => new(kind.ToString(), true, kind);

    public static Symbol N(string name) => new(name, false);
}

