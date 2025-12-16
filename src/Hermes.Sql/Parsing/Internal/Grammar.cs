namespace Hermes.Sql;

/// <summary>
/// 语法定义：由若干产生式（Production）组成，并记录开始符号（Start）。
/// <para/>
/// 该结构供 LALR(1) 表生成器使用（Compute FIRST / 构建项目集 / ACTION-GOTO）。
/// </summary>
internal sealed class Grammar
{
    private readonly List<Production> _productions = new();
    private readonly Dictionary<Symbol, List<int>> _byLhs = new();

    public Grammar(Symbol start)
    {
        Start = start;
    }

    public Symbol Start { get; }

    public IReadOnlyList<Production> Productions => _productions;

    public void Add(Production production)
    {
        var idx = _productions.Count;
        _productions.Add(production);
        if (!_byLhs.TryGetValue(production.Lhs, out var list))
        {
            list = new List<int>();
            _byLhs[production.Lhs] = list;
        }

        list.Add(idx);
    }

    public IReadOnlyList<int> GetProductions(Symbol lhs) => _byLhs.TryGetValue(lhs, out var list) ? list : Array.Empty<int>();

    public IEnumerable<Symbol> NonTerminals => _productions.Select(p => p.Lhs).Where(s => !s.IsTerminal).Distinct();

    public IEnumerable<Symbol> Symbols => _productions.SelectMany(p => new[] { p.Lhs }.Concat(p.Rhs)).Distinct();
}
