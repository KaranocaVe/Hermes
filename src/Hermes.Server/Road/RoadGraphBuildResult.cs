namespace Hermes.Server.Road
{
    /// <summary>
    /// 路网构建统计信息（便于日志与 UI 展示）。
    /// </summary>
    public sealed record RoadGraphBuildStats(int Nodes, int Edges, int FeaturesUsed, int FeaturesSkipped, string SourcePath);

    /// <summary>
    /// 路网构建结果：包含图本体与构建统计。
    /// </summary>
    public sealed record RoadGraphBuildResult(RoadGraph Graph, RoadGraphBuildStats Stats);
}
