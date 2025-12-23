using System.Globalization;

namespace Hermes.Server.Road
{
    /// <summary>
    /// 地理计算工具：距离、插值、BBox/线段相交测试等（用于路网构建与事件区域判定）。
    /// </summary>
    public static class GeoUtils
    {
        // WGS84 mean earth radius.
        private const double EarthRadiusMeters = 6_371_000.0;

        /// <summary>
        /// 使用 Haversine 公式计算两点的大圆距离（单位：米）。
        /// </summary>
        public static double HaversineDistanceMeters(in GeoPoint a, in GeoPoint b)
        {
            double lat1 = DegreesToRadians(a.Lat);
            double lat2 = DegreesToRadians(b.Lat);
            double dLat = lat2 - lat1;
            double dLon = DegreesToRadians(b.Lng - a.Lng);

            double sinLat = Math.Sin(dLat * 0.5);
            double sinLon = Math.Sin(dLon * 0.5);
            double h = sinLat * sinLat + Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon;
            return 2.0 * EarthRadiusMeters * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
        }

        /// <summary>
        /// 对两点做线性插值（t 会被 clamp 到 [0,1]）。
        /// </summary>
        public static GeoPoint Lerp(in GeoPoint a, in GeoPoint b, double t)
        {
            double clamped = Math.Clamp(t, 0.0, 1.0);
            return new GeoPoint(a.Lng + (b.Lng - a.Lng) * clamped, a.Lat + (b.Lat - a.Lat) * clamped);
        }

        /// <summary>
        /// 判断 bbox 是否与给定矩形相交（bbox 约定为 [south, west, north, east]）。
        /// </summary>
        public static bool BboxIntersects(double[] bbox, double minLng, double minLat, double maxLng, double maxLat)
        {
            if (bbox.Length != 4)
            {
                throw new ArgumentException("bbox must be [south, west, north, east].", nameof(bbox));
            }

            double south = bbox[0];
            double west = bbox[1];
            double north = bbox[2];
            double east = bbox[3];
            return !(maxLat < south || minLat > north || maxLng < west || minLng > east);
        }

        /// <summary>
        /// 判断点是否在 bbox 内（含边界；bbox 约定为 [south, west, north, east]）。
        /// </summary>
        public static bool BboxContains(double[] bbox, double lng, double lat)
        {
            double south = bbox[0];
            double west = bbox[1];
            double north = bbox[2];
            double east = bbox[3];
            return lat >= south && lat <= north && lng >= west && lng <= east;
        }

        /// <summary>
        /// 判断线段是否与 bbox 相交（bbox 约定为 [south, west, north, east]）。
        /// </summary>
        public static bool SegmentIntersectsBbox(in GeoPoint a, in GeoPoint b, double[] bbox)
        {
            if (bbox.Length != 4)
            {
                throw new ArgumentException("bbox must be [south, west, north, east].", nameof(bbox));
            }

            double south = bbox[0];
            double west = bbox[1];
            double north = bbox[2];
            double east = bbox[3];

            if (BboxContains(bbox, a.Lng, a.Lat) || BboxContains(bbox, b.Lng, b.Lat))
            {
                return true;
            }

            double x0 = a.Lng;
            double y0 = a.Lat;
            double x1 = b.Lng;
            double y1 = b.Lat;
            double dx = x1 - x0;
            double dy = y1 - y0;

            if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
            {
                return false;
            }

            double t0 = 0.0;
            double t1 = 1.0;

            static bool Clip(double p, double q, ref double t0, ref double t1)
            {
                if (Math.Abs(p) < 1e-12)
                {
                    return q >= 0;
                }

                double r = q / p;
                if (p < 0)
                {
                    if (r > t1) return false;
                    if (r > t0) t0 = r;
                    return true;
                }

                if (r < t0) return false;
                if (r < t1) t1 = r;
                return true;
            }

            // Liang–Barsky clipping against rectangle [west,east] x [south,north].
            if (!Clip(-dx, x0 - west, ref t0, ref t1)) return false;
            if (!Clip(dx, east - x0, ref t0, ref t1)) return false;
            if (!Clip(-dy, y0 - south, ref t0, ref t1)) return false;
            if (!Clip(dy, north - y0, ref t0, ref t1)) return false;

            return t0 <= t1 && t1 >= 0 && t0 <= 1;
        }

        /// <summary>
        /// 判断折线是否与 bbox 相交（点数 &lt; 2 则返回 false）。
        /// </summary>
        public static bool PolylineIntersectsBbox(IReadOnlyList<GeoPoint> points, double[] bbox)
        {
            if (points.Count < 2)
            {
                return false;
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                if (SegmentIntersectsBbox(points[i], points[i + 1], bbox))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>将浮点数以不受区域设置影响的形式输出（用于生成稳定的文本/SQL）。</summary>
        public static string ToInvariant(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static double DegreesToRadians(double deg)
        {
            return deg * (Math.PI / 180.0);
        }
    }
}
