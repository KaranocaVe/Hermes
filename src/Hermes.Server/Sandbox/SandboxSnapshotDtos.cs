namespace Hermes.Server.Sandbox
{
    public sealed record SandboxSnapshotMetaDto(
        string Id,
        int ScenarioId,
        long SimTimeMs,
        long CreatedAtMs,
        string Name,
        string Kind);

    public sealed record SandboxSnapshotRecordDto(
        SandboxSnapshotMetaDto Meta,
        SandboxSnapshotDto Snapshot,
        IReadOnlyList<ItemDto> Items,
        IReadOnlyList<VehicleDto> Vehicles,
        IReadOnlyList<NetworkEventDto> NetworkEvents);
}
