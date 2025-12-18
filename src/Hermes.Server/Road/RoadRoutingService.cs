namespace Hermes.Server.Road;

public sealed class RoadRoutingService
{
    private readonly RoadGraphStore _store;

    public RoadRoutingService(RoadGraphStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public bool IsReady => _store.CurrentGraph is not null;

    public RouteResult? TryRoute(in GeoPoint start, in GeoPoint end, RoutePlanType planType, IReadOnlyList<RoadAreaEffect>? effects = null, string? itemCategory = null)
    {
        var graph = _store.CurrentGraph;
        if (graph is null)
        {
            return null;
        }

        var router = new RoadRouter(graph);
        return router.TryRoute(start, end, planType, effects, itemCategory);
    }
}

