using Hermes.Core;
using Hermes.Protocol;
using Hermes.Server.Db;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    [ApiController, Route("api/sql")]
    public sealed class SqlController : ControllerBase
    {
        private readonly IHermesDbSession _db;

        public SqlController(IHermesDbSession db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public sealed record ExecuteSqlRequest(string Sql);

        public sealed record ExecuteSqlResponse(bool Success, int AffectedRows, string? Message, QueryResult? ResultSet);

        /// <summary>执行 SQL（用于 SQL 抽屉/验收）。</summary>
        [HttpPost]
        public async Task<ActionResult<ExecuteSqlResponse>> Execute([FromBody] ExecuteSqlRequest request, CancellationToken cancellationToken)
        {
            if (request is null || string.IsNullOrWhiteSpace(request.Sql))
            {
                return Problem(title: "请求错误", detail: "必须提供 sql。", statusCode: StatusCodes.Status400BadRequest);
            }

            ExecuteSqlResult result = await _db.ExecuteSqlAsync(request.Sql, cancellationToken).ConfigureAwait(false);
            return Ok(new ExecuteSqlResponse(true, result.AffectedRows, result.Message, result.ResultSet));
        }
    }
}
