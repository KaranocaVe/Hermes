using System.Globalization;
using System.Text.Json;
using Hermes.Server.Domain;
using Hermes.Server.Sandbox;

namespace Hermes.Server.Scenarios
{
    /// <summary>内置剧本：保持“可演示 + 可复现”，避免依赖网络。</summary>
    public sealed class BuiltInScenarioCatalog : IScenarioCatalog
    {
        private readonly IReadOnlyList<ScenarioDefinition> _scenarios;

        public BuiltInScenarioCatalog()
        {
            _scenarios = new[]
            {
                CreateChengduRainyNight(), CreateChengduConcertExodus(), CreateChengduQuakeRelief()
            };
        }

        public IReadOnlyList<ScenarioDefinition> List()
        {
            return _scenarios;
        }

        public ScenarioDefinition? Get(int id)
        {
            return _scenarios.FirstOrDefault(s => s.Id == id);
        }

        private static ScenarioDefinition CreateChengduRainyNight()
        {
            // 固定时间轴：便于答辩与 e2e（DATETIME=Unix ms）。
            const long baseTimeMs = 1730000000000;

            // BBox: [south, west, north, east]（WGS84）
            double[] bbox = new[]
            {
                30.62, 104.01, 30.71, 104.11
            };

            // 说明：RoadNet 仅作为参考目录，最终交付不依赖它；路网优先使用 data/roads（本机可替换为真实路网），
            // 若不存在则自动回退到 src/Hermes.Server/Assets/roads 下的同名小路网（保证开箱即用与测试稳定）。
            string roadGeoJsonPath = "data/roads/chengdu_roads_wgs84.geojson";

            List<NodeSeed> nodes = new()
            {
                new NodeSeed(1, "天府仓库·西", "warehouse", 104.0310, 30.6685, true, null),
                new NodeSeed(2, "天府仓库·东", "warehouse", 104.1000, 30.6670, true, null),
                new NodeSeed(3, "华西医院", "hospital", 104.0618, 30.6449, true, null),
                new NodeSeed(4, "省人民医院", "hospital", 104.0629, 30.6732, true, null),
                new NodeSeed(5, "锦江应急点", "relief", 104.0935, 30.6575, true, null),
                new NodeSeed(6, "青羊应急点", "relief", 104.0448, 30.6803, true, null),
                new NodeSeed(7, "活动场馆·中心", "venue", 104.0642, 30.6896, true, null),
                new NodeSeed(8, "无人机起降点·东", "drone_pad", 104.0965, 30.6870, true, null),
                new NodeSeed(9, "无人机起降点·西", "drone_pad", 104.0382, 30.6558, true, null),
                new NodeSeed(10, "物资集散·南", "hub", 104.0712, 30.6278, true, null),
                new NodeSeed(11, "安置点·北", "shelter", 104.0730, 30.7050, true, null),
                new NodeSeed(12, "维修点", "service", 104.0205, 30.6525, true, null)
            };

            List<VehicleSeed> vehicles = new()
            {
                new VehicleSeed(101, "面包车-01", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 38, 80, null, true),
                new VehicleSeed(102, "面包车-02", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 36, 80, null, true),
                new VehicleSeed(103, "面包车-03", "van", VehicleStatuses.Idle, nodes[1].Lng, nodes[1].Lat, 40, 80, null, true),
                new VehicleSeed(104, "面包车-04", "van", VehicleStatuses.Idle, nodes[1].Lng, nodes[1].Lat, 35, 80, null, true),
                new VehicleSeed(201, "卡车-01", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 32, 500, null, true),
                new VehicleSeed(202, "卡车-02", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 30, 500, null, true),
                new VehicleSeed(301, "骑手-01", "bike", VehicleStatuses.Idle, nodes[3].Lng, nodes[3].Lat, 18, 15, null, true),
                new VehicleSeed(302, "骑手-02", "bike", VehicleStatuses.Idle, nodes[3].Lng, nodes[3].Lat, 16, 15, null, true),
                new VehicleSeed(401, "无人机-01", "drone", VehicleStatuses.Idle, nodes[7].Lng, nodes[7].Lat, 55, 5, null, true),
                new VehicleSeed(402, "无人机-02", "drone", VehicleStatuses.Idle, nodes[8].Lng, nodes[8].Lat, 55, 5, null, true)
            };

            // 生成一些初始订单（固定随机种子，保证可复现）。
            Random rng = new(20241218);
            List<ItemSeed> items = new();
            int nextItemId = 1001;

            // 医疗急单：仓库 -> 医院（短 deadline → 高 priority / FASTEST）
            for (int i = 0; i < 6; i++)
            {
                int from = rng.Next(0, 2) == 0 ? 1 : 2;
                int to = rng.Next(0, 2) == 0 ? 3 : 4;
                long deadline = baseTimeMs + (30 + i * 5) * 60_000L;
                double weightKg = 2.0 + i * 0.3;
                int declaredValue = 5000 + i * 200;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Medical, false);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"应急药品#{i + 1}",
                    ItemCategories.Medical,
                    from,
                    to,
                    false,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 无人机急送：仓库 -> 医院（轻量高价值 → AIR_ONLY；禁飞时落地跑，解除后重新起飞）
            for (int i = 0; i < 2; i++)
            {
                int from = rng.Next(0, 2) == 0 ? 1 : 2;
                int to = rng.Next(0, 2) == 0 ? 3 : 4;
                long deadline = baseTimeMs + (25 + i * 5) * 60_000L;
                double weightKg = 1.2 + i * 0.4;
                int declaredValue = 8000 + i * 500;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Medical, true);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"无人机急送#{i + 1}",
                    ItemCategories.Medical,
                    from,
                    to,
                    true,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 场馆补给：集散 -> 场馆（中 deadline）
            for (int i = 0; i < 10; i++)
            {
                long deadline = baseTimeMs + (60 + i * 6) * 60_000L;
                double weightKg = 8 + rng.NextDouble() * 12;
                double declaredValue = 800 + rng.NextDouble() * 1200;
                bool allowAir = rng.NextDouble() < 0.2 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Venue, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"场馆补给#{i + 1}",
                    ItemCategories.Venue,
                    10,
                    7,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 应急物资：仓库/集散 -> 安置点/应急点
            int[] reliefTargets = new[]
            {
                5, 6, 11
            };
            for (int i = 0; i < 12; i++)
            {
                int from = rng.Next(0, 3) switch
                {
                    0 => 1,
                    1 => 2,
                    _ => 10
                };
                int to = reliefTargets[rng.Next(reliefTargets.Length)];
                long deadline = baseTimeMs + (90 + i * 10) * 60_000L;
                double weightKg = 5 + rng.NextDouble() * 30;
                double declaredValue = 300 + rng.NextDouble() * 800;
                bool allowAir = rng.NextDouble() < 0.15 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Relief, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"应急物资#{i + 1}",
                    ItemCategories.Relief,
                    from,
                    to,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 固定事件卡（E1–E6），方便演示与 e2e。
            List<NetworkEventSeed> events = new()
            {
                new NetworkEventSeed(2001, "暴雨积水（封路）", NetworkEventTypes.RoadClosure,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.635, 104.045, 30.655, 104.072
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        timeFactor = 1.0,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2002, "交通拥堵（限速）", NetworkEventTypes.SpeedLimit,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.665, 104.030, 30.690, 104.060
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        timeFactor = 2.5,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2003, "医疗急单波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Medical,
                        count = 3,
                        deadlineMinutes = 45
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2004, "应急通道（医疗优先）", NetworkEventTypes.PriorityLane,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.640, 104.055, 30.675, 104.085
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        forCategory = ItemCategories.Medical,
                        timeFactor = 0.7
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2005, "无人机禁飞", NetworkEventTypes.NoFlyZone,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.670, 104.080, 30.705, 104.110
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2006, "场馆补给波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Venue,
                        count = 5,
                        deadlineMinutes = 120
                    }, JsonOptions),
                    false)
            };

            return new ScenarioDefinition(
                1,
                "成都-暴雨夜",
                "大型活动 + 暴雨 + 医疗急单（沙盘仿真）",
                bbox,
                baseTimeMs,
                roadGeoJsonPath,
                nodes,
                vehicles,
                items,
                events);
        }

