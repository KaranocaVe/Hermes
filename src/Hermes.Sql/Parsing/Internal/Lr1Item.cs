namespace Hermes.Sql
{
    /// <summary>
    /// LR(1) 项：生产式索引 + 点位（Dot）+ 展望符（Lookahead）。
    /// </summary>
    internal readonly record struct Lr1Item(int ProductionIndex, int Dot, SqlTokenKind Lookahead);

    /// <summary>
    /// LR(0) 核心项：仅包含生产式索引 + 点位（用于合并成 LALR 状态）。
    /// </summary>
    internal readonly record struct CoreItem(int ProductionIndex, int Dot);
}
