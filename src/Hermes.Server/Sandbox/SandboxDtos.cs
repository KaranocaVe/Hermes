namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// 沙盘实时快照（对前端）：包含车辆位置、激活路线、事件区域与 UI 事件。
    /// </summary>
    public sealed record SandboxSnapshotDto(
        long Seq,
        bool Running,
        long SimTimeMs,
        double TimeScale,
        IReadOnlyList<SandboxVehicleDto> Vehicles,
        IReadOnlyList<SandboxRouteDto> ActiveRoutes,
        IReadOnlyList<SandboxEventAreaDto> EventAreas,
        IReadOnlyList<SandboxUiEventDto> LatestEvents);

    /// <summary>沙盘车辆最小表示（用于地图实时渲染）。</summary>
    public sealed record SandboxVehicleDto(int Id, double Lng, double Lat, string Status, int? CurrentItemId);

    /// <summary>沙盘路线折线（通常对应一个 item）。</summary>
    public sealed record SandboxRouteDto(int ItemId, string PlanType, double[][] Polyline);

    /// <summary>事件影响区域（目前用 bbox 表示）。</summary>
    public sealed record SandboxEventAreaDto(int Id, string Name, bool Active, double[] Bbox);

    /// <summary>UI 事件：用于 HUD 提示、事件卡片等。</summary>
    public sealed record SandboxUiEventDto(long TsMs, string Kind, string Message, int? ItemId = null, int? VehicleId = null);

    /// <summary>路由参数设置（对前端）。</summary>
    public sealed record SandboxRoutingSettingsDto(int BestDistancePenaltySecondsPerKm);

    /// <summary>调度参数设置（对前端）。</summary>
    public sealed record SandboxDispatchSettingsDto(
        double MaxAirWeightKg,
        double AirOnlyMinDeclaredValue,
        double AirOnlyMinValueDensity);
}
