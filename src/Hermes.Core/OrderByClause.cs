namespace Hermes.Core
{
    /// <summary>排序子句：按列排序，是否降序。</summary>
    public sealed record OrderByClause(string Column, bool Desc);
}
