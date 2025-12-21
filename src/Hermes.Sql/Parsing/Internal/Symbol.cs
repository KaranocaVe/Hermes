namespace Hermes.Sql
{
    /// <summary>
    /// Grammar 符号：终结符（TokenKind）或非终结符（自定义名称）。
    /// </summary>
    internal sealed record Symbol(string Name, bool IsTerminal, SqlTokenKind TerminalKind = SqlTokenKind.Eof)
    {
        public static Symbol T(SqlTokenKind kind)
        {
            return new Symbol(kind.ToString(), true, kind);
        }

        public static Symbol N(string name)
        {
            return new Symbol(name, false);
        }
    }
}
