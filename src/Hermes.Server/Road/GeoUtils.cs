using System.Globalization;

namespace Hermes.Server.Road;

public static class GeoUtils
{
    // WGS84 mean earth radius.
    private const double EarthRadiusMeters = 6_371_000.0;

    public static double HaversineDistanceMeters(in GeoPoint a, in GeoPoint b)
    {
        var lat1 = DegreesToRadians(a.Lat);
        var lat2 = DegreesToRadians(b.Lat);
        var dLat = lat2 - lat1;
        var dLon = DegreesToRadians(b.Lng - a.Lng);

        var sinLat = Math.Sin(dLat * 0.5);
        var sinLon = Math.Sin(dLon * 0.5);
        var h = sinLat * sinLat + Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon;
        return 2.0 * EarthRadiusMeters * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
    }

    public static GeoPoint Lerp(in GeoPoint a, in GeoPoint b, double t)
    {
        var clamped = Math.Clamp(t, 0.0, 1.0);
        return new GeoPoint(a.Lng + (b.Lng - a.Lng) * clamped, a.Lat + (b.Lat - a.Lat) * clamped);
    }

    public static bool BboxIntersects(double[] bbox, double minLng, double minLat, double maxLng, double maxLat)
    {
        if (bbox.Length != 4)
        {
            throw new ArgumentException("bbox must be [south, west, north, east].", nameof(bbox));
        }

        var south = bbox[0];
        var west = bbox[1];
        var north = bbox[2];
        var east = bbox[3];
        return !(maxLat < south || minLat > north || maxLng < west || minLng > east);
    }

    public static bool BboxContains(double[] bbox, double lng, double lat)
    {
        var south = bbox[0];
        var west = bbox[1];
        var north = bbox[2];
        var east = bbox[3];
        return lat >= south && lat <= north && lng >= west && lng <= east;
    }

    public static bool SegmentIntersectsBbox(in GeoPoint a, in GeoPoint b, double[] bbox)
    {
        if (bbox.Length != 4)
        {
            throw new ArgumentException("bbox must be [south, west, north, east].", nameof(bbox));
        }

        var south = bbox[0];
        var west = bbox[1];
        var north = bbox[2];
        var east = bbox[3];

        if (BboxContains(bbox, a.Lng, a.Lat) || BboxContains(bbox, b.Lng, b.Lat))
        {
            return true;
        }

        var x0 = a.Lng;
        var y0 = a.Lat;
        var x1 = b.Lng;
        var y1 = b.Lat;
        var dx = x1 - x0;
        var dy = y1 - y0;

        if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12)
        {
            return false;
        }

        var t0 = 0.0;
        var t1 = 1.0;

        static bool Clip(double p, double q, ref double t0, ref double t1)
        {
            if (Math.Abs(p) < 1e-12)
            {
                return q >= 0;
            }

            var r = q / p;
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

    public static bool PolylineIntersectsBbox(IReadOnlyList<GeoPoint> points, double[] bbox)
    {
        if (points.Count < 2)
        {
            return false;
        }

        for (var i = 0; i < points.Count - 1; i++)
        {
            if (SegmentIntersectsBbox(points[i], points[i + 1], bbox))
            {
                return true;
            }
        }

        return false;
    }

    public static string ToInvariant(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static double DegreesToRadians(double deg) => deg * (Math.PI / 180.0);
}
