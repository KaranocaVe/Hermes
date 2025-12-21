namespace Hermes.Core
{
    /// <summary>二级索引定义：索引名、列名、是否唯一。</summary>
    public sealed record IndexSchema(string Name, string Column, bool Unique);
}
