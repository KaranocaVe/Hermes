using System.Globalization;
using System.Text.Json;
using Hermes.Server.Domain;
using Hermes.Server.Sandbox;

namespace Hermes.Server.Scenarios;

/// <summary>内置剧本：保持“可演示 + 可复现”，避免依赖网络。</summary>
public sealed class BuiltInScenarioCatalog : IScenarioCatalog
{
    private readonly IReadOnlyList<ScenarioDefinition> _scenarios;

    public BuiltInScenarioCatalog()
    {
        _scenarios = new[] { CreateChengduRainyNight() };
    }

    public IReadOnlyList<ScenarioDefinition> List() => _scenarios;

    public ScenarioDefinition? Get(int id) => _scenarios.FirstOrDefault(s => s.Id == id);

    private static ScenarioDefinition CreateChengduRainyNight()
    {
        // 固定时间轴：便于答辩与 e2e（DATETIME=Unix ms）。
        const long baseTimeMs = 1730000000000;

        // BBox: [south, west, north, east]（WGS84）
        var bbox = new[] { 30.62, 104.01, 30.71, 104.11 };

        // 说明：RoadNet 仅作为参考目录，最终交付不依赖它；路网优先使用 data/roads（本机可替换为真实路网），
        // 若不存在则自动回退到 src/Hermes.Server/Assets/roads 下的同名小路网（保证开箱即用与测试稳定）。
        var roadGeoJsonPath = "data/roads/chengdu_roads_wgs84.geojson";

        var nodes = new List<NodeSeed>
        {
            new(1, "天府仓库·西", "warehouse", 104.0310, 30.6685, true, null),
            new(2, "天府仓库·东", "warehouse", 104.1000, 30.6670, true, null),
            new(3, "华西医院", "hospital", 104.0618, 30.6449, true, null),
            new(4, "省人民医院", "hospital", 104.0629, 30.6732, true, null),
            new(5, "锦江应急点", "relief", 104.0935, 30.6575, true, null),
            new(6, "青羊应急点", "relief", 104.0448, 30.6803, true, null),
            new(7, "活动场馆·中心", "venue", 104.0642, 30.6896, true, null),
            new(8, "无人机起降点·东", "drone_pad", 104.0965, 30.6870, true, null),
            new(9, "无人机起降点·西", "drone_pad", 104.0382, 30.6558, true, null),
            new(10, "物资集散·南", "hub", 104.0712, 30.6278, true, null),
            new(11, "安置点·北", "shelter", 104.0730, 30.7050, true, null),
            new(12, "维修点", "service", 104.0205, 30.6525, true, null),
        };

        var vehicles = new List<VehicleSeed>
        {
            new(101, "面包车-01", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 38, 80, null, true),
            new(102, "面包车-02", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 36, 80, null, true),
            new(103, "面包车-03", "van", VehicleStatuses.Idle, nodes[1].Lng, nodes[1].Lat, 40, 80, null, true),
            new(104, "面包车-04", "van", VehicleStatuses.Idle, nodes[1].Lng, nodes[1].Lat, 35, 80, null, true),
            new(201, "卡车-01", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 32, 500, null, true),
            new(202, "卡车-02", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 30, 500, null, true),
            new(301, "骑手-01", "bike", VehicleStatuses.Idle, nodes[3].Lng, nodes[3].Lat, 18, 15, null, true),
            new(302, "骑手-02", "bike", VehicleStatuses.Idle, nodes[3].Lng, nodes[3].Lat, 16, 15, null, true),
            new(401, "无人机-01", "drone", VehicleStatuses.Idle, nodes[7].Lng, nodes[7].Lat, 55, 5, null, true),
            new(402, "无人机-02", "drone", VehicleStatuses.Idle, nodes[8].Lng, nodes[8].Lat, 55, 5, null, true),
        };

        // 生成一些初始订单（固定随机种子，保证可复现）。
        var rng = new Random(20241218);
        var items = new List<ItemSeed>();
        var nextItemId = 1001;

        // 医疗急单：仓库 -> 医院（短 deadline → 高 priority / FASTEST）
        for (var i = 0; i < 6; i++)
        {
            var from = rng.Next(0, 2) == 0 ? 1 : 2;
            var to = rng.Next(0, 2) == 0 ? 3 : 4;
            var deadline = baseTimeMs + (30 + i * 5) * 60_000L;
            var weightKg = 2.0 + i * 0.3;
            var declaredValue = 5000 + i * 200;
            var decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, category: ItemCategories.Medical, allowAir: false);
            items.Add(new ItemSeed(
                nextItemId++,
                $"应急药品#{i + 1}",
                ItemCategories.Medical,
                from,
                to,
                AllowAir: false,
                DeadlineAtMs: deadline,
                WeightKg: weightKg,
                DeclaredValue: declaredValue,
                Priority: decision.Priority,
                PlanType: decision.PlanType,
                Status: ItemStatuses.Created,
                AssignedVehicleId: null,
                RouteJson: null));
        }

