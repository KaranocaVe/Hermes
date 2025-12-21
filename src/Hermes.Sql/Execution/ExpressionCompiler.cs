using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>
    /// WHERE 表达式编译器：把 AST 表达式编译成可执行的委托（输入为一行 DbValue[]）。
    /// <para/>
    /// 这里使用 bool? 表示“三值逻辑”（true/false/unknown），与 SQL 的 NULL 语义更接近：
    /// <list type="bullet">
    /// <item><description>比较中任意一侧为 NULL => unknown</description></item>
    /// <item><description>AND/OR/NOT 按三值逻辑传播 unknown</description></item>
    /// </list>
    /// </summary>
    internal static class ExpressionCompiler
    {
        public static Func<DbValue[], bool?> Compile(TableSchema schema, SqlExpression expr)
        {
            Dictionary<string, int> colIndex = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < schema.Columns.Count; i++)
            {
                colIndex[schema.Columns[i].Name] = i;
            }

            return row => Evaluate(expr, row, colIndex);
        }

        private static bool? Evaluate(SqlExpression expr, DbValue[] row, IReadOnlyDictionary<string, int> colIndex)
        {
            return expr switch
            {
                SqlLiteralExpression lit => ToTriBool(lit.Value),
                SqlIdentifierExpression id => colIndex.TryGetValue(id.Name, out int idx) ? ToTriBool(row[idx]) : throw new InvalidOperationException($"Unknown column '{id.Name}'."),
                SqlUnaryExpression u => EvalUnary(u, row, colIndex),
                SqlBinaryExpression b => EvalBinary(b, row, colIndex),
                _ => throw new InvalidOperationException($"Unknown expression type {expr.GetType().Name}.")
            };
        }

        private static bool? EvalUnary(SqlUnaryExpression u, DbValue[] row, IReadOnlyDictionary<string, int> colIndex)
        {
            return u.Op switch
            {
                SqlUnaryOp.Not => Not(Evaluate(u.Operand, row, colIndex)),
                SqlUnaryOp.Plus => Evaluate(u.Operand, row, colIndex),
                SqlUnaryOp.Negate => throw new InvalidOperationException("Unary '-' is not valid in boolean context."),
                _ => throw new InvalidOperationException($"Unknown unary op {u.Op}.")
            };
        }

        private static bool? EvalBinary(SqlBinaryExpression b, DbValue[] row, IReadOnlyDictionary<string, int> colIndex)
        {
            return b.Op switch
            {
                SqlBinaryOp.And => And(Evaluate(b.Left, row, colIndex), Evaluate(b.Right, row, colIndex)),
                SqlBinaryOp.Or => Or(Evaluate(b.Left, row, colIndex), Evaluate(b.Right, row, colIndex)),
                SqlBinaryOp.Eq or SqlBinaryOp.Neq or SqlBinaryOp.Lt or SqlBinaryOp.Lte or SqlBinaryOp.Gt or SqlBinaryOp.Gte
                    => Compare(b.Op, EvaluateValue(b.Left, row, colIndex), EvaluateValue(b.Right, row, colIndex)),
                _ => throw new InvalidOperationException($"Unknown binary op {b.Op}.")
            };
        }

        private static DbValue EvaluateValue(SqlExpression expr, DbValue[] row, IReadOnlyDictionary<string, int> colIndex)
        {
            return expr switch
            {
                SqlLiteralExpression lit => lit.Value,
                SqlIdentifierExpression id => colIndex.TryGetValue(id.Name, out int idx) ? row[idx] : throw new InvalidOperationException($"Unknown column '{id.Name}'."),
                SqlUnaryExpression { Op: SqlUnaryOp.Plus, Operand: var op } => EvaluateValue(op, row, colIndex),
                SqlUnaryExpression { Op: SqlUnaryOp.Negate, Operand: var op } => Negate(EvaluateValue(op, row, colIndex)),
                _ => throw new InvalidOperationException("Expression is not a scalar value.")
            };

            static DbValue Negate(DbValue v)
            {
                return v.Kind switch
                {
                    DbValueKind.Int64 => DbValue.FromInt64(-v.AsInt64()),
                    DbValueKind.Double => DbValue.FromDouble(-v.AsDouble()),
                    DbValueKind.Null => DbValue.Null,
                    _ => throw new InvalidOperationException("Unary '-' requires numeric value.")
                };
            }
        }

        private static bool? Compare(SqlBinaryOp op, DbValue left, DbValue right)
        {
            if (left.Kind == DbValueKind.Null || right.Kind == DbValueKind.Null)
            {
                return null;
            }

            if (left.Kind != right.Kind)
            {
                if (TryCoerceNumeric(left, right, out double l, out double r))
                {
                    return CompareNumeric(op, l, r);
                }

                if (TryCoerceDateTime(left, right, out DbValue ldt, out DbValue rdt))
                {
                    int dtCmp = ldt.CompareTo(rdt);
                    return op switch
                    {
                        SqlBinaryOp.Eq => dtCmp == 0,
                        SqlBinaryOp.Neq => dtCmp != 0,
                        SqlBinaryOp.Lt => dtCmp < 0,
                        SqlBinaryOp.Lte => dtCmp <= 0,
                        SqlBinaryOp.Gt => dtCmp > 0,
                        SqlBinaryOp.Gte => dtCmp >= 0,
                        _ => throw new InvalidOperationException($"Invalid compare op {op}.")
                    };
                }

                throw new InvalidOperationException($"Cannot compare {left.Kind} and {right.Kind}.");
            }

            int cmp = left.CompareTo(right);
            return op switch
            {
                SqlBinaryOp.Eq => cmp == 0,
                SqlBinaryOp.Neq => cmp != 0,
                SqlBinaryOp.Lt => cmp < 0,
                SqlBinaryOp.Lte => cmp <= 0,
                SqlBinaryOp.Gt => cmp > 0,
                SqlBinaryOp.Gte => cmp >= 0,
                _ => throw new InvalidOperationException($"Invalid compare op {op}.")
            };
        }

        private static bool TryCoerceNumeric(DbValue left, DbValue right, out double l, out double r)
        {
            l = 0;
            r = 0;

            if (left.Kind == DbValueKind.Int64 && right.Kind == DbValueKind.Double)
            {
                l = left.AsInt64();
                r = right.AsDouble();
                return true;
            }

            if (left.Kind == DbValueKind.Double && right.Kind == DbValueKind.Int64)
            {
                l = left.AsDouble();
                r = right.AsInt64();
                return true;
            }

            return false;
        }

        private static bool TryCoerceDateTime(DbValue left, DbValue right, out DbValue l, out DbValue r)
        {
            l = DbValue.Null;
            r = DbValue.Null;

            if (left.Kind == DbValueKind.DateTime && right.Kind is DbValueKind.Int64 or DbValueKind.String)
            {
                l = left;
                r = DbValueCoercion.ConvertTo(right, ColumnType.DateTime);
                return true;
            }

            if (right.Kind == DbValueKind.DateTime && left.Kind is DbValueKind.Int64 or DbValueKind.String)
            {
                l = DbValueCoercion.ConvertTo(left, ColumnType.DateTime);
                r = right;
                return true;
            }

            return false;
        }

        private static bool CompareNumeric(SqlBinaryOp op, double left, double right)
        {
            return op switch
            {
                SqlBinaryOp.Eq => left.Equals(right),
                SqlBinaryOp.Neq => !left.Equals(right),
                SqlBinaryOp.Lt => left < right,
                SqlBinaryOp.Lte => left <= right,
                SqlBinaryOp.Gt => left > right,
                SqlBinaryOp.Gte => left >= right,
                _ => throw new InvalidOperationException($"Invalid compare op {op}.")
            };
        }

        private static bool? ToTriBool(DbValue value)
        {
            return value.Kind switch
            {
                DbValueKind.Null => null,
                DbValueKind.Bool => value.AsBool(),
                DbValueKind.Int64 => value.AsInt64() != 0,
                DbValueKind.Double => Math.Abs(value.AsDouble()) > double.Epsilon,
                _ => throw new InvalidOperationException($"Cannot treat {value.Kind} as BOOL.")
            };
        }

        private static bool? Not(bool? v)
        {
            return v is null ? null : !v.Value;
        }

        private static bool? And(bool? a, bool? b)
        {
            if (a == false || b == false)
            {
                return false;
            }

            if (a is null || b is null)
            {
                return null;
            }

            return true;
        }

        private static bool? Or(bool? a, bool? b)
        {
            if (a == true || b == true)
            {
                return true;
            }

            if (a is null || b is null)
            {
                return null;
            }

            return false;
        }
    }
}
