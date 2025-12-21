namespace Hermes.Sql
{
    /// <summary>
    /// 表驱动的 LALR(1) 解析器（Shift/Reduce）。
    /// <para/>
    /// 运行时维护两个栈：
    /// <list type="bullet">
    /// <item><description>stateStack：状态栈</description></item>
    /// <item><description>valueStack：语义值栈（Token 或 Reduce 的结果对象）</description></item>
    /// </list>
    /// 归约时通过产生式的 Reduce 回调构建 AST。
    /// </summary>
    internal sealed class LalrParser
    {
        private readonly LalrParseTable _table;

        public LalrParser(LalrParseTable table)
        {
            _table = table ?? throw new ArgumentNullException(nameof(table));
        }

        public object? Parse(IReadOnlyList<SqlToken> tokens)
        {
            Stack<int> stateStack = new();
            Stack<object?> valueStack = new();

            stateStack.Push(0);
            int index = 0;
            SqlToken lookahead = tokens[index];

            while (true)
            {
                int stateId = stateStack.Peek();
                ParseState state = _table.States[stateId];

                if (!state.Actions.TryGetValue(lookahead.Kind, out ParseAction action))
                {
                    SqlTokenKind[] expected = state.Actions.Keys.OrderBy(k => k).ToArray();
                    throw new SqlParseException($"Unexpected token {lookahead.Kind}", lookahead, expected);
                }

                switch (action.Kind)
                {
                    case ParseActionKind.Shift:
                        // Shift：把当前 token 推入语义栈，状态转移到 action.Value。
                        valueStack.Push(lookahead);
                        stateStack.Push(action.Value);
                        index++;
                        lookahead = index < tokens.Count ? tokens[index] : new SqlToken(SqlTokenKind.Eof, string.Empty, lookahead.Line, lookahead.Column);
                        break;

                    case ParseActionKind.Reduce:
                    {
                        // Reduce：弹出 RHS 长度的（状态、语义值），执行 Reduce 得到 LHS 语义值，再走 GOTO。
                        Production production = _table.Productions[action.Value];
                        int rhsCount = production.Rhs.Length;
                        object?[] rhsValues = new object?[rhsCount];
                        for (int i = rhsCount - 1; i >= 0; i--)
                        {
                            stateStack.Pop();
                            rhsValues[i] = valueStack.Pop();
                        }

                        object? reduced = production.Reduce(rhsValues);
                        ParseState gotoState = _table.States[stateStack.Peek()];
                        if (!gotoState.Gotos.TryGetValue(production.Lhs, out int nextState))
                        {
                            throw new InvalidOperationException($"Missing GOTO for {production.Lhs.Name} in state {gotoState.Id}.");
                        }

                        valueStack.Push(reduced);
                        stateStack.Push(nextState);
                        break;
                    }

                    case ParseActionKind.Accept:
                        return valueStack.Count > 0 ? valueStack.Peek() : null;

                    default:
                        throw new InvalidOperationException($"Unknown parse action {action.Kind}.");
                }
            }
        }
    }
}
