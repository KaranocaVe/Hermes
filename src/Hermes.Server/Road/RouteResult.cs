namespace Hermes.Server.Road
{
    /// <summary>
    /// 路由结果：折线路径及其汇总指标。
    /// </summary>
    public sealed record RouteResult(IReadOnlyList<GeoPoint> Points, double TotalLengthMeters, double TotalTimeSeconds);
}
