using Hermes.Server.Road;
using Hermes.Server.Scenarios;

namespace Hermes.Server.Tests
{
    /// <summary>
    /// 资产路网文件的回归测试：确保内置场景节点可吸附、可路由。
    /// </summary>
    public sealed class AssetsRoadGraphTests
    {
        [Fact]
        public async Task ChengduAssetRoadGraph_AllScenarioNodesAreSnappable()
        {
            ScenarioDefinition? scenario = new BuiltInScenarioCatalog().Get(1);
            Assert.NotNull(scenario);

            string repoRoot = FindRepoRoot();
            string road = Path.Combine(repoRoot, "src", "Hermes.Server", "Assets", "roads", "chengdu_roads_wgs84.geojson");
            Assert.True(File.Exists(road), $"Missing asset road file: {road}");

            RoadGraphBuildResult result = await new RoadGraphBuilder().BuildFromGeoJsonAsync(road, scenario.Bbox);
            Assert.True(result.Graph.NodeCount > 0);

            foreach (NodeSeed node in scenario.Nodes)
            {
                int nearest = result.Graph.FindNearestNode(new GeoPoint(node.Lng, node.Lat));
                Assert.True(nearest >= 0, $"Scenario node not snappable to asset road graph: nodeId={node.Id} ({node.Lng},{node.Lat})");
            }
        }

        [Fact]
        public async Task ChengduAssetRoadGraph_CanRouteBetweenKeyNodes()
        {
            ScenarioDefinition? scenario = new BuiltInScenarioCatalog().Get(1);
            Assert.NotNull(scenario);

            string repoRoot = FindRepoRoot();
            string road = Path.Combine(repoRoot, "src", "Hermes.Server", "Assets", "roads", "chengdu_roads_wgs84.geojson");
            Assert.True(File.Exists(road), $"Missing asset road file: {road}");

            RoadGraphBuildResult result = await new RoadGraphBuilder().BuildFromGeoJsonAsync(road, scenario.Bbox);
            RoadRouter router = new(result.Graph);

            GeoPoint from = GetNode(scenario, 1);
            GeoPoint to = GetNode(scenario, 3);
            RouteResult? route = router.TryRoute(from, to, RoutePlanType.Fastest);
            Assert.NotNull(route);
            Assert.True(route.TotalLengthMeters > 0);
        }

        private static GeoPoint GetNode(ScenarioDefinition scenario, int nodeId)
        {
            NodeSeed? node = scenario.Nodes.FirstOrDefault(n => n.Id == nodeId);
            Assert.NotNull(node);
            return new GeoPoint(node.Lng, node.Lat);
        }

        private static string FindRepoRoot()
        {
            string[] probeRoots = new[]
            {
                Directory.GetCurrentDirectory(), AppContext.BaseDirectory
            };
            foreach (string start in probeRoots)
            {
                DirectoryInfo? dir = new(start);
                while (dir is not null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "Hermes.sln")))
                    {
                        return dir.FullName;
                    }

                    dir = dir.Parent;
                }
            }

            throw new InvalidOperationException($"Unable to locate Hermes.sln from {string.Join(", ", probeRoots)}");
        }
    }
}
