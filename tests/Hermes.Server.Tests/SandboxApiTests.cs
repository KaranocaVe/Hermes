using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Client;
using Hermes.DbWorker;
using Hermes.Server.Scenarios;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.Server.Tests;

public sealed class SandboxApiTests : IAsyncLifetime
{
    private TempDb? _tmp;
    private string? _pipeName;
    private WorkerHost? _worker;
    private CancellationTokenSource? _cts;
    private Task? _workerTask;

    private WebApplicationFactory<Hermes.Server.Program>? _factory;
    private HttpClient? _client;

    public async Task InitializeAsync()
    {
        _tmp = new TempDb();
        _pipeName = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];

        _worker = new WorkerHost(new WorkerHostOptions { DatabasePath = _tmp.DbPath, PipeName = _pipeName });
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _workerTask = _worker.RunAsync(_cts.Token);

        // Wait until worker accepts connections.
        await using var db = new DbClient(new DbClientOptions { PipeName = _pipeName, ConnectTimeout = TimeSpan.FromSeconds(5) });
        await RetryAsync(() => db.PingAsync(_cts.Token), _cts.Token);

        var geoJson = Path.Combine(AppContext.BaseDirectory, "fixtures", "tiny_roads.geojson");
        Assert.True(File.Exists(geoJson));

        _factory = new TestFactory(_pipeName, geoJson);
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (_client is not null)
        {
            _client.Dispose();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_cts is not null && _workerTask is not null)
        {
            _cts.Cancel();
            try
            {
                await _workerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        if (_worker is not null)
        {
            await _worker.DisposeAsync();
        }

        _cts?.Dispose();
        _tmp?.Dispose();
    }

    [Fact]
    public async Task Load_Step_Trigger_Reroute_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var items = await client.GetFromJsonAsync<JsonElement>("/api/items");
        Assert.True(items.ValueKind == JsonValueKind.Array);
        Assert.True(items.GetArrayLength() > 0);

        // Trigger closure: should reroute the assigned item on the "fast" bottom road.
        var trigger = await client.PostAsJsonAsync("/api/network-events/2001/trigger", new { durationMs = 600_000 });
        Assert.True(trigger.IsSuccessStatusCode);

        var trigJson = await trigger.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(trigJson.ValueKind == JsonValueKind.Object);
        Assert.True(trigJson.TryGetProperty("reroutedItemIds", out var rerouted));
        Assert.Equal(JsonValueKind.Array, rerouted.ValueKind);
        Assert.Contains(1001, rerouted.EnumerateArray().Select(x => x.GetInt32()));

        // Item status should include reroute marker.
        var status = await client.GetFromJsonAsync<JsonElement>("/api/items/1001/status");
        Assert.Equal(JsonValueKind.Array, status.ValueKind);
        Assert.Contains(status.EnumerateArray(), e => e.TryGetProperty("eventType", out var t) && t.GetString() == "已重算路线");
    }

    [Fact]
    public async Task Event_Deactivate_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var trigger = await client.PostAsJsonAsync("/api/network-events/2001/trigger", new { durationMs = 600_000 });
        Assert.True(trigger.IsSuccessStatusCode);

        var events1 = await client.GetFromJsonAsync<JsonElement>("/api/network-events");
        Assert.Equal(JsonValueKind.Array, events1.ValueKind);
        Assert.Contains(events1.EnumerateArray(), e => e.GetProperty("id").GetInt32() == 2001 && e.GetProperty("active").GetBoolean());

        var deactivate = await client.PostAsync("/api/network-events/2001/deactivate", content: null);
        Assert.True(deactivate.IsSuccessStatusCode);

