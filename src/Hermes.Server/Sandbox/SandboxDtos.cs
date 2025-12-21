namespace Hermes.Server.Sandbox
{
    public sealed record SandboxSnapshotDto(
        long Seq,
        bool Running,
        long SimTimeMs,
        double TimeScale,
        IReadOnlyList<SandboxVehicleDto> Vehicles,
        IReadOnlyList<SandboxRouteDto> ActiveRoutes,
        IReadOnlyList<SandboxEventAreaDto> EventAreas,
        IReadOnlyList<SandboxUiEventDto> LatestEvents);

    public sealed record SandboxVehicleDto(int Id, double Lng, double Lat, string Status, int? CurrentItemId);

    public sealed record SandboxRouteDto(int ItemId, string PlanType, double[][] Polyline);

    public sealed record SandboxEventAreaDto(int Id, string Name, bool Active, double[] Bbox);

    public sealed record SandboxUiEventDto(long TsMs, string Kind, string Message, int? ItemId = null, int? VehicleId = null);

    public sealed record SandboxRoutingSettingsDto(int BestDistancePenaltySecondsPerKm);

    public sealed record SandboxDispatchSettingsDto(
        double MaxAirWeightKg,
        double AirOnlyMinDeclaredValue,
        double AirOnlyMinValueDensity);
}
