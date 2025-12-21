namespace Hermes.Server.Sandbox
{
    public sealed record ItemStatusEventModel(
        int Id,
        int ItemId,
        long TsMs,
        string EventType,
        double Lng,
        double Lat,
        string? DetailJson);
}
