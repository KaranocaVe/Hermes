namespace Hermes.Server.Road;

/// <summary>粗粒度网格索引：用于“点 → 最近路网节点”的快速吸附。</summary>
public sealed class RoadGridIndex
{
    private readonly Dictionary<long, int[]> _cells;
    private readonly double _cellSizeDeg;

    private RoadGridIndex(Dictionary<long, int[]> cells, double cellSizeDeg)
    {
        _cells = cells;
        _cellSizeDeg = cellSizeDeg;
    }

    public static RoadGridIndex Build(IReadOnlyList<GeoPoint> nodes, double cellSizeDeg = 0.002)
    {
        if (cellSizeDeg <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSizeDeg));
        }

        var tmp = new Dictionary<long, List<int>>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var key = CellKey(nodes[i], cellSizeDeg);
            if (!tmp.TryGetValue(key, out var list))
            {
                list = new List<int>();
                tmp[key] = list;
            }
            list.Add(i);
        }

        var cells = tmp.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
        return new RoadGridIndex(cells, cellSizeDeg);
    }

    public int FindNearestNode(IReadOnlyList<GeoPoint> nodes, in GeoPoint point, double maxSearchRadiusMeters)
    {
        if (nodes.Count == 0)
        {
            return -1;
        }

        // 经验值：1 deg 纬度约 111km；这里转一个很粗的半径到 cell ring。
        var approxMetersPerDeg = 111_000.0;
        var maxRadiusDeg = maxSearchRadiusMeters / approxMetersPerDeg;
        var maxRing = (int)Math.Ceiling(maxRadiusDeg / _cellSizeDeg);

        var (cx, cy) = CellXY(point, _cellSizeDeg);
        var bestId = -1;
        var bestDist = double.PositiveInfinity;

        for (var ring = 0; ring <= maxRing; ring++)
        {
            var foundAny = false;
            for (var dx = -ring; dx <= ring; dx++)
            {
                for (var dy = -ring; dy <= ring; dy++)
                {
                    if (ring != 0 && Math.Abs(dx) != ring && Math.Abs(dy) != ring)
                    {
                        continue;
                    }

                    var key = Pack(cx + dx, cy + dy);
                    if (!_cells.TryGetValue(key, out var ids))
                    {
                        continue;
                    }

                    foundAny = true;
                    foreach (var id in ids)
                    {
                        var d = GeoUtils.HaversineDistanceMeters(point, nodes[id]);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestId = id;
                        }
                    }
                }
            }

            // 如果这一圈已经找到了候选，并且最佳距离足够小，提前结束。
            if (foundAny && bestDist <= ring * _cellSizeDeg * approxMetersPerDeg)
            {
                break;
            }
        }

        return bestDist <= maxSearchRadiusMeters ? bestId : -1;
    }

    private static long CellKey(in GeoPoint p, double cellSizeDeg)
    {
        var (x, y) = CellXY(p, cellSizeDeg);
        return Pack(x, y);
    }

    private static (int x, int y) CellXY(in GeoPoint p, double cellSizeDeg)
    {
        var x = (int)Math.Floor(p.Lng / cellSizeDeg);
        var y = (int)Math.Floor(p.Lat / cellSizeDeg);
        return (x, y);
    }

    private static long Pack(int x, int y) => ((long)x << 32) | (uint)y;
}

