namespace Hermes.Server.Road
{
    /// <summary>
    /// “无人机/空中”算路：默认直线飞行；遇到 NoFlyZone（bbox）时尝试绕行矩形角点。
    /// <para>目标：可演示、可复现，先不追求最优几何算法。</para>
    /// </summary>
    public sealed class AirRouter
    {
        public RouteResult? TryRoute(in GeoPoint start, in GeoPoint end, IReadOnlyList<double[]>? noFlyBboxes, double speedKmph, double detourMarginDeg = 0.0002)
        {
            double[][] bboxes = noFlyBboxes is null ? Array.Empty<double[]>() : noFlyBboxes.Where(b => b is { Length: 4 }).ToArray();

            foreach (double[] bbox in bboxes)
            {
                if (GeoUtils.BboxContains(bbox, start.Lng, start.Lat) || GeoUtils.BboxContains(bbox, end.Lng, end.Lat))
                {
                    return null;
                }
            }

            List<GeoPoint> points = new()
            {
                start,
                end
            };

            for (int iter = 0; iter < 6; iter++)
            {
                if (!TryFindFirstIntersecting(points, bboxes, out int segIndex, out double[] bbox))
                {
                    return Build(points, speedKmph);
                }

                GeoPoint a = points[segIndex];
                GeoPoint b = points[segIndex + 1];
                GeoPoint? waypoint = FindBestWaypoint(a, b, bboxes, bbox, detourMarginDeg);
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
            for (int i = 0; i < points.Count - 1; i++)
            {
                GeoPoint a = points[i];
                GeoPoint b = points[i + 1];
                foreach (double[] z in bboxes)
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
            double south = bbox[0];
            double west = bbox[1];
            double north = bbox[2];
            double east = bbox[3];

            GeoPoint[] candidates = new[]
            {
                new GeoPoint(west - marginDeg, south - marginDeg), new GeoPoint(west - marginDeg, north + marginDeg), new GeoPoint(east + marginDeg, south - marginDeg), new GeoPoint(east + marginDeg, north + marginDeg)
            };

            GeoPoint? best = null;
            double bestLen = double.PositiveInfinity;

            foreach (GeoPoint c in candidates)
            {
                if (allBboxes.Any(z => GeoUtils.BboxContains(z, c.Lng, c.Lat)))
                {
                    continue;
                }

                if (AnyIntersectsAllZones(a, c, allBboxes) || AnyIntersectsAllZones(c, b, allBboxes))
                {
                    continue;
                }

                double len = GeoUtils.HaversineDistanceMeters(a, c) + GeoUtils.HaversineDistanceMeters(c, b);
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
            foreach (double[] z in bboxes)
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
            double totalMeters = 0.0;
            for (int i = 0; i < points.Count - 1; i++)
            {
                totalMeters += GeoUtils.HaversineDistanceMeters(points[i], points[i + 1]);
            }

            double speedMps = Math.Max(0.1, speedKmph * (1000.0 / 3600.0));
            double totalSeconds = totalMeters / speedMps;
            return new RouteResult(points.ToArray(), totalMeters, totalSeconds);
        }
    }
}
