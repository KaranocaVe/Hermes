namespace Hermes.Sql;

/// <summary>
/// LALR(1) 分析表生成器。
/// <para/>
/// 主要步骤：
/// <list type="number">
/// <item><description>构建增广文法</description></item>
/// <item><description>计算 FIRST 集</description></item>
/// <item><description>构建规范 LR(1) 项目集族</description></item>
/// <item><description>按 LR(0) core 合并为 LALR 状态</description></item>
/// <item><description>生成 ACTION/GOTO 表（冲突则抛异常）</description></item>
/// </list>
/// </summary>
internal static class LalrGenerator
{
    public static LalrParseTable Build(Grammar grammar)
    {
        var augmentedStart = Symbol.N($"{grammar.Start.Name}'");
        var augmentedProduction = new Production(augmentedStart, new[] { grammar.Start }, rhs => rhs[0]);

        var augmented = new Grammar(augmentedStart);
        augmented.Add(augmentedProduction);
        foreach (var prod in grammar.Productions)
        {
            augmented.Add(prod);
        }

        var augmentedProductionIndex = 0;

        var first = ComputeFirstSets(augmented);
        var (lr1States, lr1Transitions) = BuildCanonicalCollection(augmented, first, augmentedProductionIndex);
        // 合并 LR(1) 状态为 LALR(1) 状态：按 LR(0) core 相同进行合并，展望符集合求并集。
        var (lalrStates, lalrTransitions) = MergeLalrStates(lr1States, lr1Transitions);
        // 生成 ACTION/GOTO 表；如果产生 shift/reduce 或 reduce/reduce 冲突，会抛异常。
        var table = BuildParseTable(augmented, lalrStates, lalrTransitions, augmentedProductionIndex);

        return new LalrParseTable
        {
            States = table,
            Productions = augmented.Productions,
            AugmentedStart = augmentedStart,
            AugmentedProductionIndex = augmentedProductionIndex,
        };
    }

    private static Dictionary<Symbol, FirstSet> ComputeFirstSets(Grammar grammar)
    {
        var first = new Dictionary<Symbol, FirstSet>();

        foreach (var sym in grammar.Symbols)
        {
            first[sym] = new FirstSet();
            if (sym.IsTerminal)
            {
                first[sym].Terminals.Add(sym.TerminalKind);
            }
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var prod in grammar.Productions)
            {
                var lhs = first[prod.Lhs];
                if (prod.Rhs.Length == 0)
                {
                    if (!lhs.CanBeEmpty)
                    {
                        lhs.CanBeEmpty = true;
                        changed = true;
                    }

                    continue;
                }

                var allEmpty = true;
                foreach (var sym in prod.Rhs)
                {
                    var rhsFirst = first[sym];
                    var before = lhs.Terminals.Count;
                    lhs.Terminals.UnionWith(rhsFirst.Terminals);
                    if (lhs.Terminals.Count != before)
                    {
                        changed = true;
                    }

                    if (!rhsFirst.CanBeEmpty)
                    {
                        allEmpty = false;
                        break;
                    }
                }

                if (allEmpty && !lhs.CanBeEmpty)
                {
                    lhs.CanBeEmpty = true;
                    changed = true;
                }
            }
        }

