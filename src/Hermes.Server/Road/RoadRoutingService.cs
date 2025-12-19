using System.Collections.Concurrent;

namespace Hermes.Server.Road;

public sealed class RoadRoutingService
{
    private readonly RoadGraphStore _store;
    private readonly ConcurrentDictionary<RouteCacheKey, RouteResult> _baseRouteCache = new();
    private int? _cacheScenarioId;
    private readonly object _cacheGate = new();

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

        var scenarioId = _store.CurrentScenarioId;
        if (scenarioId is not null)
        {
            EnsureCacheScenarioLocked(scenarioId.Value);
        }

        // 只缓存“无任何激活事件”的基础最短路：避免事件期间返回过时路线（答辩稳定优先）。
        var hasActiveEffect = effects is not null && effects.Any(e => e.Active);

        if (!hasActiveEffect && scenarioId is not null)
        {
            var startNode = graph.FindNearestNode(start);
            var endNode = graph.FindNearestNode(end);
            if (startNode < 0 || endNode < 0)
            {
                return null;
            }

            var key = new RouteCacheKey(scenarioId.Value, startNode, endNode, planType);
            if (!_baseRouteCache.TryGetValue(key, out var baseRoute))
            {
                var baseRouter = new RoadRouter(graph);
                var snappedStart = graph.GetNode(startNode);
                var snappedEnd = graph.GetNode(endNode);
                baseRoute = baseRouter.TryRoute(snappedStart, snappedEnd, planType, effects: null, itemCategory: null);
                if (baseRoute is null)
                {
                    return null;
                }

                // 缓存的 route 只与“图 + planType + snapped endpoints”相关。
                baseRoute = baseRoute with { Points = baseRoute.Points.ToArray() };
                _baseRouteCache.TryAdd(key, baseRoute);
            }

            // 复用 snapped 路径，只替换首尾为真实起终点（车辆中途重算也能吃缓存，性能更稳）。
            var points = baseRoute.Points as GeoPoint[] ?? baseRoute.Points.ToArray();
            if (points.Length == 0)
            {
                return null;
            }

            var outPoints = new GeoPoint[points.Length];
            Array.Copy(points, outPoints, points.Length);
            outPoints[0] = start;
            outPoints[^1] = end;

            var totalMeters = 0.0;
            for (var i = 0; i < outPoints.Length - 1; i++)
            {
                totalMeters += GeoUtils.HaversineDistanceMeters(outPoints[i], outPoints[i + 1]);
            }

            // 时间在当前阶段只用于展示/调试：用一个稳定的近似（避免把“道路限速模型”绑定进调度）。
            var totalSeconds = totalMeters / Math.Max(0.1, 30 * (1000.0 / 3600.0));
            return new RouteResult(outPoints, totalMeters, totalSeconds);
        }

        var router = new RoadRouter(graph);
        return router.TryRoute(start, end, planType, effects, itemCategory);
    }

    private void EnsureCacheScenarioLocked(int scenarioId)
    {
        if (_cacheScenarioId == scenarioId)
        {
            return;
        }

        lock (_cacheGate)
        {
            if (_cacheScenarioId == scenarioId)
            {
                return;
            }

            _cacheScenarioId = scenarioId;
            _baseRouteCache.Clear();
        }
    }

    private readonly record struct RouteCacheKey(int ScenarioId, int StartNode, int EndNode, RoutePlanType PlanType);
}
