namespace Hermes.Sql;

internal delegate object? ReductionAction(object?[] rhs);

internal sealed record Production(Symbol Lhs, Symbol[] Rhs, ReductionAction Reduce);

