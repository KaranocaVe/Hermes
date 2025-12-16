namespace Hermes.Sql;

public sealed class SqlLexException : Exception
{
    public SqlLexException(string message, int line, int column) : base($"{message} (line {line}, col {column})")
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }
    public int Column { get; }
}

