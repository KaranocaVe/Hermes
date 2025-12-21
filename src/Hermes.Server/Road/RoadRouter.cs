using System.Buffers;
using System.Text.Json;
using Hermes.Server.Domain;

namespace Hermes.Server.Road
{
    /// <summary>
    /// 基于 <see cref="RoadGraph"/> 的算路器（Dijkstra），支持：
    /// <list type="bullet">
    /// <item><description>路线策略：<see cref="RoutePlanType.Fastest"/> / <see cref="RoutePlanType.Cheapest"/> / <see cref="RoutePlanType.Best"/>。</description></item>
    /// <item><description>事件叠加：封路/限速/应急通道等对边权/可用性的动态影响（按 bbox 命中）。</description></item>
    /// <item><description>低分配：使用 <see cref="ArrayPool{T}"/> 复用 dist/prev 数组，避免高频重算导致 GC 抖动。</description></item>
    /// </list>
    /// </summary>
    public sealed class RoadRouter
    {
        private readonly RoadGraph _graph;
        private readonly double _bestCostSecondsPerMeter;

        public RoadRouter(RoadGraph graph, int bestDistancePenaltySecondsPerKm = 30)
        {
            _graph = graph ?? throw new ArgumentNullException(nameof(graph));
            // BEST = 时间 + 距离惩罚；这里把“每公里惩罚秒数”换算成“每米惩罚秒数”，便于直接参与边权计算。
            _bestCostSecondsPerMeter = Math.Max(0.0, bestDistancePenaltySecondsPerKm) / 1000.0;
        }

        public RouteResult? TryRoute(in GeoPoint start, in GeoPoint end, RoutePlanType planType, IReadOnlyList<RoadAreaEffect>? effects = null, string? itemCategory = null)
        {
            int startNode = _graph.FindNearestNode(start);
            int endNode = _graph.FindNearestNode(end);
            if (startNode < 0 || endNode < 0)
            {
                return null;
            }

            int nodeCount = _graph.NodeCount;
            double[] dist = ArrayPool<double>.Shared.Rent(nodeCount);
            int[] prev = ArrayPool<int>.Shared.Rent(nodeCount);
            try
            {
                dist.AsSpan(0, nodeCount).Fill(double.PositiveInfinity);
                prev.AsSpan(0, nodeCount).Fill(-1);
                dist[startNode] = 0;

                PriorityQueue<int, double> pq = new();
                pq.Enqueue(startNode, 0);

                while (pq.TryDequeue(out int node, out double d))
                {
                    if (d > dist[node])
                    {
                        continue;
                    }

                    if (node == endNode)
                    {
                        break;
                    }

                    foreach (RoadEdge edge in _graph.GetOutgoingEdges(node))
                    {
                        if (!IsEdgeAllowed(edge, effects, itemCategory))
                        {
                            continue;
                        }

                        double w = GetEdgeWeight(edge, planType, effects, itemCategory, _bestCostSecondsPerMeter);
                        if (!double.IsFinite(w))
                        {
                            continue;
                        }

                        double alt = d + w;
                        if (alt < dist[edge.To])
                        {
                            dist[edge.To] = alt;
                            prev[edge.To] = node;
                            pq.Enqueue(edge.To, alt);
                        }
                    }
                }

                if (startNode != endNode && prev[endNode] == -1)
                {
                    return null;
                }

                List<int> path = new();
                int cur = endNode;
                path.Add(cur);
                while (cur != startNode && cur >= 0)
                {
                    cur = prev[cur];
                    if (cur < 0)
                    {
                        break;
                    }
                    path.Add(cur);
                }
                path.Reverse();

                List<GeoPoint> points = new(path.Count + 2);
                points.Add(start);
                foreach (int id in path)
                {
                    points.Add(_graph.GetNode(id));
                }
                points.Add(end);

                // 统计距离/时间：优先用 edge 的统计（更稳定），首尾吸附段用测地距离估算。
                double totalMeters = 0.0;
                double totalSeconds = 0.0;

                if (path.Count >= 2)
                {
                    // start -> first snapped node
                    double headMeters = GeoUtils.HaversineDistanceMeters(start, _graph.GetNode(path[0]));
                    totalMeters += headMeters;
                    totalSeconds += headMeters / 10.0;

                    for (int i = 0; i < path.Count - 1; i++)
                    {
                        int u = path[i];
                        int v = path[i + 1];
                        if (TryGetEdge(u, v, out RoadEdge edge))
                        {
                            totalMeters += edge.LengthMeters;
                            totalSeconds += edge.BaseTravelTimeSeconds * GetTimeFactor(edge, effects, itemCategory);
                        }
                        else
                        {
                            GeoPoint a = _graph.GetNode(u);
                            GeoPoint b = _graph.GetNode(v);
                            double dMeters = GeoUtils.HaversineDistanceMeters(a, b);
                            totalMeters += dMeters;
                            totalSeconds += dMeters / Math.Max(0.1, 30 * (1000.0 / 3600.0));
                        }
                    }

                    // last snapped node -> end
                    GeoPoint lastSnapped = _graph.GetNode(path[^1]);
                    double tailMeters = GeoUtils.HaversineDistanceMeters(lastSnapped, end);
                    totalMeters += tailMeters;
                    totalSeconds += tailMeters / 10.0;
                }
                else
                {
                    double d = GeoUtils.HaversineDistanceMeters(start, end);
                    totalMeters = d;
                    totalSeconds = d / Math.Max(0.1, 30 * (1000.0 / 3600.0));
                }

                return new RouteResult(points, totalMeters, totalSeconds);
            }
            finally
            {
                ArrayPool<double>.Shared.Return(dist);
                ArrayPool<int>.Shared.Return(prev);
            }
        }

