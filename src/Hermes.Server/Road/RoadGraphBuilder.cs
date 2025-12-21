using System.Text.Json;
using System.Globalization;

namespace Hermes.Server.Road;

/// <summary>
/// 从 GeoJSON（OSM/Overpass 导出的 LineString/MultiLineString）构建用于算路的 <see cref="RoadGraph"/>。
/// <para/>
/// 设计目标：
/// <list type="bullet">
/// <item><description>开箱即用：输入一个 GeoJSON 文件即可构图。</description></item>
/// <item><description>可控规模：只取与场景 bbox 相交的道路要素，避免全量构图拖慢演示。</description></item>
/// <item><description>可解释权重：支持 <c>oneway</c>/<c>maxspeed</c>；缺省按 <c>highway</c> 推导经验速度。</description></item>
/// </list>
/// </summary>
public sealed class RoadGraphBuilder
{
    // 1e-5 deg ≈ 1.1m（纬度方向），用于去重/合并相同坐标点。
    private const int QuantizeFactor = 100_000;

    public async Task<RoadGraphBuildResult> BuildFromGeoJsonAsync(string geoJsonPath, double[] bbox, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(geoJsonPath))
        {
            throw new ArgumentException("必须提供 GeoJSON 路网文件路径。", nameof(geoJsonPath));
        }

        ValidateBbox(bbox);

        if (!File.Exists(geoJsonPath))
        {
            throw new FileNotFoundException($"GeoJSON 文件不存在：{geoJsonPath}", geoJsonPath);
        }

        var nodeByKey = new Dictionary<long, int>();
        var nodes = new List<GeoPoint>(64_000);
        var outgoing = new List<List<RoadEdge>>(64_000);

        var featuresUsed = 0;
        var featuresSkipped = 0;

        await using var stream = File.OpenRead(geoJsonPath);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("GeoJSON 非法：缺少 features 数组。");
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
            var speed = TryGetMaxSpeedKmph(props, out var maxSpeedKmph) ? maxSpeedKmph : InferSpeedKmph(highway);

            if (!geom.TryGetProperty("coordinates", out var coordsEl))
            {
                continue;
            }

            if (geomType == "LineString")
            {
                if (TryReadLineString(coordsEl, out var line, out var lineBounds) && GeoUtils.BboxIntersects(bbox, lineBounds.minLng, lineBounds.minLat, lineBounds.maxLng, lineBounds.maxLat))
                {
                    featuresUsed++;
                    AddLineEdges(line, oneway, speed, nodeByKey, nodes, outgoing);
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
                        AddLineEdges(line, oneway, speed, nodeByKey, nodes, outgoing);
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
        OnewayMode oneway,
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

            if (oneway == OnewayMode.Reverse)
            {
                (fromId, toId) = (toId, fromId);
            }

            var midLng = (a.Lng + b.Lng) * 0.5;
            var midLat = (a.Lat + b.Lat) * 0.5;
            outgoing[fromId].Add(new RoadEdge(toId, len, speedKmph, midLng, midLat));
            added++;
            if (oneway == OnewayMode.No)
            {
                outgoing[toId].Add(new RoadEdge(fromId, len, speedKmph, midLng, midLat));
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

    private enum OnewayMode
    {
        No = 0,
        Forward = 1,
        Reverse = 2,
    }

    private static OnewayMode TryGetOneway(JsonElement props)
    {
        if (props.ValueKind != JsonValueKind.Object)
        {
            return OnewayMode.No;
        }

        if (!props.TryGetProperty("oneway", out var el))
        {
            return OnewayMode.No;
        }

        return el.ValueKind switch
        {
            JsonValueKind.True => OnewayMode.Forward,
            JsonValueKind.False => OnewayMode.No,
            JsonValueKind.Number => el.TryGetInt32(out var i) ? (i < 0 ? OnewayMode.Reverse : i > 0 ? OnewayMode.Forward : OnewayMode.No) : OnewayMode.No,
            JsonValueKind.String => ParseOnewayString(el.GetString()),
            _ => OnewayMode.No,
        };
    }

    private static OnewayMode ParseOnewayString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return OnewayMode.No;
        }

        var s = value.Trim().ToLowerInvariant();
        return s switch
        {
            "yes" or "true" or "1" => OnewayMode.Forward,
            "-1" or "reverse" or "backward" => OnewayMode.Reverse,
            "no" or "false" or "0" => OnewayMode.No,
            _ => OnewayMode.No,
        };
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

    private static bool TryGetMaxSpeedKmph(JsonElement props, out double speedKmph)
    {
        speedKmph = default;
        if (props.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!props.TryGetProperty("maxspeed", out var el))
        {
            return false;
        }

        var ok = el.ValueKind switch
        {
            JsonValueKind.Number => el.TryGetDouble(out speedKmph),
            JsonValueKind.String => TryParseMaxSpeedString(el.GetString(), out speedKmph),
            _ => false,
        };

        if (!ok)
        {
            speedKmph = default;
            return false;
        }

        // OSM 中偶尔会出现非常大的值或异常字符串；这里做个保守裁剪。
        if (!double.IsFinite(speedKmph) || speedKmph <= 1 || speedKmph > 200)
        {
            speedKmph = default;
            return false;
        }

        return true;
    }

    private static bool TryParseMaxSpeedString(string? value, out double speedKmph)
    {
        speedKmph = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase)
            || text.Equals("signals", StringComparison.OrdinalIgnoreCase)
            || text.Equals("walk", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!TryParseFirstNumber(text.AsSpan(), out var number))
        {
            return false;
        }

        if (text.Contains("mph", StringComparison.OrdinalIgnoreCase))
        {
            number *= 1.60934;
        }

        speedKmph = number;
        return true;
    }

    private static bool TryParseFirstNumber(ReadOnlySpan<char> text, out double number)
    {
        number = default;
        text = text.Trim();
        if (text.IsEmpty)
        {
            return false;
        }

        var start = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsDigit(text[i]))
            {
                start = i;
                break;
            }
        }

        if (start < 0)
        {
            return false;
        }

        var end = start;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        var slice = text[start..end];
        return double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }

    private static void ValidateBbox(double[] bbox)
    {
        if (bbox is null || bbox.Length != 4)
        {
            throw new ArgumentOutOfRangeException(nameof(bbox), "bbox 必须是 [south, west, north, east] 四元数组。");
        }

        var south = bbox[0];
        var west = bbox[1];
        var north = bbox[2];
        var east = bbox[3];

        if (!double.IsFinite(south) || !double.IsFinite(west) || !double.IsFinite(north) || !double.IsFinite(east))
        {
            throw new ArgumentOutOfRangeException(nameof(bbox), "bbox 坐标必须是有限数字。");
        }

        if (south < -90 || south > 90 || north < -90 || north > 90)
        {
            throw new ArgumentOutOfRangeException(nameof(bbox), "bbox 纬度范围应为 [-90, 90]。");
        }

        if (west < -180 || west > 180 || east < -180 || east > 180)
        {
            throw new ArgumentOutOfRangeException(nameof(bbox), "bbox 经度范围应为 [-180, 180]。");
        }

        if (north <= south)
        {
            throw new ArgumentOutOfRangeException(nameof(bbox), "bbox north 必须大于 south。");
        }

        if (east <= west)
        {
            throw new ArgumentOutOfRangeException(nameof(bbox), "bbox east 必须大于 west。");
        }
    }
}
