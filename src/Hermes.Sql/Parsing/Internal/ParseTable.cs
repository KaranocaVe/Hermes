namespace Hermes.Sql;

internal enum ParseActionKind
{
    Shift = 1,
    Reduce = 2,
    Accept = 3,
}

internal readonly record struct ParseAction(ParseActionKind Kind, int Value);

internal sealed class ParseState
{
    public required int Id { get; init; }
    public Dictionary<SqlTokenKind, ParseAction> Actions { get; } = new();
    public Dictionary<Symbol, int> Gotos { get; } = new();
}

internal sealed class LalrParseTable
{
    public required IReadOnlyList<ParseState> States { get; init; }
    public required IReadOnlyList<Production> Productions { get; init; }
    public required Symbol AugmentedStart { get; init; }
    public required int AugmentedProductionIndex { get; init; }
}

