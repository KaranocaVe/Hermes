using Hermes.Core;

namespace Hermes.Sql;

public abstract record SqlExpression;

public sealed record SqlLiteralExpression(DbValue Value) : SqlExpression;

public sealed record SqlIdentifierExpression(string Name) : SqlExpression;

public enum SqlUnaryOp
{
    Not = 1,
    Negate = 2,
    Plus = 3,
}

public sealed record SqlUnaryExpression(SqlUnaryOp Op, SqlExpression Operand) : SqlExpression;

public enum SqlBinaryOp
{
    Or = 1,
    And = 2,
    Eq = 10,
    Neq = 11,
    Lt = 12,
    Lte = 13,
    Gt = 14,
    Gte = 15,
}

public sealed record SqlBinaryExpression(SqlBinaryOp Op, SqlExpression Left, SqlExpression Right) : SqlExpression;

