using System.Globalization;
using Hermes.Client;
using Hermes.Server.Db;
using Hermes.Server.Road;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Scenarios
{
    /// <summary>负责“加载剧本”：建表/清库/写入 seed 数据，并记录当前场景。</summary>
    public sealed class ScenarioManager
    {
        private readonly IHermesDbSession _db;
        private readonly IScenarioCatalog _catalog;
        private readonly RoadGraphStore _roadGraph;
        private readonly ILogger<ScenarioManager> _logger;
        private readonly SemaphoreSlim _loadLock = new(1, 1);
        private bool _schemaEnsured;

        public ScenarioManager(IHermesDbSession db, IScenarioCatalog catalog, RoadGraphStore roadGraph, ILogger<ScenarioManager> logger)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _roadGraph = roadGraph ?? throw new ArgumentNullException(nameof(roadGraph));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public ScenarioDefinition? CurrentScenario { get; private set; }

        /// <summary>
        /// 仅确保 HermesDB 的业务表结构存在（CREATE TABLE/INDEX IF NOT EXISTS）。
        /// <para/>
        /// 用途：首次启动/空库时，让 `/db` 管理页面也能看到基础表结构。
        /// </summary>
        public async Task EnsureSchemaOnlyAsync(CancellationToken cancellationToken = default)
        {
            await _loadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // 这里强制跑一遍 CREATE TABLE/INDEX IF NOT EXISTS，避免 DbWorker 重启/切库后服务端仍认为“已确保过 schema”。
                _schemaEnsured = false;
                await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _loadLock.Release();
            }
        }

        public async Task<LoadScenarioResult> LoadAsync(int scenarioId, CancellationToken cancellationToken = default)
        {
            ScenarioDefinition? scenario = _catalog.Get(scenarioId);
            if (scenario is null)
            {
                throw new InvalidOperationException($"场景不存在：{scenarioId}");
            }

            await _loadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
                await ClearTablesAsync(cancellationToken).ConfigureAwait(false);
                await InsertScenarioAsync(scenario, cancellationToken).ConfigureAwait(false);
                await _roadGraph.LoadAsync(scenario, cancellationToken).ConfigureAwait(false);

                CurrentScenario = scenario;
                return new LoadScenarioResult(
                    scenarioId,
                    scenario.Bbox,
                    new LoadScenarioStats(
                        scenario.Nodes.Count,
                        scenario.Vehicles.Count,
                        scenario.Items.Count,
                        scenario.NetworkEvents.Count),
                    "场景加载完成");
            }
            finally
            {
                _loadLock.Release();
            }
        }

        private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
        {
            if (_schemaEnsured)
            {
                return;
            }

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS scenarios (
                                              id INT NOT NULL,
                                              name STRING,
                                              description STRING,
                                              bbox_json STRING,
                                              road_geojson_path STRING,
                                              created_at_ms DATETIME,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS nodes (
                                              id INT NOT NULL,
                                              name STRING,
                                              kind STRING,
                                              lng DOUBLE,
                                              lat DOUBLE,
                                              enabled BOOL,
                                              meta_json STRING,
                                              created_at_ms DATETIME,
                                              updated_at_ms DATETIME,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS vehicles (
                                              id INT NOT NULL,
                                              name STRING,
                                              vehicle_type STRING,
                                              status STRING,
                                              lng DOUBLE,
                                              lat DOUBLE,
                                              speed_kmph DOUBLE,
                                              payload_kg DOUBLE,
                                              current_item_id INT,
                                              enabled BOOL,
                                              updated_at_ms DATETIME,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS items (
                                              id INT NOT NULL,
                                              title STRING,
                                              category STRING,
                                              from_node_id INT,
                                              to_node_id INT,
                                              allow_air BOOL,
                                              deadline_at_ms DATETIME,
                                              weight_kg DOUBLE,
                                              declared_value DOUBLE,
                                              priority DOUBLE,
                                              plan_type STRING,
                                              status STRING,
                                              assigned_vehicle_id INT,
                                              route_json STRING,
                                              created_at_ms DATETIME,
                                              updated_at_ms DATETIME,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS network_events (
                                              id INT NOT NULL,
                                              name STRING,
                                              event_type STRING,
                                              scope_json STRING,
                                              params_json STRING,
                                              active BOOL,
                                              start_ts_ms DATETIME,
                                              end_ts_ms DATETIME,
                                              created_at_ms DATETIME,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS item_status_events (
                                              id INT NOT NULL,
                                              item_id INT,
                                              ts_ms DATETIME,
                                              event_type STRING,
                                              lng DOUBLE,
                                              lat DOUBLE,
                                              detail_json STRING,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS vehicle_position_events (
                                              id STRING NOT NULL,
                                              scenario_id INT,
                                              vehicle_id INT,
                                              ts_ms DATETIME,
                                              lng DOUBLE,
                                              lat DOUBLE,
                                              status STRING,
                                              current_item_id INT,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateTableIfMissingAsync("""
                                            CREATE TABLE IF NOT EXISTS sandbox_snapshots (
                                              id STRING NOT NULL,
                                              scenario_id INT,
                                              sim_time_ms DATETIME,
                                              created_at_ms DATETIME,
                                              name STRING,
                                              kind STRING,
                                              state_json STRING,
                                              PRIMARY KEY(id)
                                            );
                                            """, cancellationToken).ConfigureAwait(false);

            await CreateIndexIfMissingAsync("CREATE INDEX IF NOT EXISTS idx_items_status ON items(status);", cancellationToken).ConfigureAwait(false);
            await CreateIndexIfMissingAsync("CREATE INDEX IF NOT EXISTS idx_item_events_itemid ON item_status_events(item_id);", cancellationToken).ConfigureAwait(false);
            await CreateIndexIfMissingAsync("CREATE INDEX IF NOT EXISTS idx_vehicle_status ON vehicles(status);", cancellationToken).ConfigureAwait(false);
            await CreateIndexIfMissingAsync("CREATE INDEX IF NOT EXISTS idx_vpos_vehicle ON vehicle_position_events(vehicle_id);", cancellationToken).ConfigureAwait(false);
            await CreateIndexIfMissingAsync("CREATE INDEX IF NOT EXISTS idx_vpos_ts ON vehicle_position_events(ts_ms);", cancellationToken).ConfigureAwait(false);
            await CreateIndexIfMissingAsync("CREATE INDEX IF NOT EXISTS idx_snapshot_scenario ON sandbox_snapshots(scenario_id);", cancellationToken).ConfigureAwait(false);

            _schemaEnsured = true;
        }

        private async Task ClearTablesAsync(CancellationToken cancellationToken)
        {
            // 清库：顺序只是为了“读起来像有外键”，HermesDB 目前不做 FK 校验。
            await _db.ExecuteSqlAsync("DELETE FROM item_status_events;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM vehicle_position_events;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM sandbox_snapshots;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM items;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM vehicles;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM nodes;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM network_events;", cancellationToken).ConfigureAwait(false);
            await _db.ExecuteSqlAsync("DELETE FROM scenarios;", cancellationToken).ConfigureAwait(false);
        }

        private async Task InsertScenarioAsync(ScenarioDefinition scenario, CancellationToken cancellationToken)
        {
            long nowMs = scenario.BaseTimeMs;

            await _db.ExecuteSqlAsync($"""
                                       INSERT INTO scenarios (id, name, description, bbox_json, road_geojson_path, created_at_ms)
                                       VALUES ({scenario.Id}, {Lit(scenario.Name)}, {Lit(scenario.Description)}, {Lit(System.Text.Json.JsonSerializer.Serialize(scenario.Bbox))}, {Lit(scenario.RoadGeoJsonPath)}, {nowMs});
                                       """, cancellationToken).ConfigureAwait(false);

            foreach (NodeSeed node in scenario.Nodes)
            {
                await _db.ExecuteSqlAsync($"""
                                           INSERT INTO nodes (id, name, kind, lng, lat, enabled, meta_json, created_at_ms, updated_at_ms)
                                           VALUES ({node.Id}, {Lit(node.Name)}, {Lit(node.Kind)}, {D(node.Lng)}, {D(node.Lat)}, {B(node.Enabled)}, {LitOrNull(node.MetaJson)}, {nowMs}, {nowMs});
                                           """, cancellationToken).ConfigureAwait(false);
            }

            foreach (VehicleSeed vehicle in scenario.Vehicles)
            {
                await _db.ExecuteSqlAsync($"""
                                           INSERT INTO vehicles (id, name, vehicle_type, status, lng, lat, speed_kmph, payload_kg, current_item_id, enabled, updated_at_ms)
                                           VALUES ({vehicle.Id}, {Lit(vehicle.Name)}, {Lit(vehicle.VehicleType)}, {Lit(vehicle.Status)}, {D(vehicle.Lng)}, {D(vehicle.Lat)}, {D(vehicle.SpeedKmph)}, {D(vehicle.PayloadKg)}, {IOrNull(vehicle.CurrentItemId)}, {B(vehicle.Enabled)}, {nowMs});
                                           """, cancellationToken).ConfigureAwait(false);
            }

            foreach (ItemSeed item in scenario.Items)
            {
                await _db.ExecuteSqlAsync($"""
                                           INSERT INTO items (id, title, category, from_node_id, to_node_id, allow_air, deadline_at_ms, weight_kg, declared_value, priority, plan_type, status, assigned_vehicle_id, route_json, created_at_ms, updated_at_ms)
                                           VALUES ({item.Id}, {Lit(item.Title)}, {Lit(item.Category)}, {item.FromNodeId}, {item.ToNodeId}, {B(item.AllowAir)}, {item.DeadlineAtMs}, {D(item.WeightKg)}, {D(item.DeclaredValue)}, {D(item.Priority)}, {Lit(item.PlanType)}, {Lit(item.Status)}, {IOrNull(item.AssignedVehicleId)}, {LitOrNull(item.RouteJson)}, {nowMs}, {nowMs});
                                           """, cancellationToken).ConfigureAwait(false);
            }

            foreach (NetworkEventSeed ev in scenario.NetworkEvents)
            {
                await _db.ExecuteSqlAsync($"""
                                           INSERT INTO network_events (id, name, event_type, scope_json, params_json, active, start_ts_ms, end_ts_ms, created_at_ms)
                                           VALUES ({ev.Id}, {Lit(ev.Name)}, {Lit(ev.EventType)}, {Lit(ev.ScopeJson)}, {Lit(ev.ParamsJson)}, {B(ev.Active)}, NULL, NULL, {nowMs});
                                           """, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task CreateTableIfMissingAsync(string sql, CancellationToken cancellationToken)
        {
            try
            {
                await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            }
            catch (HermesDbException ex) when (IsAlreadyExists(ex))
            {
                _logger.LogDebug("CreateTable skipped: {Message}", ex.Message);
            }
        }

        private async Task CreateIndexIfMissingAsync(string sql, CancellationToken cancellationToken)
        {
            try
            {
                await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            }
            catch (HermesDbException ex) when (IsAlreadyExists(ex))
            {
                _logger.LogDebug("CreateIndex skipped: {Message}", ex.Message);
            }
        }

        private static bool IsAlreadyExists(HermesDbException ex)
        {
            return ex.Code == "exception" && ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase);
        }

        private static string Lit(string s)
        {
            if (s is null)
            {
                throw new ArgumentNullException(nameof(s));
            }

            string escaped = s.Replace("'", "''", StringComparison.Ordinal);
            return $"'{escaped}'";
        }

        private static string LitOrNull(string? s)
        {
            return s is null ? "NULL" : Lit(s);
        }

        private static string B(bool v)
        {
            return v ? "TRUE" : "FALSE";
        }

        private static string D(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string IOrNull(int? v)
        {
            return v is null ? "NULL" : v.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    public sealed record LoadScenarioStats(int Nodes, int Vehicles, int Items, int EventCards);

    public sealed record LoadScenarioResult(int ScenarioId, double[] Bbox, LoadScenarioStats Stats, string Message);
}
