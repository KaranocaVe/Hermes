namespace Hermes.Server.Road
{
    /// <summary>
    /// 路网边：从某节点指向 <see cref="To"/> 的有向边，包含长度与基础速度等信息。
    /// </summary>
    public readonly record struct RoadEdge(
        int To,
        double LengthMeters,
        double BaseSpeedKmph,
        double MidLng,
        double MidLat)
    {
        /// <summary>
        /// 以基础速度估算的行驶时间（秒）。
        /// </summary>
        public double BaseTravelTimeSeconds
        {
            get => LengthMeters / Math.Max(0.1, BaseSpeedKmph * (1000.0 / 3600.0));
        }
    }
}
