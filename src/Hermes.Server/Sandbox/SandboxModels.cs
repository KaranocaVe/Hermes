using System.Text.Json;
using Hermes.Server.Domain;
using Hermes.Server.Road;

namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// 沙盘运行时的内存态状态树（所有读写均应受 <c>SandboxRuntime</c> 的 gate 保护）。
    /// </summary>
    public sealed class SandboxState
    {
        public required int ScenarioId { get; init; }

        public required long SimTimeMs { get; set; }

        public required double TimeScale { get; set; }

        public required bool Running { get; set; }

        public required Dictionary<int, NodeModel> NodesById { get; init; }

        public required Dictionary<int, VehicleModel> VehiclesById { get; init; }

        public required Dictionary<int, ItemModel> ItemsById { get; init; }

        public required Dictionary<int, NetworkEventModel> NetworkEventsById { get; init; }

        public required List<SandboxUiEventDto> LatestEvents { get; init; }

        public required List<ItemStatusEventModel> ItemStatusEvents { get; init; }

        public int NextItemId { get; set; }

        public int NextItemStatusEventId { get; set; }
    }

    /// <summary>节点（站点/仓/医院等）的运行时模型。</summary>
    public sealed record NodeModel(int Id, string Name, string Kind, GeoPoint Position, bool Enabled, string? MetaJson);

    /// <summary>车辆运行时模型（位置、状态与当前任务等）。</summary>
    public sealed class VehicleModel
    {
        public required int Id { get; init; }
        public required string Name { get; init; }
        public required string VehicleType { get; init; }
        public required double SpeedKmph { get; set; }
        public required double PayloadKg { get; init; }
        public required bool Enabled { get; init; }

        public required string Status { get; set; }
        public required GeoPoint Position { get; set; }
        public int? CurrentItemId { get; set; }
        public VehicleRouteProgress? RouteProgress { get; set; }

        public long LastPersistedAtMs { get; set; }
    }

    /// <summary>车辆沿路线推进的进度（用于 tick 中更新位置）。</summary>
    public sealed class VehicleRouteProgress
    {
        public required int ItemId { get; init; }
        public required GeoPoint[] Points { get; init; }
        public required int TargetNodeId { get; init; }
        public required string TargetKind { get; init; } // "pickup" | "dropoff"
        public int SegmentIndex { get; set; }
        public double SegmentOffsetMeters { get; set; }

        /// <summary>路线终点（points 为空则返回 default）。</summary>
        public GeoPoint Destination
        {
            get => Points.Length == 0 ? default : Points[^1];
        }
    }

    /// <summary>Item（订单/物资）运行时模型。</summary>
    public sealed class ItemModel
    {
        public required int Id { get; init; }
        public required string Title { get; set; }
        public required string Category { get; init; }
        public required int FromNodeId { get; init; }
        public required int ToNodeId { get; init; }
        public required bool AllowAir { get; init; }
        public required long DeadlineAtMs { get; set; }
        public required double WeightKg { get; init; }
        public required double DeclaredValue { get; init; }
        public required double Priority { get; set; }
        public required string PlanType { get; set; }
        public required string Status { get; set; }
        public int? AssignedVehicleId { get; set; }
        public GeoPoint[]? RoutePoints { get; set; }
    }

    /// <summary>网络事件运行时模型（含作用范围、参数与生效状态）。</summary>
    public sealed class NetworkEventModel
    {
        public required int Id { get; init; }
        public required string Name { get; init; }
        public required string EventType { get; init; }
        public required JsonElement Scope { get; init; }
        public required JsonElement Params { get; init; }
        public required bool Active { get; set; }
        public long? StartTsMs { get; set; }
        public long? EndTsMs { get; set; }

        public double[]? Bbox { get; init; }
        public double TimeFactor { get; init; }
        public double CostFactor { get; init; }
        public string? ForCategory { get; init; }

        /// <summary>是否为“道路类”影响（封路/限速/优先道）。</summary>
        public bool IsRoadEffect
        {
            get => EventType is NetworkEventTypes.RoadClosure or NetworkEventTypes.SpeedLimit or NetworkEventTypes.PriorityLane;
        }

        /// <summary>是否为“无人机类”影响（如禁飞区）。</summary>
        public bool IsDroneEffect
        {
            get => EventType is NetworkEventTypes.NoFlyZone;
        }
    }
}
