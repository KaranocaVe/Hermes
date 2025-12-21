namespace Hermes.Sql
{
    /// <summary>SQL 词法单元类型（Lexer 输出）。</summary>
    public enum SqlTokenKind
    {
        Eof = 0,

        Identifier = 1,
        Number = 2,
        String = 3,

        Comma = 10,
        LParen = 11,
        RParen = 12,
        Semicolon = 13,
        Star = 14,

        Eq = 20,
        Neq = 21,
        Lt = 22,
        Lte = 23,
        Gt = 24,
        Gte = 25,

        Plus = 30,
        Minus = 31,

        Create = 100,
        Table = 101,
        Primary = 102,
        Key = 103,
        Insert = 104,
        Into = 105,
        Values = 106,
        Update = 107,
        Set = 108,
        Where = 109,
        Select = 110,
        From = 111,
        Order = 112,
        By = 113,
        Limit = 114,
        Delete = 115,
        Index = 116,
        On = 117,
        Unique = 118,
        If = 119,
        Exists = 120,

        Vacuum = 130,
        Snapshot = 131,

        And = 200,
        Or = 201,
        Not = 202,

        Null = 210,
        True = 211,
        False = 212,

        Asc = 220,
        Desc = 221,

        Int = 300,
        Double = 301,
        Bool = 302,
        StringType = 303,
        DateTime = 304,

        NotKeyword = 400
    }
}
