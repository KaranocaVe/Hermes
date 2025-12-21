namespace Hermes.Sql
{
    /// <summary>
    /// 归约动作：当产生式被归约时，将 RHS 的语义值数组转换为 LHS 的语义值（用于构建 AST）。
    /// </summary>
    internal delegate object? ReductionAction(object?[] rhs);

    /// <summary>
    /// 产生式：LHS -> RHS，并包含归约动作 Reduce。
    /// </summary>
    internal sealed record Production(Symbol Lhs, Symbol[] Rhs, ReductionAction Reduce);
}
