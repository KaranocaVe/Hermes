using Hermes.Server.Road;

namespace Hermes.Server.Tests;

public sealed class RoadGraphBuilderTests
{
    [Fact]
    public async Task BuildFromGeoJsonAsync_ParsesMaxspeed_And_Oneway()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "road_builder_speed_oneway.geojson");
        Assert.True(File.Exists(path));

        var builder = new RoadGraphBuilder();
        var bbox = new[] { 29.999, 103.999, 30.002, 104.003 };

        var result = await builder.BuildFromGeoJsonAsync(path, bbox);
        var graph = result.Graph;

        // Feature #10: oneway=-1（反向），maxspeed="30 mph"（≈48.28 km/h）
        var a = new GeoPoint(104.0000, 30.0000);
        var b = new GeoPoint(104.0010, 30.0000);
        var aId = graph.FindNearestNode(a, maxSearchRadiusMeters: 2000);
        var bId = graph.FindNearestNode(b, maxSearchRadiusMeters: 2000);
        Assert.True(aId >= 0);
        Assert.True(bId >= 0);
        Assert.NotEqual(aId, bId);

        Assert.Equal(0, graph.GetOutgoingEdges(aId).Length);

        var edgesFromB = graph.GetOutgoingEdges(bId).ToArray();
        Assert.Single(edgesFromB);
        Assert.Equal(aId, edgesFromB[0].To);
        Assert.InRange(edgesFromB[0].BaseSpeedKmph, 48.27, 48.29);

        // Feature #11: oneway=yes（正向），maxspeed=80
        var c = new GeoPoint(104.0000, 30.0010);
        var d = new GeoPoint(104.0010, 30.0010);
        var cId = graph.FindNearestNode(c, maxSearchRadiusMeters: 2000);
        var dId = graph.FindNearestNode(d, maxSearchRadiusMeters: 2000);
        Assert.True(cId >= 0);
        Assert.True(dId >= 0);
        Assert.NotEqual(cId, dId);

        var edgesFromC = graph.GetOutgoingEdges(cId).ToArray();
        Assert.Single(edgesFromC);
        Assert.Equal(dId, edgesFromC[0].To);
        Assert.Equal(80.0, edgesFromC[0].BaseSpeedKmph, precision: 6);
        Assert.Equal(0, graph.GetOutgoingEdges(dId).Length);
    }

    [Fact]
    public async Task BuildFromGeoJsonAsync_InvalidBbox_Throws()
    {
        var builder = new RoadGraphBuilder();
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "road_builder_speed_oneway.geojson");

        var ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            builder.BuildFromGeoJsonAsync(path, new[] { 30.0, 104.0, 30.1 }));
        Assert.Equal("bbox", ex.ParamName);
    }
}

