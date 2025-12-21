using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>SQL 表达式 AST 基类（WHERE/字面量/列引用等）。</summary>
    public abstract record SqlExpression;

    /// <summary>字面量（数字/字符串/布尔/NULL 等）。</summary>
    public sealed record SqlLiteralExpression(DbValue Value) : SqlExpression;

    /// <summary>标识符（列名）。</summary>
    public sealed record SqlIdentifierExpression(string Name) : SqlExpression;

    /// <summary>一元运算符。</summary>
    public enum SqlUnaryOp
    {
        Not = 1,
        Negate = 2,
        Plus = 3
    }

    /// <summary>一元表达式。</summary>
    public sealed record SqlUnaryExpression(SqlUnaryOp Op, SqlExpression Operand) : SqlExpression;

    /// <summary>二元运算符。</summary>
    public enum SqlBinaryOp
    {
        Or = 1,
        And = 2,
        Eq = 10,
        Neq = 11,
        Lt = 12,
        Lte = 13,
        Gt = 14,
        Gte = 15
    }

    /// <summary>二元表达式。</summary>
    public sealed record SqlBinaryExpression(SqlBinaryOp Op, SqlExpression Left, SqlExpression Right) : SqlExpression;
}
