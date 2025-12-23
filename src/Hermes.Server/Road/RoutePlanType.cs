namespace Hermes.Server.Road
{
    /// <summary>
    /// 路径规划策略（内部枚举）：对外仍可通过字符串（FASTEST/CHEAPEST/BEST/AIR_ONLY）进行选择。
    /// </summary>
    public enum RoutePlanType
    {
        /// <summary>最短时间（基于速度与长度）。</summary>
        Fastest = 0,
        /// <summary>最低成本（示例：可按长度/费用模型）。</summary>
        Cheapest = 1,
        /// <summary>折中策略（可引入“距离惩罚”等稳定参数）。</summary>
        Best = 2,
        /// <summary>仅空运（不走道路）。</summary>
        AirOnly = 3
    }
}