        return first;
    }

    private static HashSet<SqlTokenKind> FirstOfSequence(Dictionary<Symbol, FirstSet> first, Symbol[] seq, SqlTokenKind lookahead)
    {
        var result = new HashSet<SqlTokenKind>();
        if (seq.Length == 0)
        {
            result.Add(lookahead);
            return result;
        }

        var allEmpty = true;
        foreach (var sym in seq)
        {
            var fs = first[sym];
            result.UnionWith(fs.Terminals);
            if (!fs.CanBeEmpty)
            {
                allEmpty = false;
                break;
            }
        }

        if (allEmpty)
        {
            result.Add(lookahead);
        }

        return result;
    }

    private static (List<HashSet<Lr1Item>> States, Dictionary<(int State, Symbol Sym), int> Transitions) BuildCanonicalCollection(
        Grammar grammar,
        Dictionary<Symbol, FirstSet> first,
        int augmentedProductionIndex)
    {
        var states = new List<HashSet<Lr1Item>>();
        var transitions = new Dictionary<(int, Symbol), int>();

        var start = Closure(grammar, first, new HashSet<Lr1Item> { new Lr1Item(augmentedProductionIndex, 0, SqlTokenKind.Eof) });
        states.Add(start);

        var stateKeyToId = new Dictionary<string, int> { [StateKey(start)] = 0 };
        var queue = new Queue<int>();
        queue.Enqueue(0);

        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            var state = states[i];

            foreach (var sym in NextSymbols(grammar, state))
            {
                var gotoSet = Goto(grammar, first, state, sym);
                if (gotoSet.Count == 0)
                {
                    continue;
                }

                var key = StateKey(gotoSet);
                if (!stateKeyToId.TryGetValue(key, out var j))
                {
                    j = states.Count;
                    states.Add(gotoSet);
                    stateKeyToId[key] = j;
                    queue.Enqueue(j);
                }

                transitions[(i, sym)] = j;
            }
        }

        return (states, transitions);
    }

    private static IEnumerable<Symbol> NextSymbols(Grammar grammar, HashSet<Lr1Item> state)
    {
        var result = new HashSet<Symbol>();
        foreach (var item in state)
        {
            var prod = grammar.Productions[item.ProductionIndex];
            if (item.Dot < prod.Rhs.Length)
            {
                result.Add(prod.Rhs[item.Dot]);
            }
        }

        return result;
    }

    private static HashSet<Lr1Item> Closure(Grammar grammar, Dictionary<Symbol, FirstSet> first, HashSet<Lr1Item> items)
    {
        var closure = new HashSet<Lr1Item>(items);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var item in closure.ToArray())
            {
                var prod = grammar.Productions[item.ProductionIndex];
                if (item.Dot >= prod.Rhs.Length)
                {
                    continue;
                }

                var next = prod.Rhs[item.Dot];
                if (next.IsTerminal)
                {
                    continue;
                }

                var beta = prod.Rhs[(item.Dot + 1)..];
                var lookaheads = FirstOfSequence(first, beta, item.Lookahead);
                foreach (var pIndex in grammar.GetProductions(next))
                {
                    var p = grammar.Productions[pIndex];
                    foreach (var la in lookaheads)
                    {
                        var newItem = new Lr1Item(pIndex, 0, la);
                        if (closure.Add(newItem))
                        {
                            changed = true;
                        }
                    }
                }
            }
        }

        return closure;
    }

    private static HashSet<Lr1Item> Goto(Grammar grammar, Dictionary<Symbol, FirstSet> first, HashSet<Lr1Item> state, Symbol sym)
    {
        var moved = new HashSet<Lr1Item>();
        foreach (var item in state)
        {
            var prod = grammar.Productions[item.ProductionIndex];
            if (item.Dot < prod.Rhs.Length && prod.Rhs[item.Dot] == sym)
            {
                moved.Add(new Lr1Item(item.ProductionIndex, item.Dot + 1, item.Lookahead));
            }
        }

        return moved.Count == 0 ? moved : Closure(grammar, first, moved);
    }

    private static (List<Dictionary<CoreItem, HashSet<SqlTokenKind>>> States, Dictionary<(int State, Symbol Sym), int> Transitions) MergeLalrStates(
        List<HashSet<Lr1Item>> lr1States,
        Dictionary<(int State, Symbol Sym), int> lr1Transitions)
    {
        var groups = new Dictionary<string, List<int>>();
        for (var i = 0; i < lr1States.Count; i++)
        {
            var key = CoreKey(lr1States[i]);
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<int>();
                groups[key] = list;
            }

            list.Add(i);
        }

        var mergedStates = new List<Dictionary<CoreItem, HashSet<SqlTokenKind>>>();
        var oldToNew = new int[lr1States.Count];
        var groupIndex = 0;
        foreach (var list in groups.Values)
        {
            var merged = new Dictionary<CoreItem, HashSet<SqlTokenKind>>();
            foreach (var stateId in list)
            {
                foreach (var item in lr1States[stateId])
                {
                    var core = new CoreItem(item.ProductionIndex, item.Dot);
                    if (!merged.TryGetValue(core, out var las))
                    {
                        las = new HashSet<SqlTokenKind>();
                        merged[core] = las;
                    }

                    las.Add(item.Lookahead);
                }

                oldToNew[stateId] = groupIndex;
            }

            mergedStates.Add(merged);
            groupIndex++;
        }

        var mergedTransitions = new Dictionary<(int, Symbol), int>();
        foreach (var ((s, sym), t) in lr1Transitions)
        {
            var ns = oldToNew[s];
            var nt = oldToNew[t];
            if (mergedTransitions.TryGetValue((ns, sym), out var existing) && existing != nt)
            {
                throw new InvalidOperationException("LALR merge produced inconsistent transitions.");
            }

            mergedTransitions[(ns, sym)] = nt;
        }

        return (mergedStates, mergedTransitions);
    }

    private static List<ParseState> BuildParseTable(
        Grammar grammar,
        List<Dictionary<CoreItem, HashSet<SqlTokenKind>>> states,
        Dictionary<(int State, Symbol Sym), int> transitions,
        int augmentedProductionIndex)
    {
        var parseStates = new List<ParseState>(states.Count);
        for (var i = 0; i < states.Count; i++)
        {
            parseStates.Add(new ParseState { Id = i });
        }

        for (var i = 0; i < states.Count; i++)
        {
            var coreMap = states[i];
            foreach (var (core, lookaheads) in coreMap)
            {
                var prod = grammar.Productions[core.ProductionIndex];
                if (core.Dot < prod.Rhs.Length)
                {
                    var next = prod.Rhs[core.Dot];
                    if (next.IsTerminal)
                    {
                        if (!transitions.TryGetValue((i, next), out var target))
                        {
                            continue;
                        }

                        SetAction(parseStates[i], next.TerminalKind, new ParseAction(ParseActionKind.Shift, target));
                    }

                    continue;
                }

                foreach (var la in lookaheads)
                {
                    if (core.ProductionIndex == augmentedProductionIndex && la == SqlTokenKind.Eof)
                    {
                        SetAction(parseStates[i], SqlTokenKind.Eof, new ParseAction(ParseActionKind.Accept, 0));
                    }
                    else
                    {
                        SetAction(parseStates[i], la, new ParseAction(ParseActionKind.Reduce, core.ProductionIndex));
                    }
                }
            }

            foreach (var ((s, sym), t) in transitions)
            {
                if (s != i)
                {
                    continue;
                }

                if (!sym.IsTerminal)
                {
                    parseStates[i].Gotos[sym] = t;
                }
            }
        }

        return parseStates;
    }

    private static void SetAction(ParseState state, SqlTokenKind terminal, ParseAction action)
    {
        if (state.Actions.TryGetValue(terminal, out var existing))
        {
            if (existing.Equals(action))
            {
                return;
            }

            throw new InvalidOperationException($"Parse table conflict in state {state.Id} on {terminal}: {existing} vs {action}.");
        }

        state.Actions[terminal] = action;
    }

    private static string StateKey(HashSet<Lr1Item> items)
    {
        var ordered = items.OrderBy(i => i.ProductionIndex).ThenBy(i => i.Dot).ThenBy(i => (int)i.Lookahead);
        return string.Join("|", ordered.Select(i => $"{i.ProductionIndex}.{i.Dot}.{(int)i.Lookahead}"));
    }

    private static string CoreKey(HashSet<Lr1Item> items)
    {
        var ordered = items
            .Select(i => new CoreItem(i.ProductionIndex, i.Dot))
            .Distinct()
            .OrderBy(c => c.ProductionIndex)
            .ThenBy(c => c.Dot);
        return string.Join("|", ordered.Select(c => $"{c.ProductionIndex}.{c.Dot}"));
    }
}
