namespace Hermes.Server.Road;

/// <summary>
/// “无人机/空中”算路：默认直线飞行；遇到 NoFlyZone（bbox）时尝试绕行矩形角点。
/// <para>目标：可演示、可复现，先不追求最优几何算法。</para>
/// </summary>
public sealed class AirRouter
{
    public RouteResult? TryRoute(in GeoPoint start, in GeoPoint end, IReadOnlyList<double[]>? noFlyBboxes, double speedKmph, double detourMarginDeg = 0.0002)
    {
        var bboxes = noFlyBboxes is null ? Array.Empty<double[]>() : noFlyBboxes.Where(b => b is { Length: 4 }).ToArray();

        foreach (var bbox in bboxes)
        {
            if (GeoUtils.BboxContains(bbox, start.Lng, start.Lat) || GeoUtils.BboxContains(bbox, end.Lng, end.Lat))
            {
                return null;
            }
        }

        var points = new List<GeoPoint> { start, end };

        for (var iter = 0; iter < 6; iter++)
        {
            if (!TryFindFirstIntersecting(points, bboxes, out var segIndex, out var bbox))
            {
                return Build(points, speedKmph);
            }

            var a = points[segIndex];
            var b = points[segIndex + 1];
            var waypoint = FindBestWaypoint(a, b, bboxes, bbox, detourMarginDeg);
            if (waypoint is null)
            {
                return null;
            }

            points.Insert(segIndex + 1, waypoint.Value);
        }

        return null;
    }

    private static bool TryFindFirstIntersecting(IReadOnlyList<GeoPoint> points, IReadOnlyList<double[]> bboxes, out int segIndex, out double[] bbox)
    {
        for (var i = 0; i < points.Count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            foreach (var z in bboxes)
            {
                if (GeoUtils.SegmentIntersectsBbox(a, b, z))
                {
                    segIndex = i;
                    bbox = z;
                    return true;
                }
            }
        }

        segIndex = -1;
        bbox = Array.Empty<double>();
        return false;
    }

    private static GeoPoint? FindBestWaypoint(in GeoPoint a, in GeoPoint b, IReadOnlyList<double[]> allBboxes, double[] bbox, double marginDeg)
    {
        var south = bbox[0];
        var west = bbox[1];
        var north = bbox[2];
        var east = bbox[3];

        var candidates = new[]
        {
            new GeoPoint(west - marginDeg, south - marginDeg),
            new GeoPoint(west - marginDeg, north + marginDeg),
            new GeoPoint(east + marginDeg, south - marginDeg),
            new GeoPoint(east + marginDeg, north + marginDeg),
        };

        GeoPoint? best = null;
        var bestLen = double.PositiveInfinity;

        foreach (var c in candidates)
        {
            if (allBboxes.Any(z => GeoUtils.BboxContains(z, c.Lng, c.Lat)))
            {
                continue;
            }

            if (AnyIntersectsAllZones(a, c, allBboxes) || AnyIntersectsAllZones(c, b, allBboxes))
            {
                continue;
            }

            var len = GeoUtils.HaversineDistanceMeters(a, c) + GeoUtils.HaversineDistanceMeters(c, b);
            if (len < bestLen)
            {
                bestLen = len;
                best = c;
            }
        }

        return best;
    }

    private static bool AnyIntersectsAllZones(in GeoPoint a, in GeoPoint b, IReadOnlyList<double[]> bboxes)
    {
        foreach (var z in bboxes)
        {
            if (GeoUtils.SegmentIntersectsBbox(a, b, z))
            {
                return true;
            }
        }

        return false;
    }

    private static RouteResult Build(IReadOnlyList<GeoPoint> points, double speedKmph)
    {
        var totalMeters = 0.0;
        for (var i = 0; i < points.Count - 1; i++)
        {
            totalMeters += GeoUtils.HaversineDistanceMeters(points[i], points[i + 1]);
        }

        var speedMps = Math.Max(0.1, speedKmph * (1000.0 / 3600.0));
        var totalSeconds = totalMeters / speedMps;
        return new RouteResult(points.ToArray(), totalMeters, totalSeconds);
    }
}
