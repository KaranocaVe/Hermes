using Hermes.Core;
using Hermes.Protocol;
using Hermes.Server.Db;
using Hermes.Server.Scenarios;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>数据库管理/诊断接口（供 Web 的“类似 phpMyAdmin”页面使用）。</summary>
    [ApiController, Route("api/db")]
    public sealed class DbAdminController : ControllerBase
    {
        private readonly IHermesDbSession _db;
        private readonly ScenarioManager _scenarios;

        public DbAdminController(IHermesDbSession db, ScenarioManager scenarios)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _scenarios = scenarios ?? throw new ArgumentNullException(nameof(scenarios));
        }

        public sealed record DbColumnDto(string Name, string Type, bool Nullable);

        public sealed record DbIndexDto(string Name, string Column, bool Unique);

        public sealed record DbTableSchemaDto(string Name, string PrimaryKey, int PrimaryKeyIndex, DbColumnDto[] Columns, DbIndexDto[] Indexes);

        public sealed record EnsureSchemaResponse(string Message);

        /// <summary>数据库状态（大小/快照偏移/表数量等）。</summary>
        [HttpGet("status")]
        public async Task<ActionResult<DatabaseStatus>> GetStatus(CancellationToken cancellationToken)
        {
            DatabaseStatus status = await _db.GetDatabaseStatusAsync(cancellationToken).ConfigureAwait(false);
            return Ok(status);
        }

        /// <summary>
        /// 初始化/补齐业务表结构（CREATE TABLE/INDEX IF NOT EXISTS）。
        /// <para/>
        /// 注意：不会写入场景 seed 数据；只用于让空库也有可管理的基础表。
        /// </summary>
        [HttpPost("ensure-schema")]
        public async Task<ActionResult<EnsureSchemaResponse>> EnsureSchema(CancellationToken cancellationToken)
        {
            await _scenarios.EnsureSchemaOnlyAsync(cancellationToken).ConfigureAwait(false);
            return Ok(new EnsureSchemaResponse("Schema ensured."));
        }

        /// <summary>列出所有表名。</summary>
        [HttpGet("tables")]
        public async Task<ActionResult<IReadOnlyList<string>>> ListTables(CancellationToken cancellationToken)
        {
            IReadOnlyList<string> tables = await _db.ListTablesAsync(cancellationToken).ConfigureAwait(false);
            return Ok(tables);
        }

        /// <summary>获取指定表的 schema。</summary>
        [HttpGet("tables/{tableName}/schema")]
        public async Task<ActionResult<DbTableSchemaDto>> GetTableSchema([FromRoute] string tableName, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(tableName))
            {
                return Problem(title: "请求错误", detail: "必须提供 tableName。", statusCode: StatusCodes.Status400BadRequest);
            }

            TableSchema schema = await _db.GetTableSchemaAsync(tableName, cancellationToken).ConfigureAwait(false);
            DbTableSchemaDto dto = new(
                schema.Name,
                schema.PrimaryKey,
                schema.PrimaryKeyIndex,
                schema.Columns.Select(c => new DbColumnDto(c.Name, ToSqlTypeText(c.Type), c.Nullable)).ToArray(),
                schema.Indexes.Select(i => new DbIndexDto(i.Name, i.Column, i.Unique)).ToArray());
            return Ok(dto);
        }

        /// <summary>调试：枚举 WAL 帧（偏移/类型/表/长度）。</summary>
        [HttpGet("frames")]
        public async Task<ActionResult<IReadOnlyList<WalFrameInfo>>> DumpFrames([FromQuery] int? limit, CancellationToken cancellationToken)
        {
            int safeLimit = limit ?? 200;
            safeLimit = Math.Clamp(safeLimit, 1, 2000);
            IReadOnlyList<WalFrameInfo> frames = await _db.DumpWalFramesAsync(safeLimit, cancellationToken).ConfigureAwait(false);
            return Ok(frames);
        }

        private static string ToSqlTypeText(ColumnType type)
        {
            return type switch
            {
                ColumnType.Int64 => "INT",
                ColumnType.Double => "DOUBLE",
                ColumnType.Bool => "BOOL",
                ColumnType.String => "STRING",
                ColumnType.DateTime => "DATETIME",
                _ => type.ToString().ToUpperInvariant()
            };
        }
    }
}
