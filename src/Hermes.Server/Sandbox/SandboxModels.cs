using System.Text.Json;
using Hermes.Server.Domain;
using Hermes.Server.Road;

namespace Hermes.Server.Sandbox
{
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

    public sealed record NodeModel(int Id, string Name, string Kind, GeoPoint Position, bool Enabled, string? MetaJson);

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

    public sealed class VehicleRouteProgress
    {
        public required int ItemId { get; init; }
        public required GeoPoint[] Points { get; init; }
        public required int TargetNodeId { get; init; }
        public required string TargetKind { get; init; } // "pickup" | "dropoff"
        public int SegmentIndex { get; set; }
        public double SegmentOffsetMeters { get; set; }

        public GeoPoint Destination
        {
            get => Points.Length == 0 ? default : Points[^1];
        }
    }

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

        public bool IsRoadEffect
        {
            get => EventType is NetworkEventTypes.RoadClosure or NetworkEventTypes.SpeedLimit or NetworkEventTypes.PriorityLane;
        }

        public bool IsDroneEffect
        {
            get => EventType is NetworkEventTypes.NoFlyZone;
        }
    }
}
