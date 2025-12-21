namespace Hermes.Sql
{
    /// <summary>分析表动作类型：移进 / 归约 / 接受。</summary>
    internal enum ParseActionKind
    {
        Shift = 1,
        Reduce = 2,
        Accept = 3
    }

    /// <summary>分析表动作：Kind + Value（移进目标状态或归约产生式索引）。</summary>
    internal readonly record struct ParseAction(ParseActionKind Kind, int Value);

    /// <summary>
    /// 解析状态：ACTION 表（terminal -> action）与 GOTO 表（non-terminal -> next state）。
    /// </summary>
    internal sealed class ParseState
    {
        public required int Id { get; init; }
        public Dictionary<SqlTokenKind, ParseAction> Actions { get; } = new();
        public Dictionary<Symbol, int> Gotos { get; } = new();
    }

    /// <summary>LALR(1) 解析表：状态集合 + 产生式集合 + 增广开始符号信息。</summary>
    internal sealed class LalrParseTable
    {
        public required IReadOnlyList<ParseState> States { get; init; }
        public required IReadOnlyList<Production> Productions { get; init; }
        public required Symbol AugmentedStart { get; init; }
        public required int AugmentedProductionIndex { get; init; }
    }
}
