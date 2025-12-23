namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// 沙盘 KPI 聚合结果：用于 HUD 展示与答辩解释（尽量保持字段稳定）。
    /// </summary>
    public sealed record SandboxKpiDto(
        int ScenarioId,
        bool Running,
        long SimTimeMs,
        double TimeScale,
        int ItemsTotal,
        int ItemsCreated,
        int ItemsAssigned,
        int ItemsInTransit,
        int ItemsDelivered,
        int ItemsCancelled,
        int ItemsOverdue,
        int ItemsStuck,
        int DeliveredOnTime,
        int DeliveredLate,
        int RerouteCount,
        int ActiveEventCount,
        int VehiclesTotal,
        int VehiclesIdle,
        int VehiclesBusy,
        int VehiclesStuck,
        int VehiclesFaulted);
}