        private static ScenarioDefinition CreateChengduConcertExodus()
        {
            // 固定时间轴：便于演示（DATETIME=Unix ms）。
            const long baseTimeMs = 1730200000000;

            // BBox: [south, west, north, east]（WGS84）
            double[] bbox = new[]
            {
                30.635, 104.015, 30.715, 104.125
            };

            string roadGeoJsonPath = "data/roads/chengdu_roads_wgs84.geojson";

            // “演唱会散场”剧本：场馆补给 + 医疗急救 + 安置点人流（强调事件卡触发后的 reroute / 禁飞回退）
            List<NodeSeed> nodes = new()
            {
                new NodeSeed(1, "主仓·西", "warehouse", 104.0310, 30.6685, true, null),
                new NodeSeed(2, "主仓·东", "warehouse", 104.1000, 30.6670, true, null),
                new NodeSeed(3, "急救中心·南", "hospital", 104.0618, 30.6449, true, null),
                new NodeSeed(4, "急救中心·北", "hospital", 104.0629, 30.6732, true, null),
                new NodeSeed(5, "临时救助点·锦江", "relief", 104.0935, 30.6575, true, null),
                new NodeSeed(6, "临时救助点·青羊", "relief", 104.0448, 30.6803, true, null),
                new NodeSeed(7, "演唱会场馆", "venue", 104.0642, 30.6896, true, null),
                new NodeSeed(8, "无人机起降·场馆东", "drone_pad", 104.0965, 30.6870, true, null),
                new NodeSeed(9, "无人机起降·场馆西", "drone_pad", 104.0382, 30.6558, true, null),
                new NodeSeed(10, "临时分拣·南", "hub", 104.0712, 30.6278, true, null),
                new NodeSeed(11, "临时安置点·北", "shelter", 104.0730, 30.7050, true, null),
                new NodeSeed(12, "维修点", "service", 104.0205, 30.6525, true, null)
            };

            List<VehicleSeed> vehicles = new()
            {
                new VehicleSeed(101, "面包车-01", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 36, 80, null, true),
                new VehicleSeed(102, "面包车-02", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 34, 80, null, true),
                new VehicleSeed(103, "面包车-03", "van", VehicleStatuses.Idle, nodes[1].Lng, nodes[1].Lat, 38, 80, null, true),
                new VehicleSeed(201, "卡车-01", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 30, 500, null, true),
                new VehicleSeed(202, "卡车-02", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 28, 500, null, true),
                new VehicleSeed(301, "骑手-01", "bike", VehicleStatuses.Idle, nodes[6].Lng, nodes[6].Lat, 17, 15, null, true),
                new VehicleSeed(302, "骑手-02", "bike", VehicleStatuses.Idle, nodes[6].Lng, nodes[6].Lat, 16, 15, null, true),
                new VehicleSeed(303, "骑手-03", "bike", VehicleStatuses.Idle, nodes[7].Lng, nodes[7].Lat, 18, 15, null, true),
                new VehicleSeed(401, "无人机-01", "drone", VehicleStatuses.Idle, nodes[8 - 1].Lng, nodes[8 - 1].Lat, 55, 5, null, true),
                new VehicleSeed(402, "无人机-02", "drone", VehicleStatuses.Idle, nodes[9 - 1].Lng, nodes[9 - 1].Lat, 55, 5, null, true)
            };

            Random rng = new(20250102);
            List<ItemSeed> items = new();
            int nextItemId = 3001;

            // 场馆补给：分拣点 -> 场馆（中等 deadline，BEST；部分可空运）
            for (int i = 0; i < 10; i++)
            {
                long deadline = baseTimeMs + (70 + i * 6) * 60_000L;
                double weightKg = 4 + rng.NextDouble() * 22;
                double declaredValue = 300 + rng.NextDouble() * 1800;
                bool allowAir = rng.NextDouble() < 0.12 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Venue, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"场馆补给#{i + 1}",
                    ItemCategories.Venue,
                    10,
                    7,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 医疗急救：仓库 -> 医院（短 deadline，高 priority；允许少量空运）
            for (int i = 0; i < 6; i++)
            {
                int from = rng.Next(0, 2) == 0 ? 1 : 2;
                int to = rng.Next(0, 2) == 0 ? 3 : 4;
                long deadline = baseTimeMs + (25 + i * 4) * 60_000L;
                double weightKg = 0.8 + rng.NextDouble() * 3.2;
                double declaredValue = 4500 + rng.NextDouble() * 8000;
                bool allowAir = rng.NextDouble() < 0.55 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Medical, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"医疗急救#{i + 1}",
                    ItemCategories.Medical,
                    from,
                    to,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 安置点人流：仓库/分拣 -> 安置点/救助点（大件应急，更多 CHEAPEST）
            int[] targets = new[]
            {
                5, 6, 11
            };
            for (int i = 0; i < 12; i++)
            {
                int from = rng.Next(0, 3) switch
                {
                    0 => 1,
                    1 => 2,
                    _ => 10
                };
                int to = targets[rng.Next(targets.Length)];
                long deadline = baseTimeMs + (95 + i * 9) * 60_000L;
                double weightKg = 8 + rng.NextDouble() * 35;
                double declaredValue = 200 + rng.NextDouble() * 1200;
                bool allowAir = rng.NextDouble() < 0.06 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Relief, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"安置补给#{i + 1}",
                    ItemCategories.Relief,
                    from,
                    to,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            List<NetworkEventSeed> events = new()
            {
                new NetworkEventSeed(2101, "散场人潮（限速）", NetworkEventTypes.SpeedLimit,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.675, 104.050, 30.705, 104.082
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        timeFactor = 3.2,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2102, "安保封控（封路）", NetworkEventTypes.RoadClosure,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.685, 104.056, 30.698, 104.073
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        timeFactor = 1.0,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2103, "VIP 医疗直通（优先通道）", NetworkEventTypes.PriorityLane,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.650, 104.054, 30.690, 104.085
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        forCategory = ItemCategories.Medical,
                        timeFactor = 0.65,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2104, "临时禁飞（安保）", NetworkEventTypes.NoFlyZone,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.676, 104.054, 30.704, 104.086
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2105, "加单：医疗急救波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Medical,
                        count = 4,
                        deadlineMinutes = 40
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2106, "加单：场馆补给波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Venue,
                        count = 6,
                        deadlineMinutes = 120
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2107, "加单：安置点补给波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Relief,
                        count = 5,
                        deadlineMinutes = 160
                    }, JsonOptions),
                    false)
            };

            return new ScenarioDefinition(
                2,
                "成都-演唱会散场",
                "人流拥堵 + 安保封控 + 禁飞回退（事件卡驱动 reroute）",
                bbox,
                baseTimeMs,
                roadGeoJsonPath,
                nodes,
                vehicles,
                items,
                events);
        }

        private static ScenarioDefinition CreateChengduQuakeRelief()
        {
            // 固定时间轴：便于演示（DATETIME=Unix ms）。
            const long baseTimeMs = 1730300000000;

            // BBox: [south, west, north, east]（WGS84）
            double[] bbox = new[]
            {
                30.615, 104.000, 30.725, 104.120
            };

            string roadGeoJsonPath = "data/roads/chengdu_roads_wgs84.geojson";

            // “地震救援”剧本：重载物资 + 医疗生命线 + 直升机航线禁飞（强调多类型运力协同）
            List<NodeSeed> nodes = new()
            {
                new NodeSeed(1, "救援仓库·西", "warehouse", 104.0310, 30.6685, true, null),
                new NodeSeed(2, "救援仓库·东", "warehouse", 104.1000, 30.6670, true, null),
                new NodeSeed(3, "应急医院·南", "hospital", 104.0618, 30.6449, true, null),
                new NodeSeed(4, "应急医院·北", "hospital", 104.0629, 30.6732, true, null),
                new NodeSeed(5, "受灾点·锦江", "relief", 104.0935, 30.6575, true, null),
                new NodeSeed(6, "受灾点·青羊", "relief", 104.0448, 30.6803, true, null),
                new NodeSeed(7, "指挥中心", "venue", 104.0642, 30.6896, true, null),
                new NodeSeed(8, "无人机起降·东", "drone_pad", 104.0965, 30.6870, true, null),
                new NodeSeed(9, "无人机起降·西", "drone_pad", 104.0382, 30.6558, true, null),
                new NodeSeed(10, "物资集散·南", "hub", 104.0712, 30.6278, true, null),
                new NodeSeed(11, "安置点·北", "shelter", 104.0730, 30.7050, true, null),
                new NodeSeed(12, "维修点", "service", 104.0205, 30.6525, true, null),
                new NodeSeed(13, "受灾点·南", "relief", 104.0820, 30.6355, true, null),
                new NodeSeed(14, "受灾点·北", "relief", 104.0520, 30.7070, true, null)
            };

            List<VehicleSeed> vehicles = new()
            {
                new VehicleSeed(101, "面包车-01", "van", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 36, 80, null, true),
                new VehicleSeed(102, "面包车-02", "van", VehicleStatuses.Idle, nodes[1].Lng, nodes[1].Lat, 36, 80, null, true),
                new VehicleSeed(201, "卡车-01", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 28, 600, null, true),
                new VehicleSeed(202, "卡车-02", "truck", VehicleStatuses.Idle, nodes[10 - 1].Lng, nodes[10 - 1].Lat, 26, 600, null, true),
                new VehicleSeed(203, "卡车-03", "truck", VehicleStatuses.Idle, nodes[0].Lng, nodes[0].Lat, 27, 600, null, true),
                new VehicleSeed(301, "骑手-01", "bike", VehicleStatuses.Idle, nodes[3].Lng, nodes[3].Lat, 16, 15, null, true),
                new VehicleSeed(401, "无人机-01", "drone", VehicleStatuses.Idle, nodes[8 - 1].Lng, nodes[8 - 1].Lat, 55, 5, null, true),
                new VehicleSeed(402, "无人机-02", "drone", VehicleStatuses.Idle, nodes[9 - 1].Lng, nodes[9 - 1].Lat, 55, 5, null, true),
                new VehicleSeed(403, "无人机-03", "drone", VehicleStatuses.Idle, nodes[8 - 1].Lng, nodes[8 - 1].Lat, 55, 5, null, true)
            };

            Random rng = new(20250103);
            List<ItemSeed> items = new();
            int nextItemId = 4001;

            // 医疗生命线：仓库 -> 医院（急单 + 高价值，触发 AIR_ONLY/FASTEST）
            for (int i = 0; i < 8; i++)
            {
                int from = rng.Next(0, 2) == 0 ? 1 : 2;
                int to = rng.Next(0, 2) == 0 ? 3 : 4;
                long deadline = baseTimeMs + (20 + i * 5) * 60_000L;
                double weightKg = 0.7 + rng.NextDouble() * 3.5;
                double declaredValue = 6000 + rng.NextDouble() * 12000;
                bool allowAir = rng.NextDouble() < 0.6 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Medical, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"生命线医疗#{i + 1}",
                    ItemCategories.Medical,
                    from,
                    to,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 重载应急物资：仓库/集散 -> 受灾点/安置点（更偏 CHEAPEST）
            int[] reliefTargets = new[]
            {
                5, 6, 11, 13, 14
            };
            for (int i = 0; i < 16; i++)
            {
                int from = rng.Next(0, 3) switch
                {
                    0 => 1,
                    1 => 2,
                    _ => 10
                };
                int to = reliefTargets[rng.Next(reliefTargets.Length)];
                long deadline = baseTimeMs + (90 + i * 8) * 60_000L;
                double weightKg = 12 + rng.NextDouble() * 55;
                double declaredValue = 220 + rng.NextDouble() * 1400;
                bool allowAir = rng.NextDouble() < 0.05 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Relief, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"应急物资#{i + 1}",
                    ItemCategories.Relief,
                    from,
                    to,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            // 指挥中心补给：集散点 -> 指挥中心（BEST；用于演示“可控的非急单”）
            for (int i = 0; i < 6; i++)
            {
                long deadline = baseTimeMs + (140 + i * 12) * 60_000L;
                double weightKg = 3 + rng.NextDouble() * 18;
                double declaredValue = 400 + rng.NextDouble() * 2600;
                bool allowAir = rng.NextDouble() < 0.18 && weightKg <= ItemDispatchingSettings.Default.MaxAirWeightKg;
                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(baseTimeMs, deadline, weightKg, declaredValue, ItemCategories.Venue, allowAir);
                items.Add(new ItemSeed(
                    nextItemId++,
                    $"指挥补给#{i + 1}",
                    ItemCategories.Venue,
                    10,
                    7,
                    allowAir,
                    deadline,
                    weightKg,
                    declaredValue,
                    decision.Priority,
                    decision.PlanType,
                    ItemStatuses.Created,
                    null,
                    null));
            }

            List<NetworkEventSeed> events = new()
            {
                new NetworkEventSeed(2201, "桥梁受损（封路）", NetworkEventTypes.RoadClosure,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.640, 104.040, 30.660, 104.070
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        timeFactor = 1.0,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2202, "落石拥堵（限速）", NetworkEventTypes.SpeedLimit,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.660, 104.020, 30.695, 104.055
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        timeFactor = 2.4,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2203, "生命线（医疗优先通道）", NetworkEventTypes.PriorityLane,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.635, 104.055, 30.685, 104.095
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        forCategory = ItemCategories.Medical,
                        timeFactor = 0.6,
                        costFactor = 1.0
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2204, "直升机航线（禁飞区）", NetworkEventTypes.NoFlyZone,
                    JsonSerializer.Serialize(new
                    {
                        type = "bbox",
                        bbox = new[]
                        {
                            30.655, 104.080, 30.720, 104.120
                        }
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2205, "加单：余震医疗波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Medical,
                        count = 5,
                        deadlineMinutes = 45
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2206, "加单：救援物资波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Relief,
                        count = 8,
                        deadlineMinutes = 170
                    }, JsonOptions),
                    false),
                new NetworkEventSeed(2207, "加单：指挥中心补给波次", NetworkEventTypes.NewOrders,
                    JsonSerializer.Serialize(new
                    {
                        type = "global"
                    }),
                    JsonSerializer.Serialize(new
                    {
                        enabled = true,
                        kind = ItemCategories.Venue,
                        count = 4,
                        deadlineMinutes = 110
                    }, JsonOptions),
                    false)
            };

            return new ScenarioDefinition(
                3,
                "成都-地震救援",
                "桥梁封路 + 生命线优先通道 + 直升机禁飞（多运力协同）",
                bbox,
                baseTimeMs,
                roadGeoJsonPath,
                nodes,
                vehicles,
                items,
                events);
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
        };
    }
}
