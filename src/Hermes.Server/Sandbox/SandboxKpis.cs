namespace Hermes.Server.Sandbox
{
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
