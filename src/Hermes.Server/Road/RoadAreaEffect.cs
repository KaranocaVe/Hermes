namespace Hermes.Server.Road
{
    public sealed record RoadAreaEffect(
        int Id,
        string Name,
        string EventType,
        double[] Bbox,
        bool Active,
        double TimeFactor,
        double CostFactor,
        string? ForCategory);
}
