namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// Item 状态事件（运行时内部模型）：用于生成时间线/KPI/解释性日志。
    /// </summary>
    public sealed record ItemStatusEventModel(
        int Id,
        int ItemId,
        long TsMs,
        string EventType,
        double Lng,
        double Lat,
        string? DetailJson);
}
