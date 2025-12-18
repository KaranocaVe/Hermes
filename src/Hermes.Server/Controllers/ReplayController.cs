using Hermes.Core;
using Hermes.Server.Db;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/replay")]
public sealed class ReplayController : ControllerBase
{
    private readonly IHermesDbSession _db;

    public ReplayController(IHermesDbSession db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public sealed record VehiclePositionEventDto(
        string Id,
        int ScenarioId,
        int VehicleId,
        long TsMs,
        double Lng,
        double Lat,
        string Status,
        int? CurrentItemId);

    [HttpGet("vehicles/{vehicleId:int}/positions")]
    public async Task<ActionResult<IReadOnlyList<VehiclePositionEventDto>>> VehiclePositions(
        [FromRoute] int vehicleId,
        [FromQuery] int? scenarioId,
        [FromQuery] long? fromMs,
        [FromQuery] long? toMs,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var lim = limit is null ? 2000 : Math.Clamp(limit.Value, 1, 20000);
        var where = new List<string> { $"vehicle_id={vehicleId}" };
        if (scenarioId is not null)
        {
            where.Add($"scenario_id={scenarioId.Value}");
        }

        if (fromMs is not null)
        {
            where.Add($"ts_ms>={fromMs.Value}");
        }

        if (toMs is not null)
        {
            where.Add($"ts_ms<={toMs.Value}");
        }

        var sql = $"""
            SELECT id, scenario_id, vehicle_id, ts_ms, lng, lat, status, current_item_id
            FROM vehicle_position_events
            WHERE {string.Join(" AND ", where)}
            ORDER BY ts_ms ASC
            LIMIT {lim};
            """;

        var result = await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
        var rs = result.ResultSet;
        if (rs is null || rs.Rows.Length == 0)
        {
            return Ok(Array.Empty<VehiclePositionEventDto>());
        }

        var idxId = ColumnIndex(rs, "id");
        var idxScenario = ColumnIndex(rs, "scenario_id");
        var idxVehicle = ColumnIndex(rs, "vehicle_id");
        var idxTs = ColumnIndex(rs, "ts_ms");
        var idxLng = ColumnIndex(rs, "lng");
        var idxLat = ColumnIndex(rs, "lat");
        var idxStatus = ColumnIndex(rs, "status");
        var idxCur = ColumnIndex(rs, "current_item_id");

        var list = new List<VehiclePositionEventDto>(rs.Rows.Length);
        foreach (var row in rs.Rows)
        {
            var id = GetString(row[idxId]);
            var sc = (int)GetInt64(row[idxScenario]);
            var vid = (int)GetInt64(row[idxVehicle]);
            var ts = GetDateTimeMsOrInt64(row[idxTs]);
            var lng = GetDouble(row[idxLng]);
            var lat = GetDouble(row[idxLat]);
            var status = GetString(row[idxStatus]);
            var cur = row[idxCur].Kind == DbValueKind.Null ? (int?)null : (int)row[idxCur].AsInt64();
            list.Add(new VehiclePositionEventDto(id, sc, vid, ts, lng, lat, status, cur));
        }

        return Ok(list);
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

    private static long GetDateTimeMsOrInt64(DbValue v) => v.Kind == DbValueKind.DateTime ? v.AsDateTimeMs() : GetInt64(v);

    private static double GetDouble(DbValue v) => v.Kind == DbValueKind.Null ? 0 : v.Kind == DbValueKind.Double ? v.AsDouble() : v.AsInt64();
}

