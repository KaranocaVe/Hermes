namespace Hermes.Core
{
    /// <summary>查询结果：列名数组 + 行数据二维数组。</summary>
    public sealed record QueryResult(string[] Columns, DbValue[][] Rows);
}
