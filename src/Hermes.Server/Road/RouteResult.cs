namespace Hermes.Server.Road
{
    public sealed record RouteResult(IReadOnlyList<GeoPoint> Points, double TotalLengthMeters, double TotalTimeSeconds);
}
