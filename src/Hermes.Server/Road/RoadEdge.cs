namespace Hermes.Server.Road
{
    public readonly record struct RoadEdge(
        int To,
        double LengthMeters,
        double BaseSpeedKmph,
        double MidLng,
        double MidLat)
    {
        public double BaseTravelTimeSeconds
        {
            get => LengthMeters / Math.Max(0.1, BaseSpeedKmph * (1000.0 / 3600.0));
        }
    }
}
