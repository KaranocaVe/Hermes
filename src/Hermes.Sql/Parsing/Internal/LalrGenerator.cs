namespace Hermes.Sql
{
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
            Symbol augmentedStart = Symbol.N($"{grammar.Start.Name}'");
            Production augmentedProduction = new(augmentedStart, new[]
            {
                grammar.Start
            }, rhs => rhs[0]);

            Grammar augmented = new(augmentedStart);
            augmented.Add(augmentedProduction);
            foreach (Production prod in grammar.Productions)
            {
                augmented.Add(prod);
            }

            int augmentedProductionIndex = 0;

            Dictionary<Symbol, FirstSet> first = ComputeFirstSets(augmented);
            (List<HashSet<Lr1Item>> lr1States, Dictionary<(int State, Symbol Sym), int> lr1Transitions) = BuildCanonicalCollection(augmented, first, augmentedProductionIndex);
            // 合并 LR(1) 状态为 LALR(1) 状态：按 LR(0) core 相同进行合并，展望符集合求并集。
            (List<Dictionary<CoreItem, HashSet<SqlTokenKind>>> lalrStates, Dictionary<(int State, Symbol Sym), int> lalrTransitions) = MergeLalrStates(lr1States, lr1Transitions);
            // 生成 ACTION/GOTO 表；如果产生 shift/reduce 或 reduce/reduce 冲突，会抛异常。
            List<ParseState> table = BuildParseTable(augmented, lalrStates, lalrTransitions, augmentedProductionIndex);

            return new LalrParseTable
            {
                States = table,
                Productions = augmented.Productions,
                AugmentedStart = augmentedStart,
                AugmentedProductionIndex = augmentedProductionIndex
            };
        }

        private static Dictionary<Symbol, FirstSet> ComputeFirstSets(Grammar grammar)
        {
            Dictionary<Symbol, FirstSet> first = new();

            foreach (Symbol sym in grammar.Symbols)
            {
                first[sym] = new FirstSet();
                if (sym.IsTerminal)
                {
                    first[sym].Terminals.Add(sym.TerminalKind);
                }
            }

            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (Production prod in grammar.Productions)
                {
                    FirstSet lhs = first[prod.Lhs];
                    if (prod.Rhs.Length == 0)
                    {
                        if (!lhs.CanBeEmpty)
                        {
                            lhs.CanBeEmpty = true;
                            changed = true;
                        }

                        continue;
                    }

                    bool allEmpty = true;
                    foreach (Symbol sym in prod.Rhs)
                    {
                        FirstSet rhsFirst = first[sym];
                        int before = lhs.Terminals.Count;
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
            HashSet<SqlTokenKind> result = new();
            if (seq.Length == 0)
            {
                result.Add(lookahead);
                return result;
            }

            bool allEmpty = true;
            foreach (Symbol sym in seq)
            {
                FirstSet fs = first[sym];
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
            List<HashSet<Lr1Item>> states = new();
            Dictionary<(int, Symbol), int> transitions = new();

            HashSet<Lr1Item> start = Closure(grammar, first, new HashSet<Lr1Item>
            {
                new(augmentedProductionIndex, 0, SqlTokenKind.Eof)
            });
            states.Add(start);

            Dictionary<string, int> stateKeyToId = new()
            {
                [StateKey(start)] = 0
            };
            Queue<int> queue = new();
            queue.Enqueue(0);

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                HashSet<Lr1Item> state = states[i];

                foreach (Symbol sym in NextSymbols(grammar, state))
                {
                    HashSet<Lr1Item> gotoSet = Goto(grammar, first, state, sym);
                    if (gotoSet.Count == 0)
                    {
                        continue;
                    }

                    string key = StateKey(gotoSet);
                    if (!stateKeyToId.TryGetValue(key, out int j))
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
            HashSet<Symbol> result = new();
            foreach (Lr1Item item in state)
            {
                Production prod = grammar.Productions[item.ProductionIndex];
                if (item.Dot < prod.Rhs.Length)
                {
                    result.Add(prod.Rhs[item.Dot]);
                }
            }

            return result;
        }

        private static HashSet<Lr1Item> Closure(Grammar grammar, Dictionary<Symbol, FirstSet> first, HashSet<Lr1Item> items)
        {
            HashSet<Lr1Item> closure = new(items);
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (Lr1Item item in closure.ToArray())
                {
                    Production prod = grammar.Productions[item.ProductionIndex];
                    if (item.Dot >= prod.Rhs.Length)
                    {
                        continue;
                    }

                    Symbol next = prod.Rhs[item.Dot];
                    if (next.IsTerminal)
                    {
                        continue;
                    }

                    Symbol[] beta = prod.Rhs[(item.Dot + 1)..];
                    HashSet<SqlTokenKind> lookaheads = FirstOfSequence(first, beta, item.Lookahead);
                    foreach (int pIndex in grammar.GetProductions(next))
                    {
                        Production p = grammar.Productions[pIndex];
                        foreach (SqlTokenKind la in lookaheads)
                        {
                            Lr1Item newItem = new(pIndex, 0, la);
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
            HashSet<Lr1Item> moved = new();
            foreach (Lr1Item item in state)
            {
                Production prod = grammar.Productions[item.ProductionIndex];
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
            Dictionary<string, List<int>> groups = new();
            for (int i = 0; i < lr1States.Count; i++)
            {
                string key = CoreKey(lr1States[i]);
                if (!groups.TryGetValue(key, out List<int>? list))
                {
                    list = new List<int>();
                    groups[key] = list;
                }

                list.Add(i);
            }

            List<Dictionary<CoreItem, HashSet<SqlTokenKind>>> mergedStates = new();
            int[] oldToNew = new int[lr1States.Count];
            int groupIndex = 0;
            foreach (List<int> list in groups.Values)
            {
                Dictionary<CoreItem, HashSet<SqlTokenKind>> merged = new();
                foreach (int stateId in list)
                {
                    foreach (Lr1Item item in lr1States[stateId])
                    {
                        CoreItem core = new(item.ProductionIndex, item.Dot);
                        if (!merged.TryGetValue(core, out HashSet<SqlTokenKind>? las))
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

            Dictionary<(int, Symbol), int> mergedTransitions = new();
            foreach (((int s, Symbol sym), int t) in lr1Transitions)
            {
                int ns = oldToNew[s];
                int nt = oldToNew[t];
                if (mergedTransitions.TryGetValue((ns, sym), out int existing) && existing != nt)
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
            List<ParseState> parseStates = new(states.Count);
            for (int i = 0; i < states.Count; i++)
            {
                parseStates.Add(new ParseState
                {
                    Id = i
                });
            }

            for (int i = 0; i < states.Count; i++)
            {
                Dictionary<CoreItem, HashSet<SqlTokenKind>> coreMap = states[i];
                foreach ((CoreItem core, HashSet<SqlTokenKind> lookaheads) in coreMap)
                {
                    Production prod = grammar.Productions[core.ProductionIndex];
                    if (core.Dot < prod.Rhs.Length)
                    {
                        Symbol next = prod.Rhs[core.Dot];
                        if (next.IsTerminal)
                        {
                            if (!transitions.TryGetValue((i, next), out int target))
                            {
                                continue;
                            }

                            SetAction(parseStates[i], next.TerminalKind, new ParseAction(ParseActionKind.Shift, target));
                        }

                        continue;
                    }

                    foreach (SqlTokenKind la in lookaheads)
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

                foreach (((int s, Symbol sym), int t) in transitions)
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
            if (state.Actions.TryGetValue(terminal, out ParseAction existing))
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
            IOrderedEnumerable<Lr1Item> ordered = items.OrderBy(i => i.ProductionIndex).ThenBy(i => i.Dot).ThenBy(i => (int)i.Lookahead);
            return string.Join("|", ordered.Select(i => $"{i.ProductionIndex}.{i.Dot}.{(int)i.Lookahead}"));
        }

        private static string CoreKey(HashSet<Lr1Item> items)
        {
            IOrderedEnumerable<CoreItem> ordered = items
                .Select(i => new CoreItem(i.ProductionIndex, i.Dot))
                .Distinct()
                .OrderBy(c => c.ProductionIndex)
                .ThenBy(c => c.Dot);
            return string.Join("|", ordered.Select(c => $"{c.ProductionIndex}.{c.Dot}"));
        }
    }
}