        public static string ToRouteJson(RouteResult route)
        {
            double[][] polyline = route.Points.Select(p => new[]
            {
                p.Lng, p.Lat
            }).ToArray();
            return JsonSerializer.Serialize(new
            {
                polyline
            });
        }

        private static bool IsEdgeAllowed(in RoadEdge edge, IReadOnlyList<RoadAreaEffect>? effects, string? itemCategory)
        {
            if (effects is null)
            {
                return true;
            }

            foreach (RoadAreaEffect e in effects)
            {
                if (!e.Active)
                {
                    continue;
                }

                if (!GeoUtils.BboxContains(e.Bbox, edge.MidLng, edge.MidLat))
                {
                    continue;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.RoadClosure, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.NoFlyZone, StringComparison.OrdinalIgnoreCase))
                {
                    // NoFlyZone 对路网不生效（给无人机用）。
                    continue;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.PriorityLane, StringComparison.OrdinalIgnoreCase) && e.ForCategory is not null)
                {
                    // PriorityLane 只对特定类别生效（例如 medical）。
                    if (!string.Equals(itemCategory, e.ForCategory, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
            }

            return true;
        }

        private static double GetEdgeWeight(
            in RoadEdge edge,
            RoutePlanType planType,
            IReadOnlyList<RoadAreaEffect>? effects,
            string? itemCategory,
            double bestCostSecondsPerMeter)
        {
            if (planType == RoutePlanType.AirOnly)
            {
                return double.PositiveInfinity;
            }

            if (effects is null)
            {
                return planType switch
                {
                    RoutePlanType.Fastest => edge.BaseTravelTimeSeconds,
                    RoutePlanType.Cheapest => edge.LengthMeters,
                    RoutePlanType.Best => edge.BaseTravelTimeSeconds + edge.LengthMeters * bestCostSecondsPerMeter,
                    _ => edge.BaseTravelTimeSeconds
                };
            }

            double timeFactor = 1.0;
            double costFactor = 1.0;

            foreach (RoadAreaEffect e in effects)
            {
                if (!e.Active)
                {
                    continue;
                }

                if (!GeoUtils.BboxContains(e.Bbox, edge.MidLng, edge.MidLat))
                {
                    continue;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.RoadClosure, StringComparison.OrdinalIgnoreCase))
                {
                    return double.PositiveInfinity;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.SpeedLimit, StringComparison.OrdinalIgnoreCase))
                {
                    timeFactor *= Math.Max(0.1, e.TimeFactor);
                    continue;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.PriorityLane, StringComparison.OrdinalIgnoreCase))
                {
                    if (e.ForCategory is null || string.Equals(itemCategory, e.ForCategory, StringComparison.OrdinalIgnoreCase))
                    {
                        timeFactor *= Math.Max(0.1, e.TimeFactor);
                    }
                    continue;
                }

                // 其他事件：先不影响路网权重。
                costFactor *= Math.Max(0.1, e.CostFactor);
            }

            return planType switch
            {
                RoutePlanType.Fastest => edge.BaseTravelTimeSeconds * timeFactor,
                RoutePlanType.Cheapest => edge.LengthMeters * costFactor,
                RoutePlanType.Best => edge.BaseTravelTimeSeconds * timeFactor + edge.LengthMeters * bestCostSecondsPerMeter * costFactor,
                _ => edge.BaseTravelTimeSeconds * timeFactor
            };
        }

        private bool TryGetEdge(int from, int to, out RoadEdge edge)
        {
            foreach (RoadEdge e in _graph.GetOutgoingEdges(from))
            {
                if (e.To == to)
                {
                    edge = e;
                    return true;
                }
            }

            edge = default;
            return false;
        }

        private static double GetTimeFactor(in RoadEdge edge, IReadOnlyList<RoadAreaEffect>? effects, string? itemCategory)
        {
            if (effects is null)
            {
                return 1.0;
            }

            double timeFactor = 1.0;
            foreach (RoadAreaEffect e in effects)
            {
                if (!e.Active)
                {
                    continue;
                }

                if (!GeoUtils.BboxContains(e.Bbox, edge.MidLng, edge.MidLat))
                {
                    continue;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.SpeedLimit, StringComparison.OrdinalIgnoreCase))
                {
                    timeFactor *= Math.Max(0.1, e.TimeFactor);
                    continue;
                }

                if (string.Equals(e.EventType, NetworkEventTypes.PriorityLane, StringComparison.OrdinalIgnoreCase))
                {
                    if (e.ForCategory is null || string.Equals(itemCategory, e.ForCategory, StringComparison.OrdinalIgnoreCase))
                    {
                        timeFactor *= Math.Max(0.1, e.TimeFactor);
                    }
                }
            }

            return timeFactor;
        }
    }
}
