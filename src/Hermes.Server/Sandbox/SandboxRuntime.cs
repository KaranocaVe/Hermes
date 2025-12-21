using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Hermes.Core;
using Hermes.Server.Domain;
using Hermes.Server.Db;
using Hermes.Server.Road;
using Hermes.Server.Scenarios;

namespace Hermes.Server.Sandbox;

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

    public SandboxSnapshotDto GetSnapshot()
    {
        lock (_gate)
        {
            return _state is null ? EmptySnapshot() : BuildSnapshotLocked(_state);
        }
    }

    public SandboxKpiDto GetKpis()
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return new SandboxKpiDto(
                    ScenarioId: 0,
                    Running: false,
                    SimTimeMs: 0,
                    TimeScale: 1.0,
                    ItemsTotal: 0,
                    ItemsCreated: 0,
                    ItemsAssigned: 0,
                    ItemsInTransit: 0,
                    ItemsDelivered: 0,
                    ItemsCancelled: 0,
                    ItemsOverdue: 0,
                    ItemsStuck: 0,
                    DeliveredOnTime: 0,
                    DeliveredLate: 0,
                    RerouteCount: 0,
                    ActiveEventCount: 0,
                    VehiclesTotal: 0,
                    VehiclesIdle: 0,
                    VehiclesBusy: 0,
                    VehiclesStuck: 0,
                    VehiclesFaulted: 0);
            }

            var state = _state;
            var sim = state.SimTimeMs;

            var created = 0;
            var assigned = 0;
            var inTransit = 0;
            var delivered = 0;
            var cancelled = 0;
            var overdue = 0;
            var stuckItems = 0;

            foreach (var item in state.ItemsById.Values)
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
                    && state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out var v)
                    && string.Equals(v.Status, VehicleStatuses.Stuck, StringComparison.OrdinalIgnoreCase))
                {
                    stuckItems++;
                }
            }

            var deliveredAt = new Dictionary<int, long>();
            foreach (var ev in state.ItemStatusEvents)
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

            var onTime = 0;
            var late = 0;
            foreach (var (itemId, ts) in deliveredAt)
            {
                if (!state.ItemsById.TryGetValue(itemId, out var item))
                {
                    continue;
                }

                if (ts <= item.DeadlineAtMs) onTime++;
                else late++;
            }

            var rerouteCount = state.ItemStatusEvents.Count(e => string.Equals(e.EventType, "已重算路线", StringComparison.OrdinalIgnoreCase));
            var activeEvents = state.NetworkEventsById.Values.Count(e => e.Active);

            var vehiclesEnabled = state.VehiclesById.Values.Where(v => v.Enabled).ToArray();
            var vehiclesTotal = vehiclesEnabled.Length;
            var vehiclesIdle = vehiclesEnabled.Count(v => string.Equals(v.Status, VehicleStatuses.Idle, StringComparison.OrdinalIgnoreCase));
            var vehiclesStuck = vehiclesEnabled.Count(v => string.Equals(v.Status, VehicleStatuses.Stuck, StringComparison.OrdinalIgnoreCase));
            var vehiclesFaulted = vehiclesEnabled.Count(v => string.Equals(v.Status, VehicleStatuses.Faulted, StringComparison.OrdinalIgnoreCase));
            var vehiclesBusy = vehiclesTotal - vehiclesIdle - vehiclesStuck - vehiclesFaulted;

            return new SandboxKpiDto(
                ScenarioId: state.ScenarioId,
                Running: state.Running,
                SimTimeMs: sim,
                TimeScale: state.TimeScale,
                ItemsTotal: state.ItemsById.Count,
                ItemsCreated: created,
                ItemsAssigned: assigned,
                ItemsInTransit: inTransit,
                ItemsDelivered: delivered,
                ItemsCancelled: cancelled,
                ItemsOverdue: overdue,
                ItemsStuck: stuckItems,
                DeliveredOnTime: onTime,
                DeliveredLate: late,
                RerouteCount: rerouteCount,
                ActiveEventCount: activeEvents,
                VehiclesTotal: vehiclesTotal,
                VehiclesIdle: vehiclesIdle,
                VehiclesBusy: Math.Max(0, vehiclesBusy),
                VehiclesStuck: vehiclesStuck,
                VehiclesFaulted: vehiclesFaulted);
        }
    }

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

            var id = Guid.NewGuid().ToString("N");
            var createdAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            snapshotName = string.IsNullOrWhiteSpace(name) ? $"snapshot-{_state.ScenarioId}-{_state.SimTimeMs}" : name.Trim();
            snapshotKind = string.IsNullOrWhiteSpace(kind) ? "manual" : kind.Trim();

            var meta = new SandboxSnapshotMetaDto(
                Id: id,
                ScenarioId: _state.ScenarioId,
                SimTimeMs: _state.SimTimeMs,
                CreatedAtMs: createdAtMs,
                Name: snapshotName,
                Kind: snapshotKind);

            var snapshot = BuildSnapshotLocked(_state);
            var items = _state.ItemsById.Values
                .OrderByDescending(i => i.Priority)
                .ThenBy(i => i.Id)
                .Select(i => ToItemDtoLocked(_state, i))
                .ToArray();

            var vehicles = _state.VehiclesById.Values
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

            var networkEvents = _state.NetworkEventsById.Values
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

        var json = JsonSerializer.Serialize(record);
        await _db.ExecuteSqlAsync($"""
            INSERT INTO sandbox_snapshots (id, scenario_id, sim_time_ms, created_at_ms, name, kind, state_json)
            VALUES ({Lit(record.Meta.Id)}, {record.Meta.ScenarioId}, {record.Meta.SimTimeMs}, {record.Meta.CreatedAtMs}, {Lit(snapshotName)}, {Lit(snapshotKind)}, {Lit(json)});
            """, cancellationToken).ConfigureAwait(false);

        return record.Meta;
    }

    public async Task<IReadOnlyList<SandboxSnapshotMetaDto>> ListSnapshotsAsync(int? scenarioId = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        var lim = Math.Clamp(limit, 1, 200);
        var where = scenarioId is null ? string.Empty : $" WHERE scenario_id={scenarioId.Value}";
        var sql = $"SELECT id, scenario_id, sim_time_ms, created_at_ms, name, kind FROM sandbox_snapshots{where} ORDER BY created_at_ms DESC LIMIT {lim};";
        var result = await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
        var rs = result.ResultSet;
        if (rs is null || rs.Rows.Length == 0)
        {
            return Array.Empty<SandboxSnapshotMetaDto>();
        }

        var idxId = ColumnIndex(rs, "id");
        var idxScenario = ColumnIndex(rs, "scenario_id");
        var idxSim = ColumnIndex(rs, "sim_time_ms");
        var idxCreated = ColumnIndex(rs, "created_at_ms");
        var idxName = ColumnIndex(rs, "name");
        var idxKind = ColumnIndex(rs, "kind");

        var list = new List<SandboxSnapshotMetaDto>(rs.Rows.Length);
        foreach (var row in rs.Rows)
        {
            var id = GetString(row[idxId]);
            var sc = (int)GetInt64(row[idxScenario]);
            var sim = GetDateTimeMsOrInt64(row[idxSim]);
            var created = GetDateTimeMsOrInt64(row[idxCreated]);
            var nm = GetString(row[idxName]);
            var kd = GetString(row[idxKind]);
            list.Add(new SandboxSnapshotMetaDto(id, sc, sim, created, nm, kd));
        }

        return list;
    }

    public async Task<SandboxSnapshotRecordDto?> GetSnapshotRecordAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Snapshot id is required.", nameof(id));
        }

        var result = await _db.ExecuteSqlAsync($"SELECT state_json FROM sandbox_snapshots WHERE id={Lit(id)} LIMIT 1;", cancellationToken).ConfigureAwait(false);
        var rs = result.ResultSet;
        if (rs is null || rs.Rows.Length == 0 || rs.Rows[0].Length == 0)
        {
            return null;
        }

        var jsonValue = rs.Rows[0][0];
        if (jsonValue.Kind == DbValueKind.Null)
        {
            return null;
        }

        var json = jsonValue.AsString();
        return JsonSerializer.Deserialize<SandboxSnapshotRecordDto>(json);
    }

    public async Task DeleteSnapshotAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("必须提供快照 id。", nameof(id));
        }

        await _db.ExecuteSqlAsync($"DELETE FROM sandbox_snapshots WHERE id={Lit(id)};", cancellationToken).ConfigureAwait(false);
    }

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

        var record = await GetSnapshotRecordAsync(snapshotId, cancellationToken).ConfigureAwait(false);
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
            var maxExisting = _state.ItemStatusEvents.Count == 0 ? 90000 : _state.ItemStatusEvents.Max(e => e.Id);
            nextItemStatusEventId = resetLogs ? 90001 : Math.Max(90001, maxExisting + 1);
        }

        var restored = BuildStateFromSnapshotRecord(record, nodes, nextItemStatusEventId);

        var sql = BuildRestoreSql(record, resetLogs);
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
        var items = new Dictionary<int, ItemModel>(record.Items.Count);
        foreach (var dto in record.Items)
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
                RoutePoints = PolylineToPoints(dto.Route?.Polyline),
            };
        }

        var vehicles = new Dictionary<int, VehicleModel>(record.Vehicles.Count);
        foreach (var dto in record.Vehicles)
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
                LastPersistedAtMs = record.Meta.SimTimeMs,
            };
        }

        foreach (var v in vehicles.Values)
        {
            if (v.CurrentItemId is null)
            {
                continue;
            }

            if (!items.TryGetValue(v.CurrentItemId.Value, out var item) || item.RoutePoints is null || item.RoutePoints.Length < 2)
            {
                v.RouteProgress = null;
                continue;
            }

            var targetKind = string.Equals(v.Status, VehicleStatuses.ToPickup, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Pickup
                : string.Equals(v.Status, VehicleStatuses.Delivering, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Dropoff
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

            var targetNodeId = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? item.FromNodeId : item.ToNodeId;
            if (!TryBuildRouteProgress(item.Id, item.RoutePoints, v.Position, targetNodeId, targetKind, out var rp))
            {
                v.RouteProgress = null;
                continue;
            }

            v.Position = rp.PositionOnRoute;
            v.RouteProgress = rp.Progress;
        }

        var events = new Dictionary<int, NetworkEventModel>(record.NetworkEvents.Count);
        foreach (var dto in record.NetworkEvents)
        {
            events[dto.Id] = ParseEventDto(dto);
        }

        var maxItemId = items.Count == 0 ? 1000 : items.Keys.Max();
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
            NextItemStatusEventId = nextItemStatusEventId,
        };
    }

    private static GeoPoint[]? PolylineToPoints(double[][]? polyline)
    {
        if (polyline is null || polyline.Length < 2)
        {
            return null;
        }

        var points = new GeoPoint[polyline.Length];
        for (var i = 0; i < polyline.Length; i++)
        {
            var p = polyline[i];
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

        var bestSeg = 0;
        var bestT = 0.0;
        var bestDist = double.PositiveInfinity;

        for (var i = 0; i < points.Length - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var (t, distMeters) = ProjectPointToSegmentMeters(position, a, b);
            if (distMeters < bestDist)
            {
                bestDist = distMeters;
                bestSeg = i;
                bestT = t;
            }
        }

        var segLenMeters = GeoUtils.HaversineDistanceMeters(points[bestSeg], points[bestSeg + 1]);
        var offsetMeters = Math.Clamp(bestT, 0.0, 1.0) * segLenMeters;
        var posOnRoute = GeoUtils.Lerp(points[bestSeg], points[bestSeg + 1], bestT);

        result = new RouteProgressBuildResult(
            posOnRoute,
            new VehicleRouteProgress
            {
                ItemId = itemId,
                Points = points,
                TargetNodeId = targetNodeId,
                TargetKind = targetKind,
                SegmentIndex = bestSeg,
                SegmentOffsetMeters = offsetMeters,
            });
        return true;
    }

    private static (double t, double distanceMeters) ProjectPointToSegmentMeters(in GeoPoint p, in GeoPoint a, in GeoPoint b)
    {
        const double r = 6_371_000.0;
        const double deg2rad = Math.PI / 180.0;

        var lat0 = (a.Lat + b.Lat + p.Lat) / 3.0;
        var cosLat = Math.Cos(lat0 * deg2rad);

        var bx = (b.Lng - a.Lng) * cosLat * r * deg2rad;
        var by = (b.Lat - a.Lat) * r * deg2rad;
        var px = (p.Lng - a.Lng) * cosLat * r * deg2rad;
        var py = (p.Lat - a.Lat) * r * deg2rad;

        var len2 = bx * bx + by * by;
        if (len2 <= 1e-6)
        {
            return (0.0, Math.Sqrt(px * px + py * py));
        }

        var t = (px * bx + py * by) / len2;
        var clamped = Math.Clamp(t, 0.0, 1.0);
        var projx = bx * clamped;
        var projy = by * clamped;
        var dx = px - projx;
        var dy = py - projy;
        return (clamped, Math.Sqrt(dx * dx + dy * dy));
    }

    private static NetworkEventModel ParseEventDto(NetworkEventDto dto)
    {
        double[]? bbox = null;
        if (dto.Scope.ValueKind == JsonValueKind.Object
            && dto.Scope.TryGetProperty("type", out var t)
            && string.Equals(t.GetString(), "bbox", StringComparison.OrdinalIgnoreCase)
            && dto.Scope.TryGetProperty("bbox", out var b)
            && b.ValueKind == JsonValueKind.Array)
        {
            bbox = b.EnumerateArray().Select(x => x.GetDouble()).ToArray();
        }

        var timeFactor = TryGetDouble(dto.Params, "timeFactor", 1.0);
        var costFactor = TryGetDouble(dto.Params, "costFactor", 1.0);
        var forCategory = TryGetString(dto.Params, "forCategory", null);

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
            ForCategory = forCategory,
        };
    }

    private string BuildRestoreSql(SandboxSnapshotRecordDto record, bool resetLogs)
    {
        var sb = new StringBuilder();

        if (resetLogs)
        {
            sb.AppendLine("DELETE FROM item_status_events;");
            sb.AppendLine("DELETE FROM vehicle_position_events;");
        }

        sb.AppendLine("DELETE FROM items;");
        sb.AppendLine("DELETE FROM vehicles;");
        sb.AppendLine("DELETE FROM network_events;");

        foreach (var ev in record.NetworkEvents)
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

        foreach (var v in record.Vehicles)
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

        foreach (var item in record.Items)
        {
            var routeJson = item.Route is null ? "NULL" : Lit(JsonSerializer.Serialize(new { polyline = item.Route.Polyline }));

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
        for (var i = 0; i < rs.Columns.Length; i++)
        {
            if (string.Equals(rs.Columns[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new InvalidOperationException($"ResultSet missing column '{name}'.");
    }

    private static string GetString(DbValue v) => v.Kind == DbValueKind.Null ? string.Empty : v.AsString();

    private static long GetInt64(DbValue v) => v.Kind == DbValueKind.Null ? 0 : v.AsInt64();

    private static long GetDateTimeMsOrInt64(DbValue v)
        => v.Kind == DbValueKind.DateTime ? v.AsDateTimeMs() : GetInt64(v);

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
                    LastPersistedAtMs = scenario.BaseTimeMs,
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
                    RoutePoints = null,
                }),
                NetworkEventsById = scenario.NetworkEvents.ToDictionary(e => e.Id, e => ParseEvent(e)),
                LatestEvents = new List<SandboxUiEventDto>(64),
                ItemStatusEvents = new List<ItemStatusEventModel>(256),
                NextItemId = Math.Max(1001, scenario.Items.Max(i => i.Id) + 1),
                NextItemStatusEventId = 90001,
            };
        }
    }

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

            TickLocked(_state, deltaSimMs: 1_000);
            PushUiLocked(_state, "event", "已单步推进 1 秒");
            return Task.FromResult(BuildSnapshotLocked(_state));
        }
    }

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

    public SandboxRoutingSettingsDto GetRoutingSettings()
        => new(_routing.BestDistancePenaltySecondsPerKm);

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

    public SandboxDispatchSettingsDto GetDispatchSettings()
        => new(_dispatchSettings.MaxAirWeightKg, _dispatchSettings.AirOnlyMinDeclaredValue, _dispatchSettings.AirOnlyMinValueDensity);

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
        var changed = 0;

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

    public Task<IReadOnlyList<NetworkEventDto>> ListNetworkEventsAsync()
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.FromResult<IReadOnlyList<NetworkEventDto>>(Array.Empty<NetworkEventDto>());
            }

            var list = _state.NetworkEventsById.Values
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
                rerouted = RerouteAffectedLocked(_state, affected, reason: $"{ev.EventType}#{ev.Id}");
            }

            PushUiLocked(_state, "event", $"已触发：{ev.Name}", itemId: null, vehicleId: null);
            snap = BuildSnapshotLocked(_state);
        }

        if (snap is not null)
        {
            _stream.PublishSnapshot(snap);
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return new TriggerEventResult(affected, rerouted, created);
    }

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
                ? RerouteAffectedLocked(_state, affected, reason: $"{ev.EventType}#{ev.Id}:deactivate")
                : Array.Empty<int>();

            PushUiLocked(_state, "event", $"{ev.Name} 已结束", itemId: null, vehicleId: null);
            snap = BuildSnapshotLocked(_state);
        }

        if (snap is not null)
        {
            _stream.PublishSnapshot(snap);
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return new TriggerEventResult(affected, rerouted, Array.Empty<int>());
    }

    public async Task<CreateNetworkEventResult> CreateBoxRoadClosureAsync(double[] bbox, long? durationMs, CancellationToken cancellationToken = default)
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

        SandboxSnapshotDto? snap = null;
        int[] affected;
        int[] rerouted;
        var created = Array.Empty<int>();
        var eventId = 0;

        lock (_gate)
        {
            if (_state is null)
            {
                throw new InvalidOperationException("场景未加载。");
            }

            var maxId = _state.NetworkEventsById.Keys.DefaultIfEmpty(0).Max();
            eventId = Math.Max(9000, maxId + 1);
            while (_state.NetworkEventsById.ContainsKey(eventId))
            {
                eventId++;
            }

            var name = $"框选封路#{eventId}";
            var scopeJson = JsonSerializer.Serialize(new { type = "bbox", bbox = new[] { south, west, north, east } });
            const string paramsJson = "{}";

            long? endTsMs = null;
            if (durationMs is not null)
            {
                var d = Math.Max(0, durationMs.Value);
                var maxAdd = long.MaxValue - _state.SimTimeMs;
                endTsMs = _state.SimTimeMs + Math.Min(d, maxAdd);
            }

            using var scopeDoc = JsonDocument.Parse(scopeJson);
            using var paramsDoc = JsonDocument.Parse(paramsJson);

            var ev = new NetworkEventModel
            {
                Id = eventId,
                Name = name,
                EventType = NetworkEventTypes.RoadClosure,
                Scope = scopeDoc.RootElement.Clone(),
                Params = paramsDoc.RootElement.Clone(),
                Active = true,
                StartTsMs = _state.SimTimeMs,
                EndTsMs = endTsMs,
                Bbox = new[] { south, west, north, east },
                TimeFactor = 1.0,
                CostFactor = 1.0,
                ForCategory = null,
            };

            _state.NetworkEventsById[eventId] = ev;

            _writer.TryEnqueue($"""
                INSERT INTO network_events (id, name, event_type, scope_json, params_json, active, start_ts_ms, end_ts_ms, created_at_ms)
                VALUES ({eventId}, {Lit(name)}, {Lit(ev.EventType)}, {Lit(scopeJson)}, {Lit(paramsJson)}, TRUE, {_state.SimTimeMs}, {EndOrNull(endTsMs)}, {_state.SimTimeMs});
                """);

            affected = GetAffectedItemsLocked(_state, ev);
            rerouted = RerouteAffectedLocked(_state, affected, reason: $"{ev.EventType}#{ev.Id}:box");

            PushUiLocked(_state, "event", $"已触发：{ev.Name}", itemId: null, vehicleId: null);
            snap = BuildSnapshotLocked(_state);
        }

        if (snap is not null)
        {
            _stream.PublishSnapshot(snap);
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return new CreateNetworkEventResult(eventId, affected, rerouted, created);
    }

    public Task<SandboxSnapshotDto> CancelItemAsync(int itemId, CancellationToken cancellationToken = default)
    {
        SandboxSnapshotDto? snap = null;

        lock (_gate)
        {
            if (_state is null)
            {
                throw new InvalidOperationException("场景未加载。");
            }

            if (!_state.ItemsById.TryGetValue(itemId, out var item))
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
            if (item.AssignedVehicleId is not null && _state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out var v))
            {
                vehicle = v;
            }

            var pos = vehicle?.Position ?? _state.NodesById[item.FromNodeId].Position;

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

            AppendItemStatusLocked(_state, item.Id, "已取消", pos, detailJson: null);
            PushUiLocked(_state, "item", $"物品 {item.Id} 已取消", item.Id, vehicle?.Id);
            snap = BuildSnapshotLocked(_state);
        }

        if (snap is not null)
        {
            _stream.PublishSnapshot(snap);
        }

        return Task.FromResult(snap ?? EmptySnapshot());
    }

    public Task<SandboxSnapshotDto> RerouteItemAsync(int itemId, string? planType = null, CancellationToken cancellationToken = default)
    {
        SandboxSnapshotDto? snap = null;

        lock (_gate)
        {
            if (_state is null)
            {
                throw new InvalidOperationException("场景未加载。");
            }

            if (!_state.ItemsById.TryGetValue(itemId, out var item))
            {
                throw new InvalidOperationException($"物品不存在：{itemId}");
            }

            if (string.Equals(item.Status, ItemStatuses.Delivered, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"物品 {itemId} 已送达，无需重算。");
            }

            if (item.AssignedVehicleId is null || !_state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out var vehicle))
            {
                throw new InvalidOperationException($"物品 {itemId} 尚未分配车辆。");
            }

            var targetKind = string.Equals(item.Status, ItemStatuses.Assigned, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Pickup
                : string.Equals(item.Status, ItemStatuses.InTransit, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Dropoff
                : string.Equals(vehicle.Status, VehicleStatuses.ToPickup, StringComparison.OrdinalIgnoreCase) ? RouteTargetKinds.Pickup
                : RouteTargetKinds.Dropoff;

            var targetNodeId = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? item.FromNodeId : item.ToNodeId;
            var targetPos = _state.NodesById[targetNodeId].Position;
	            var isDrone = string.Equals(vehicle.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);

	            var roadEffects = GetActiveRoadEffectsLocked(_state);
	            var noFlyBboxes = GetActiveNoFlyBboxesLocked(_state);

	            var overridePlanRaw = string.IsNullOrWhiteSpace(planType) ? null : planType.Trim();
	            if (overridePlanRaw is not null)
	            {
	                    if (!TryParsePlanType(overridePlanRaw, out var parsed))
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

	            var itemPlanType = ParsePlanType(item.PlanType);
	            if (itemPlanType == RoutePlanType.AirOnly && !isDrone)
	            {
	                throw new InvalidOperationException("运单方案 AIR_ONLY 仅支持无人机运力，但当前分配的不是无人机。");
	            }

		            RouteResult? route;
		            if (isDrone)
		            {
			                var planForGround = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase)
			                    ? RoutePlanType.Fastest
			                    : itemPlanType;
		                route = TryRouteDroneWithNoFlyFallbackLocked(vehicle, item, vehicle.Position, targetPos, planForGround, roadEffects, noFlyBboxes);
		            }
		            else
		            {
			                var plan = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase)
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
                AppendItemStatusLocked(_state, item.Id, "规划失败", vehicle.Position, detailJson: LitJson(new { reason = "manual" }));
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
                    SegmentOffsetMeters = 0,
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
                AppendItemStatusLocked(_state, item.Id, "已重算路线", vehicle.Position, detailJson: LitJson(new { reason = "manual" }));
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

    public Task<SandboxSnapshotDto> SetVehicleFaultAsync(int vehicleId, string? reason = null, CancellationToken cancellationToken = default)
    {
        SandboxSnapshotDto? snap = null;

        lock (_gate)
        {
            if (_state is null)
            {
                throw new InvalidOperationException("场景未加载。");
            }

            if (!_state.VehiclesById.TryGetValue(vehicleId, out var v))
            {
                throw new InvalidOperationException($"车辆不存在：{vehicleId}");
            }

            v.Status = VehicleStatuses.Faulted;
            _writer.TryEnqueue($"""
                UPDATE vehicles SET status={Lit(VehicleStatuses.Faulted)}, updated_at_ms={_state.SimTimeMs} WHERE id={v.Id};
                """);
            EnqueueVehiclePositionEventLocked(_state, v);
            PushUiLocked(_state, "event", $"{v.Name} 故障{(string.IsNullOrWhiteSpace(reason) ? string.Empty : $"：{reason.Trim()}")}", itemId: v.CurrentItemId, vehicleId: v.Id);
            snap = BuildSnapshotLocked(_state);
        }

        if (snap is not null)
        {
            _stream.PublishSnapshot(snap);
        }

        return Task.FromResult(snap ?? EmptySnapshot());
    }

    public Task<SandboxSnapshotDto> RecoverVehicleAsync(int vehicleId, CancellationToken cancellationToken = default)
    {
        SandboxSnapshotDto? snap = null;

        lock (_gate)
        {
            if (_state is null)
            {
                throw new InvalidOperationException("场景未加载。");
            }

            if (!_state.VehiclesById.TryGetValue(vehicleId, out var v))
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
            PushUiLocked(_state, "event", $"{v.Name} 已恢复", itemId: v.CurrentItemId, vehicleId: v.Id);
            snap = BuildSnapshotLocked(_state);
        }

        if (snap is not null)
        {
            _stream.PublishSnapshot(snap);
        }

        return Task.FromResult(snap ?? EmptySnapshot());
    }

    public Task<IReadOnlyList<ItemDto>> ListItemsAsync()
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.FromResult<IReadOnlyList<ItemDto>>(Array.Empty<ItemDto>());
            }

            var list = _state.ItemsById.Values
                .OrderByDescending(i => i.Priority)
                .ThenBy(i => i.Id)
                .Select(i => ToItemDtoLocked(_state, i))
                .ToArray();
            return Task.FromResult<IReadOnlyList<ItemDto>>(list);
        }
    }

    public Task<PlanTreeDto> GetPlanTreeAsync()
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.FromResult(new PlanTreeDto(ScenarioId: 0, SimTimeMs: 0, Plans: Array.Empty<PlanTreePlanNodeDto>()));
            }

            var items = _state.ItemsById.Values
                .OrderByDescending(i => i.Priority)
                .ThenBy(i => i.Id)
                .ToArray();

            var plans = items
                .GroupBy(i => ParsePlanType(i.PlanType))
                .OrderBy(g => (int)g.Key)
                .Select(g => BuildPlanTreePlanNode(g.Key, g))
                .Where(p => p.TotalCount > 0)
                .ToArray();

            return Task.FromResult(new PlanTreeDto(_state.ScenarioId, _state.SimTimeMs, plans));
        }
    }

    public Task<IReadOnlyList<NodeDto>> ListNodesAsync()
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.FromResult<IReadOnlyList<NodeDto>>(Array.Empty<NodeDto>());
            }

            var list = _state.NodesById.Values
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

    public Task<IReadOnlyList<VehicleDto>> ListVehiclesAsync()
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.FromResult<IReadOnlyList<VehicleDto>>(Array.Empty<VehicleDto>());
            }

            var list = _state.VehiclesById.Values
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

    public Task<ItemDto?> GetItemAsync(int itemId)
    {
        lock (_gate)
        {
            if (_state is null || !_state.ItemsById.TryGetValue(itemId, out var item))
            {
                return Task.FromResult<ItemDto?>(null);
            }

            return Task.FromResult<ItemDto?>(ToItemDtoLocked(_state, item));
        }
    }

    public Task<IReadOnlyList<ItemStatusEventDto>> GetItemStatusAsync(int itemId)
    {
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.FromResult<IReadOnlyList<ItemStatusEventDto>>(Array.Empty<ItemStatusEventDto>());
            }

            var list = _state.ItemStatusEvents
                .Where(e => e.ItemId == itemId)
                .OrderBy(e => e.TsMs)
                .Select(e => new ItemStatusEventDto(e.Id, e.ItemId, e.TsMs, e.EventType, e.Lng, e.Lat, e.DetailJson))
                .ToArray();
            return Task.FromResult<IReadOnlyList<ItemStatusEventDto>>(list);
        }
    }

		    public Task<RouteDto?> GetItemRouteAsync(int itemId, string? plan)
		    {
		        lock (_gate)
		        {
		            if (_state is null || !_state.ItemsById.TryGetValue(itemId, out var item))
		            {
		                return Task.FromResult<RouteDto?>(null);
		            }

	            var from = _state.NodesById[item.FromNodeId].Position;
	            var to = _state.NodesById[item.ToNodeId].Position;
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
		            var effectivePlanType = planType;
			            if (planType == RoutePlanType.AirOnly)
			            {
			                if (!item.AllowAir)
			                {
			                    return Task.FromResult<RouteDto?>(null);
			                }

			                var noFlyBboxes = GetActiveNoFlyBboxesLocked(_state);
			                if (noFlyBboxes.Count > 0 && IsNoFlyBlocking(from, to, noFlyBboxes))
			                {
			                    var effects = GetActiveRoadEffectsLocked(_state);
			                    route = _routing.TryRoute(from, to, RoutePlanType.Best, effects, item.Category);
			                    if (route is not null)
			                    {
			                        effectivePlanType = RoutePlanType.Best;
			                    }
			                    else
			                    {
			                        route = _air.TryRoute(from, to, noFlyBboxes, speedKmph: 55);
			                        effectivePlanType = RoutePlanType.AirOnly;
			                    }
			                }
			                else
			                {
			                    route = _air.TryRoute(from, to, noFlyBboxes, speedKmph: 55);
			                    effectivePlanType = RoutePlanType.AirOnly;
			                    if (route is null)
			                    {
			                        var effects = GetActiveRoadEffectsLocked(_state);
			                        route = _routing.TryRoute(from, to, RoutePlanType.Best, effects, item.Category);
			                        effectivePlanType = RoutePlanType.Best;
			                    }
			                }
			            }
			            else
			            {
			                var effects = GetActiveRoadEffectsLocked(_state);
			                route = _routing.TryRoute(from, to, planType, effects, item.Category);
		            }

	            if (route is null)
	            {
	                return Task.FromResult<RouteDto?>(null);
		            }

		            var polyline = route.Points.Select(p => new[] { p.Lng, p.Lat }).ToArray();
		            return Task.FromResult<RouteDto?>(new RouteDto(PlanTypeToString(effectivePlanType), polyline));
		        }
		    }

    private void EnsureLoopStartedLocked()
    {
        if (_loopTask is not null)
        {
            return;
        }

        _loopCts = new CancellationTokenSource();
        var token = _loopCts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(token), token);
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var lastReal = sw.ElapsedMilliseconds;
        var lastPublishRealMs = 0L;
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                var nowReal = sw.ElapsedMilliseconds;
                var deltaReal = Math.Max(0, nowReal - lastReal);
                lastReal = nowReal;

                SandboxSnapshotDto? snap = null;
                var shouldPing = false;

                lock (_gate)
                {
                    if (_state is null || !_state.Running)
                    {
                        break;
                    }

                    var deltaSim = (long)Math.Round(deltaReal * _state.TimeScale);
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
        foreach (var ev in state.NetworkEventsById.Values)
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
                var affected = GetInFlightDroneItemIdsLocked(state);
                if (affected.Length > 0)
                {
                    RerouteAffectedLocked(state, affected, reason: $"{ev.EventType}#{ev.Id}:expire");
                }
            }
        }
    }

    private void AssignPendingItemsLocked(SandboxState state)
    {
        var idleVehicles = state.VehiclesById.Values.Where(v => v.Enabled && v.Status == VehicleStatuses.Idle).ToArray();
        if (idleVehicles.Length == 0)
        {
            return;
        }

        var pending = state.ItemsById.Values
            .Where(i => i.Status == ItemStatuses.Created && i.AssignedVehicleId is null)
            .OrderByDescending(i => i.Priority)
            .ThenBy(i => i.Id)
            .ToArray();

        if (pending.Length == 0)
        {
            return;
        }

        foreach (var item in pending)
        {
            var assignment = FindBestAssignmentLocked(state, item, idleVehicles);
            if (assignment is null)
            {
                continue;
            }

            var vehicle = assignment.Vehicle;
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
                    SegmentOffsetMeters = 0,
                };
            vehicle.LastPersistedAtMs = state.SimTimeMs;

            item.AssignedVehicleId = vehicle.Id;
            item.Status = ItemStatuses.Assigned;

            var routeJson = item.RoutePoints is null ? "NULL" : Lit(RoadRouter.ToRouteJson(new RouteResult(item.RoutePoints, 0, 0)));
            _writer.TryEnqueue($"""
                UPDATE items SET status={Lit(ItemStatuses.Assigned)}, assigned_vehicle_id={vehicle.Id}, route_json={routeJson}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                """);
            _writer.TryEnqueue($"""
                UPDATE vehicles SET status={Lit(VehicleStatuses.ToPickup)}, current_item_id={item.Id}, lng={D(vehicle.Position.Lng)}, lat={D(vehicle.Position.Lat)}, updated_at_ms={state.SimTimeMs} WHERE id={vehicle.Id};
                """);
            EnqueueVehiclePositionEventLocked(state, vehicle);

            AppendItemStatusLocked(state, item.Id, "已分配", vehicle.Position, detailJson: null);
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
        foreach (var z in noFlyBboxes)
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
        => planType == RoutePlanType.AirOnly ? RoutePlanType.Best : planType;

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
            var groundPlan = NormalizeDroneGroundFallbackPlan(planForGround);
            var ground = _routing.TryRoute(start, end, groundPlan, roadEffects, item.Category);
            if (ground is not null)
            {
                return ground;
            }
        }

        var air = _air.TryRoute(start, end, noFlyBboxes, drone.SpeedKmph);
        if (air is not null)
        {
            return air;
        }

        var fallbackPlan = NormalizeDroneGroundFallbackPlan(planForGround);
        return _routing.TryRoute(start, end, fallbackPlan, roadEffects, item.Category);
    }

    private VehicleAssignment? FindBestAssignmentLocked(SandboxState state, ItemModel item, IReadOnlyList<VehicleModel> idleVehicles)
    {
        if (!state.NodesById.TryGetValue(item.FromNodeId, out var fromNode) || !state.NodesById.TryGetValue(item.ToNodeId, out var toNode))
        {
            return null;
        }

        var roadEffects = GetActiveRoadEffectsLocked(state);
        var noFlyBboxes = GetActiveNoFlyBboxesLocked(state);
        var planToDropoff = ParsePlanType(item.PlanType);
        var allowedSeconds = (item.DeadlineAtMs - state.SimTimeMs) / 1000.0;
        var penaltyFactor = GetDeadlinePenaltyFactor(item.Category);

        VehicleModel? bestVehicle = null;
        GeoPoint[]? bestPickupPoints = null;
        var bestCost = double.PositiveInfinity;

	        foreach (var v in idleVehicles)
	        {
            if (!v.Enabled || v.Status != VehicleStatuses.Idle)
            {
                continue;
            }

            if (item.WeightKg > v.PayloadKg + 1e-6)
            {
                continue;
            }

	            var isDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
	            if (planToDropoff == RoutePlanType.AirOnly && !isDrone)
	            {
	                continue;
	            }

	            if (isDrone && !item.AllowAir)
	            {
	                continue;
	            }

	            // 两段路：vehicle -> pickup（优先 FASTEST） + pickup -> dropoff（按 item.planType）。
	            var toPickup = isDrone
	                ? TryRouteDroneWithNoFlyFallbackLocked(v, item, v.Position, fromNode.Position, RoutePlanType.Fastest, roadEffects, noFlyBboxes)
	                : _routing.TryRoute(v.Position, fromNode.Position, RoutePlanType.Fastest, roadEffects, item.Category);
	            if (toPickup is null)
	            {
	                continue;
	            }

	            var pickupToDrop = isDrone
	                ? TryRouteDroneWithNoFlyFallbackLocked(v, item, fromNode.Position, toNode.Position, planToDropoff, roadEffects, noFlyBboxes)
	                : _routing.TryRoute(fromNode.Position, toNode.Position, planToDropoff, roadEffects, item.Category);
	            if (pickupToDrop is null)
	            {
	                continue;
            }

            var totalMeters = toPickup.TotalLengthMeters + pickupToDrop.TotalLengthMeters;
            var speedMps = Math.Max(0.1, v.SpeedKmph * (1000.0 / 3600.0));
            var etaSeconds = totalMeters / speedMps;

            var lateness = Math.Max(0.0, etaSeconds - allowedSeconds);
            var cost = etaSeconds + lateness * penaltyFactor;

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
        var effects = GetActiveRoadEffectsLocked(state);
        var route = _routing.TryRoute(vehicle.Position, targetPos, plan, effects, item.Category);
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
            SegmentOffsetMeters = 0,
        };
    }

    private IReadOnlyList<RoadAreaEffect> GetActiveRoadEffectsLocked(SandboxState state)
    {
        var list = new List<RoadAreaEffect>();
        foreach (var e in state.NetworkEventsById.Values)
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

        var deltaSeconds = deltaSimMs / 1000.0;

        foreach (var v in state.VehiclesById.Values)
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

            if (!state.ItemsById.TryGetValue(v.CurrentItemId.Value, out var item))
            {
                v.Status = VehicleStatuses.Idle;
                v.CurrentItemId = null;
                v.RouteProgress = null;
                continue;
            }

            var speedMps = Math.Max(0.1, v.SpeedKmph * (1000.0 / 3600.0));
            var speedFactor = ComputeMovementSpeedFactorLocked(state, v, item);
            var metersToMove = speedMps * speedFactor * deltaSeconds;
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

        var roadEffects = GetActiveRoadEffectsLocked(state);
        var noFlyBboxes = GetActiveNoFlyBboxesLocked(state);
	        var plan = ParsePlanType(item.PlanType);
	        var dropPos = state.NodesById[item.ToNodeId].Position;
	        var isDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
	        var route = isDrone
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
            SegmentOffsetMeters = 0,
        };

        _writer.TryEnqueue($"""
            UPDATE items SET status={Lit(ItemStatuses.InTransit)}, route_json={Lit(RoadRouter.ToRouteJson(route))}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
            """);
        _writer.TryEnqueue($"""
            UPDATE vehicles SET status={Lit(VehicleStatuses.Delivering)}, lng={D(v.Position.Lng)}, lat={D(v.Position.Lat)}, updated_at_ms={state.SimTimeMs} WHERE id={v.Id};
            """);
        EnqueueVehiclePositionEventLocked(state, v);

        AppendItemStatusLocked(state, item.Id, "已取货", v.Position, detailJson: null);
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

        AppendItemStatusLocked(state, item.Id, "已送达", v.Position, detailJson: null);
        PushUiLocked(state, "item", $"物品 {item.Id} 已送达", item.Id, v.Id);
    }

    private static void AdvanceAlongRoute(VehicleModel v, double metersToMove)
    {
        var rp = v.RouteProgress;
        if (rp is null || rp.Points.Length < 2)
        {
            return;
        }

        while (metersToMove > 0 && rp.SegmentIndex < rp.Points.Length - 1)
        {
            var a = rp.Points[rp.SegmentIndex];
            var b = rp.Points[rp.SegmentIndex + 1];
            var segLen = GeoUtils.HaversineDistanceMeters(a, b);
            if (segLen <= 0.01)
            {
                rp.SegmentIndex++;
                rp.SegmentOffsetMeters = 0;
                continue;
            }

            var remainingSeg = segLen - rp.SegmentOffsetMeters;
            if (metersToMove < remainingSeg)
            {
                rp.SegmentOffsetMeters += metersToMove;
                var t = rp.SegmentOffsetMeters / segLen;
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
        => rp.Points.Length >= 2 && rp.SegmentIndex >= rp.Points.Length - 1;

    private int[] GetAffectedItemsLocked(SandboxState state, NetworkEventModel ev)
    {
        if (ev.Bbox is null)
        {
            return Array.Empty<int>();
        }

        var isNoFly = string.Equals(ev.EventType, NetworkEventTypes.NoFlyZone, StringComparison.OrdinalIgnoreCase);
        var isRoad = ev.IsRoadEffect;

        var list = new List<int>();
        foreach (var item in state.ItemsById.Values)
        {
            if (item.AssignedVehicleId is null || item.RoutePoints is null)
            {
                continue;
            }

            if (!state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out var v))
            {
                continue;
            }

            var vehicleIsDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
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
        var list = new List<int>();

        foreach (var item in state.ItemsById.Values)
        {
            if (item.AssignedVehicleId is null || item.RoutePoints is null)
            {
                continue;
            }

            if (string.Equals(item.Status, ItemStatuses.Delivered, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out var v) || v.RouteProgress is null)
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
        new("P0", "P0（≥90）"),
        new("P1", "P1（80–89）"),
        new("P2", "P2（70–79）"),
        new("P3", "P3（60–69）"),
        new("P4", "P4（<60）"),
    };

    private sealed record PlanTreeBucketDef(string Id, string Label);

    private static PlanTreePlanNodeDto BuildPlanTreePlanNode(RoutePlanType planType, IEnumerable<ItemModel> items)
    {
        var buckets = new Dictionary<string, List<PlanTreeItemNodeDto>>(StringComparer.Ordinal);
        foreach (var def in PlanTreePriorityBuckets)
        {
            buckets[def.Id] = new List<PlanTreeItemNodeDto>();
        }

        foreach (var item in items.OrderByDescending(i => i.Priority).ThenBy(i => i.Id))
        {
            var bucketId = GetPriorityBucketId(item.Priority);
            if (!buckets.TryGetValue(bucketId, out var list))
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

        var outBuckets = new List<PlanTreeBucketNodeDto>();
        foreach (var def in PlanTreePriorityBuckets)
        {
            var list = buckets[def.Id];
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
        var changed = 0;

        foreach (var item in state.ItemsById.Values)
        {
            if (item.AssignedVehicleId is not null)
            {
                continue;
            }

            if (!string.Equals(item.Status, ItemStatuses.Created, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var decision = ItemDispatchingPolicy.Decide(
                simTimeMs: state.SimTimeMs,
                deadlineAtMs: item.DeadlineAtMs,
                weightKg: item.WeightKg,
                declaredValue: item.DeclaredValue,
                category: item.Category,
                allowAir: item.AllowAir,
                settings: settings);

            var updated = false;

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
        var roadEffects = GetActiveRoadEffectsLocked(state);
        var noFlyBboxes = GetActiveNoFlyBboxesLocked(state);
        var rerouted = new List<int>();

        foreach (var itemId in affectedItemIds)
        {
            if (!state.ItemsById.TryGetValue(itemId, out var item) || item.AssignedVehicleId is null)
            {
                continue;
            }

            if (!state.VehiclesById.TryGetValue(item.AssignedVehicleId.Value, out var v) || v.RouteProgress is null)
            {
                continue;
            }

            var targetKind = v.RouteProgress.TargetKind;
            var targetNodeId = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? item.FromNodeId : item.ToNodeId;
            var targetPos = state.NodesById[targetNodeId].Position;
	            var plan = string.Equals(targetKind, RouteTargetKinds.Pickup, StringComparison.OrdinalIgnoreCase) ? RoutePlanType.Fastest : ParsePlanType(item.PlanType);
	            var isDrone = string.Equals(v.VehicleType, "drone", StringComparison.OrdinalIgnoreCase);
	            var route = isDrone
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
                SegmentOffsetMeters = 0,
            };

            rerouted.Add(item.Id);
            _writer.TryEnqueue($"""
                UPDATE items SET route_json={Lit(RoadRouter.ToRouteJson(route))}, updated_at_ms={state.SimTimeMs} WHERE id={item.Id};
                """);
            EnqueueVehiclePositionEventLocked(state, v);

            AppendItemStatusLocked(state, item.Id, "已重算路线", v.Position, detailJson: LitJson(new { reason }));
            PushUiLocked(state, "item", $"物品 {item.Id} 已重算路线", item.Id, v.Id);
        }

        return rerouted.ToArray();
    }

    private int[] CreateNewOrdersLocked(SandboxState state, NetworkEventModel ev)
    {
        var count = TryGetInt(ev.Params, "count", 1);
        var kind = TryGetString(ev.Params, "kind", "normal");
        var deadlineMinutes = TryGetInt(ev.Params, "deadlineMinutes", 60);

        var rng = new Random(ev.Id + (int)(state.SimTimeMs % 10_000));
        var created = new List<int>();

        for (var i = 0; i < count; i++)
        {
            var id = state.NextItemId++;
            var (from, to, title, category) = kind switch
            {
                ItemCategories.Medical => (rng.Next(0, 2) == 0 ? 1 : 2, rng.Next(0, 2) == 0 ? 3 : 4, $"医疗急单#{id}", ItemCategories.Medical),
                ItemCategories.Venue => (10, 7, $"场馆补给#{id}", ItemCategories.Venue),
                _ => (rng.Next(0, 3) switch { 0 => 1, 1 => 2, _ => 10 }, new[] { 5, 6, 11 }[rng.Next(3)], $"新订单#{id}", ItemCategories.Relief),
            };

            var deadline = state.SimTimeMs + deadlineMinutes * 60_000L;

            var (weightKg, declaredValue) = kind switch
            {
                ItemCategories.Medical => (0.6 + rng.NextDouble() * 3.0, 3500 + rng.NextDouble() * 7000),
                ItemCategories.Venue => (6.0 + rng.NextDouble() * 18.0, 600 + rng.NextDouble() * 2500),
                _ => (4.0 + rng.NextDouble() * 35.0, 200 + rng.NextDouble() * 1500),
            };

            var allowAir = kind == ItemCategories.Medical
                ? weightKg <= _dispatchSettings.MaxAirWeightKg && rng.NextDouble() < 0.55
                : weightKg <= _dispatchSettings.MaxAirWeightKg && rng.NextDouble() < 0.12;

            var decision = ItemDispatchingPolicy.Decide(state.SimTimeMs, deadline, weightKg, declaredValue, category, allowAir, _dispatchSettings);

            var item = new ItemModel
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
                RoutePoints = null,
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
        var id = state.NextItemStatusEventId++;
        var e = new ItemStatusEventModel(id, itemId, state.SimTimeMs, eventType, pos.Lng, pos.Lat, detailJson);
        state.ItemStatusEvents.Add(e);

        _writer.TryEnqueue($"""
            INSERT INTO item_status_events (id, item_id, ts_ms, event_type, lng, lat, detail_json)
            VALUES ({id}, {itemId}, {state.SimTimeMs}, {Lit(eventType)}, {D(pos.Lng)}, {D(pos.Lat)}, {detailJson ?? "NULL"});
            """);
    }

    private void EnqueueVehiclePositionEventLocked(SandboxState state, VehicleModel vehicle)
    {
        var id = Guid.NewGuid().ToString("N");
        _writer.TryEnqueue($"""
            INSERT INTO vehicle_position_events (id, scenario_id, vehicle_id, ts_ms, lng, lat, status, current_item_id)
            VALUES ({Lit(id)}, {state.ScenarioId}, {vehicle.Id}, {state.SimTimeMs}, {D(vehicle.Position.Lng)}, {D(vehicle.Position.Lat)}, {Lit(vehicle.Status)}, {IOrNull(vehicle.CurrentItemId)});
            """);
    }

    private static bool RouteIntersectsBbox(IReadOnlyList<GeoPoint> points, double[] bbox)
        => GeoUtils.PolylineIntersectsBbox(points, bbox);

    private static NetworkEventModel ParseEvent(NetworkEventSeed seed)
    {
        using var scopeDoc = JsonDocument.Parse(seed.ScopeJson);
        using var paramsDoc = JsonDocument.Parse(seed.ParamsJson);
        var scopeRoot = scopeDoc.RootElement.Clone();
        var paramsRoot = paramsDoc.RootElement.Clone();

        double[]? bbox = null;
        if (scopeRoot.TryGetProperty("type", out var t) && string.Equals(t.GetString(), "bbox", StringComparison.OrdinalIgnoreCase))
        {
            if (scopeRoot.TryGetProperty("bbox", out var b) && b.ValueKind == JsonValueKind.Array)
            {
                bbox = b.EnumerateArray().Select(x => x.GetDouble()).ToArray();
            }
        }

        var timeFactor = TryGetDouble(paramsRoot, "timeFactor", 1.0);
        var costFactor = TryGetDouble(paramsRoot, "costFactor", 1.0);
        var forCategory = TryGetString(paramsRoot, "forCategory", null);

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
            ForCategory = forCategory,
        };
    }

    private ItemDto ToItemDtoLocked(SandboxState state, ItemModel item)
    {
        var route = item.RoutePoints is null
            ? null
            : new RouteShapeDto(item.RoutePoints.Select(p => new[] { p.Lng, p.Lat }).ToArray());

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
        var seq = Interlocked.Increment(ref _snapshotSeq);

        var vehicles = state.VehiclesById.Values
            .Where(v => v.Enabled)
            .OrderBy(v => v.Id)
            .Select(v => new SandboxVehicleDto(v.Id, v.Position.Lng, v.Position.Lat, v.Status, v.CurrentItemId))
            .ToArray();

        var routes = state.ItemsById.Values
            .Where(i => i.RoutePoints is not null && i.AssignedVehicleId is not null && i.Status != ItemStatuses.Delivered)
            .Select(i => new SandboxRouteDto(
                i.Id,
                i.PlanType,
                i.RoutePoints!.Select(p => new[] { p.Lng, p.Lat }).ToArray()))
            .ToArray();

        var areas = state.NetworkEventsById.Values
            .Where(e => e.Bbox is not null)
            .OrderBy(e => e.Id)
            .Select(e => new SandboxEventAreaDto(e.Id, e.Name, e.Active, e.Bbox!))
            .ToArray();

        var latest = state.LatestEvents.TakeLast(20).ToArray();

        return new SandboxSnapshotDto(seq, state.Running, state.SimTimeMs, state.TimeScale, vehicles, routes, areas, latest);
    }

    private static SandboxSnapshotDto EmptySnapshot()
        => new(0, false, 0, 1.0, Array.Empty<SandboxVehicleDto>(), Array.Empty<SandboxRouteDto>(), Array.Empty<SandboxEventAreaDto>(), Array.Empty<SandboxUiEventDto>());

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

        var factor = 1.0;

        foreach (var ev in state.NetworkEventsById.Values)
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
            _ => 10.0,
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
        if (TryParsePlanType(plan, out var planType))
        {
            return planType;
        }

        plan = plan?.Trim() ?? string.Empty;
        _logger.LogWarning("Unknown route plan type: {PlanType}. Falling back to {Fallback}.", plan, RoutePlanTypes.Fastest);
        return RoutePlanType.Fastest;
    }

    private static string PlanTypeToString(RoutePlanType planType)
        => planType switch
        {
            RoutePlanType.Fastest => RoutePlanTypes.Fastest,
            RoutePlanType.Cheapest => RoutePlanTypes.Cheapest,
            RoutePlanType.Best => RoutePlanTypes.Best,
            RoutePlanType.AirOnly => RoutePlanTypes.AirOnly,
            _ => RoutePlanTypes.Fastest,
        };

    private static string EndOrNull(long? ms) => ms is null ? "NULL" : ms.Value.ToString(CultureInfo.InvariantCulture);

    private static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string IOrNull(int? v) => v is null ? "NULL" : v.Value.ToString(CultureInfo.InvariantCulture);

    private static string Lit(string s)
    {
        if (s is null)
        {
            throw new ArgumentNullException(nameof(s));
        }

        var escaped = s.Replace("'", "''", StringComparison.Ordinal);
        return $"'{escaped}'";
    }

    private static string LitJson(object obj) => Lit(JsonSerializer.Serialize(obj));

    private static int TryGetInt(JsonElement root, string key, int fallback)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        if (!root.TryGetProperty(key, out var el))
        {
            return fallback;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number => el.TryGetInt32(out var i) ? i : fallback,
            JsonValueKind.String => int.TryParse(el.GetString(), out var i) ? i : fallback,
            _ => fallback,
        };
    }

    private static double TryGetDouble(JsonElement root, string key, double fallback)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        if (!root.TryGetProperty(key, out var el))
        {
            return fallback;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number => el.GetDouble(),
            JsonValueKind.String => double.TryParse(el.GetString(), out var d) ? d : fallback,
            _ => fallback,
        };
    }

    private static string? TryGetString(JsonElement root, string key, string? fallback)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        if (!root.TryGetProperty(key, out var el))
        {
            return fallback;
        }

        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            _ => fallback,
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
