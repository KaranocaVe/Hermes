namespace Hermes.Sql;

internal sealed class LalrParser
{
    private readonly LalrParseTable _table;

    public LalrParser(LalrParseTable table)
    {
        _table = table ?? throw new ArgumentNullException(nameof(table));
    }

    public object? Parse(IReadOnlyList<SqlToken> tokens)
    {
        var stateStack = new Stack<int>();
        var valueStack = new Stack<object?>();

        stateStack.Push(0);
        var index = 0;
        var lookahead = tokens[index];

        while (true)
        {
            var stateId = stateStack.Peek();
            var state = _table.States[stateId];

            if (!state.Actions.TryGetValue(lookahead.Kind, out var action))
            {
                var expected = state.Actions.Keys.OrderBy(k => k).ToArray();
                throw new SqlParseException($"Unexpected token {lookahead.Kind}", lookahead, expected);
            }

            switch (action.Kind)
            {
                case ParseActionKind.Shift:
                    valueStack.Push(lookahead);
                    stateStack.Push(action.Value);
                    index++;
                    lookahead = index < tokens.Count ? tokens[index] : new SqlToken(SqlTokenKind.Eof, string.Empty, lookahead.Line, lookahead.Column);
                    break;

                case ParseActionKind.Reduce:
                {
                    var production = _table.Productions[action.Value];
                    var rhsCount = production.Rhs.Length;
                    var rhsValues = new object?[rhsCount];
                    for (var i = rhsCount - 1; i >= 0; i--)
                    {
                        stateStack.Pop();
                        rhsValues[i] = valueStack.Pop();
                    }

                    var reduced = production.Reduce(rhsValues);
                    var gotoState = _table.States[stateStack.Peek()];
                    if (!gotoState.Gotos.TryGetValue(production.Lhs, out var nextState))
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

