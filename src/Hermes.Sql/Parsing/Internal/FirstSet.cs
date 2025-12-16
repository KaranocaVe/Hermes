namespace Hermes.Sql;

internal sealed class FirstSet
{
    public HashSet<SqlTokenKind> Terminals { get; } = new();

    public bool CanBeEmpty { get; set; }
}

