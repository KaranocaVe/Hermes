namespace Hermes.Server.Road
{
    public sealed record RoadGraphBuildStats(int Nodes, int Edges, int FeaturesUsed, int FeaturesSkipped, string SourcePath);

    public sealed record RoadGraphBuildResult(RoadGraph Graph, RoadGraphBuildStats Stats);
}
