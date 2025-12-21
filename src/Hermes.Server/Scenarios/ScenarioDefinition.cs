namespace Hermes.Server.Scenarios
{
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

    public sealed record NodeSeed(
        int Id,
        string Name,
        string Kind,
        double Lng,
        double Lat,
        bool Enabled,
        string? MetaJson);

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

    public sealed record NetworkEventSeed(
        int Id,
        string Name,
        string EventType,
        string ScopeJson,
        string ParamsJson,
        bool Active);
}
