namespace Hermes.Server.Domain
{
    // 全仓共享的“字符串契约”常量：
// - 对外协议仍用字符串（便于前后端 JSON/SQL 直接对齐）
// - 代码内部尽量不写魔法字符串，统一从这里引用，减少拼写错误与口径漂移
    public static class NetworkEventTypes
    {
        public const string RoadClosure = "RoadClosure";
        public const string SpeedLimit = "SpeedLimit";
        public const string PriorityLane = "PriorityLane";
        public const string NoFlyZone = "NoFlyZone";
        public const string NewOrders = "NewOrders";
    }

    public static class RoutePlanTypes
    {
        public const string Fastest = "FASTEST";
        public const string Cheapest = "CHEAPEST";
        public const string Best = "BEST";
        public const string AirOnly = "AIR_ONLY";
    }

    public static class ItemCategories
    {
        public const string Medical = "medical";
        public const string Venue = "venue";
        public const string Relief = "relief";
    }

    public static class ItemStatuses
    {
        public const string Created = "created";
        public const string Assigned = "assigned";
        public const string InTransit = "in_transit";
        public const string Delivered = "delivered";
        public const string Cancelled = "cancelled";
    }

    public static class VehicleStatuses
    {
        public const string Idle = "idle";
        public const string ToPickup = "to_pickup";
        public const string Delivering = "delivering";
        public const string Stuck = "stuck";
        public const string Faulted = "faulted";
    }

    public static class RouteTargetKinds
    {
        public const string Pickup = "pickup";
        public const string Dropoff = "dropoff";
    }
}
