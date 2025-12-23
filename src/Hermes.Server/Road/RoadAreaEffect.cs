namespace Hermes.Server.Road
{
    /// <summary>
    /// 区域型道路影响：由网络事件生成，用于在路由计算中施加时间/成本惩罚或通行限制。
    /// </summary>
    public sealed record RoadAreaEffect(
        int Id,
        string Name,
        string EventType,
        double[] Bbox,
        bool Active,
        double TimeFactor,
        double CostFactor,
        string? ForCategory);
}
