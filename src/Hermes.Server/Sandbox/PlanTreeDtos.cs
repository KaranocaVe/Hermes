namespace Hermes.Server.Sandbox
{
    /// <summary>方案分类树：PlanType -> Bucket -> Items。</summary>
    public sealed record PlanTreeDto(
        int ScenarioId,
        long SimTimeMs,
        IReadOnlyList<PlanTreePlanNodeDto> Plans);

    public sealed record PlanTreePlanNodeDto(
        string PlanType,
        int TotalCount,
        IReadOnlyList<PlanTreeBucketNodeDto> Buckets);

    public sealed record PlanTreeBucketNodeDto(
        string BucketId,
        string Label,
        int Count,
        IReadOnlyList<PlanTreeItemNodeDto> Items);

    public sealed record PlanTreeItemNodeDto(
        int Id,
        string Title,
        string Status,
        string Category,
        double Priority,
        long DeadlineAtMs,
        int? AssignedVehicleId);
}
