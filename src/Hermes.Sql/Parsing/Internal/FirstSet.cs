namespace Hermes.Sql
{
    /// <summary>
    /// FIRST 集：用于构建 LR(1)/LALR(1) 分析表。
    /// <para/>
    /// Terminals 表示该符号能推导出的终结符集合；CanBeEmpty 表示是否可推出空串。
    /// </summary>
    internal sealed class FirstSet
    {
        public HashSet<SqlTokenKind> Terminals { get; } = new();

        public bool CanBeEmpty { get; set; }
    }
}
