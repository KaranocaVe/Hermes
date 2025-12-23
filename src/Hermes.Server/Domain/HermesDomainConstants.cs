namespace Hermes.Server.Domain
{
    /// <summary>
    /// 网络事件类型标识（字符串契约）：用于前后端 JSON/DB 对齐，避免散落魔法字符串。
    /// </summary>
    public static class NetworkEventTypes
    {
        public const string RoadClosure = "RoadClosure";
        public const string SpeedLimit = "SpeedLimit";
        public const string PriorityLane = "PriorityLane";
        public const string NoFlyZone = "NoFlyZone";
        public const string NewOrders = "NewOrders";
    }

    /// <summary>
    /// 路径规划策略标识（字符串契约）：与前端/存储保持一致。
    /// </summary>
    public static class RoutePlanTypes
    {
        public const string Fastest = "FASTEST";
        public const string Cheapest = "CHEAPEST";
        public const string Best = "BEST";
        public const string AirOnly = "AIR_ONLY";
    }

    /// <summary>
    /// Item 类别标识（字符串契约）。
    /// </summary>
    public static class ItemCategories
    {
        public const string Medical = "medical";
        public const string Venue = "venue";
        public const string Relief = "relief";
    }

    /// <summary>
    /// Item 状态标识（字符串契约）。
    /// </summary>
    public static class ItemStatuses
    {
        public const string Created = "created";
        public const string Assigned = "assigned";
        public const string InTransit = "in_transit";
        public const string Delivered = "delivered";
        public const string Cancelled = "cancelled";
    }

    /// <summary>
    /// 车辆状态标识（字符串契约）。
    /// </summary>
    public static class VehicleStatuses
    {
        public const string Idle = "idle";
        public const string ToPickup = "to_pickup";
        public const string Delivering = "delivering";
        public const string Stuck = "stuck";
        public const string Faulted = "faulted";
    }

    /// <summary>
    /// 路线目标节点类型（字符串契约）：用于标记路径终点是取货点还是送达点。
    /// </summary>
    public static class RouteTargetKinds
    {
        public const string Pickup = "pickup";
        public const string Dropoff = "dropoff";
    }
}
