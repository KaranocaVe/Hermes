using System.Globalization;
using System.Text;
using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>
    /// SQL Lexer（DFA 风格）：把输入 SQL 文本转换为 Token 序列。
    /// 支持：关键字/标识符、数字（含小数/指数）、字符串（单引号 + <c>''</c> 转义）、注释（<c>--</c> 与 <c>/* */</c>）。
    /// </summary>
    public sealed class SqlLexer
    {
        private readonly string _text;
        private int _pos;
        private int _line = 1;
        private int _col = 1;

        private static readonly Dictionary<string, SqlTokenKind> Keywords = new(StringComparer.OrdinalIgnoreCase)
        {
            ["CREATE"] = SqlTokenKind.Create,
            ["TABLE"] = SqlTokenKind.Table,
            ["PRIMARY"] = SqlTokenKind.Primary,
            ["KEY"] = SqlTokenKind.Key,
            ["INSERT"] = SqlTokenKind.Insert,
            ["INTO"] = SqlTokenKind.Into,
            ["VALUES"] = SqlTokenKind.Values,
            ["UPDATE"] = SqlTokenKind.Update,
            ["SET"] = SqlTokenKind.Set,
            ["WHERE"] = SqlTokenKind.Where,
            ["SELECT"] = SqlTokenKind.Select,
            ["FROM"] = SqlTokenKind.From,
            ["ORDER"] = SqlTokenKind.Order,
            ["BY"] = SqlTokenKind.By,
            ["LIMIT"] = SqlTokenKind.Limit,
            ["DELETE"] = SqlTokenKind.Delete,
            ["INDEX"] = SqlTokenKind.Index,
            ["ON"] = SqlTokenKind.On,
            ["UNIQUE"] = SqlTokenKind.Unique,
            ["IF"] = SqlTokenKind.If,
            ["EXISTS"] = SqlTokenKind.Exists,
            ["VACUUM"] = SqlTokenKind.Vacuum,
            ["SNAPSHOT"] = SqlTokenKind.Snapshot,
            ["AND"] = SqlTokenKind.And,
            ["OR"] = SqlTokenKind.Or,
            ["NOT"] = SqlTokenKind.Not,
            ["NULL"] = SqlTokenKind.Null,
            ["TRUE"] = SqlTokenKind.True,
            ["FALSE"] = SqlTokenKind.False,
            ["ASC"] = SqlTokenKind.Asc,
            ["DESC"] = SqlTokenKind.Desc,
            ["INT"] = SqlTokenKind.Int,
            ["DOUBLE"] = SqlTokenKind.Double,
            ["BOOL"] = SqlTokenKind.Bool,
            ["STRING"] = SqlTokenKind.StringType,
            ["DATETIME"] = SqlTokenKind.DateTime
        };

        private enum State
        {
            Start = 0,
            Identifier = 1,
            NumberInt = 2,
            NumberFrac = 3,
            NumberExpStart = 4,
            NumberExp = 5,
            String = 6
        }

        public SqlLexer(string text)
        {
            _text = text ?? throw new ArgumentNullException(nameof(text));
        }

        /// <summary>
        /// 对输入文本做词法分析，输出 Token 列表（列表最后一定包含 Eof）。
        /// </summary>
        public List<SqlToken> Lex()
        {
            List<SqlToken> tokens = new();
            while (true)
            {
                SkipTrivia();
                if (IsEof())
                {
                    tokens.Add(new SqlToken(SqlTokenKind.Eof, string.Empty, _line, _col));
                    return tokens;
                }

                tokens.Add(ReadToken());
            }
        }

        private SqlToken ReadToken()
        {
            int startPos = _pos;
            int startLine = _line;
            int startCol = _col;

            State state = State.Start;
            while (true)
            {
                char ch = Peek();
                int cls = Classify(ch);
                state = Transition(state, cls);

                switch (state)
                {
                    case State.Identifier:
                    {
                        Advance();
                        while (!IsEof() && IsIdentifierPart(Peek()))
                        {
                            Advance();
                        }

                        string lexeme = _text[startPos.._pos];
                        if (Keywords.TryGetValue(lexeme, out SqlTokenKind kind))
                        {
                            return kind switch
                            {
                                SqlTokenKind.Null => new SqlToken(kind, lexeme, startLine, startCol, DbValue.Null),
                                SqlTokenKind.True => new SqlToken(kind, lexeme, startLine, startCol, DbValue.FromBool(true)),
                                SqlTokenKind.False => new SqlToken(kind, lexeme, startLine, startCol, DbValue.FromBool(false)),
                                _ => new SqlToken(kind, lexeme, startLine, startCol)
                            };
                        }

                        return new SqlToken(SqlTokenKind.Identifier, lexeme, startLine, startCol);
                    }

                    case State.NumberInt:
                    {
                        Advance();
                        while (!IsEof() && char.IsDigit(Peek()))
                        {
                            Advance();
                        }

                        if (!IsEof() && Peek() == '.')
                        {
                            Advance();
                            state = State.NumberFrac;
                            continue;
                        }

                        if (!IsEof() && (Peek() == 'e' || Peek() == 'E'))
                        {
                            Advance();
                            state = State.NumberExpStart;
                            continue;
                        }

                        string lexeme = _text[startPos.._pos];
                        if (!long.TryParse(lexeme, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
                        {
                            throw new SqlLexException($"Invalid integer literal '{lexeme}'.", startLine, startCol);
                        }

                        return new SqlToken(SqlTokenKind.Number, lexeme, startLine, startCol, DbValue.FromInt64(l));
                    }

                    case State.NumberFrac:
                    {
                        while (!IsEof() && char.IsDigit(Peek()))
                        {
                            Advance();
                        }

                        if (!IsEof() && (Peek() == 'e' || Peek() == 'E'))
                        {
                            Advance();
                            state = State.NumberExpStart;
                            continue;
                        }

                        string lexeme = _text[startPos.._pos];
                        if (!double.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        {
                            throw new SqlLexException($"Invalid float literal '{lexeme}'.", startLine, startCol);
                        }

                        return new SqlToken(SqlTokenKind.Number, lexeme, startLine, startCol, DbValue.FromDouble(d));
                    }

                    case State.NumberExpStart:
                    {
                        if (!IsEof() && (Peek() == '+' || Peek() == '-'))
                        {
                            Advance();
                        }

                        if (IsEof() || !char.IsDigit(Peek()))
                        {
                            string lexeme = _text[startPos.._pos];
                            throw new SqlLexException($"Invalid exponent in number literal '{lexeme}'.", startLine, startCol);
                        }

                        state = State.NumberExp;
                        continue;
                    }

                    case State.NumberExp:
                    {
                        while (!IsEof() && char.IsDigit(Peek()))
                        {
                            Advance();
                        }

                        string lexeme = _text[startPos.._pos];
                        if (!double.TryParse(lexeme, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        {
                            throw new SqlLexException($"Invalid float literal '{lexeme}'.", startLine, startCol);
                        }

                        return new SqlToken(SqlTokenKind.Number, lexeme, startLine, startCol, DbValue.FromDouble(d));
                    }

                    case State.String:
                    {
                        Advance();
                        StringBuilder sb = new();
                        while (true)
                        {
                            if (IsEof())
                            {
                                throw new SqlLexException("Unterminated string literal.", startLine, startCol);
                            }

                            char c = Peek();
                            Advance();
                            if (c == '\'')
                            {
                                if (!IsEof() && Peek() == '\'')
                                {
                                    Advance();
                                    sb.Append('\'');
                                    continue;
                                }

                                break;
                            }

                            sb.Append(c);
                        }

                        string rawLexeme = _text[startPos.._pos];
                        return new SqlToken(SqlTokenKind.String, rawLexeme, startLine, startCol, DbValue.FromString(sb.ToString()));
                    }

                    default:
                        break;
                }

                return ReadSymbolToken(startLine, startCol);
            }
        }

        private SqlToken ReadSymbolToken(int startLine, int startCol)
        {
            char c = Peek();
            string lexeme = c.ToString();
            Advance();

            return c switch
            {
                ',' => new SqlToken(SqlTokenKind.Comma, lexeme, startLine, startCol),
                '(' => new SqlToken(SqlTokenKind.LParen, lexeme, startLine, startCol),
                ')' => new SqlToken(SqlTokenKind.RParen, lexeme, startLine, startCol),
                ';' => new SqlToken(SqlTokenKind.Semicolon, lexeme, startLine, startCol),
                '*' => new SqlToken(SqlTokenKind.Star, lexeme, startLine, startCol),
                '+' => new SqlToken(SqlTokenKind.Plus, lexeme, startLine, startCol),
                '-' => new SqlToken(SqlTokenKind.Minus, lexeme, startLine, startCol),
                '=' => new SqlToken(SqlTokenKind.Eq, lexeme, startLine, startCol),
                '!' => MatchSecond('=', SqlTokenKind.Neq, "!="),
                '<' => MatchSecond('=', SqlTokenKind.Lte, "<=", SqlTokenKind.Lt, "<"),
                '>' => MatchSecond('=', SqlTokenKind.Gte, ">=", SqlTokenKind.Gt, ">"),
                _ => throw new SqlLexException($"Unexpected character '{c}'.", startLine, startCol)
            };

            SqlToken MatchSecond(char expected, SqlTokenKind kind, string fullLexeme, SqlTokenKind? altKind = null, string? altLexeme = null)
            {
                if (!IsEof() && Peek() == expected)
                {
                    Advance();
                    return new SqlToken(kind, fullLexeme, startLine, startCol);
                }

                if (altKind is not null && altLexeme is not null)
                {
                    return new SqlToken(altKind.Value, altLexeme, startLine, startCol);
                }

                throw new SqlLexException($"Unexpected character sequence starting with '{c}'.", startLine, startCol);
            }
        }

        private static int Classify(char ch)
        {
            if (char.IsLetter(ch) || ch == '_')
            {
                return 1;
            }

            if (char.IsDigit(ch))
            {
                return 2;
            }

            if (ch == '\'')
            {
                return 3;
            }

            return 0;
        }

        private static State Transition(State state, int cls)
        {
            return state switch
            {
                State.Start => cls switch
                {
                    1 => State.Identifier,
                    2 => State.NumberInt,
                    3 => State.String,
                    _ => State.Start
                },
                _ => state
            };
        }

        private void SkipTrivia()
        {
            while (!IsEof())
            {
                char c = Peek();
                if (char.IsWhiteSpace(c))
                {
                    Advance();
                    continue;
                }

                if (c == '-' && PeekNext() == '-')
                {
                    Advance();
                    Advance();
                    while (!IsEof() && Peek() != '\n')
                    {
                        Advance();
                    }

                    continue;
                }

                if (c == '/' && PeekNext() == '*')
                {
                    Advance();
                    Advance();
                    while (!IsEof())
                    {
                        if (Peek() == '*' && PeekNext() == '/')
                        {
                            Advance();
                            Advance();
                            break;
                        }

                        Advance();
                    }

                    continue;
                }

                break;
            }
        }

        private bool IsEof()
        {
            return _pos >= _text.Length;
        }

        private char Peek()
        {
            return IsEof() ? '\0' : _text[_pos];
        }

        private char PeekNext()
        {
            return _pos + 1 >= _text.Length ? '\0' : _text[_pos + 1];
        }

        private void Advance()
        {
            if (IsEof())
            {
                return;
            }

            char c = _text[_pos++];
            if (c == '\n')
            {
                _line++;
                _col = 1;
            }
            else
            {
                _col++;
            }
        }

        private static bool IsIdentifierPart(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }
    }
}
