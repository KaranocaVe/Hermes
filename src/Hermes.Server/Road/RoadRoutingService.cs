using System.Collections.Concurrent;

namespace Hermes.Server.Road
{
    /// <summary>
    /// 路由服务门面：基于 <see cref="RoadGraphStore"/> 提供按策略的路径规划，并对“基础最短路”做缓存。
    /// <para/>
    /// 设计目标：优先保证答辩演示的稳定性与可复现性（事件生效时不复用缓存，避免返回过时路线）。
    /// </summary>
    public sealed class RoadRoutingService
    {
        private readonly RoadGraphStore _store;
        private readonly ConcurrentDictionary<RouteCacheKey, RouteResult> _baseRouteCache = new();
        private int? _cacheScenarioId;
        private readonly object _cacheGate = new();
        private int _bestDistancePenaltySecondsPerKm = 30;

        public RoadRoutingService(RoadGraphStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>当前是否已加载路网。</summary>
        public bool IsReady
        {
            get => _store.CurrentGraph is not null;
        }

        /// <summary>
        /// BEST 策略的“距离惩罚”参数：每公里增加的秒数（越大越倾向走更短距离）。
        /// </summary>
        public int BestDistancePenaltySecondsPerKm
        {
            get => _bestDistancePenaltySecondsPerKm;
        }

        /// <summary>更新 BEST 策略的距离惩罚，并清空缓存。</summary>
        public void SetBestDistancePenaltySecondsPerKm(int secondsPerKm)
        {
            if (secondsPerKm < 0 || secondsPerKm > 300)
            {
                throw new ArgumentOutOfRangeException(nameof(secondsPerKm), "BEST 距离惩罚范围应为 0–300 秒/公里。");
            }

            lock (_cacheGate)
            {
                _bestDistancePenaltySecondsPerKm = secondsPerKm;
                _baseRouteCache.Clear();
            }
        }

        /// <summary>
        /// 尝试计算从 <paramref name="start"/> 到 <paramref name="end"/> 的路线；失败返回 null。
        /// <para/>
        /// 当 <paramref name="effects"/> 无激活事件时，会尝试复用缓存的“基础最短路”。
        /// </summary>
        public RouteResult? TryRoute(in GeoPoint start, in GeoPoint end, RoutePlanType planType, IReadOnlyList<RoadAreaEffect>? effects = null, string? itemCategory = null)
        {
            if (planType == RoutePlanType.AirOnly)
            {
                return null;
            }

            int bestSecondsPerKm = _bestDistancePenaltySecondsPerKm;
            RoadGraph? graph = _store.CurrentGraph;
            if (graph is null)
            {
                return null;
            }

            int? scenarioId = _store.CurrentScenarioId;
            if (scenarioId is not null)
            {
                EnsureCacheScenarioLocked(scenarioId.Value);
            }

            // 只缓存“无任何激活事件”的基础最短路：避免事件期间返回过时路线（答辩稳定优先）。
            bool hasActiveEffect = effects is not null && effects.Any(e => e.Active);

            if (!hasActiveEffect && scenarioId is not null)
            {
                int startNode = graph.FindNearestNode(start);
                int endNode = graph.FindNearestNode(end);
                if (startNode < 0 || endNode < 0)
                {
                    return null;
                }

                RouteCacheKey key = new(scenarioId.Value, startNode, endNode, planType, planType == RoutePlanType.Best ? bestSecondsPerKm : 0);
                if (!_baseRouteCache.TryGetValue(key, out RouteResult? baseRoute))
                {
                    RoadRouter baseRouter = new(graph, bestSecondsPerKm);
                    GeoPoint snappedStart = graph.GetNode(startNode);
                    GeoPoint snappedEnd = graph.GetNode(endNode);
                    baseRoute = baseRouter.TryRoute(snappedStart, snappedEnd, planType, null, null);
                    if (baseRoute is null)
                    {
                        return null;
                    }

                    // 缓存的 route 只与“图 + planType + snapped endpoints”相关。
                    baseRoute = baseRoute with
                    {
                        Points = baseRoute.Points.ToArray()
                    };
                    _baseRouteCache.TryAdd(key, baseRoute);
                }

                // 复用 snapped 路径，只替换首尾为真实起终点（车辆中途重算也能吃缓存，性能更稳）。
                GeoPoint[] points = baseRoute.Points as GeoPoint[] ?? baseRoute.Points.ToArray();
                if (points.Length == 0)
                {
                    return null;
                }

                GeoPoint[] outPoints = new GeoPoint[points.Length];
                Array.Copy(points, outPoints, points.Length);
                outPoints[0] = start;
                outPoints[^1] = end;

                double totalMeters = 0.0;
                for (int i = 0; i < outPoints.Length - 1; i++)
                {
                    totalMeters += GeoUtils.HaversineDistanceMeters(outPoints[i], outPoints[i + 1]);
                }

                // 时间在当前阶段只用于展示/调试：用一个稳定的近似（避免把“道路限速模型”绑定进调度）。
                double totalSeconds = totalMeters / Math.Max(0.1, 30 * (1000.0 / 3600.0));
                return new RouteResult(outPoints, totalMeters, totalSeconds);
            }

            RoadRouter router = new(graph, bestSecondsPerKm);
            return router.TryRoute(start, end, planType, effects, itemCategory);
        }

        /// <summary>
        /// 把任意点吸附到最近的路网节点（用于“地图任意点击算路”等交互）。
        /// </summary>
        public bool TrySnapToRoad(in GeoPoint point, double maxSearchRadiusMeters, out GeoPoint snappedPoint, out double distanceMeters)
        {
            snappedPoint = default;
            distanceMeters = double.PositiveInfinity;

            if (!double.IsFinite(maxSearchRadiusMeters) || maxSearchRadiusMeters <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxSearchRadiusMeters), "吸附半径必须为正数。");
            }

            RoadGraph? graph = _store.CurrentGraph;
            if (graph is null)
            {
                return false;
            }

            int nodeId = graph.FindNearestNode(point, maxSearchRadiusMeters);
            if (nodeId < 0)
            {
                return false;
            }

            snappedPoint = graph.GetNode(nodeId);
            distanceMeters = GeoUtils.HaversineDistanceMeters(point, snappedPoint);
            return true;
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

        private readonly record struct RouteCacheKey(int ScenarioId, int StartNode, int EndNode, RoutePlanType PlanType, int BestDistancePenaltySecondsPerKm);
    }
}
