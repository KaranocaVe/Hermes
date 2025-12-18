using System.Text.Json;

namespace Hermes.Server.Road;

public sealed class RoadGraphBuilder
{
    // 1e-5 deg ≈ 1.1m（纬度方向），用于去重/合并相同坐标点。
    private const int QuantizeFactor = 100_000;

    public async Task<RoadGraphBuildResult> BuildFromGeoJsonAsync(string geoJsonPath, double[] bbox, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(geoJsonPath))
        {
            throw new ArgumentException("GeoJSON path is required.", nameof(geoJsonPath));
        }

        if (!File.Exists(geoJsonPath))
        {
            throw new FileNotFoundException($"GeoJSON not found: {geoJsonPath}", geoJsonPath);
        }

        var nodeByKey = new Dictionary<long, int>();
        var nodes = new List<GeoPoint>(64_000);
        var outgoing = new List<List<RoadEdge>>(64_000);

        var featuresUsed = 0;
        var featuresSkipped = 0;
        var edges = 0;

        await using var stream = File.OpenRead(geoJsonPath);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Invalid GeoJSON: missing features array.");
        }

        foreach (var feature in features.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!feature.TryGetProperty("geometry", out var geom) || geom.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var geomType = geom.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
            if (geomType is not ("LineString" or "MultiLineString"))
            {
                continue;
            }

            var props = feature.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;

            var oneway = TryGetOneway(props);
            var highway = TryGetString(props, "highway");
            var speed = InferSpeedKmph(highway);

            if (!geom.TryGetProperty("coordinates", out var coordsEl))
            {
                continue;
            }

            if (geomType == "LineString")
            {
                if (TryReadLineString(coordsEl, out var line, out var lineBounds) && GeoUtils.BboxIntersects(bbox, lineBounds.minLng, lineBounds.minLat, lineBounds.maxLng, lineBounds.maxLat))
                {
                    featuresUsed++;
                    edges += AddLineEdges(line, oneway, speed, nodeByKey, nodes, outgoing);
                }
                else
                {
                    featuresSkipped++;
                }
            }
            else
            {
                // MultiLineString
                if (coordsEl.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var anyUsed = false;
                foreach (var part in coordsEl.EnumerateArray())
                {
                    if (TryReadLineString(part, out var line, out var lineBounds) && GeoUtils.BboxIntersects(bbox, lineBounds.minLng, lineBounds.minLat, lineBounds.maxLng, lineBounds.maxLat))
                    {
                        anyUsed = true;
                        edges += AddLineEdges(line, oneway, speed, nodeByKey, nodes, outgoing);
                    }
                }

                if (anyUsed)
                {
                    featuresUsed++;
                }
                else
                {
                    featuresSkipped++;
                }
            }
        }

        // Build adjacency arrays.
        var adjacency = new RoadEdge[nodes.Count][];
        for (var i = 0; i < adjacency.Length; i++)
        {
            adjacency[i] = outgoing[i].ToArray();
        }

        var grid = RoadGridIndex.Build(nodes);
        var graph = new RoadGraph(nodes.ToArray(), adjacency, grid);
        return new RoadGraphBuildResult(graph, new RoadGraphBuildStats(graph.NodeCount, graph.EdgeCount, featuresUsed, featuresSkipped, geoJsonPath));
    }

    private static int AddLineEdges(
        IReadOnlyList<GeoPoint> points,
        bool oneway,
        double speedKmph,
        Dictionary<long, int> nodeByKey,
        List<GeoPoint> nodes,
        List<List<RoadEdge>> outgoing)
    {
        if (points.Count < 2)
        {
            return 0;
        }

        var added = 0;
        for (var i = 0; i < points.Count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];

            var fromId = GetOrAddNode(a, nodeByKey, nodes, outgoing);
            var toId = GetOrAddNode(b, nodeByKey, nodes, outgoing);

            if (fromId == toId)
            {
                continue;
            }

            var len = GeoUtils.HaversineDistanceMeters(a, b);
            if (len <= 0.01)
            {
                continue;
            }

            var mid = GeoUtils.Lerp(a, b, 0.5);
            outgoing[fromId].Add(new RoadEdge(toId, len, speedKmph, mid.Lng, mid.Lat));
            added++;
            if (!oneway)
            {
                outgoing[toId].Add(new RoadEdge(fromId, len, speedKmph, mid.Lng, mid.Lat));
                added++;
            }
        }

        return added;
    }

    private static int GetOrAddNode(in GeoPoint p, Dictionary<long, int> nodeByKey, List<GeoPoint> nodes, List<List<RoadEdge>> outgoing)
    {
        var key = QuantizeKey(p);
        if (nodeByKey.TryGetValue(key, out var id))
        {
            return id;
        }

        id = nodes.Count;
        nodes.Add(p);
        outgoing.Add(new List<RoadEdge>(4));
        nodeByKey[key] = id;
        return id;
    }

    private static long QuantizeKey(in GeoPoint p)
    {
        var qLng = (int)Math.Round(p.Lng * QuantizeFactor);
        var qLat = (int)Math.Round(p.Lat * QuantizeFactor);
        return ((long)qLng << 32) | (uint)qLat;
    }

    private static bool TryReadLineString(JsonElement coordsEl, out List<GeoPoint> points, out (double minLng, double minLat, double maxLng, double maxLat) bounds)
    {
        points = new List<GeoPoint>(16);
        bounds = (double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

        if (coordsEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var coord in coordsEl.EnumerateArray())
        {
            if (coord.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var enumerator = coord.EnumerateArray();
            if (!enumerator.MoveNext())
            {
                continue;
            }
            var lng = enumerator.Current.GetDouble();
            if (!enumerator.MoveNext())
            {
                continue;
            }
            var lat = enumerator.Current.GetDouble();

            points.Add(new GeoPoint(lng, lat));
            bounds.minLng = Math.Min(bounds.minLng, lng);
            bounds.minLat = Math.Min(bounds.minLat, lat);
            bounds.maxLng = Math.Max(bounds.maxLng, lng);
            bounds.maxLat = Math.Max(bounds.maxLat, lat);
        }

        return points.Count >= 2 && double.IsFinite(bounds.minLng);
    }

    private static bool TryGetOneway(JsonElement props)
    {
        if (props.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!props.TryGetProperty("oneway", out var el))
        {
            return false;
        }

        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => el.TryGetInt32(out var i) && i != 0,
            JsonValueKind.String => IsOnewayString(el.GetString()),
            _ => false,
        };
    }

    private static bool IsOnewayString(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return false;
        }

        return s.Trim().ToLowerInvariant() is "yes" or "true" or "1";
    }

    private static string? TryGetString(JsonElement props, string key)
    {
        if (props.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!props.TryGetProperty(key, out var el))
        {
            return null;
        }

        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.Number => el.GetRawText(),
            _ => null,
        };
    }

    private static double InferSpeedKmph(string? highway)
    {
        if (string.IsNullOrWhiteSpace(highway))
        {
            return 30;
        }

        return highway.ToLowerInvariant() switch
        {
            "motorway" => 80,
            "motorway_link" => 60,
            "trunk" => 60,
            "trunk_link" => 50,
            "primary" => 50,
            "primary_link" => 45,
            "secondary" => 40,
            "secondary_link" => 35,
            "tertiary" => 35,
            "tertiary_link" => 30,
            "residential" => 25,
            "service" => 20,
            "living_street" => 15,
            _ => 30,
        };
    }
}

