using Hermes.Core;
using Hermes.Protocol;
using Hermes.Server.Db;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// 回放/追溯 API：从 HermesDB 读取事件表（当前主要用于车辆位置轨迹）。
    /// </summary>
    [ApiController, Route("api/replay")]
    public sealed class ReplayController : ControllerBase
    {
        private readonly IHermesDbSession _db;

        public ReplayController(IHermesDbSession db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        /// <summary>车辆位置事件（用于回放曲线与状态轨迹）。</summary>
        public sealed record VehiclePositionEventDto(
            string Id,
            int ScenarioId,
            int VehicleId,
            long TsMs,
            double Lng,
            double Lat,
            string Status,
            int? CurrentItemId);

        /// <summary>
        /// 查询某车辆在时间窗内的位置事件列表（支持按 scenarioId/fromMs/toMs 过滤）。
        /// </summary>
        [HttpGet("vehicles/{vehicleId:int}/positions")]
        public async Task<ActionResult<IReadOnlyList<VehiclePositionEventDto>>> VehiclePositions(
            [FromRoute] int vehicleId,
            [FromQuery] int? scenarioId,
            [FromQuery] long? fromMs,
            [FromQuery] long? toMs,
            [FromQuery] int? limit,
            CancellationToken cancellationToken)
        {
            int lim = limit is null ? 2000 : Math.Clamp(limit.Value, 1, 20000);
            List<string> where = new()
            {
                $"vehicle_id={vehicleId}"
            };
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

            string sql = $"""
                          SELECT id, scenario_id, vehicle_id, ts_ms, lng, lat, status, current_item_id
                          FROM vehicle_position_events
                          WHERE {string.Join(" AND ", where)}
                          ORDER BY ts_ms ASC
                          LIMIT {lim};
                          """;

            ExecuteSqlResult result = await _db.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            QueryResult? rs = result.ResultSet;
            if (rs is null || rs.Rows.Length == 0)
            {
                return Ok(Array.Empty<VehiclePositionEventDto>());
            }

            int idxId = ColumnIndex(rs, "id");
            int idxScenario = ColumnIndex(rs, "scenario_id");
            int idxVehicle = ColumnIndex(rs, "vehicle_id");
            int idxTs = ColumnIndex(rs, "ts_ms");
            int idxLng = ColumnIndex(rs, "lng");
            int idxLat = ColumnIndex(rs, "lat");
            int idxStatus = ColumnIndex(rs, "status");
            int idxCur = ColumnIndex(rs, "current_item_id");

            List<VehiclePositionEventDto> list = new(rs.Rows.Length);
            foreach (DbValue[] row in rs.Rows)
            {
                string id = GetString(row[idxId]);
                int sc = (int)GetInt64(row[idxScenario]);
                int vid = (int)GetInt64(row[idxVehicle]);
                long ts = GetDateTimeMsOrInt64(row[idxTs]);
                double lng = GetDouble(row[idxLng]);
                double lat = GetDouble(row[idxLat]);
                string status = GetString(row[idxStatus]);
                int? cur = row[idxCur].Kind == DbValueKind.Null ? (int?)null : (int)row[idxCur].AsInt64();
                list.Add(new VehiclePositionEventDto(id, sc, vid, ts, lng, lat, status, cur));
            }

            return Ok(list);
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

        private static double GetDouble(DbValue v)
        {
            return v.Kind == DbValueKind.Null ? 0 : v.Kind == DbValueKind.Double ? v.AsDouble() : v.AsInt64();
        }
    }
}
