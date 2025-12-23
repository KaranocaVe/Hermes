using Hermes.Server.Road;

namespace Hermes.Server.Tests
{
    /// <summary>
    /// 路网构建器测试：覆盖 GeoJSON 解析、oneway/maxspeed 等关键字段处理。
    /// </summary>
    public sealed class RoadGraphBuilderTests
    {
        [Fact]
        public async Task BuildFromGeoJsonAsync_ParsesMaxspeed_And_Oneway()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "road_builder_speed_oneway.geojson");
            Assert.True(File.Exists(path));

            RoadGraphBuilder builder = new();
            double[] bbox = new[]
            {
                29.999, 103.999, 30.002, 104.003
            };

            RoadGraphBuildResult result = await builder.BuildFromGeoJsonAsync(path, bbox);
            RoadGraph graph = result.Graph;

            // Feature #10: oneway=-1（反向），maxspeed="30 mph"（≈48.28 km/h）
            GeoPoint a = new(104.0000, 30.0000);
            GeoPoint b = new(104.0010, 30.0000);
            int aId = graph.FindNearestNode(a, 2000);
            int bId = graph.FindNearestNode(b, 2000);
            Assert.True(aId >= 0);
            Assert.True(bId >= 0);
            Assert.NotEqual(aId, bId);

            Assert.Equal(0, graph.GetOutgoingEdges(aId).Length);

            RoadEdge[] edgesFromB = graph.GetOutgoingEdges(bId).ToArray();
            Assert.Single(edgesFromB);
            Assert.Equal(aId, edgesFromB[0].To);
            Assert.InRange(edgesFromB[0].BaseSpeedKmph, 48.27, 48.29);

            // Feature #11: oneway=yes（正向），maxspeed=80
            GeoPoint c = new(104.0000, 30.0010);
            GeoPoint d = new(104.0010, 30.0010);
            int cId = graph.FindNearestNode(c, 2000);
            int dId = graph.FindNearestNode(d, 2000);
            Assert.True(cId >= 0);
            Assert.True(dId >= 0);
            Assert.NotEqual(cId, dId);

            RoadEdge[] edgesFromC = graph.GetOutgoingEdges(cId).ToArray();
            Assert.Single(edgesFromC);
            Assert.Equal(dId, edgesFromC[0].To);
            Assert.Equal(80.0, edgesFromC[0].BaseSpeedKmph, 6);
            Assert.Equal(0, graph.GetOutgoingEdges(dId).Length);
        }

        [Fact]
        public async Task BuildFromGeoJsonAsync_InvalidBbox_Throws()
        {
            RoadGraphBuilder builder = new();
            string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "road_builder_speed_oneway.geojson");

            ArgumentOutOfRangeException ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                builder.BuildFromGeoJsonAsync(path, new[]
                {
                    30.0, 104.0, 30.1
                }));
            Assert.Equal("bbox", ex.ParamName);
        }
    }
}