        var events2 = await client.GetFromJsonAsync<JsonElement>("/api/network-events");
        Assert.Equal(JsonValueKind.Array, events2.ValueKind);
        Assert.Contains(events2.EnumerateArray(), e => e.GetProperty("id").GetInt32() == 2001 && !e.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task SqlEndpoint_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var table = "t_api_" + Guid.NewGuid().ToString("N")[..8];
        var create = await client.PostAsJsonAsync("/api/sql", new { sql = $"CREATE TABLE {table} (id INT NOT NULL, v STRING, PRIMARY KEY(id));" });
        Assert.True(create.IsSuccessStatusCode);

        var insert = await client.PostAsJsonAsync("/api/sql", new { sql = $"INSERT INTO {table} (id,v) VALUES (1,'a');" });
        Assert.True(insert.IsSuccessStatusCode);

        var select = await client.PostAsJsonAsync("/api/sql", new { sql = $"SELECT id,v FROM {table} WHERE id=1;" });
        Assert.True(select.IsSuccessStatusCode);

        var json = await select.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.TryGetProperty("resultSet", out var rs));
        Assert.True(rs.TryGetProperty("rows", out var rows));
        Assert.Equal(1, rows.GetArrayLength());
    }

    [Fact]
    public async Task Snapshots_Crud_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var create = await client.PostAsJsonAsync("/api/sandbox/snapshots", new { name = "t1", kind = "manual" });
        Assert.True(create.IsSuccessStatusCode);

        var meta = await create.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Object, meta.ValueKind);
        Assert.True(meta.TryGetProperty("id", out var idProp));
        var id = idProp.GetString();
        Assert.False(string.IsNullOrWhiteSpace(id));

        var list = await client.GetFromJsonAsync<JsonElement>("/api/sandbox/snapshots?scenarioId=1&limit=50");
        Assert.Equal(JsonValueKind.Array, list.ValueKind);
        Assert.Contains(list.EnumerateArray(), e => e.TryGetProperty("id", out var x) && x.GetString() == id);

        var get = await client.GetAsync($"/api/sandbox/snapshots/{id}");
        Assert.True(get.IsSuccessStatusCode);
        var record = await get.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(record.TryGetProperty("meta", out var meta2));
        Assert.True(meta2.TryGetProperty("id", out var id2));
        Assert.Equal(id, id2.GetString());

        var del = await client.DeleteAsync($"/api/sandbox/snapshots/{id}");
        Assert.Equal(System.Net.HttpStatusCode.NoContent, del.StatusCode);

        var get2 = await client.GetAsync($"/api/sandbox/snapshots/{id}");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, get2.StatusCode);
    }

    [Fact]
    public async Task Replay_VehiclePositions_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        for (var i = 0; i < 3; i++)
        {
            var step = await client.PostAsync("/api/sandbox/step", content: null);
            Assert.True(step.IsSuccessStatusCode);
        }

        JsonElement? events = null;
        await RetryAsync(async () =>
        {
            var res = await client.GetFromJsonAsync<JsonElement>("/api/replay/vehicles/101/positions?scenarioId=1&limit=200");
            if (res.ValueKind != JsonValueKind.Array || res.GetArrayLength() == 0)
            {
                throw new InvalidOperationException("Replay events not ready.");
            }

            events = res;
        }, CancellationToken.None);

        Assert.True(events is not null);
        var arr = events.Value;
        Assert.True(arr.GetArrayLength() > 0);

        long lastTs = long.MinValue;
        foreach (var e in arr.EnumerateArray())
        {
            Assert.Equal(1, e.GetProperty("scenarioId").GetInt32());
            Assert.Equal(101, e.GetProperty("vehicleId").GetInt32());

            var ts = e.GetProperty("tsMs").GetInt64();
            Assert.True(ts >= lastTs);
            lastTs = ts;
        }
    }

    [Fact]
    public async Task ItemRoute_WithBest_And_AirOnly_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load1 = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load1.IsSuccessStatusCode);

        var step1 = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step1.IsSuccessStatusCode);

        var best = await client.GetFromJsonAsync<JsonElement>("/api/items/1001/route?plan=BEST");
        Assert.Equal(JsonValueKind.Object, best.ValueKind);
        Assert.Equal("BEST", best.GetProperty("planType").GetString());
        Assert.True(best.GetProperty("polyline").GetArrayLength() > 1);

        var unknown = await client.GetAsync("/api/items/1001/route?plan=NOPE");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, unknown.StatusCode);

        var load2 = await client.PostAsync("/api/scenarios/load/2", content: null);
        Assert.True(load2.IsSuccessStatusCode);

        var step2 = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step2.IsSuccessStatusCode);

        var airOnly = await client.GetFromJsonAsync<JsonElement>("/api/items/2001/route?plan=AIR_ONLY");
        Assert.Equal(JsonValueKind.Object, airOnly.ValueKind);
        Assert.Equal("AIR_ONLY", airOnly.GetProperty("planType").GetString());
        Assert.True(airOnly.GetProperty("polyline").GetArrayLength() > 1);
    }

    [Fact]
    public async Task Snapshot_Restore_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var created = await client.PostAsJsonAsync("/api/sandbox/snapshots", new { name = "restore-1", kind = "manual" });
        Assert.True(created.IsSuccessStatusCode);
        var meta = await created.Content.ReadFromJsonAsync<JsonElement>();
        var snapshotId = meta.GetProperty("id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(snapshotId));

        var recordRes = await client.GetAsync($"/api/sandbox/snapshots/{snapshotId}");
        Assert.True(recordRes.IsSuccessStatusCode);
        var record = await recordRes.Content.ReadFromJsonAsync<JsonElement>();
        var snapPolylineJson = record.GetProperty("items")
            .EnumerateArray()
            .First(e => e.GetProperty("id").GetInt32() == 1001)
            .GetProperty("route")
            .GetProperty("polyline")
            .GetRawText();

        var trigger = await client.PostAsJsonAsync("/api/network-events/2001/trigger", new { durationMs = 600_000 });
        Assert.True(trigger.IsSuccessStatusCode);

        var afterTrigger = await client.GetFromJsonAsync<JsonElement>("/api/items/1001");
        var afterPolylineJson = afterTrigger.GetProperty("route").GetProperty("polyline").GetRawText();
        Assert.NotEqual(snapPolylineJson, afterPolylineJson);

        var restore = await client.PostAsJsonAsync($"/api/sandbox/snapshots/{snapshotId}/restore", new { resume = false, resetLogs = true });
        Assert.True(restore.IsSuccessStatusCode);
        var restoredSnap = await restore.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(restoredSnap.GetProperty("running").GetBoolean());

        var afterRestore = await client.GetFromJsonAsync<JsonElement>("/api/items/1001");
        var restoredPolylineJson = afterRestore.GetProperty("route").GetProperty("polyline").GetRawText();
        Assert.Equal(snapPolylineJson, restoredPolylineJson);
    }

    [Fact]
    public async Task Kpis_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var kpis1 = await client.GetFromJsonAsync<JsonElement>("/api/kpis");
        Assert.Equal(1, kpis1.GetProperty("scenarioId").GetInt32());
        Assert.False(kpis1.GetProperty("running").GetBoolean());
        Assert.True(kpis1.GetProperty("itemsTotal").GetInt32() > 0);

        var start = await client.PostAsync("/api/sandbox/start", content: null);
        Assert.True(start.IsSuccessStatusCode);

        var kpis2 = await client.GetFromJsonAsync<JsonElement>("/api/kpis");
        Assert.Equal(1, kpis2.GetProperty("scenarioId").GetInt32());
        Assert.True(kpis2.GetProperty("running").GetBoolean());
    }

    [Fact]
    public async Task RoutingSettings_Get_And_Set_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var initial = await client.GetFromJsonAsync<JsonElement>("/api/sandbox/routing-settings");
        Assert.Equal(30, initial.GetProperty("bestDistancePenaltySecondsPerKm").GetInt32());

        var set = await client.PostAsJsonAsync("/api/sandbox/routing-settings", new { bestDistancePenaltySecondsPerKm = 80 });
        Assert.True(set.IsSuccessStatusCode);
        var updated = await set.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(80, updated.GetProperty("bestDistancePenaltySecondsPerKm").GetInt32());
    }

    [Fact]
    public async Task DispatchSettings_Get_And_Set_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var initial = await client.GetFromJsonAsync<JsonElement>("/api/sandbox/dispatch-settings");
        var maxAir = initial.GetProperty("maxAirWeightKg").GetDouble();
        var minValue = initial.GetProperty("airOnlyMinDeclaredValue").GetDouble();
        var minDensity = initial.GetProperty("airOnlyMinValueDensity").GetDouble();

        var set = await client.PostAsJsonAsync("/api/sandbox/dispatch-settings", new
        {
            maxAirWeightKg = 1.0,
            airOnlyMinDeclaredValue = minValue,
            airOnlyMinValueDensity = minDensity,
            recomputeCreatedItems = false,
        });
        Assert.True(set.IsSuccessStatusCode);
        var updated = await set.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1.0, updated.GetProperty("maxAirWeightKg").GetDouble());

        var restore = await client.PostAsJsonAsync("/api/sandbox/dispatch-settings", new
        {
            maxAirWeightKg = maxAir,
            airOnlyMinDeclaredValue = minValue,
            airOnlyMinValueDensity = minDensity,
            recomputeCreatedItems = false,
        });
        Assert.True(restore.IsSuccessStatusCode);
    }

    [Fact]
    public async Task PlanTree_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var tree = await client.GetFromJsonAsync<JsonElement>("/api/items/plan-tree");
        Assert.Equal(1, tree.GetProperty("scenarioId").GetInt32());

        var plans = tree.GetProperty("plans");
        Assert.Equal(JsonValueKind.Array, plans.ValueKind);

        var byType = plans.EnumerateArray().ToDictionary(p => p.GetProperty("planType").GetString() ?? string.Empty);
        Assert.Contains("FASTEST", byType.Keys);
        Assert.Contains("CHEAPEST", byType.Keys);
        Assert.Contains("BEST", byType.Keys);
        Assert.Contains("AIR_ONLY", byType.Keys);

        var fastest = byType["FASTEST"];
        var p0 = fastest
            .GetProperty("buckets")
            .EnumerateArray()
            .First(b => b.GetProperty("bucketId").GetString() == "P0");
        Assert.Contains(p0.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetInt32() == 1001);
    }

    [Fact]
    public async Task ManualIntervention_Cancel_And_Reroute_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var reroute = await client.PostAsJsonAsync("/api/items/1001/reroute", new { planType = "FASTEST" });
        Assert.True(reroute.IsSuccessStatusCode);

        var status1 = await client.GetFromJsonAsync<JsonElement>("/api/items/1001/status");
        Assert.Equal(JsonValueKind.Array, status1.ValueKind);
        Assert.Contains(status1.EnumerateArray(), e => e.TryGetProperty("eventType", out var t) && t.GetString() == "已重算路线");

        var cancel = await client.PostAsync("/api/items/1001/cancel", content: null);
        Assert.True(cancel.IsSuccessStatusCode);

        var item = await client.GetFromJsonAsync<JsonElement>("/api/items/1001");
        Assert.Equal("cancelled", item.GetProperty("status").GetString());

        var status2 = await client.GetFromJsonAsync<JsonElement>("/api/items/1001/status");
        Assert.Contains(status2.EnumerateArray(), e => e.TryGetProperty("eventType", out var t) && t.GetString() == "已取消");
    }

    [Fact]
    public async Task ManualIntervention_VehicleFault_And_Recover_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/1", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var fault = await client.PostAsJsonAsync("/api/vehicles/101/fault", new { reason = "test" });
        Assert.True(fault.IsSuccessStatusCode);

        var vehicles1 = await client.GetFromJsonAsync<JsonElement>("/api/vehicles");
        Assert.Equal(JsonValueKind.Array, vehicles1.ValueKind);
        Assert.Contains(vehicles1.EnumerateArray(), v => v.GetProperty("id").GetInt32() == 101 && v.GetProperty("status").GetString() == "faulted");

        var recover = await client.PostAsync("/api/vehicles/101/recover", content: null);
        Assert.True(recover.IsSuccessStatusCode);

        var vehicles2 = await client.GetFromJsonAsync<JsonElement>("/api/vehicles");
        Assert.Contains(vehicles2.EnumerateArray(), v => v.GetProperty("id").GetInt32() == 101 && v.GetProperty("status").GetString() != "faulted");
    }

    [Fact]
    public async Task DemoDirector_Start_Stop_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var start = await client.PostAsJsonAsync("/api/demo/start", new { scenarioId = 1 });
        Assert.True(start.IsSuccessStatusCode);

        var status1 = await client.GetFromJsonAsync<JsonElement>("/api/demo/status");
        Assert.True(status1.GetProperty("running").GetBoolean());

        var stop = await client.PostAsync("/api/demo/stop", content: null);
        Assert.True(stop.IsSuccessStatusCode);

        var status2 = await client.GetFromJsonAsync<JsonElement>("/api/demo/status");
        Assert.False(status2.GetProperty("running").GetBoolean());
    }

    [Fact]
    public async Task NoFlyZone_Triggers_Drone_Reroute_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/2", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var itemBefore = await client.GetFromJsonAsync<JsonElement>("/api/items/2001");
        Assert.Equal(201, itemBefore.GetProperty("assignedVehicleId").GetInt32());
        var polyBefore = itemBefore.GetProperty("route").GetProperty("polyline");
        Assert.Equal(JsonValueKind.Array, polyBefore.ValueKind);
        Assert.Equal(2, polyBefore.GetArrayLength());

        var trigger = await client.PostAsJsonAsync("/api/network-events/3001/trigger", new { durationMs = 600_000 });
        Assert.True(trigger.IsSuccessStatusCode);

        var trigJson = await trigger.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(trigJson.TryGetProperty("reroutedItemIds", out var rerouted));
        Assert.Contains(2001, rerouted.EnumerateArray().Select(x => x.GetInt32()));

        var itemAfter = await client.GetFromJsonAsync<JsonElement>("/api/items/2001");
        var polyAfter = itemAfter.GetProperty("route").GetProperty("polyline");
        Assert.True(polyAfter.GetArrayLength() >= 3);

        var status = await client.GetFromJsonAsync<JsonElement>("/api/items/2001/status");
        Assert.Equal(JsonValueKind.Array, status.ValueKind);
        Assert.Contains(status.EnumerateArray(), e => e.TryGetProperty("eventType", out var t) && t.GetString() == "已重算路线");
    }

    [Fact]
    public async Task NoFlyZone_AirOnly_Falls_Back_To_Ground_Best_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/2", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var before = await client.GetFromJsonAsync<JsonElement>("/api/items/2001/route?plan=AIR_ONLY");
        Assert.Equal("AIR_ONLY", before.GetProperty("planType").GetString());
        Assert.True(before.GetProperty("polyline").GetArrayLength() > 1);

        var trigger = await client.PostAsJsonAsync("/api/network-events/3001/trigger", new { durationMs = 600_000 });
        Assert.True(trigger.IsSuccessStatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>("/api/items/2001/route?plan=AIR_ONLY");
        Assert.Equal("BEST", after.GetProperty("planType").GetString());
        Assert.True(after.GetProperty("polyline").GetArrayLength() > 1);
    }

    [Fact]
    public async Task NoFlyZone_Deactivate_Makes_Drone_Takeoff_Again_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/2", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var trigger = await client.PostAsJsonAsync("/api/network-events/3001/trigger", new { durationMs = 600_000 });
        Assert.True(trigger.IsSuccessStatusCode);

        var itemAfterTrigger = await client.GetFromJsonAsync<JsonElement>("/api/items/2001");
        var polyAfterTrigger = itemAfterTrigger.GetProperty("route").GetProperty("polyline");
        Assert.True(polyAfterTrigger.GetArrayLength() >= 3);

        var deactivate = await client.PostAsync("/api/network-events/3001/deactivate", content: null);
        Assert.True(deactivate.IsSuccessStatusCode);

        var itemAfterDeactivate = await client.GetFromJsonAsync<JsonElement>("/api/items/2001");
        var polyAfterDeactivate = itemAfterDeactivate.GetProperty("route").GetProperty("polyline");
        Assert.Equal(2, polyAfterDeactivate.GetArrayLength());
    }

    [Fact]
    public async Task NoFlyZone_Expire_Makes_Drone_Takeoff_Again_Works()
    {
        var client = _client ?? throw new InvalidOperationException("Client not ready.");

        var load = await client.PostAsync("/api/scenarios/load/2", content: null);
        Assert.True(load.IsSuccessStatusCode);

        var step = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(step.IsSuccessStatusCode);

        var trigger = await client.PostAsJsonAsync("/api/network-events/3001/trigger", new { durationMs = 500 });
        Assert.True(trigger.IsSuccessStatusCode);

        var itemAfterTrigger = await client.GetFromJsonAsync<JsonElement>("/api/items/2001");
        var polyAfterTrigger = itemAfterTrigger.GetProperty("route").GetProperty("polyline");
        Assert.True(polyAfterTrigger.GetArrayLength() >= 3);

        var stepToExpire = await client.PostAsync("/api/sandbox/step", content: null);
        Assert.True(stepToExpire.IsSuccessStatusCode);

        var itemAfterExpire = await client.GetFromJsonAsync<JsonElement>("/api/items/2001");
        var polyAfterExpire = itemAfterExpire.GetProperty("route").GetProperty("polyline");
        Assert.Equal(2, polyAfterExpire.GetArrayLength());
    }

    private sealed class TestFactory : WebApplicationFactory<Hermes.Server.Program>
    {
        private readonly string _pipeName;
        private readonly string _geoJsonPath;

        public TestFactory(string pipeName, string geoJsonPath)
        {
            _pipeName = pipeName;
            _geoJsonPath = geoJsonPath;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["HermesDb:PipeName"] = _pipeName,
                    ["HermesDb:ServerName"] = ".",
                    ["HermesDb:ConnectTimeoutMs"] = "5000",
                });
            });

            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IScenarioCatalog>(new TestScenarioCatalog(_geoJsonPath));
            });
        }
    }

    private sealed class TestScenarioCatalog : IScenarioCatalog
    {
        private readonly ScenarioDefinition _scenario;
        private readonly ScenarioDefinition _droneScenario;

        public TestScenarioCatalog(string geoJsonPath)
        {
            var bbox = new[] { 29.999, 103.999, 30.002, 104.003 };
            _scenario = new ScenarioDefinition(
                Id: 1,
                Name: "Tiny-Test",
                Description: "Tiny road graph for deterministic server tests",
                Bbox: bbox,
                BaseTimeMs: 1730000000000,
                RoadGeoJsonPath: geoJsonPath,
                Nodes: new[]
                {
                    new NodeSeed(1, "Warehouse", "warehouse", 104.0000, 30.0000, true, null),
                    new NodeSeed(3, "Hospital", "hospital", 104.0020, 30.0000, true, null),
                },
                Vehicles: new[]
                {
                    new VehicleSeed(101, "Van-01", "van", "idle", 104.0000, 30.0000, 36, 80, null, true),
                },
                Items: new[]
                {
                    new ItemSeed(1001, "Med-1", "medical", 1, 3, false, 1730003600000, 2.0, 5000, 90, "FASTEST", "created", null, null),
                    new ItemSeed(1002, "Relief-1", "relief", 1, 3, false, 1730007200000, 8.0, 300, 75, "CHEAPEST", "created", null, null),
                    new ItemSeed(1003, "Venue-1", "venue", 1, 3, false, 1730010800000, 4.0, 800, 65, "BEST", "created", null, null),
                    new ItemSeed(1004, "Air-Only-1", "relief", 1, 3, true, 1730010800000, 1.0, 120, 55, "AIR_ONLY", "created", null, null),
                },
                NetworkEvents: new[]
                {
                    new NetworkEventSeed(
                        2001,
                        "Closure",
                        "RoadClosure",
                        ScopeJson: "{\"type\":\"bbox\",\"bbox\":[29.9996,103.9999,30.0004,104.0021]}",
                        ParamsJson: "{\"enabled\":true,\"timeFactor\":1.0,\"costFactor\":1.0}",
                        Active: false),
                });

            _droneScenario = new ScenarioDefinition(
                Id: 2,
                Name: "Tiny-Drone-Test",
                Description: "Deterministic NoFlyZone reroute test",
                Bbox: bbox,
                BaseTimeMs: 1730000000000,
                RoadGeoJsonPath: geoJsonPath,
                Nodes: new[]
                {
                    new NodeSeed(1, "Pickup", "warehouse", 104.0020, 30.0010, true, null),
                    new NodeSeed(2, "Drop", "shelter", 104.0000, 30.0010, true, null),
                },
                Vehicles: new[]
                {
                    new VehicleSeed(201, "Drone-01", "drone", "idle", 104.0000, 30.0010, 60, 5, null, true),
                },
                Items: new[]
                {
                    new ItemSeed(2001, "Air-1", "relief", 1, 2, true, 1730003600000, 1.0, 100, 60, "FASTEST", "created", null, null),
                },
                NetworkEvents: new[]
                {
                    new NetworkEventSeed(
                        3001,
                        "NoFly",
                        "NoFlyZone",
                        ScopeJson: "{\"type\":\"bbox\",\"bbox\":[30.0009,104.0008,30.0011,104.0012]}",
                        ParamsJson: "{\"enabled\":true}",
                        Active: false),
                });
        }

        public IReadOnlyList<ScenarioDefinition> List() => new[] { _scenario, _droneScenario };

        public ScenarioDefinition? Get(int id) => id switch
        {
            1 => _scenario,
            2 => _droneScenario,
            _ => null,
        };
    }

    private static async Task RetryAsync(Func<Task> action, CancellationToken token)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        Exception? last = null;
        while (DateTimeOffset.UtcNow < deadline && !token.IsCancellationRequested)
        {
            try
            {
                await action().ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }

        throw last ?? new TimeoutException("Retry failed.");
    }
}