        // 无人机急送：仓库 -> 医院（轻量高价值 → AIR_ONLY；禁飞时落地跑，解除后重新起飞）
        for (var i = 0; i < 2; i++)
        {
            var from = rng.Next(0, 2) == 0 ? 1 : 2;
            var to = rng.Next(0, 2) == 0 ? 3 : 4;
            var deadline = baseTimeMs + (25 + i * 5) * 60_000L;
            var weightKg = 1.2 + i * 0.4;
            var declaredValue = 8000 + i * 500;
            var decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, category: ItemCategories.Medical, allowAir: true);
            items.Add(new ItemSeed(
                nextItemId++,
                $"无人机急送#{i + 1}",
                ItemCategories.Medical,
                from,
                to,
                AllowAir: true,
                DeadlineAtMs: deadline,
                WeightKg: weightKg,
                DeclaredValue: declaredValue,
                Priority: decision.Priority,
                PlanType: decision.PlanType,
                Status: ItemStatuses.Created,
                AssignedVehicleId: null,
                RouteJson: null));
        }

        // 场馆补给：集散 -> 场馆（中 deadline）
        for (var i = 0; i < 10; i++)
        {
            var deadline = baseTimeMs + (60 + i * 6) * 60_000L;
            var weightKg = 8 + rng.NextDouble() * 12;
            var declaredValue = 800 + rng.NextDouble() * 1200;
            var allowAir = rng.NextDouble() < 0.2 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
            var decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, category: ItemCategories.Venue, allowAir: allowAir);
            items.Add(new ItemSeed(
                nextItemId++,
                $"场馆补给#{i + 1}",
                ItemCategories.Venue,
                10,
                7,
                AllowAir: allowAir,
                DeadlineAtMs: deadline,
                WeightKg: weightKg,
                DeclaredValue: declaredValue,
                Priority: decision.Priority,
                PlanType: decision.PlanType,
                Status: ItemStatuses.Created,
                AssignedVehicleId: null,
                RouteJson: null));
        }

        // 应急物资：仓库/集散 -> 安置点/应急点
        var reliefTargets = new[] { 5, 6, 11 };
        for (var i = 0; i < 12; i++)
        {
            var from = rng.Next(0, 3) switch
            {
                0 => 1,
                1 => 2,
                _ => 10,
            };
            var to = reliefTargets[rng.Next(reliefTargets.Length)];
            var deadline = baseTimeMs + (90 + i * 10) * 60_000L;
            var weightKg = 5 + rng.NextDouble() * 30;
            var declaredValue = 300 + rng.NextDouble() * 800;
            var allowAir = rng.NextDouble() < 0.15 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
            var decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, category: ItemCategories.Relief, allowAir);
            items.Add(new ItemSeed(
                nextItemId++,
                $"应急物资#{i + 1}",
                ItemCategories.Relief,
                from,
                to,
                AllowAir: allowAir,
                DeadlineAtMs: deadline,
                WeightKg: weightKg,
                DeclaredValue: declaredValue,
                Priority: decision.Priority,
                PlanType: decision.PlanType,
                Status: ItemStatuses.Created,
                AssignedVehicleId: null,
                RouteJson: null));
        }

        // 固定事件卡（E1–E6），方便演示与 e2e。
        var events = new List<NetworkEventSeed>
        {
            new(2001, "暴雨积水（封路）", NetworkEventTypes.RoadClosure,
                ScopeJson: JsonSerializer.Serialize(new { type = "bbox", bbox = new[] { 30.635, 104.045, 30.655, 104.072 } }),
                ParamsJson: JsonSerializer.Serialize(new { enabled = true, timeFactor = 1.0, costFactor = 1.0 }, JsonOptions),
                Active: false),
            new(2002, "交通拥堵（限速）", NetworkEventTypes.SpeedLimit,
                ScopeJson: JsonSerializer.Serialize(new { type = "bbox", bbox = new[] { 30.665, 104.030, 30.690, 104.060 } }),
                ParamsJson: JsonSerializer.Serialize(new { enabled = true, timeFactor = 2.5, costFactor = 1.0 }, JsonOptions),
                Active: false),
            new(2003, "医疗急单波次", NetworkEventTypes.NewOrders,
                ScopeJson: JsonSerializer.Serialize(new { type = "global" }),
                ParamsJson: JsonSerializer.Serialize(new { enabled = true, kind = ItemCategories.Medical, count = 3, deadlineMinutes = 45 }, JsonOptions),
                Active: false),
            new(2004, "应急通道（医疗优先）", NetworkEventTypes.PriorityLane,
                ScopeJson: JsonSerializer.Serialize(new { type = "bbox", bbox = new[] { 30.640, 104.055, 30.675, 104.085 } }),
                ParamsJson: JsonSerializer.Serialize(new { enabled = true, forCategory = ItemCategories.Medical, timeFactor = 0.7 }, JsonOptions),
                Active: false),
            new(2005, "无人机禁飞", NetworkEventTypes.NoFlyZone,
                ScopeJson: JsonSerializer.Serialize(new { type = "bbox", bbox = new[] { 30.670, 104.080, 30.705, 104.110 } }),
                ParamsJson: JsonSerializer.Serialize(new { enabled = true }, JsonOptions),
                Active: false),
            new(2006, "场馆补给波次", NetworkEventTypes.NewOrders,
                ScopeJson: JsonSerializer.Serialize(new { type = "global" }),
                ParamsJson: JsonSerializer.Serialize(new { enabled = true, kind = ItemCategories.Venue, count = 5, deadlineMinutes = 120 }, JsonOptions),
                Active: false),
        };

        return new ScenarioDefinition(
            Id: 1,
            Name: "成都-暴雨夜",
            Description: "大型活动 + 暴雨 + 医疗急单（沙盘仿真）",
            Bbox: bbox,
            BaseTimeMs: baseTimeMs,
            RoadGeoJsonPath: roadGeoJsonPath,
            Nodes: nodes,
            Vehicles: vehicles,
            Items: items,
            NetworkEvents: events);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };
}
