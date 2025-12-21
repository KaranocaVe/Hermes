namespace Hermes.Core
{
    /// <summary>列定义：列名、类型、是否允许 NULL。</summary>
    public sealed record ColumnSchema(string Name, ColumnType Type, bool Nullable);
}
