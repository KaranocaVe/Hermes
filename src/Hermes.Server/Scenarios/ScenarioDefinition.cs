namespace Hermes.Server.Scenarios
{
    /// <summary>
    /// 场景定义：用于初始化沙盘（路网 + 节点/车辆/item/事件种子数据）。
    /// </summary>
    public sealed record ScenarioDefinition(
        int Id,
        string Name,
        string Description,
        double[] Bbox,
        long BaseTimeMs,
        string RoadGeoJsonPath,
        IReadOnlyList<NodeSeed> Nodes,
        IReadOnlyList<VehicleSeed> Vehicles,
        IReadOnlyList<ItemSeed> Items,
        IReadOnlyList<NetworkEventSeed> NetworkEvents);

    /// <summary>节点种子数据（用于初始化节点表与运行时状态）。</summary>
    public sealed record NodeSeed(
        int Id,
        string Name,
        string Kind,
        double Lng,
        double Lat,
        bool Enabled,
        string? MetaJson);

    /// <summary>车辆种子数据（用于初始化车辆表与运行时状态）。</summary>
    public sealed record VehicleSeed(
        int Id,
        string Name,
        string VehicleType,
        string Status,
        double Lng,
        double Lat,
        double SpeedKmph,
        double PayloadKg,
        int? CurrentItemId,
        bool Enabled);

    /// <summary>Item 种子数据（用于初始化订单/物资表与运行时状态）。</summary>
    public sealed record ItemSeed(
        int Id,
        string Title,
        string Category,
        int FromNodeId,
        int ToNodeId,
        bool AllowAir,
        long DeadlineAtMs,
        double WeightKg,
        double DeclaredValue,
        double Priority,
        string PlanType,
        string Status,
        int? AssignedVehicleId,
        string? RouteJson);

    /// <summary>网络事件种子数据（用于初始化事件表与运行时状态）。</summary>
    public sealed record NetworkEventSeed(
        int Id,
        string Name,
        string EventType,
        string ScopeJson,
        string ParamsJson,
        bool Active);
}
