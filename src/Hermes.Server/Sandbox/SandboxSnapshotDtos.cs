namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// 快照元信息：用于列表展示与检索（不含实际快照内容）。
    /// </summary>
    public sealed record SandboxSnapshotMetaDto(
        string Id,
        int ScenarioId,
        long SimTimeMs,
        long CreatedAtMs,
        string Name,
        string Kind);

    /// <summary>
    /// 快照记录：包含元信息 + 快照内容 + 关键实体集合（用于恢复与复现）。
    /// </summary>
    public sealed record SandboxSnapshotRecordDto(
        SandboxSnapshotMetaDto Meta,
        SandboxSnapshotDto Snapshot,
        IReadOnlyList<ItemDto> Items,
        IReadOnlyList<VehicleDto> Vehicles,
        IReadOnlyList<NetworkEventDto> NetworkEvents);
}
