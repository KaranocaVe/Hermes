using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Hermes.Core;
using Hermes.Protocol;
using Hermes.Server.Domain;
using Hermes.Server.Db;
using Hermes.Server.Road;
using Hermes.Server.Scenarios;

namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// “实验四”沙盘运行时：负责场景装载、仿真 tick、调度与事件注入，并对外提供快照/实体查询 API。
    /// <para/>
    /// 线程模型：通过内部 gate 保护状态树，并把对外操作序列化为可复现的状态转移。
    /// </summary>
    public sealed class SandboxRuntime
    {
        private readonly IHermesDbSession _db;
        private readonly SandboxDbWriter _writer;
        private readonly RoadRoutingService _routing;
        private readonly AirRouter _air;
        private readonly ScenarioManager _scenarios;
        private readonly SandboxStreamHub _stream;
        private readonly ILogger<SandboxRuntime> _logger;

        private readonly object _gate = new();
        private SandboxState? _state;
        private CancellationTokenSource? _loopCts;
        private Task? _loopTask;
        private long _snapshotSeq;
        private ItemDispatchingSettings _dispatchSettings = ItemDispatchingSettings.Default;

        public SandboxRuntime(
            IHermesDbSession db,
            SandboxDbWriter writer,
            RoadRoutingService routing,
            AirRouter air,
            ScenarioManager scenarios,
            SandboxStreamHub stream,
            ILogger<SandboxRuntime> logger)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _routing = routing ?? throw new ArgumentNullException(nameof(routing));
            _air = air ?? throw new ArgumentNullException(nameof(air));
            _scenarios = scenarios ?? throw new ArgumentNullException(nameof(scenarios));
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>获取当前沙盘快照（用于前端实时渲染）。</summary>
        public SandboxSnapshotDto GetSnapshot()
        {
            lock (_gate)
            {
                return _state is null ? EmptySnapshot() : BuildSnapshotLocked(_state);
            }
        }

        /// <summary>获取当前 KPI 聚合结果（用于 HUD/仪表盘）。</summary>
        public SandboxKpiDto GetKpis()
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return new SandboxKpiDto(
                        0,
                        false,
                        0,
                        1.0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0,
                        0);
                }

                SandboxState? state = _state;
                long sim = state.SimTimeMs;

                int created = 0;
                int assigned = 0;
                int inTransit = 0;
                int delivered = 0;
                int cancelled = 0;
                int overdue = 0;
                int stuckItems = 0;

                foreach (ItemModel item in state.ItemsById.Values)
                {
                    if (item.Status == ItemStatuses.Created) created++;
                    else if (item.Status == ItemStatuses.Assigned) assigned++;
                    else if (item.Status == ItemStatuses.InTransit) inTransit++;
                    else if (item.Status == ItemStatuses.Delivered) delivered++;
                    else if (item.Status == ItemStatuses.Cancelled) cancelled++;

                    if (item.Status != ItemStatuses.Delivered && sim > item.DeadlineAtMs)
                    {
                        overdue++;
                    }

                    if (item.AssignedVehicleId is not null
                        && state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out VehicleModel? v)
                        && string.Equals(v.Status, VehicleStatuses.Stuck, StringComparison.OrdinalIgnoreCase))
                    {
                        stuckItems++;
                    }
                }

                Dictionary<int, long> deliveredAt = new();
                foreach (ItemStatusEventModel ev in state.ItemStatusEvents)
                {
                    if (!string.Equals(ev.EventType, "已送达", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!deliveredAt.ContainsKey(ev.ItemId))
                    {
                        deliveredAt[ev.ItemId] = ev.TsMs;
                    }
                }

                int onTime = 0;
                int late = 0;
                foreach ((int itemId, long ts) in deliveredAt)
                {
                    if (!state.ItemsById.TryGetValue(itemId, out ItemModel? item))
                    {
                        continue;
                    }

                    if (ts <= item.DeadlineAtMs) onTime++;
                    else late++;
                }

                int rerouteCount = state.ItemStatusEvents.Count(e => string.Equals(e.EventType, "已重算路线", StringComparison.OrdinalIgnoreCase));
                int activeEvents = state.NetworkEventsById.Values.Count(e => e.Active);

                VehicleModel[] vehiclesEnabled = state.VehiclesById.Values.Where(v => v.Enabled).ToArray();
                int vehiclesTotal = vehiclesEnabled.Length;
                int vehiclesIdle = vehiclesEnabled.Count(v => string.Equals(v.Status, VehicleStatuses.Idle, StringComparison.OrdinalIgnoreCase));
                int vehiclesStuck = vehiclesEnabled.Count(v => string.Equals(v.Status, VehicleStatuses.Stuck, StringComparison.OrdinalIgnoreCase));
                int vehiclesFaulted = vehiclesEnabled.Count(v => string.Equals(v.Status, VehicleStatuses.Faulted, StringComparison.OrdinalIgnoreCase));
                int vehiclesBusy = vehiclesTotal - vehiclesIdle - vehiclesStuck - vehiclesFaulted;

                return new SandboxKpiDto(
                    state.ScenarioId,
                    state.Running,
                    sim,
                    state.TimeScale,
                    state.ItemsById.Count,
                    created,
                    assigned,
                    inTransit,
                    delivered,
                    cancelled,
                    overdue,
                    stuckItems,
                    onTime,
                    late,
                    rerouteCount,
                    activeEvents,
                    vehiclesTotal,
                    vehiclesIdle,
                    Math.Max(0, vehiclesBusy),
                    vehiclesStuck,
                    vehiclesFaulted);
            }
        }

        /// <summary>
        /// 创建一个可恢复的运行时快照，并持久化到 HermesDB。
        /// </summary>
        public async Task<SandboxSnapshotMetaDto> CreateSnapshotAsync(string? name, string? kind = null, CancellationToken cancellationToken = default)
        {
            SandboxSnapshotRecordDto record;
            string snapshotName;
            string snapshotKind;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                string id = Guid.NewGuid().ToString("N");
                long createdAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                snapshotName = string.IsNullOrWhiteSpace(name) ? $"snapshot-{_state.ScenarioId}-{_state.SimTimeMs}" : name.Trim();
                snapshotKind = string.IsNullOrWhiteSpace(kind) ? "manual" : kind.Trim();

                SandboxSnapshotMetaDto meta = new(
                    id,
                    _state.ScenarioId,
                    _state.SimTimeMs,
                    createdAtMs,
                    snapshotName,
                    snapshotKind);

                SandboxSnapshotDto snapshot = BuildSnapshotLocked(_state);
                ItemDto[] items = _state.ItemsById.Values
                    .OrderByDescending(i => i.Priority)
                    .ThenBy(i => i.Id)
                    .Select(i => ToItemDtoLocked(_state, i))
                    .ToArray();

                VehicleDto[] vehicles = _state.VehiclesById.Values
                    .OrderBy(v => v.Id)
                    .Select(v => new VehicleDto(
                        v.Id,
                        v.Name,
                        v.VehicleType,
                        v.Status,
                        v.Position.Lng,
                        v.Position.Lat,
                        v.SpeedKmph,
                        v.PayloadKg,
                        v.CurrentItemId,
                        v.Enabled,
                        _state.SimTimeMs))
                    .ToArray();

                NetworkEventDto[] networkEvents = _state.NetworkEventsById.Values
                    .OrderBy(e => e.Id)
                    .Select(e => new NetworkEventDto(
                        e.Id,
                        e.Name,
                        e.EventType,
                        e.Scope,
                        e.Params,
                        e.Active,
                        e.StartTsMs,
                        e.EndTsMs,
                        _state.SimTimeMs))
                    .ToArray();

                record = new SandboxSnapshotRecordDto(meta, snapshot, items, vehicles, networkEvents);
            }

            string json = JsonSerializer.Serialize(record);
            await _db.ExecuteSqlAsync($"""
                                       INSERT INTO sandbox_snapshots (id, scenario_id, sim_time_ms, created_at_ms, name, kind, state_json)
                                       VALUES ({Lit(record.Meta.Id)}, {record.Meta.ScenarioId}, {record.Meta.SimTimeMs}, {record.Meta.CreatedAtMs}, {Lit(snapshotName)}, {Lit(snapshotKind)}, {Lit(json)});
                                       """, cancellationToken).ConfigureAwait(false);

            return record.Meta;
        }

        /// <summary>列出历史快照元信息（可按 scenarioId 过滤）。</summary>
        public async Task<IReadOnlyList<SandboxSnapshotMetaDto>> ListSnapshotsAsync(int? scenarioId = null, int limit = 50, CancellationToken cancellationToken = default)
        {
            int lim = Math.Clamp(limit, 1, 200);
            string where = scenarioId is null ? string.Empty : $" WHERE scenario_id={scenarioId.Value}";
            string sql = $"SELECT id, scenario_id, sim_time_ms, created_at_ms, name, kind FROM sandbox_snapshots{where} ORDER BY created_at_ms DESC LIMIT {lim};";
            ExecuteSqlResult result = await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            QueryResult? rs = result.ResultSet;
            if (rs is null || rs.Rows.Length == 0)
            {
                return Array.Empty<SandboxSnapshotMetaDto>();
            }

            int idxId = ColumnIndex(rs, "id");
            int idxScenario = ColumnIndex(rs, "scenario_id");
            int idxSim = ColumnIndex(rs, "sim_time_ms");
            int idxCreated = ColumnIndex(rs, "created_at_ms");
            int idxName = ColumnIndex(rs, "name");
            int idxKind = ColumnIndex(rs, "kind");

            List<SandboxSnapshotMetaDto> list = new(rs.Rows.Length);
            foreach (DbValue[] row in rs.Rows)
            {
                string id = GetString(row[idxId]);
                int sc = (int)GetInt64(row[idxScenario]);
                long sim = GetDateTimeMsOrInt64(row[idxSim]);
                long created = GetDateTimeMsOrInt64(row[idxCreated]);
                string nm = GetString(row[idxName]);
                string kd = GetString(row[idxKind]);
                list.Add(new SandboxSnapshotMetaDto(id, sc, sim, created, nm, kd));
            }

            return list;
        }

        /// <summary>读取指定快照的完整记录；不存在则返回 null。</summary>
        public async Task<SandboxSnapshotRecordDto?> GetSnapshotRecordAsync(string id, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Snapshot id is required.", nameof(id));
            }

            ExecuteSqlResult result = await _db.ExecuteSqlAsync($"SELECT state_json FROM sandbox_snapshots WHERE id={Lit(id)} LIMIT 1;", cancellationToken).ConfigureAwait(false);
            QueryResult? rs = result.ResultSet;
            if (rs is null || rs.Rows.Length == 0 || rs.Rows[0].Length == 0)
            {
                return null;
            }

            DbValue jsonValue = rs.Rows[0][0];
            if (jsonValue.Kind == DbValueKind.Null)
            {
                return null;
            }

            string json = jsonValue.AsString();
            return JsonSerializer.Deserialize<SandboxSnapshotRecordDto>(json);
        }

        /// <summary>删除指定快照。</summary>
        public async Task DeleteSnapshotAsync(string id, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("必须提供快照 id。", nameof(id));
            }

            await _db.ExecuteSqlAsync($"DELETE FROM sandbox_snapshots WHERE id={Lit(id)};", cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 从已持久化的快照恢复沙盘状态（可选择恢复后立即继续运行）。
        /// </summary>
        public async Task<SandboxSnapshotDto> RestoreSnapshotAsync(
            string snapshotId,
            bool resume = false,
            bool resetLogs = true,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(snapshotId))
            {
                throw new ArgumentException("必须提供快照 id。", nameof(snapshotId));
            }

            await PauseAsync(cancellationToken).ConfigureAwait(false);
            await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);

            SandboxSnapshotRecordDto? record = await GetSnapshotRecordAsync(snapshotId, cancellationToken).ConfigureAwait(false);
            if (record is null)
            {
                throw new InvalidOperationException($"快照不存在：{snapshotId}");
            }

            Dictionary<int, NodeModel> nodes;
            int nextItemStatusEventId;
            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (_state.ScenarioId != record.Meta.ScenarioId)
                {
                    throw new InvalidOperationException($"快照场景不一致（当前={_state.ScenarioId}，快照={record.Meta.ScenarioId}）。请先加载相同场景。");
                }

                nodes = _state.NodesById.ToDictionary(kv => kv.Key, kv => kv.Value);
                int maxExisting = _state.ItemStatusEvents.Count == 0 ? 90000 : _state.ItemStatusEvents.Max(e => e.Id);
                nextItemStatusEventId = resetLogs ? 90001 : Math.Max(90001, maxExisting + 1);
            }

            SandboxState restored = BuildStateFromSnapshotRecord(record, nodes, nextItemStatusEventId);

            string sql = BuildRestoreSql(record, resetLogs);
            await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);

            SandboxSnapshotDto snap;
            lock (_gate)
            {
                _state = restored;
                _state.Running = resume;
                PushUiLocked(_state, "event", $"已恢复快照：{record.Meta.Name}");
                if (_state.Running)
                {
                    EnsureLoopStartedLocked();
                }

                snap = BuildSnapshotLocked(_state);
            }

            _stream.PublishSnapshot(snap);
            return snap;
        }

        private static SandboxState BuildStateFromSnapshotRecord(SandboxSnapshotRecordDto record, Dictionary<int, NodeModel> nodes, int nextItemStatusEventId)
        {
            Dictionary<int, ItemModel> items = new(record.Items.Count);
            foreach (ItemDto dto in record.Items)
            {
                items[dto.Id] = new ItemModel
                {
                    Id = dto.Id,
                    Title = dto.Title,
                    Category = dto.Category,
                    FromNodeId = dto.FromNodeId,
                    ToNodeId = dto.ToNodeId,
                    AllowAir = dto.AllowAir,
                    DeadlineAtMs = dto.DeadlineAtMs,
                    WeightKg = dto.WeightKg,
                    DeclaredValue = dto.DeclaredValue,
                    Priority = dto.Priority,
                    PlanType = dto.PlanType,
                    Status = dto.Status,
                    AssignedVehicleId = dto.AssignedVehicleId,
                    RoutePoints = PolylineToPoints(dto.Route?.Polyline)
                };
            }

            Dictionary<int, VehicleModel> vehicles = new(record.Vehicles.Count);
            foreach (VehicleDto dto in record.Vehicles)
            {
                vehicles[dto.Id] = new VehicleModel
                {
                    Id = dto.Id,
                    Name = dto.Name,
                    VehicleType = dto.VehicleType,
                    Status = dto.Status,
                    Position = new GeoPoint(dto.Lng, dto.Lat),
                    SpeedKmph = dto.SpeedKmph,
                    PayloadKg = dto.PayloadKg,
                    CurrentItemId = dto.CurrentItemId,
                    Enabled = dto.Enabled,
                    LastPersistedAtMs = record.Meta.SimTimeMs
                };
            }

            foreach (VehicleModel v in vehicles.Values)
            {
                if (v.CurrentItemId is null)
                {
                    continue;
                }

                if (!items.TryGetValue(v.CurrentItemId.Value, out ItemModel? item) || item.RoutePoints is null || item.RoutePoints.Length < 2)
                {
                    v.RouteProgress = null;
                    continue;
                }

                string? targetKind = string.Equals(v.Status, VehicleStatuses.ToPickup, StringComparison.OrdinalIgnoreCase)
                    ? RouteTargetKinds.Pickup
                    : string.Equals(v.Status, VehicleStatuses.Delivering, StringComparison.OrdinalIgnoreCase)
                        ? RouteTargetKinds.Dropoff
                        : string.Equals(v.Status, VehicleStatuses.Faulted, StringComparison.OrdinalIgnoreCase)
                            ? string.Equals(item.Status, ItemStatuses.Assigned, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Pickup
                            : string.Equals(item.Status, ItemStatuses.InTransit, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Dropoff
                            : null
                            : null;
                if (targetKind is null)
                {
                    v.RouteProgress = null;
                    continue;
                }

                int targetNodeId = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? item.FromNodeId : item.ToNodeId;
                if (!TryBuildRouteProgress(item.Id, item.RoutePoints, v.Position, targetNodeId, targetKind, out RouteProgressBuildResult rp))
                {
                    v.RouteProgress = null;
                    continue;
                }

                v.Position = rp.PositionOnRoute;
                v.RouteProgress = rp.Progress;
            }

            Dictionary<int, NetworkEventModel> events = new(record.NetworkEvents.Count);
            foreach (NetworkEventDto dto in record.NetworkEvents)
            {
                events[dto.Id] = ParseEventDto(dto);
            }

            int maxItemId = items.Count == 0 ? 1000 : items.Keys.Max();
            return new SandboxState
            {
                ScenarioId = record.Meta.ScenarioId,
                SimTimeMs = record.Snapshot.SimTimeMs,
                TimeScale = Math.Clamp(record.Snapshot.TimeScale, 0.25, 64.0),
                Running = false,
                NodesById = nodes,
                VehiclesById = vehicles,
                ItemsById = items,
                NetworkEventsById = events,
                LatestEvents = record.Snapshot.LatestEvents is null ? new List<SandboxUiEventDto>(64) : new List<SandboxUiEventDto>(record.Snapshot.LatestEvents),
                ItemStatusEvents = new List<ItemStatusEventModel>(256),
                NextItemId = Math.Max(1001, maxItemId + 1),
                NextItemStatusEventId = nextItemStatusEventId
            };
        }

        private static GeoPoint[]? PolylineToPoints(double[][]? polyline)
        {
            if (polyline is null || polyline.Length < 2)
            {
                return null;
            }

            GeoPoint[] points = new GeoPoint[polyline.Length];
            for (int i = 0; i < polyline.Length; i++)
            {
                double[] p = polyline[i];
                if (p is not { Length: >= 2 })
                {
                    return null;
                }

                points[i] = new GeoPoint(p[0], p[1]);
            }

            return points;
        }

        private readonly record struct RouteProgressBuildResult(GeoPoint PositionOnRoute, VehicleRouteProgress Progress);

        private static bool TryBuildRouteProgress(int itemId, GeoPoint[] points, in GeoPoint position, int targetNodeId, string targetKind, out RouteProgressBuildResult result)
        {
            result = default;
            if (points.Length < 2)
            {
                return false;
            }

            int bestSeg = 0;
            double bestT = 0.0;
            double bestDist = double.PositiveInfinity;

            for (int i = 0; i < points.Length - 1; i++)
            {
                GeoPoint a = points[i];
                GeoPoint b = points[i + 1];
                (double t, double distMeters) = ProjectPointToSegmentMeters(position, a, b);
                if (distMeters < bestDist)
                {
                    bestDist = distMeters;
                    bestSeg = i;
                    bestT = t;
                }
            }

            double segLenMeters = GeoUtils.HaversineDistanceMeters(points[bestSeg], points[bestSeg + 1]);
            double offsetMeters = Math.Clamp(bestT, 0.0, 1.0) * segLenMeters;
            GeoPoint posOnRoute = GeoUtils.Lerp(points[bestSeg], points[bestSeg + 1], bestT);

            result = new RouteProgressBuildResult(
                posOnRoute,
                new VehicleRouteProgress
                {
                    ItemId = itemId,
                    Points = points,
                    TargetNodeId = targetNodeId,
                    TargetKind = targetKind,
                    SegmentIndex = bestSeg,
                    SegmentOffsetMeters = offsetMeters
                });
            return true;
        }

        private static (double t, double distanceMeters) ProjectPointToSegmentMeters(in GeoPoint p, in GeoPoint a, in GeoPoint b)
        {
            const double r = 6_371_000.0;
            const double deg2rad = Math.PI / 180.0;

            double lat0 = (a.Lat + b.Lat + p.Lat) / 3.0;
            double cosLat = Math.Cos(lat0 * deg2rad);

            double bx = (b.Lng - a.Lng) * cosLat * r * deg2rad;
            double by = (b.Lat - a.Lat) * r * deg2rad;
            double px = (p.Lng - a.Lng) * cosLat * r * deg2rad;
            double py = (p.Lat - a.Lat) * r * deg2rad;

            double len2 = bx * bx + by * by;
            if (len2 <= 1e-6)
            {
                return (0.0, Math.Sqrt(px * px + py * py));
            }

            double t = (px * bx + py * by) / len2;
            double clamped = Math.Clamp(t, 0.0, 1.0);
            double projx = bx * clamped;
            double projy = by * clamped;
            double dx = px - projx;
            double dy = py - projy;
            return (clamped, Math.Sqrt(dx * dx + dy * dy));
        }

        private static NetworkEventModel ParseEventDto(NetworkEventDto dto)
        {
            double[]? bbox = null;
            if (dto.Scope.ValueKind == JsonValueKind.Object
                && dto.Scope.TryGetProperty("type", out JsonElement t)
                && string.Equals(t.GetString(), "bbox", StringComparison.OrdinalIgnoreCase)
                && dto.Scope.TryGetProperty("bbox", out JsonElement b)
                && b.ValueKind == JsonValueKind.Array)
            {
                bbox = b.EnumerateArray().Select(x => x.GetDouble()).ToArray();
            }

            double timeFactor = TryGetDouble(dto.Params, "timeFactor", 1.0);
            double costFactor = TryGetDouble(dto.Params, "costFactor", 1.0);
            string? forCategory = TryGetString(dto.Params, "forCategory", null);

            return new NetworkEventModel
            {
                Id = dto.Id,
                Name = dto.Name,
                EventType = dto.EventType,
                Scope = dto.Scope.Clone(),
                Params = dto.Params.Clone(),
                Active = dto.Active,
                StartTsMs = dto.StartTsMs,
                EndTsMs = dto.EndTsMs,
                Bbox = bbox,
                TimeFactor = timeFactor,
                CostFactor = costFactor,
                ForCategory = forCategory
            };
        }

        private string BuildRestoreSql(SandboxSnapshotRecordDto record, bool resetLogs)
        {
            StringBuilder sb = new();

            if (resetLogs)
            {
                sb.AppendLine("DELETE FROM item_status_events;");
                sb.AppendLine("DELETE FROM vehicle_position_events;");
            }

            sb.AppendLine("DELETE FROM items;");
            sb.AppendLine("DELETE FROM vehicles;");
            sb.AppendLine("DELETE FROM network_events;");

            foreach (NetworkEventDto ev in record.NetworkEvents)
            {
                sb.Append("INSERT INTO network_events (id, name, event_type, scope_json, params_json, active, start_ts_ms, end_ts_ms, created_at_ms) VALUES (");
                sb.Append(ev.Id.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(Lit(ev.Name));
                sb.Append(", ");
                sb.Append(Lit(ev.EventType));
                sb.Append(", ");
                sb.Append(Lit(ev.Scope.GetRawText()));
                sb.Append(", ");
                sb.Append(Lit(ev.Params.GetRawText()));
                sb.Append(", ");
                sb.Append(ev.Active ? "TRUE" : "FALSE");
                sb.Append(", ");
                sb.Append(EndOrNull(ev.StartTsMs));
                sb.Append(", ");
                sb.Append(EndOrNull(ev.EndTsMs));
                sb.Append(", ");
                sb.Append(record.Meta.SimTimeMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine(");");
            }

            foreach (VehicleDto v in record.Vehicles)
            {
                sb.Append("INSERT INTO vehicles (id, name, vehicle_type, status, lng, lat, speed_kmph, payload_kg, current_item_id, enabled, updated_at_ms) VALUES (");
                sb.Append(v.Id.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(Lit(v.Name));
                sb.Append(", ");
                sb.Append(Lit(v.VehicleType));
                sb.Append(", ");
                sb.Append(Lit(v.Status));
                sb.Append(", ");
                sb.Append(D(v.Lng));
                sb.Append(", ");
                sb.Append(D(v.Lat));
                sb.Append(", ");
                sb.Append(D(v.SpeedKmph));
                sb.Append(", ");
                sb.Append(D(v.PayloadKg));
                sb.Append(", ");
                sb.Append(IOrNull(v.CurrentItemId));
                sb.Append(", ");
                sb.Append(v.Enabled ? "TRUE" : "FALSE");
                sb.Append(", ");
                sb.Append(record.Meta.SimTimeMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine(");");

                sb.Append("INSERT INTO vehicle_position_events (id, scenario_id, vehicle_id, ts_ms, lng, lat, status, current_item_id) VALUES (");
                sb.Append(Lit(Guid.NewGuid().ToString("N")));
                sb.Append(", ");
                sb.Append(record.Meta.ScenarioId.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(v.Id.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(record.Meta.SimTimeMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(D(v.Lng));
                sb.Append(", ");
                sb.Append(D(v.Lat));
                sb.Append(", ");
                sb.Append(Lit(v.Status));
                sb.Append(", ");
                sb.Append(IOrNull(v.CurrentItemId));
                sb.AppendLine(");");
            }

            foreach (ItemDto item in record.Items)
            {
                string routeJson = item.Route is null ? "NULL" : Lit(JsonSerializer.Serialize(new
                {
                    polyline = item.Route.Polyline
                }));

                sb.Append("INSERT INTO items (id, title, category, from_node_id, to_node_id, allow_air, deadline_at_ms, weight_kg, declared_value, priority, plan_type, status, assigned_vehicle_id, route_json, created_at_ms, updated_at_ms) VALUES (");
                sb.Append(item.Id.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(Lit(item.Title));
                sb.Append(", ");
                sb.Append(Lit(item.Category));
                sb.Append(", ");
                sb.Append(item.FromNodeId.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(item.ToNodeId.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(item.AllowAir ? "TRUE" : "FALSE");
                sb.Append(", ");
                sb.Append(item.DeadlineAtMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(D(item.WeightKg));
                sb.Append(", ");
                sb.Append(D(item.DeclaredValue));
                sb.Append(", ");
                sb.Append(D(item.Priority));
                sb.Append(", ");
                sb.Append(Lit(item.PlanType));
                sb.Append(", ");
                sb.Append(Lit(item.Status));
                sb.Append(", ");
                sb.Append(IOrNull(item.AssignedVehicleId));
                sb.Append(", ");
                sb.Append(routeJson);
                sb.Append(", ");
                sb.Append(record.Meta.SimTimeMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(", ");
                sb.Append(record.Meta.SimTimeMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine(");");
            }

            return sb.ToString();
        }

        private static int ColumnIndex(QueryResult rs, string name)
        {
            for (int i = 0; i < rs.Columns.Length; i++)
            {
                if (string.Equals(rs.Columns[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            throw new InvalidOperationException($"ResultSet missing column '{name}'.");
        }

        private static string GetString(DbValue v)
        {
            return v.Kind == DbValueKind.Null ? string.Empty : v.AsString();
        }

        private static long GetInt64(DbValue v)
        {
            return v.Kind == DbValueKind.Null ? 0 : v.AsInt64();
        }

        private static long GetDateTimeMsOrInt64(DbValue v)
        {
            return v.Kind == DbValueKind.DateTime ? v.AsDateTimeMs() : GetInt64(v);
        }

        /// <summary>
        /// 用指定场景的静态配置重置运行时状态（通常在加载场景后调用）。
        /// </summary>
        public async Task ResetFromScenarioAsync(ScenarioDefinition scenario, CancellationToken cancellationToken = default)
        {
            if (scenario is null)
            {
                throw new ArgumentNullException(nameof(scenario));
            }

            await PauseAsync(cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                _state = new SandboxState
                {
                    ScenarioId = scenario.Id,
                    SimTimeMs = scenario.BaseTimeMs,
                    TimeScale = 32.0,
                    Running = false,
                    NodesById = scenario.Nodes.ToDictionary(n => n.Id, n =>
                        new NodeModel(n.Id, n.Name, n.Kind, new GeoPoint(n.Lng, n.Lat), n.Enabled, n.MetaJson)),
                    VehiclesById = scenario.Vehicles.ToDictionary(v => v.Id, v => new VehicleModel
                    {
                        Id = v.Id,
                        Name = v.Name,
                        VehicleType = v.VehicleType,
                        Status = v.Status,
                        Position = new GeoPoint(v.Lng, v.Lat),
                        SpeedKmph = v.SpeedKmph,
                        PayloadKg = v.PayloadKg,
                        CurrentItemId = v.CurrentItemId,
                        Enabled = v.Enabled,
                        LastPersistedAtMs = scenario.BaseTimeMs
                    }),
                    ItemsById = scenario.Items.ToDictionary(i => i.Id, i => new ItemModel
                    {
                        Id = i.Id,
                        Title = i.Title,
                        Category = i.Category,
                        FromNodeId = i.FromNodeId,
                        ToNodeId = i.ToNodeId,
                        AllowAir = i.AllowAir,
                        DeadlineAtMs = i.DeadlineAtMs,
                        WeightKg = i.WeightKg,
                        DeclaredValue = i.DeclaredValue,
                        Priority = i.Priority,
                        PlanType = i.PlanType,
                        Status = i.Status,
                        AssignedVehicleId = i.AssignedVehicleId,
                        RoutePoints = null
                    }),
                    NetworkEventsById = scenario.NetworkEvents.ToDictionary(e => e.Id, e => ParseEvent(e)),
                    LatestEvents = new List<SandboxUiEventDto>(64),
                    ItemStatusEvents = new List<ItemStatusEventModel>(256),
                    NextItemId = Math.Max(1001, scenario.Items.Max(i => i.Id) + 1),
                    NextItemStatusEventId = 90001
                };
            }
        }

        /// <summary>开始仿真循环（如果尚未开始），并返回最新快照。</summary>
        public async Task<SandboxSnapshotDto> StartAsync(CancellationToken cancellationToken = default)
        {
            SandboxSnapshotDto snap;
            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (_state.Running)
                {
                    return BuildSnapshotLocked(_state);
                }

                _state.Running = true;
                EnsureLoopStartedLocked();
                PushUiLocked(_state, "event", $"沙盘开始运行（×{_state.TimeScale:0.##}）");
                snap = BuildSnapshotLocked(_state);
            }

            await Task.CompletedTask.ConfigureAwait(false);
            return snap;
        }

        /// <summary>暂停仿真循环（如果正在运行），并返回最新快照。</summary>
        public async Task<SandboxSnapshotDto> PauseAsync(CancellationToken cancellationToken = default)
        {
            Task? toAwait = null;
            lock (_gate)
            {
                if (_state is null)
                {
                    return EmptySnapshot();
                }

                _state.Running = false;
                PushUiLocked(_state, "event", "沙盘已暂停");
                if (_loopCts is not null)
                {
                    _loopCts.Cancel();
                    toAwait = _loopTask;
                    _loopCts = null;
                    _loopTask = null;
                }
            }

            if (toAwait is not null)
            {
                try
                {
                    await toAwait.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            try
            {
                await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            return GetSnapshot();
        }

        /// <summary>单步推进一次 tick（暂停状态下也可调用），并返回最新快照。</summary>
        public Task<SandboxSnapshotDto> StepAsync(CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult(EmptySnapshot());
                }

                if (_state.Running)
                {
                    return Task.FromResult(BuildSnapshotLocked(_state));
                }

                TickLocked(_state, 1_000);
                PushUiLocked(_state, "event", "已单步推进 1 秒");
                return Task.FromResult(BuildSnapshotLocked(_state));
            }
        }

        /// <summary>设置时间倍率（timeScale），并返回最新快照。</summary>
        public Task<SandboxSnapshotDto> SetSpeedAsync(double timeScale, CancellationToken cancellationToken = default)
        {
            if (timeScale <= 0 || !double.IsFinite(timeScale))
            {
                throw new ArgumentOutOfRangeException(nameof(timeScale));
            }

            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult(EmptySnapshot());
                }

                _state.TimeScale = Math.Clamp(timeScale, 0.25, 64.0);
                PushUiLocked(_state, "event", $"已设置倍速（×{_state.TimeScale:0.##}）");
                return Task.FromResult(BuildSnapshotLocked(_state));
            }
        }

        /// <summary>获取路由相关设置（用于前端设置面板）。</summary>
        public SandboxRoutingSettingsDto GetRoutingSettings()
        {
            return new SandboxRoutingSettingsDto(_routing.BestDistancePenaltySecondsPerKm);
        }

        /// <summary>更新 BEST 路由距离惩罚参数，并返回更新后的设置。</summary>
        public SandboxRoutingSettingsDto SetBestDistancePenaltySecondsPerKm(int bestDistancePenaltySecondsPerKm)
        {
            _routing.SetBestDistancePenaltySecondsPerKm(bestDistancePenaltySecondsPerKm);

            lock (_gate)
            {
                if (_state is not null)
                {
                    PushUiLocked(_state, "event", $"BEST 距离惩罚已设置为 {bestDistancePenaltySecondsPerKm} 秒/公里");
                }
            }

            return GetRoutingSettings();
        }

        /// <summary>获取调度相关设置（用于前端设置面板）。</summary>
        public SandboxDispatchSettingsDto GetDispatchSettings()
        {
            return new SandboxDispatchSettingsDto(_dispatchSettings.MaxAirWeightKg, _dispatchSettings.AirOnlyMinDeclaredValue, _dispatchSettings.AirOnlyMinValueDensity);
        }

        /// <summary>更新调度相关设置，并返回更新后的设置。</summary>
        public SandboxDispatchSettingsDto SetDispatchSettings(
            double maxAirWeightKg,
            double airOnlyMinDeclaredValue,
            double airOnlyMinValueDensity,
            bool recomputeCreatedItems = true)
        {
            if (!double.IsFinite(maxAirWeightKg) || maxAirWeightKg <= 0 || maxAirWeightKg > 10)
            {
                throw new ArgumentOutOfRangeException(nameof(maxAirWeightKg), "空运重量上限范围应为 (0, 10] kg。");
            }

            if (!double.IsFinite(airOnlyMinDeclaredValue) || airOnlyMinDeclaredValue < 0 || airOnlyMinDeclaredValue > 200_000)
            {
                throw new ArgumentOutOfRangeException(nameof(airOnlyMinDeclaredValue), "AIR_ONLY 价值阈值范围应为 [0, 200000]。");
            }

            if (!double.IsFinite(airOnlyMinValueDensity) || airOnlyMinValueDensity < 0 || airOnlyMinValueDensity > 200_000)
            {
                throw new ArgumentOutOfRangeException(nameof(airOnlyMinValueDensity), "AIR_ONLY 价值密度阈值范围应为 [0, 200000]。");
            }

            SandboxSnapshotDto? snap = null;
            int changed = 0;

            lock (_gate)
            {
                _dispatchSettings = new ItemDispatchingSettings(maxAirWeightKg, airOnlyMinDeclaredValue, airOnlyMinValueDensity);

                if (_state is not null && recomputeCreatedItems)
                {
                    changed = ApplyDispatchingPolicyToCreatedItemsLocked(_state, _dispatchSettings);
                    PushUiLocked(_state, "event", $"调度策略已更新（已重算待派单：{changed}）");
                    snap = BuildSnapshotLocked(_state);
                }
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            return GetDispatchSettings();
        }

        /// <summary>列出当前场景的网络事件。</summary>
        public Task<IReadOnlyList<NetworkEventDto>> ListNetworkEventsAsync()
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult<IReadOnlyList<NetworkEventDto>>(Array.Empty<NetworkEventDto>());
                }

                NetworkEventDto[] list = _state.NetworkEventsById.Values
                    .OrderBy(e => e.Id)
                    .Select(e => new NetworkEventDto(
                        e.Id,
                        e.Name,
                        e.EventType,
                        e.Scope,
                        e.Params,
                        e.Active,
                        e.StartTsMs,
                        e.EndTsMs,
                        _state.SimTimeMs))
                    .ToArray();
                return Task.FromResult<IReadOnlyList<NetworkEventDto>>(list);
            }
        }

        /// <summary>触发指定网络事件（可选持续时间），并返回受影响/重算统计。</summary>
        public async Task<TriggerEventResult> TriggerNetworkEventAsync(int eventId, long? durationMs, CancellationToken cancellationToken = default)
        {
            NetworkEventModel? ev;
            SandboxSnapshotDto? snap = null;
            int[] affected;
            int[] rerouted;
            int[] created = Array.Empty<int>();

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (!_state.NetworkEventsById.TryGetValue(eventId, out ev))
                {
                    throw new InvalidOperationException($"事件不存在：{eventId}");
                }

                ev.Active = true;
                ev.StartTsMs = _state.SimTimeMs;
                ev.EndTsMs = durationMs is null ? null : _state.SimTimeMs + Math.Max(0, durationMs.Value);

                _writer.TryEnqueue($"""
                                    UPDATE network_events SET active=TRUE, start_ts_ms={_state.SimTimeMs}, end_ts_ms={EndOrNull(ev.EndTsMs)} WHERE id={ev.Id};
                                    """);

                affected = GetAffectedItemsLocked(_state, ev);
                rerouted = Array.Empty<int>();

                if (string.Equals(ev.EventType, NetworkEventTypes.NewOrders, StringComparison.OrdinalIgnoreCase))
                {
                    created = CreateNewOrdersLocked(_state, ev);
                    affected = created;
                }
                else if (ev.IsRoadEffect || ev.IsDroneEffect)
                {
                    rerouted = RerouteAffectedLocked(_state, affected, $"{ev.EventType}#{ev.Id}");
                }

                PushUiLocked(_state, "event", $"已触发：{ev.Name}", null, null);
                snap = BuildSnapshotLocked(_state);
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            await Task.CompletedTask.ConfigureAwait(false);
            return new TriggerEventResult(affected, rerouted, created);
        }

        /// <summary>撤销指定网络事件，并返回受影响/重算统计。</summary>
        public async Task<TriggerEventResult> DeactivateNetworkEventAsync(int eventId, CancellationToken cancellationToken = default)
        {
            NetworkEventModel? ev;
            SandboxSnapshotDto? snap = null;
            int[] affected;
            int[] rerouted;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (!_state.NetworkEventsById.TryGetValue(eventId, out ev))
                {
                    throw new InvalidOperationException($"事件不存在：{eventId}");
                }

                if (!ev.Active)
                {
                    return new TriggerEventResult(Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>());
                }

                affected = ev.IsDroneEffect ? GetInFlightDroneItemIdsLocked(_state) : GetAffectedItemsLocked(_state, ev);
                ev.Active = false;
                ev.EndTsMs = _state.SimTimeMs;

                _writer.TryEnqueue($"""
                                    UPDATE network_events SET active=FALSE, end_ts_ms={_state.SimTimeMs} WHERE id={ev.Id};
                                    """);

                rerouted = ev.IsRoadEffect || ev.IsDroneEffect
                    ? RerouteAffectedLocked(_state, affected, $"{ev.EventType}#{ev.Id}:deactivate")
                    : Array.Empty<int>();

                PushUiLocked(_state, "event", $"{ev.Name} 已结束", null, null);
                snap = BuildSnapshotLocked(_state);
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            await Task.CompletedTask.ConfigureAwait(false);
            return new TriggerEventResult(affected, rerouted, Array.Empty<int>());
        }

        /// <summary>创建一个矩形区域的道路封控事件，并返回受影响/重算统计。</summary>
        public async Task<CreateNetworkEventResult> CreateBoxRoadClosureAsync(double[] bbox, long? durationMs, CancellationToken cancellationToken = default)
        {
            if (bbox is null || bbox.Length != 4)
            {
                throw new ArgumentOutOfRangeException(nameof(bbox), "bbox 必须是 [south, west, north, east] 四元数组。");
            }

            double south = bbox[0];
            double west = bbox[1];
            double north = bbox[2];
            double east = bbox[3];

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

            SandboxSnapshotDto? snap = null;
            int[] affected;
            int[] rerouted;
            int[] created = Array.Empty<int>();
            int eventId = 0;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                int maxId = _state.NetworkEventsById.Keys.DefaultIfEmpty(0).Max();
                eventId = Math.Max(9000, maxId + 1);
                while (_state.NetworkEventsById.ContainsKey(eventId))
                {
                    eventId++;
                }

                string name = $"框选封路#{eventId}";
                string scopeJson = JsonSerializer.Serialize(new
                {
                    type = "bbox",
                    bbox = new[]
                    {
                        south, west, north, east
                    }
                });
                const string paramsJson = "{}";

                long? endTsMs = null;
                if (durationMs is not null)
                {
                    long d = Math.Max(0, durationMs.Value);
                    long maxAdd = long.MaxValue - _state.SimTimeMs;
                    endTsMs = _state.SimTimeMs + Math.Min(d, maxAdd);
                }

                using JsonDocument scopeDoc = JsonDocument.Parse(scopeJson);
                using JsonDocument paramsDoc = JsonDocument.Parse(paramsJson);

                NetworkEventModel ev = new()
                {
                    Id = eventId,
                    Name = name,
                    EventType = NetworkEventTypes.RoadClosure,
                    Scope = scopeDoc.RootElement.Clone(),
                    Params = paramsDoc.RootElement.Clone(),
                    Active = true,
                    StartTsMs = _state.SimTimeMs,
                    EndTsMs = endTsMs,
                    Bbox = new[]
                    {
                        south, west, north, east
                    },
                    TimeFactor = 1.0,
                    CostFactor = 1.0,
                    ForCategory = null
                };

                _state.NetworkEventsById[eventId] = ev;

                _writer.TryEnqueue($"""
                                    INSERT INTO network_events (id, name, event_type, scope_json, params_json, active, start_ts_ms, end_ts_ms, created_at_ms)
                                    VALUES ({eventId}, {Lit(name)}, {Lit(ev.EventType)}, {Lit(scopeJson)}, {Lit(paramsJson)}, TRUE, {_state.SimTimeMs}, {EndOrNull(endTsMs)}, {_state.SimTimeMs});
                                    """);

                affected = GetAffectedItemsLocked(_state, ev);
                rerouted = RerouteAffectedLocked(_state, affected, $"{ev.EventType}#{ev.Id}:box");

                PushUiLocked(_state, "event", $"已触发：{ev.Name}", null, null);
                snap = BuildSnapshotLocked(_state);
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            await Task.CompletedTask.ConfigureAwait(false);
            return new CreateNetworkEventResult(eventId, affected, rerouted, created);
        }

        /// <summary>取消指定 item（会写入状态事件并触发必要的调度），并返回最新快照。</summary>
        public Task<SandboxSnapshotDto> CancelItemAsync(int itemId, CancellationToken cancellationToken = default)
        {
            SandboxSnapshotDto? snap = null;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (!_state.ItemsById.TryGetValue(itemId, out ItemModel? item))
                {
                    throw new InvalidOperationException($"物品不存在：{itemId}");
                }

                if (string.Equals(item.Status, ItemStatuses.Delivered, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"物品 {itemId} 已送达，无法取消。");
                }

                if (string.Equals(item.Status, ItemStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(BuildSnapshotLocked(_state));
                }

                VehicleModel? vehicle = null;
                if (item.AssignedVehicleId is not null && _state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out VehicleModel? v))
                {
                    vehicle = v;
                }

                GeoPoint pos = vehicle?.Position ?? _state.NodesById[item.FromNodeId].Position;

                item.Status = ItemStatuses.Cancelled;
                item.AssignedVehicleId = null;
                item.RoutePoints = null;

                _writer.TryEnqueue($"""
                                    UPDATE items SET status={Lit(ItemStatuses.Cancelled)}, assigned_vehicle_id=NULL, route_json=NULL, updated_at_ms={_state.SimTimeMs} WHERE id={item.Id};
                                    """);

                if (vehicle is not null && vehicle.CurrentItemId == item.Id)
                {
                    vehicle.Status = VehicleStatuses.Idle;
                    vehicle.CurrentItemId = null;
                    vehicle.RouteProgress = null;
                    _writer.TryEnqueue($"""
                                        UPDATE vehicles SET status={Lit(VehicleStatuses.Idle)}, current_item_id=NULL, updated_at_ms={_state.SimTimeMs} WHERE id={vehicle.Id};
                                        """);
                    EnqueueVehiclePositionEventLocked(_state, vehicle);
                }

                AppendItemStatusLocked(_state, item.Id, "已取消", pos, null);
                PushUiLocked(_state, "item", $"物品 {item.Id} 已取消", item.Id, vehicle?.Id);
                snap = BuildSnapshotLocked(_state);
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            return Task.FromResult(snap ?? EmptySnapshot());
        }

        /// <summary>为指定 item 重算路线（可指定 planType），并返回最新快照。</summary>
        public Task<SandboxSnapshotDto> RerouteItemAsync(int itemId, string? planType = null, CancellationToken cancellationToken = default)
        {
            SandboxSnapshotDto? snap = null;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (!_state.ItemsById.TryGetValue(itemId, out ItemModel? item))
                {
                    throw new InvalidOperationException($"物品不存在：{itemId}");
                }

                if (string.Equals(item.Status, ItemStatuses.Delivered, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"物品 {itemId} 已送达，无需重算。");
                }

                if (item.AssignedVehicleId is null || !_state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out VehicleModel? vehicle))
                {
                    throw new InvalidOperationException($"物品 {itemId} 尚未分配车辆。");
                }

                string targetKind = string.Equals(item.Status, ItemStatuses.Assigned, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Pickup
                    : string.Equals(item.Status, ItemStatuses.InTransit, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Dropoff
                    : string.Equals(vehicle.Status, VehicleStatuses.ToPickup, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Pickup
                    : RouteTargetKinds.Dropoff;

                int targetNodeId = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? item.FromNodeId : item.ToNodeId;
                GeoPoint targetPos = _state.NodesById[targetNodeId].Position;
                bool isDrone = string.Equals(vehicle.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);

                IReadOnlyList<RoadAreaEffect> roadEffects = GetActiveRoadEffectsLocked(_state);
                IReadOnlyList<double[]> noFlyBboxes = GetActiveNoFlyBboxesLocked(_state);

                string? overridePlanRaw = string.IsNullOrWhiteSpace(planType) ? null : planType.Trim();
                if (overridePlanRaw is not null)
                {
                    if (!TryParsePlanType(overridePlanRaw, out RoutePlanType parsed))
                    {
                        throw new InvalidOperationException($"未知的方案类型：{overridePlanRaw}（支持：{RoutePlanTypes.Fastest}/{RoutePlanTypes.Cheapest}/{RoutePlanTypes.Best}/{RoutePlanTypes.AirOnly}）");
                    }

                    if (parsed == RoutePlanType.AirOnly && !isDrone)
                    {
                        throw new InvalidOperationException("AIR_ONLY 只能用于无人机运力。该运单当前分配的不是无人机。");
                    }

                    item.PlanType = PlanTypeToString(parsed);
                    _writer.TryEnqueue($"""
                                        UPDATE items SET plan_type={Lit(item.PlanType)}, updated_at_ms={_state.SimTimeMs} WHERE id={item.Id};
                                        """);
                }

                RoutePlanType itemPlanType = ParsePlanType(item.PlanType);
                if (itemPlanType == RoutePlanType.AirOnly && !isDrone)
                {
                    throw new InvalidOperationException("运单方案 AIR_ONLY 仅支持无人机运力，但当前分配的不是无人机。");
                }

                RouteResult? route;
                if (isDrone)
                {
                    RoutePlanType planForGround = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase)
                        ? RoutePlanType.Fastest
                        : itemPlanType;
                    route = TryRouteDroneWithNoFlyFallbackLocked(vehicle, item, vehicle.Position, targetPos, planForGround, roadEffects, noFlyBboxes);
                }
                else
                {
                    RoutePlanType plan = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase)
                        ? RoutePlanType.Fastest
                        : itemPlanType;
                    route = _routing.TryRoute(vehicle.Position, targetPos, plan, roadEffects, item.Category);
                }

                if (route is null)
                {
                    vehicle.Status = VehicleStatuses.Stuck;
                    vehicle.RouteProgress = null;
                    _writer.TryEnqueue($"""
                                        UPDATE vehicles SET status={Lit(VehicleStatuses.Stuck)}, updated_at_ms={_state.SimTimeMs} WHERE id={vehicle.Id};
                                        """);
                    EnqueueVehiclePositionEventLocked(_state, vehicle);
                    AppendItemStatusLocked(_state, item.Id, "规划失败", vehicle.Position, LitJson(new
                    {
                        reason = "manual"
                    }));
                    PushUiLocked(_state, "item", $"物品 {item.Id} 仍无法规划路线", item.Id, vehicle.Id);
                    snap = BuildSnapshotLocked(_state);
                }
                else
                {
                    item.RoutePoints = route.Points.ToArray();
                    vehicle.RouteProgress = new VehicleRouteProgress
                    {
                        ItemId = item.Id,
                        Points = item.RoutePoints,
                        TargetNodeId = targetNodeId,
                        TargetKind = targetKind,
                        SegmentIndex = 0,
                        SegmentOffsetMeters = 0
                    };

                    if (string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Status = ItemStatuses.Assigned;
                        vehicle.Status = VehicleStatuses.ToPickup;
                    }
                    else
                    {
                        item.Status = ItemStatuses.InTransit;
                        vehicle.Status = VehicleStatuses.Delivering;
                    }

                    _writer.TryEnqueue($"""
                                        UPDATE items SET status={Lit(item.Status)}, route_json={Lit(RoadRouter.ToRouteJson(route))}, updated_at_ms={_state.SimTimeMs} WHERE id={item.Id};
                                        """);
                    _writer.TryEnqueue($"""
                                        UPDATE vehicles SET status={Lit(vehicle.Status)}, updated_at_ms={_state.SimTimeMs} WHERE id={vehicle.Id};
                                        """);

                    EnqueueVehiclePositionEventLocked(_state, vehicle);
                    AppendItemStatusLocked(_state, item.Id, "已重算路线", vehicle.Position, LitJson(new
                    {
                        reason = "manual"
                    }));
                    PushUiLocked(_state, "item", $"物品 {item.Id} 已手动重算路线", item.Id, vehicle.Id);
                    snap = BuildSnapshotLocked(_state);
                }
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            return Task.FromResult(snap ?? EmptySnapshot());
        }

        /// <summary>将指定车辆置为故障状态（可选原因），并返回最新快照。</summary>
        public Task<SandboxSnapshotDto> SetVehicleFaultAsync(int vehicleId, string? reason = null, CancellationToken cancellationToken = default)
        {
            SandboxSnapshotDto? snap = null;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (!_state.VehiclesById.TryGetValue(vehicleId, out VehicleModel? v))
                {
                    throw new InvalidOperationException($"车辆不存在：{vehicleId}");
                }

                v.Status = VehicleStatuses.Faulted;
                _writer.TryEnqueue($"""
                                    UPDATE vehicles SET status={Lit(VehicleStatuses.Faulted)}, updated_at_ms={_state.SimTimeMs} WHERE id={v.Id};
                                    """);
                EnqueueVehiclePositionEventLocked(_state, v);
                PushUiLocked(_state, "event", $"{v.Name} 故障{(string.IsNullOrWhiteSpace(reason) ? string.Empty : $"：{reason.Trim()}")}", v.CurrentItemId, v.Id);
                snap = BuildSnapshotLocked(_state);
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            return Task.FromResult(snap ?? EmptySnapshot());
        }

        /// <summary>恢复指定车辆到可用状态，并返回最新快照。</summary>
        public Task<SandboxSnapshotDto> RecoverVehicleAsync(int vehicleId, CancellationToken cancellationToken = default)
        {
            SandboxSnapshotDto? snap = null;

            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                if (!_state.VehiclesById.TryGetValue(vehicleId, out VehicleModel? v))
                {
                    throw new InvalidOperationException($"车辆不存在：{vehicleId}");
                }

                if (!string.Equals(v.Status, VehicleStatuses.Faulted, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(BuildSnapshotLocked(_state));
                }

                if (v.CurrentItemId is null)
                {
                    v.Status = VehicleStatuses.Idle;
                }
                else if (v.RouteProgress is not null)
                {
                    v.Status = string.Equals(v.RouteProgress.TargetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase)
                        ? VehicleStatuses.ToPickup
                        : VehicleStatuses.Delivering;
                }
                else
                {
                    v.Status = VehicleStatuses.Stuck;
                }

                _writer.TryEnqueue($"""
                                    UPDATE vehicles SET status={Lit(v.Status)}, updated_at_ms={_state.SimTimeMs} WHERE id={v.Id};
                                    """);
                EnqueueVehiclePositionEventLocked(_state, v);
                PushUiLocked(_state, "event", $"{v.Name} 已恢复", v.CurrentItemId, v.Id);
                snap = BuildSnapshotLocked(_state);
            }

            if (snap is not null)
            {
                _stream.PublishSnapshot(snap);
            }

            return Task.FromResult(snap ?? EmptySnapshot());
        }

        /// <summary>列出 items（对外 DTO）。</summary>
        public Task<IReadOnlyList<ItemDto>> ListItemsAsync()
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult<IReadOnlyList<ItemDto>>(Array.Empty<ItemDto>());
                }

                ItemDto[] list = _state.ItemsById.Values
                    .OrderByDescending(i => i.Priority)
                    .ThenBy(i => i.Id)
                    .Select(i => ToItemDtoLocked(_state, i))
                    .ToArray();
                return Task.FromResult<IReadOnlyList<ItemDto>>(list);
            }
        }

        /// <summary>返回调度计划树（用于 UI 展示与解释性调试）。</summary>
        public Task<PlanTreeDto> GetPlanTreeAsync()
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult(new PlanTreeDto(0, 0, Array.Empty<PlanTreePlanNodeDto>()));
                }

                ItemModel[] items = _state.ItemsById.Values
                    .OrderByDescending(i => i.Priority)
                    .ThenBy(i => i.Id)
                    .ToArray();

                PlanTreePlanNodeDto[] plans = items
                    .GroupBy(i => ParsePlanType(i.PlanType))
                    .OrderBy(g => (int)g.Key)
                    .Select(g => BuildPlanTreePlanNode(g.Key, g))
                    .Where(p => p.TotalCount > 0)
                    .ToArray();

                return Task.FromResult(new PlanTreeDto(_state.ScenarioId, _state.SimTimeMs, plans));
            }
        }

        /// <summary>列出节点（对外 DTO）。</summary>
        public Task<IReadOnlyList<NodeDto>> ListNodesAsync()
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult<IReadOnlyList<NodeDto>>(Array.Empty<NodeDto>());
                }

                NodeDto[] list = _state.NodesById.Values
                    .OrderBy(n => n.Id)
                    .Select(n => new NodeDto(
                        n.Id,
                        n.Name,
                        n.Kind,
                        n.Position.Lng,
                        n.Position.Lat,
                        n.Enabled,
                        n.MetaJson,
                        _state.SimTimeMs,
                        _state.SimTimeMs))
                    .ToArray();
                return Task.FromResult<IReadOnlyList<NodeDto>>(list);
            }
        }

        /// <summary>列出车辆（对外 DTO）。</summary>
        public Task<IReadOnlyList<VehicleDto>> ListVehiclesAsync()
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult<IReadOnlyList<VehicleDto>>(Array.Empty<VehicleDto>());
                }

                VehicleDto[] list = _state.VehiclesById.Values
                    .OrderBy(v => v.Id)
                    .Select(v => new VehicleDto(
                        v.Id,
                        v.Name,
                        v.VehicleType,
                        v.Status,
                        v.Position.Lng,
                        v.Position.Lat,
                        v.SpeedKmph,
                        v.PayloadKg,
                        v.CurrentItemId,
                        v.Enabled,
                        _state.SimTimeMs))
                    .ToArray();
                return Task.FromResult<IReadOnlyList<VehicleDto>>(list);
            }
        }

        /// <summary>获取单个 item（不存在返回 null）。</summary>
        public Task<ItemDto?> GetItemAsync(int itemId)
        {
            lock (_gate)
            {
                if (_state is null || !_state.ItemsById.TryGetValue(itemId, out ItemModel? item))
                {
                    return Task.FromResult<ItemDto?>(null);
                }

                return Task.FromResult<ItemDto?>(ToItemDtoLocked(_state, item));
            }
        }

        /// <summary>获取指定 item 的状态事件列表（按时间顺序）。</summary>
        public Task<IReadOnlyList<ItemStatusEventDto>> GetItemStatusAsync(int itemId)
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    return Task.FromResult<IReadOnlyList<ItemStatusEventDto>>(Array.Empty<ItemStatusEventDto>());
                }

                ItemStatusEventDto[] list = _state.ItemStatusEvents
                    .Where(e => e.ItemId == itemId)
                    .OrderBy(e => e.TsMs)
                    .Select(e => new ItemStatusEventDto(e.Id, e.ItemId, e.TsMs, e.EventType, e.Lng, e.Lat, e.DetailJson))
                    .ToArray();
                return Task.FromResult<IReadOnlyList<ItemStatusEventDto>>(list);
            }
        }

        /// <summary>
        /// 获取指定 item 的路线折线（plan 为空则使用 item 当前 planType）；不可用返回 null。
        /// </summary>
        public Task<RouteDto?> GetItemRouteAsync(int itemId, string? plan)
        {
            lock (_gate)
            {
                if (_state is null || !_state.ItemsById.TryGetValue(itemId, out ItemModel? item))
                {
                    return Task.FromResult<RouteDto?>(null);
                }

                GeoPoint from = _state.NodesById[item.FromNodeId].Position;
                GeoPoint to = _state.NodesById[item.ToNodeId].Position;
                RoutePlanType planType;
                if (!string.IsNullOrWhiteSpace(plan))
                {
                    if (!TryParsePlanType(plan, out planType))
                    {
                        return Task.FromResult<RouteDto?>(null);
                    }
                }
                else
                {
                    planType = ParsePlanType(item.PlanType);
                }

                RouteResult? route;
                RoutePlanType effectivePlanType = planType;
                if (planType == RoutePlanType.AirOnly)
                {
                    if (!item.AllowAir)
                    {
                        return Task.FromResult<RouteDto?>(null);
                    }

                    IReadOnlyList<double[]> noFlyBboxes = GetActiveNoFlyBboxesLocked(_state);
                    if (noFlyBboxes.Count > 0 && IsNoFlyBlocking(from, to, noFlyBboxes))
                    {
                        IReadOnlyList<RoadAreaEffect> effects = GetActiveRoadEffectsLocked(_state);
                        route = _routing.TryRoute(from, to, RoutePlanType.Best, effects, item.Category);
                        if (route is not null)
                        {
                            effectivePlanType = RoutePlanType.Best;
                        }
                        else
                        {
                            route = _air.TryRoute(from, to, noFlyBboxes, 55);
                            effectivePlanType = RoutePlanType.AirOnly;
                        }
                    }
                    else
                    {
                        route = _air.TryRoute(from, to, noFlyBboxes, 55);
                        effectivePlanType = RoutePlanType.AirOnly;
                        if (route is null)
                        {
                            IReadOnlyList<RoadAreaEffect> effects = GetActiveRoadEffectsLocked(_state);
                            route = _routing.TryRoute(from, to, RoutePlanType.Best, effects, item.Category);
                            effectivePlanType = RoutePlanType.Best;
                        }
                    }
                }
                else
                {
                    IReadOnlyList<RoadAreaEffect> effects = GetActiveRoadEffectsLocked(_state);
                    route = _routing.TryRoute(from, to, planType, effects, item.Category);
                }

                if (route is null)
                {
                    return Task.FromResult<RouteDto?>(null);
                }

                double[][] polyline = route.Points.Select(p => new[]
                {
                    p.Lng, p.Lat
                }).ToArray();
                return Task.FromResult<RouteDto?>(new RouteDto(PlanTypeToString(effectivePlanType), polyline));
            }
        }

        /// <summary>
        /// 手动算路：给定起点/终点坐标，立即返回路线折线（用于前端“地图选点算路”交互）。
        /// </summary>
        public Task<RouteDto?> GetAdHocRouteAsync(double[] start, double[] end, string? planType)
        {
            lock (_gate)
            {
                if (_state is null)
                {
                    throw new InvalidOperationException("场景未加载。");
                }

                GeoPoint startPoint = ParseLngLat(start, "start");
                GeoPoint endPoint = ParseLngLat(end, "end");

                if (!TryParsePlanType(planType, out RoutePlanType parsed))
                {
                    string raw = planType?.Trim() ?? string.Empty;
                    throw new InvalidOperationException($"未知的方案类型：{raw}（支持：FASTEST/CHEAPEST/BEST）");
                }

                if (parsed == RoutePlanType.AirOnly)
                {
                    throw new InvalidOperationException("AIR_ONLY 暂不支持手动算路（仅空运）。");
                }

                // 手动选点允许“随便点”：把起终点吸附到最近路网节点，避免因为离路网较远导致 404。
                // 这里用“场景 bbox 对角线”作为上限，兼顾可用性与性能。
                double maxSnapMeters = 50_000.0;
                ScenarioDefinition? scenario = _scenarios.CurrentScenario;
                if (scenario?.Bbox is {Length: 4})
                {
                    double south = scenario.Bbox[0];
                    double west = scenario.Bbox[1];
                    double north = scenario.Bbox[2];
                    double east = scenario.Bbox[3];
                    double diag = GeoUtils.HaversineDistanceMeters(new GeoPoint(west, south), new GeoPoint(east, north));
                    if (double.IsFinite(diag) && diag > 0)
                    {
                        maxSnapMeters = Math.Clamp(diag, 10_000.0, 120_000.0);
                    }
                }

                if (!_routing.TrySnapToRoad(startPoint, maxSnapMeters, out GeoPoint snappedStart, out _))
                {
                    return Task.FromResult<RouteDto?>(null);
                }
                if (!_routing.TrySnapToRoad(endPoint, maxSnapMeters, out GeoPoint snappedEnd, out _))
                {
                    return Task.FromResult<RouteDto?>(null);
                }

                IReadOnlyList<RoadAreaEffect> effects = GetActiveRoadEffectsLocked(_state);
                RouteResult? route = _routing.TryRoute(snappedStart, snappedEnd, parsed, effects, itemCategory: null);
                if (route is null)
                {
                    return Task.FromResult<RouteDto?>(null);
                }

                double[][] polyline = route.Points.Select(p => new[]
                {
                    p.Lng, p.Lat
                }).ToArray();
                return Task.FromResult<RouteDto?>(new RouteDto(PlanTypeToString(parsed), polyline));
            }
        }

        private void EnsureLoopStartedLocked()
        {
            if (_loopTask is not null)
            {
                return;
            }

            _loopCts = new CancellationTokenSource();
            CancellationToken token = _loopCts.Token;
            _loopTask = Task.Run(() => RunLoopAsync(token), token);
        }

        private async Task RunLoopAsync(CancellationToken cancellationToken)
        {
            Stopwatch sw = Stopwatch.StartNew();
            long lastReal = sw.ElapsedMilliseconds;
            long lastPublishRealMs = 0L;
            PeriodicTimer timer = new(TimeSpan.FromMilliseconds(100));

            try
            {
                while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    long nowReal = sw.ElapsedMilliseconds;
                    long deltaReal = Math.Max(0, nowReal - lastReal);
                    lastReal = nowReal;

                    SandboxSnapshotDto? snap = null;
                    bool shouldPing = false;

                    lock (_gate)
                    {
                        if (_state is null || !_state.Running)
                        {
                            break;
                        }

                        long deltaSim = (long)Math.Round(deltaReal * _state.TimeScale);
                        TickLocked(_state, deltaSim);

                        if (nowReal - lastPublishRealMs >= 250)
                        {
                            lastPublishRealMs = nowReal;
                            snap = BuildSnapshotLocked(_state);
                        }

                        shouldPing = nowReal % 5_000 < 120;
                    }

                    if (snap is not null)
                    {
                        _stream.PublishSnapshot(snap);
                    }

                    if (shouldPing)
                    {
                        _stream.PublishPing(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                timer.Dispose();
            }
        }

        private void TickLocked(SandboxState state, long deltaSimMs)
        {
            state.SimTimeMs += Math.Max(0, deltaSimMs);

            ExpireEventsLocked(state);
            AssignPendingItemsLocked(state);
            MoveVehiclesLocked(state, deltaSimMs);
        }

        private void ExpireEventsLocked(SandboxState state)
        {
            foreach (NetworkEventModel ev in state.NetworkEventsById.Values)
            {
                if (!ev.Active || ev.EndTsMs is null)
                {
                    continue;
                }

                if (state.SimTimeMs < ev.EndTsMs.Value)
                {
                    continue;
                }

                ev.Active = false;
                _writer.TryEnqueue($"""UPDATE network_events SET active=FALSE, end_ts_ms={ev.EndTsMs.Value} WHERE id={ev.Id};""");
                PushUiLocked(state, "event", $"{ev.Name} 已结束");

                // 禁飞结束：无人机应尝试重新起飞（回到空中算路），避免一直“落地跑”。
                if (ev.IsDroneEffect)
                {
                    int[] affected = GetInFlightDroneItemIdsLocked(state);
                    if (affected.Length > 0)
                    {
                        RerouteAffectedLocked(state, affected, $"{ev.EventType}#{ev.Id}:expire");
                    }
                }
            }
        }

        private void AssignPendingItemsLocked(SandboxState state)
        {
            VehicleModel[] idleVehicles = state.VehiclesById.Values.Where(v => v.Enabled && v.Status == VehicleStatuses.Idle).ToArray();
            if (idleVehicles.Length == 0)
            {
                return;
            }

            ItemModel[] pending = state.ItemsById.Values
                .Where(i => i.Status == ItemStatuses.Created && i.AssignedVehicleId is null)
                .OrderByDescending(i => i.Priority)
                .ThenBy(i => i.Id)
                .ToArray();

            if (pending.Length == 0)
            {
                return;
            }

            foreach (ItemModel item in pending)
            {
                VehicleAssignment? assignment = FindBestAssignmentLocked(state, item, idleVehicles);
                if (assignment is null)
                {
                    continue;
                }

                VehicleModel vehicle = assignment.Vehicle;
                item.RoutePoints = assignment.PickupPoints;
                vehicle.Status = VehicleStatuses.ToPickup;
                vehicle.CurrentItemId = item.Id;
                vehicle.RouteProgress = assignment.PickupPoints.Length == 0
                    ? null
                    : new VehicleRouteProgress
                    {
                        ItemId = item.Id,
                        Points = assignment.PickupPoints,
                        TargetNodeId = item.FromNodeId,
                        TargetKind = RouteTargetKinds.Pickup,
                        SegmentIndex = 0,
                        SegmentOffsetMeters = 0
                    };
                vehicle.LastPersistedAtMs = state.SimTimeMs;

                item.AssignedVehicleId = vehicle.Id;
                item.Status = ItemStatuses.Assigned;

                string routeJson = item.RoutePoints is null ? "NULL" : Lit(RoadRouter.ToRouteJson(new RouteResult(item.RoutePoints, 0, 0)));
                _writer.TryEnqueue($"""
                                    UPDATE items SET status={Lit(ItemStatuses.Assigned)}, assigned_vehicle_id={vehicle.Id}, route_json={routeJson}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                                    """);
                _writer.TryEnqueue($"""
                                    UPDATE vehicles SET status={Lit(VehicleStatuses.ToPickup)}, current_item_id={item.Id}, lng={D(vehicle.Position.Lng)}, lat={D(vehicle.Position.Lat)}, updated_at_ms={state.SimTimeMs} WHERE id={vehicle.Id};
                                    """);
                EnqueueVehiclePositionEventLocked(state, vehicle);

                AppendItemStatusLocked(state, item.Id, "已分配", vehicle.Position, null);
                PushUiLocked(state, "item", $"物品 {item.Id} 已分配 → {vehicle.Name}", item.Id, vehicle.Id);

                idleVehicles = idleVehicles.Where(v => v.Id != vehicle.Id).ToArray();
                if (idleVehicles.Length == 0)
                {
                    break;
                }
            }
        }

        private sealed record VehicleAssignment(VehicleModel Vehicle, GeoPoint[] PickupPoints);

        private static bool IsNoFlyBlocking(in GeoPoint start, in GeoPoint end, IReadOnlyList<double[]> noFlyBboxes)
        {
            foreach (double[] z in noFlyBboxes)
            {
                if (GeoUtils.BboxContains(z, start.Lng, start.Lat) || GeoUtils.BboxContains(z, end.Lng, end.Lat))
                {
                    return true;
                }

                if (GeoUtils.SegmentIntersectsBbox(start, end, z))
                {
                    return true;
                }
            }

            return false;
        }

        private static RoutePlanType NormalizeDroneGroundFallbackPlan(RoutePlanType planType)
        {
            return planType == RoutePlanType.AirOnly ? RoutePlanType.Best : planType;
        }

        private RouteResult? TryRouteDroneWithNoFlyFallbackLocked(
            VehicleModel drone,
            ItemModel item,
            in GeoPoint start,
            in GeoPoint end,
            RoutePlanType planForGround,
            IReadOnlyList<RoadAreaEffect> roadEffects,
            IReadOnlyList<double[]> noFlyBboxes)
        {
            if (noFlyBboxes.Count > 0 && IsNoFlyBlocking(start, end, noFlyBboxes))
            {
                RoutePlanType groundPlan = NormalizeDroneGroundFallbackPlan(planForGround);
                RouteResult? ground = _routing.TryRoute(start, end, groundPlan, roadEffects, item.Category);
                if (ground is not null)
                {
                    return ground;
                }
            }

            RouteResult? air = _air.TryRoute(start, end, noFlyBboxes, drone.SpeedKmph);
            if (air is not null)
            {
                return air;
            }

            RoutePlanType fallbackPlan = NormalizeDroneGroundFallbackPlan(planForGround);
            return _routing.TryRoute(start, end, fallbackPlan, roadEffects, item.Category);
        }

        private VehicleAssignment? FindBestAssignmentLocked(SandboxState state, ItemModel item, IReadOnlyList<VehicleModel> idleVehicles)
        {
            if (!state.NodesById.TryGetValue(item.FromNodeId, out NodeModel? fromNode) || !state.NodesById.TryGetValue(item.ToNodeId, out NodeModel? toNode))
            {
                return null;
            }

            IReadOnlyList<RoadAreaEffect> roadEffects = GetActiveRoadEffectsLocked(state);
            IReadOnlyList<double[]> noFlyBboxes = GetActiveNoFlyBboxesLocked(state);
            RoutePlanType planToDropoff = ParsePlanType(item.PlanType);
            double allowedSeconds = (item.DeadlineAtMs - state.SimTimeMs) / 1000.0;
            double penaltyFactor = GetDeadlinePenaltyFactor(item.Category);

            VehicleModel? bestVehicle = null;
            GeoPoint[]? bestPickupPoints = null;
            double bestCost = double.PositiveInfinity;

            foreach (VehicleModel v in idleVehicles)
            {
                if (!v.Enabled || v.Status != VehicleStatuses.Idle)
                {
                    continue;
                }

                if (item.WeightKg > v.PayloadKg + 1e-6)
                {
                    continue;
                }

                bool isDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
                if (planToDropoff == RoutePlanType.AirOnly && !isDrone)
                {
                    continue;
                }

                if (isDrone && !item.AllowAir)
                {
                    continue;
                }

                // 两段路：vehicle -> pickup（优先 FASTEST） + pickup -> dropoff（按 item.planType）。
                RouteResult? toPickup = isDrone
                    ? TryRouteDroneWithNoFlyFallbackLocked(v, item, v.Position, fromNode.Position, RoutePlanType.Fastest, roadEffects, noFlyBboxes)
                    : _routing.TryRoute(v.Position, fromNode.Position, RoutePlanType.Fastest, roadEffects, item.Category);
                if (toPickup is null)
                {
                    continue;
                }

                RouteResult? pickupToDrop = isDrone
                    ? TryRouteDroneWithNoFlyFallbackLocked(v, item, fromNode.Position, toNode.Position, planToDropoff, roadEffects, noFlyBboxes)
                    : _routing.TryRoute(fromNode.Position, toNode.Position, planToDropoff, roadEffects, item.Category);
                if (pickupToDrop is null)
                {
                    continue;
                }

                double totalMeters = toPickup.TotalLengthMeters + pickupToDrop.TotalLengthMeters;
                double speedMps = Math.Max(0.1, v.SpeedKmph * (1000.0 / 3600.0));
                double etaSeconds = totalMeters / speedMps;

                double lateness = Math.Max(0.0, etaSeconds - allowedSeconds);
                double cost = etaSeconds + lateness * penaltyFactor;

                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestVehicle = v;
                    bestPickupPoints = toPickup.Points.ToArray();
                }
            }

            return bestVehicle is null || bestPickupPoints is null ? null : new VehicleAssignment(bestVehicle, bestPickupPoints);
        }

        private VehicleRouteProgress? BuildRouteProgressToNodeLocked(
            SandboxState state,
            VehicleModel vehicle,
            ItemModel item,
            int targetNodeId,
            string targetKind,
            in GeoPoint targetPos,
            RoutePlanType plan)
        {
            IReadOnlyList<RoadAreaEffect> effects = GetActiveRoadEffectsLocked(state);
            RouteResult? route = _routing.TryRoute(vehicle.Position, targetPos, plan, effects, item.Category);
            if (route is null)
            {
                return null;
            }

            item.RoutePoints = route.Points.ToArray();
            return new VehicleRouteProgress
            {
                ItemId = item.Id,
                Points = item.RoutePoints,
                TargetNodeId = targetNodeId,
                TargetKind = targetKind,
                SegmentIndex = 0,
                SegmentOffsetMeters = 0
            };
        }

        private IReadOnlyList<RoadAreaEffect> GetActiveRoadEffectsLocked(SandboxState state)
        {
            List<RoadAreaEffect> list = new();
            foreach (NetworkEventModel e in state.NetworkEventsById.Values)
            {
                if (!e.Active || !e.IsRoadEffect || e.Bbox is null)
                {
                    continue;
                }

                list.Add(new RoadAreaEffect(
                    e.Id,
                    e.Name,
                    e.EventType,
                    e.Bbox,
                    e.Active,
                    e.TimeFactor,
                    e.CostFactor,
                    e.ForCategory));
            }

            return list;
        }

        private static IReadOnlyList<double[]> GetActiveNoFlyBboxesLocked(SandboxState state)
        {
            return state.NetworkEventsById.Values
                .Where(e => e.Active && e.IsDroneEffect && e.Bbox is not null)
                .Select(e => e.Bbox!)
                .ToArray();
        }

        private void MoveVehiclesLocked(SandboxState state, long deltaSimMs)
        {
            if (deltaSimMs <= 0)
            {
                return;
            }

            double deltaSeconds = deltaSimMs / 1000.0;

            foreach (VehicleModel v in state.VehiclesById.Values)
            {
                if (!v.Enabled)
                {
                    continue;
                }

                if (string.Equals(v.Status, VehicleStatuses.Faulted, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (v.RouteProgress is null || v.CurrentItemId is null)
                {
                    continue;
                }

                if (!state.ItemsById.TryGetValue(v.CurrentItemId.Value, out ItemModel? item))
                {
                    v.Status = VehicleStatuses.Idle;
                    v.CurrentItemId = null;
                    v.RouteProgress = null;
                    continue;
                }

                double speedMps = Math.Max(0.1, v.SpeedKmph * (1000.0 / 3600.0));
                double speedFactor = ComputeMovementSpeedFactorLocked(state, v, item);
                double metersToMove = speedMps * speedFactor * deltaSeconds;
                AdvanceAlongRoute(v, metersToMove);

                if (state.SimTimeMs - v.LastPersistedAtMs >= 1_000)
                {
                    v.LastPersistedAtMs = state.SimTimeMs;
                    _writer.TryEnqueue($"""
                                        UPDATE vehicles SET lng={D(v.Position.Lng)}, lat={D(v.Position.Lat)}, updated_at_ms={state.SimTimeMs} WHERE id={v.Id};
                                        """);
                    EnqueueVehiclePositionEventLocked(state, v);
                }

                if (v.RouteProgress is not null && IsRouteFinished(v.RouteProgress))
                {
                    if (string.Equals(v.RouteProgress.TargetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase))
                    {
                        ArrivePickupLocked(state, v, item);
                    }
                    else
                    {
                        CompleteDeliveryLocked(state, v, item);
                    }
                }
            }
        }

        private void ArrivePickupLocked(SandboxState state, VehicleModel v, ItemModel item)
        {
            if (v.CurrentItemId is null || v.CurrentItemId.Value != item.Id)
            {
                return;
            }

            item.Status = ItemStatuses.InTransit;
            v.Status = VehicleStatuses.Delivering;

            IReadOnlyList<RoadAreaEffect> roadEffects = GetActiveRoadEffectsLocked(state);
            IReadOnlyList<double[]> noFlyBboxes = GetActiveNoFlyBboxesLocked(state);
            RoutePlanType plan = ParsePlanType(item.PlanType);
            GeoPoint dropPos = state.NodesById[item.ToNodeId].Position;
            bool isDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
            RouteResult? route = isDrone
                ? TryRouteDroneWithNoFlyFallbackLocked(v, item, v.Position, dropPos, plan, roadEffects, noFlyBboxes)
                : _routing.TryRoute(v.Position, dropPos, plan, roadEffects, item.Category);
            if (route is null)
            {
                // 无法继续算路：保留任务与车辆占用，等待人工处理（前端可做“手动重算/取消”）。
                v.Status = VehicleStatuses.Stuck;
                v.RouteProgress = null;
                PushUiLocked(state, "item", $"物品 {item.Id} 无法规划到目的地", item.Id, v.Id);
                return;
            }

            item.RoutePoints = route.Points.ToArray();
            v.RouteProgress = new VehicleRouteProgress
            {
                ItemId = item.Id,
                Points = item.RoutePoints,
                TargetNodeId = item.ToNodeId,
                TargetKind = RouteTargetKinds.Dropoff,
                SegmentIndex = 0,
                SegmentOffsetMeters = 0
            };

            _writer.TryEnqueue($"""
                                UPDATE items SET status={Lit(ItemStatuses.InTransit)}, route_json={Lit(RoadRouter.ToRouteJson(route))}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                                """);
            _writer.TryEnqueue($"""
                                UPDATE vehicles SET status={Lit(VehicleStatuses.Delivering)}, lng={D(v.Position.Lng)}, lat={D(v.Position.Lat)}, updated_at_ms={state.SimTimeMs} WHERE id={v.Id};
                                """);
            EnqueueVehiclePositionEventLocked(state, v);

            AppendItemStatusLocked(state, item.Id, "已取货", v.Position, null);
            PushUiLocked(state, "item", $"物品 {item.Id} 已取货", item.Id, v.Id);
        }

        private void CompleteDeliveryLocked(SandboxState state, VehicleModel v, ItemModel item)
        {
            if (v.CurrentItemId is null || v.CurrentItemId.Value != item.Id)
            {
                return;
            }

            item.Status = ItemStatuses.Delivered;
            v.Status = VehicleStatuses.Idle;
            v.CurrentItemId = null;
            v.RouteProgress = null;

            _writer.TryEnqueue($"""
                                UPDATE items SET status={Lit(ItemStatuses.Delivered)}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                                """);
            _writer.TryEnqueue($"""
                                UPDATE vehicles SET status={Lit(VehicleStatuses.Idle)}, current_item_id=NULL, updated_at_ms={state.SimTimeMs} WHERE id={v.Id};
                                """);
            EnqueueVehiclePositionEventLocked(state, v);

            AppendItemStatusLocked(state, item.Id, "已送达", v.Position, null);
            PushUiLocked(state, "item", $"物品 {item.Id} 已送达", item.Id, v.Id);
        }

        private static void AdvanceAlongRoute(VehicleModel v, double metersToMove)
        {
            VehicleRouteProgress? rp = v.RouteProgress;
            if (rp is null || rp.Points.Length < 2)
            {
                return;
            }

            while (metersToMove > 0 && rp.SegmentIndex < rp.Points.Length - 1)
            {
                GeoPoint a = rp.Points[rp.SegmentIndex];
                GeoPoint b = rp.Points[rp.SegmentIndex + 1];
                double segLen = GeoUtils.HaversineDistanceMeters(a, b);
                if (segLen <= 0.01)
                {
                    rp.SegmentIndex++;
                    rp.SegmentOffsetMeters = 0;
                    continue;
                }

                double remainingSeg = segLen - rp.SegmentOffsetMeters;
                if (metersToMove < remainingSeg)
                {
                    rp.SegmentOffsetMeters += metersToMove;
                    double t = rp.SegmentOffsetMeters / segLen;
                    v.Position = GeoUtils.Lerp(a, b, t);
                    metersToMove = 0;
                    return;
                }

                metersToMove -= remainingSeg;
                rp.SegmentIndex++;
                rp.SegmentOffsetMeters = 0;
                v.Position = b;
            }
        }

        private static bool IsRouteFinished(VehicleRouteProgress rp)
        {
            return rp.Points.Length >= 2 && rp.SegmentIndex >= rp.Points.Length - 1;
        }

        private int[] GetAffectedItemsLocked(SandboxState state, NetworkEventModel ev)
        {
            if (ev.Bbox is null)
            {
                return Array.Empty<int>();
            }

            bool isNoFly = string.Equals(ev.EventType, NetworkEventTypes.NoFlyZone, StringComparison.OrdinalIgnoreCase);
            bool isRoad = ev.IsRoadEffect;

            List<int> list = new();
            foreach (ItemModel item in state.ItemsById.Values)
            {
                if (item.AssignedVehicleId is null || item.RoutePoints is null)
                {
                    continue;
                }

                if (!state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out VehicleModel? v))
                {
                    continue;
                }

                bool vehicleIsDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
                if (isNoFly && !vehicleIsDrone)
                {
                    continue;
                }

                if (isRoad && vehicleIsDrone)
                {
                    continue;
                }

                if (RouteIntersectsBbox(item.RoutePoints, ev.Bbox))
                {
                    list.Add(item.Id);
                }
            }

            return list.ToArray();
        }

        private static int[] GetInFlightDroneItemIdsLocked(SandboxState state)
        {
            List<int> list = new();

            foreach (ItemModel item in state.ItemsById.Values)
            {
                if (item.AssignedVehicleId is null || item.RoutePoints is null)
                {
                    continue;
                }

                if (string.Equals(item.Status, ItemStatuses.Delivered, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out VehicleModel? v) || v.RouteProgress is null)
                {
                    continue;
                }

                if (!string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!item.AllowAir)
                {
                    continue;
                }

                list.Add(item.Id);
            }

            return list.ToArray();
        }

        private static readonly PlanTreeBucketDef[] PlanTreePriorityBuckets =
        {
            new("P0", "P0（≥90）"), new("P1", "P1（80–89）"), new("P2", "P2（70–79）"), new("P3", "P3（60–69）"), new("P4", "P4（<60）")
        };

        private sealed record PlanTreeBucketDef(string Id, string Label);

        private static PlanTreePlanNodeDto BuildPlanTreePlanNode(RoutePlanType planType, IEnumerable<ItemModel> items)
        {
            Dictionary<string, List<PlanTreeItemNodeDto>> buckets = new(StringComparer.Ordinal);
            foreach (PlanTreeBucketDef def in PlanTreePriorityBuckets)
            {
                buckets[def.Id] = new List<PlanTreeItemNodeDto>();
            }

            foreach (ItemModel item in items.OrderByDescending(i => i.Priority).ThenBy(i => i.Id))
            {
                string bucketId = GetPriorityBucketId(item.Priority);
                if (!buckets.TryGetValue(bucketId, out List<PlanTreeItemNodeDto>? list))
                {
                    continue;
                }

                list.Add(new PlanTreeItemNodeDto(
                    item.Id,
                    item.Title,
                    item.Status,
                    item.Category,
                    item.Priority,
                    item.DeadlineAtMs,
                    item.AssignedVehicleId));
            }

            List<PlanTreeBucketNodeDto> outBuckets = new();
            foreach (PlanTreeBucketDef def in PlanTreePriorityBuckets)
            {
                List<PlanTreeItemNodeDto> list = buckets[def.Id];
                if (list.Count == 0)
                {
                    continue;
                }

                outBuckets.Add(new PlanTreeBucketNodeDto(def.Id, def.Label, list.Count, list));
            }

            return new PlanTreePlanNodeDto(PlanTypeToString(planType), outBuckets.Sum(b => b.Count), outBuckets);
        }

        private static string GetPriorityBucketId(double priority)
        {
            if (priority >= 90.0) return "P0";
            if (priority >= 80.0) return "P1";
            if (priority >= 70.0) return "P2";
            if (priority >= 60.0) return "P3";
            return "P4";
        }

        private int ApplyDispatchingPolicyToCreatedItemsLocked(SandboxState state, ItemDispatchingSettings settings)
        {
            int changed = 0;

            foreach (ItemModel item in state.ItemsById.Values)
            {
                if (item.AssignedVehicleId is not null)
                {
                    continue;
                }

                if (!string.Equals(item.Status, ItemStatuses.Created, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(
                    state.SimTimeMs,
                    item.DeadlineAtMs,
                    item.WeightKg,
                    item.DeclaredValue,
                    item.Category,
                    item.AllowAir,
                    settings);

                bool updated = false;

                if (Math.Abs(item.Priority - decision.Priority) > 1e-6)
                {
                    item.Priority = decision.Priority;
                    updated = true;
                }

                if (!string.Equals(item.PlanType, decision.PlanType, StringComparison.OrdinalIgnoreCase))
                {
                    item.PlanType = decision.PlanType;
                    updated = true;
                }

                if (!updated)
                {
                    continue;
                }

                changed++;

                _writer.TryEnqueue($"""
                                    UPDATE items SET priority={D(item.Priority)}, plan_type={Lit(item.PlanType)}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                                    """);
            }

            return changed;
        }

        private int[] RerouteAffectedLocked(SandboxState state, int[] affectedItemIds, string reason)
        {
            IReadOnlyList<RoadAreaEffect> roadEffects = GetActiveRoadEffectsLocked(state);
            IReadOnlyList<double[]> noFlyBboxes = GetActiveNoFlyBboxesLocked(state);
            List<int> rerouted = new();

            foreach (int itemId in affectedItemIds)
            {
                if (!state.ItemsById.TryGetValue(itemId, out ItemModel? item) || item.AssignedVehicleId is null)
                {
                    continue;
                }

                if (!state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out VehicleModel? v) || v.RouteProgress is null)
                {
                    continue;
                }

                string targetKind = v.RouteProgress.TargetKind;
                int targetNodeId = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? item.FromNodeId : item.ToNodeId;
                GeoPoint targetPos = state.NodesById[targetNodeId].Position;
                RoutePlanType plan = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? RoutePlanType.Fastest : ParsePlanType(item.PlanType);
                bool isDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
                RouteResult? route = isDrone
                    ? TryRouteDroneWithNoFlyFallbackLocked(v, item, v.Position, targetPos, plan, roadEffects, noFlyBboxes)
                    : _routing.TryRoute(v.Position, targetPos, plan, roadEffects, item.Category);
                if (route is null)
                {
                    continue;
                }

                item.RoutePoints = route.Points.ToArray();
                v.RouteProgress = new VehicleRouteProgress
                {
                    ItemId = item.Id,
                    Points = item.RoutePoints,
                    TargetNodeId = targetNodeId,
                    TargetKind = targetKind,
                    SegmentIndex = 0,
                    SegmentOffsetMeters = 0
                };

                rerouted.Add(item.Id);
                _writer.TryEnqueue($"""
                                    UPDATE items SET route_json={Lit(RoadRouter.ToRouteJson(route))}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                                    """);
                EnqueueVehiclePositionEventLocked(state, v);

                AppendItemStatusLocked(state, item.Id, "已重算路线", v.Position, LitJson(new
                {
                    reason
                }));
                PushUiLocked(state, "item", $"物品 {item.Id} 已重算路线", item.Id, v.Id);
            }

            return rerouted.ToArray();
        }

        private int[] CreateNewOrdersLocked(SandboxState state, NetworkEventModel ev)
        {
            int count = TryGetInt(ev.Params, "count", 1);
            string? kind = TryGetString(ev.Params, "kind", "normal");
            int deadlineMinutes = TryGetInt(ev.Params, "deadlineMinutes", 60);

            Random rng = new(ev.Id + (int)(state.SimTimeMs % 10_000));
            List<int> created = new();

            for (int i = 0; i < count; i++)
            {
                int id = state.NextItemId++;
                (int from, int to, string? title, string category) = kind switch
                {
                    ItemCategories.Medical => (rng.Next(0, 2) == 0 ? 1 : 2, rng.Next(0, 2) == 0 ? 3 : 4, $"医疗急单#{id}", ItemCategories.Medical),
                    ItemCategories.Venue => (10, 7, $"场馆补给#{id}", ItemCategories.Venue),
                    _ => (rng.Next(0, 3) switch { 0 => 1, 1 => 2, _ => 10 }, new[]
                        {
                            5, 6, 11
                        }[rng.Next(3)], $"新订单#{id}", ItemCategories.Relief)
                };

                long deadline = state.SimTimeMs + deadlineMinutes * 60_000L;

                (double weightKg, double declaredValue) = kind switch
                {
                    ItemCategories.Medical => (0.6 + rng.NextDouble() * 3.0, 3500 + rng.NextDouble() * 7000),
                    ItemCategories.Venue => (6.0 + rng.NextDouble() * 18.0, 600 + rng.NextDouble() * 2500),
                    _ => (4.0 + rng.NextDouble() * 35.0, 200 + rng.NextDouble() * 1500)
                };

                bool allowAir = kind == ItemCategories.Medical
                    ? weightKg <= _dispatchSettings.MaxAirWeightKg && rng.NextDouble() < 0.55
                    : weightKg <= _dispatchSettings.MaxAirWeightKg && rng.NextDouble() < 0.12;

                ItemDispatchDecision decision = ItemDispatchingPolicy.Decide(state.SimTimeMs, deadline, weightKg, declaredValue, category, allowAir, _dispatchSettings);

                ItemModel item = new()
                {
                    Id = id,
                    Title = title,
                    Category = category,
                    FromNodeId = from,
                    ToNodeId = to,
                    AllowAir = allowAir,
                    DeadlineAtMs = deadline,
                    WeightKg = weightKg,
                    DeclaredValue = declaredValue,
                    Priority = decision.Priority,
                    PlanType = decision.PlanType,
                    Status = ItemStatuses.Created,
                    AssignedVehicleId = null,
                    RoutePoints = null
                };

                state.ItemsById[id] = item;
                created.Add(id);

                _writer.TryEnqueue($"""
                                    INSERT INTO items (id, title, category, from_node_id, to_node_id, allow_air, deadline_at_ms, weight_kg, declared_value, priority, plan_type, status, assigned_vehicle_id, route_json, created_at_ms, updated_at_ms)
                                    VALUES ({id}, {Lit(title)}, {Lit(category)}, {from}, {to}, {allowAir.ToString().ToUpperInvariant()}, {deadline}, {D(item.WeightKg)}, {D(item.DeclaredValue)}, {D(item.Priority)}, {Lit(item.PlanType)}, {Lit(item.Status)}, NULL, NULL, {state.SimTimeMs}, {state.SimTimeMs});
                                    """);
            }

            PushUiLocked(state, "event", $"已创建新订单：{created.Count}");
            return created.ToArray();
        }

        private void AppendItemStatusLocked(SandboxState state, int itemId, string eventType, in GeoPoint pos, string? detailJson)
        {
            int id = state.NextItemStatusEventId++;
            ItemStatusEventModel e = new(id, itemId, state.SimTimeMs, eventType, pos.Lng, pos.Lat, detailJson);
            state.ItemStatusEvents.Add(e);

            _writer.TryEnqueue($"""
                                INSERT INTO item_status_events (id, item_id, ts_ms, event_type, lng, lat, detail_json)
                                VALUES ({id}, {itemId}, {state.SimTimeMs}, {Lit(eventType)}, {D(pos.Lng)}, {D(pos.Lat)}, {detailJson ?? "NULL"});
                                """);
        }

        private void EnqueueVehiclePositionEventLocked(SandboxState state, VehicleModel vehicle)
        {
            string id = Guid.NewGuid().ToString("N");
            _writer.TryEnqueue($"""
                                INSERT INTO vehicle_position_events (id, scenario_id, vehicle_id, ts_ms, lng, lat, status, current_item_id)
                                VALUES ({Lit(id)}, {state.ScenarioId}, {vehicle.Id}, {state.SimTimeMs}, {D(vehicle.Position.Lng)}, {D(vehicle.Position.Lat)}, {Lit(vehicle.Status)}, {IOrNull(vehicle.CurrentItemId)});
                                """);
        }

        private static bool RouteIntersectsBbox(IReadOnlyList<GeoPoint> points, double[] bbox)
        {
            return GeoUtils.PolylineIntersectsBbox(points, bbox);
        }

        private static NetworkEventModel ParseEvent(NetworkEventSeed seed)
        {
            using JsonDocument scopeDoc = JsonDocument.Parse(seed.ScopeJson);
            using JsonDocument paramsDoc = JsonDocument.Parse(seed.ParamsJson);
            JsonElement scopeRoot = scopeDoc.RootElement.Clone();
            JsonElement paramsRoot = paramsDoc.RootElement.Clone();

            double[]? bbox = null;
            if (scopeRoot.TryGetProperty("type", out JsonElement t) && string.Equals(t.GetString(), "bbox", StringComparison.OrdinalIgnoreCase))
            {
                if (scopeRoot.TryGetProperty("bbox", out JsonElement b) && b.ValueKind == JsonValueKind.Array)
                {
                    bbox = b.EnumerateArray().Select(x => x.GetDouble()).ToArray();
                }
            }

            double timeFactor = TryGetDouble(paramsRoot, "timeFactor", 1.0);
            double costFactor = TryGetDouble(paramsRoot, "costFactor", 1.0);
            string? forCategory = TryGetString(paramsRoot, "forCategory", null);

            return new NetworkEventModel
            {
                Id = seed.Id,
                Name = seed.Name,
                EventType = seed.EventType,
                Scope = scopeRoot,
                Params = paramsRoot,
                Active = seed.Active,
                StartTsMs = null,
                EndTsMs = null,
                Bbox = bbox,
                TimeFactor = timeFactor,
                CostFactor = costFactor,
                ForCategory = forCategory
            };
        }

        private ItemDto ToItemDtoLocked(SandboxState state, ItemModel item)
        {
            RouteShapeDto? route = item.RoutePoints is null
                ? null
                : new RouteShapeDto(item.RoutePoints.Select(p => new[]
                {
                    p.Lng, p.Lat
                }).ToArray());

            return new ItemDto(
                item.Id,
                item.Title,
                item.Category,
                item.FromNodeId,
                item.ToNodeId,
                item.AllowAir,
                item.DeadlineAtMs,
                item.WeightKg,
                item.DeclaredValue,
                item.Priority,
                item.PlanType,
                item.Status,
                item.AssignedVehicleId,
                route,
                state.SimTimeMs,
                state.SimTimeMs);
        }

        private SandboxSnapshotDto BuildSnapshotLocked(SandboxState state)
        {
            long seq = Interlocked.Increment(ref _snapshotSeq);

            SandboxVehicleDto[] vehicles = state.VehiclesById.Values
                .Where(v => v.Enabled)
                .OrderBy(v => v.Id)
                .Select(v => new SandboxVehicleDto(v.Id, v.Position.Lng, v.Position.Lat, v.Status, v.CurrentItemId))
                .ToArray();

            SandboxRouteDto[] routes = state.ItemsById.Values
                .Where(i => i.RoutePoints is not null && i.AssignedVehicleId is not null && i.Status != ItemStatuses.Delivered)
                .Select(i => new SandboxRouteDto(
                    i.Id,
                    i.PlanType,
                    i.RoutePoints!.Select(p => new[]
                    {
                        p.Lng, p.Lat
                    }).ToArray()))
                .ToArray();

            SandboxEventAreaDto[] areas = state.NetworkEventsById.Values
                .Where(e => e.Bbox is not null)
                .OrderBy(e => e.Id)
                .Select(e => new SandboxEventAreaDto(e.Id, e.Name, e.Active, e.Bbox!))
                .ToArray();

            SandboxUiEventDto[] latest = state.LatestEvents.TakeLast(20).ToArray();

            return new SandboxSnapshotDto(seq, state.Running, state.SimTimeMs, state.TimeScale, vehicles, routes, areas, latest);
        }

        private static SandboxSnapshotDto EmptySnapshot()
        {
            return new SandboxSnapshotDto(0, false, 0, 1.0, Array.Empty<SandboxVehicleDto>(), Array.Empty<SandboxRouteDto>(), Array.Empty<SandboxEventAreaDto>(), Array.Empty<SandboxUiEventDto>());
        }

        private static void PushUiLocked(SandboxState state, string kind, string message, int? itemId = null, int? vehicleId = null)
        {
            state.LatestEvents.Add(new SandboxUiEventDto(state.SimTimeMs, kind, message, itemId, vehicleId));
            if (state.LatestEvents.Count > 200)
            {
                state.LatestEvents.RemoveRange(0, 50);
            }
        }

        private static double ComputeMovementSpeedFactorLocked(SandboxState state, VehicleModel vehicle, ItemModel item)
        {
            if (string.Equals(vehicle.VehicleType, "drone", StringComparison.OrdinalIgnoreCase))
            {
                return 1.0;
            }

            double factor = 1.0;

            foreach (NetworkEventModel ev in state.NetworkEventsById.Values)
            {
                if (!ev.Active || ev.Bbox is null)
                {
                    continue;
                }

                if (!GeoUtils.BboxContains(ev.Bbox, vehicle.Position.Lng, vehicle.Position.Lat))
                {
                    continue;
                }

                if (string.Equals(ev.EventType, NetworkEventTypes.SpeedLimit, StringComparison.OrdinalIgnoreCase))
                {
                    factor *= 1.0 / Math.Max(0.1, ev.TimeFactor);
                    continue;
                }

                if (string.Equals(ev.EventType, NetworkEventTypes.PriorityLane, StringComparison.OrdinalIgnoreCase))
                {
                    if (ev.ForCategory is null || string.Equals(item.Category, ev.ForCategory, StringComparison.OrdinalIgnoreCase))
                    {
                        factor *= 1.0 / Math.Max(0.1, ev.TimeFactor);
                    }
                }
            }

            return Math.Clamp(factor, 0.15, 4.0);
        }

        private static double GetDeadlinePenaltyFactor(string category)
        {
            if (string.IsNullOrWhiteSpace(category))
            {
                return 10.0;
            }

            return category.ToLowerInvariant() switch
            {
                ItemCategories.Medical => 120.0,
                ItemCategories.Venue => 40.0,
                ItemCategories.Relief => 20.0,
                _ => 10.0
            };
        }

        private bool TryParsePlanType(string? plan, out RoutePlanType planType)
        {
            planType = RoutePlanType.Fastest;

            if (string.IsNullOrWhiteSpace(plan))
            {
                return true;
            }

            plan = plan.Trim();
            if (string.Equals(plan, RoutePlanTypes.Fastest, StringComparison.OrdinalIgnoreCase))
            {
                planType = RoutePlanType.Fastest;
                return true;
            }

            if (string.Equals(plan, RoutePlanTypes.Cheapest, StringComparison.OrdinalIgnoreCase))
            {
                planType = RoutePlanType.Cheapest;
                return true;
            }

            if (string.Equals(plan, RoutePlanTypes.Best, StringComparison.OrdinalIgnoreCase))
            {
                planType = RoutePlanType.Best;
                return true;
            }

            if (string.Equals(plan, RoutePlanTypes.AirOnly, StringComparison.OrdinalIgnoreCase))
            {
                planType = RoutePlanType.AirOnly;
                return true;
            }

            return false;
        }

        private RoutePlanType ParsePlanType(string? plan)
        {
            if (TryParsePlanType(plan, out RoutePlanType planType))
            {
                return planType;
            }

            plan = plan?.Trim() ?? string.Empty;
            _logger.LogWarning("Unknown route plan type: {PlanType}. Falling back to {Fallback}.", plan, RoutePlanTypes.Fastest);
            return RoutePlanType.Fastest;
        }

        private static string PlanTypeToString(RoutePlanType planType)
        {
            return planType switch
            {
                RoutePlanType.Fastest => RoutePlanTypes.Fastest,
                RoutePlanType.Cheapest => RoutePlanTypes.Cheapest,
                RoutePlanType.Best => RoutePlanTypes.Best,
                RoutePlanType.AirOnly => RoutePlanTypes.AirOnly,
                _ => RoutePlanTypes.Fastest
            };
        }

        private static string EndOrNull(long? ms)
        {
            return ms is null ? "NULL" : ms.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static GeoPoint ParseLngLat(double[] lngLat, string name)
        {
            if (lngLat is null || lngLat.Length != 2)
            {
                throw new ArgumentOutOfRangeException(name, $"{name} 必须是 [lng, lat] 二元数组。");
            }

            double lng = lngLat[0];
            double lat = lngLat[1];

            if (!double.IsFinite(lng) || !double.IsFinite(lat))
            {
                throw new ArgumentOutOfRangeException(name, $"{name} 坐标必须是有限数字。");
            }

            if (lat < -90 || lat > 90)
            {
                throw new ArgumentOutOfRangeException(name, $"{name} 纬度范围应为 [-90, 90]。");
            }

            if (lng < -180 || lng > 180)
            {
                throw new ArgumentOutOfRangeException(name, $"{name} 经度范围应为 [-180, 180]。");
            }

            return new GeoPoint(lng, lat);
        }

        private static string D(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string IOrNull(int? v)
        {
            return v is null ? "NULL" : v.Value.ToString(CultureInfo.InvariantCulture);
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

        private static string LitJson(object obj)
        {
            return Lit(JsonSerializer.Serialize(obj));
        }

        private static int TryGetInt(JsonElement root, string key, int fallback)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                return fallback;
            }

            if (!root.TryGetProperty(key, out JsonElement el))
            {
                return fallback;
            }

            return el.ValueKind switch
            {
                JsonValueKind.Number => el.TryGetInt32(out int i) ? i : fallback,
                JsonValueKind.String => int.TryParse(el.GetString(), out int i) ? i : fallback,
                _ => fallback
            };
        }

        private static double TryGetDouble(JsonElement root, string key, double fallback)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                return fallback;
            }

            if (!root.TryGetProperty(key, out JsonElement el))
            {
                return fallback;
            }

            return el.ValueKind switch
            {
                JsonValueKind.Number => el.GetDouble(),
                JsonValueKind.String => double.TryParse(el.GetString(), out double d) ? d : fallback,
                _ => fallback
            };
        }

        private static string? TryGetString(JsonElement root, string key, string? fallback)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                return fallback;
            }

            if (!root.TryGetProperty(key, out JsonElement el))
            {
                return fallback;
            }

            return el.ValueKind switch
            {
                JsonValueKind.String => el.GetString(),
                _ => fallback
            };
        }
    }

    public sealed record TriggerEventResult(int[] AffectedItemIds, int[] ReroutedItemIds, int[] CreatedItemIds);

    public sealed record CreateNetworkEventResult(int EventId, int[] AffectedItemIds, int[] ReroutedItemIds, int[] CreatedItemIds);

    public sealed record NetworkEventDto(
        int Id,
        string Name,
        string EventType,
        JsonElement Scope,
        JsonElement Params,
        bool Active,
        long? StartTsMs,
        long? EndTsMs,
        long CreatedAtMs);

    public sealed record RouteDto(string PlanType, double[][] Polyline);

    public sealed record RouteShapeDto(double[][] Polyline);

    public sealed record ItemDto(
        int Id,
        string Title,
        string Category,
        int FromNodeId,
        int ToNodeId,
        bool AllowAir,
        long DeadlineAtMs,
        double WeightKg,
        double DeclaredValue,
        double Priority,
        string PlanType,
        string Status,
        int? AssignedVehicleId,
        RouteShapeDto? Route,
        long CreatedAtMs,
        long UpdatedAtMs);

    public sealed record ItemStatusEventDto(
        int Id,
        int ItemId,
        long TsMs,
        string EventType,
        double Lng,
        double Lat,
        string? DetailJson);

    public sealed record NodeDto(
        int Id,
        string Name,
        string Kind,
        double Lng,
        double Lat,
        bool Enabled,
        string? MetaJson,
        long CreatedAtMs,
        long UpdatedAtMs);

    public sealed record VehicleDto(
        int Id,
        string Name,
        string VehicleType,
        string Status,
        double Lng,
        double Lat,
        double SpeedKmph,
        double PayloadKg,
        int? CurrentItemId,
        bool Enabled,
        long UpdatedAtMs);
}
