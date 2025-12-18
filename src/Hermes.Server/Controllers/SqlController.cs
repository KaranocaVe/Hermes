using Hermes.Core;
using Hermes.Client;
using Hermes.Server.Db;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/sql")]
public sealed class SqlController : ControllerBase
{
    private readonly IHermesDbSession _db;
    private readonly ILogger<SqlController> _logger;

    public SqlController(IHermesDbSession db, ILogger<SqlController> logger)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public sealed record ExecuteSqlRequest(string Sql);

    public sealed record ExecuteSqlResponse(bool Success, int AffectedRows, string? Message, QueryResult? ResultSet);

    /// <summary>执行 SQL（用于 SQL 抽屉/验收）。</summary>
    [HttpPost]
    public async Task<ActionResult<ExecuteSqlResponse>> Execute([FromBody] ExecuteSqlRequest request, CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Sql))
        {
            return Problem(title: "BadRequest", detail: "sql is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var result = await _db.ExecuteSqlAsync(request.Sql, cancellationToken).ConfigureAwait(false);
            return Ok(new ExecuteSqlResponse(true, result.AffectedRows, result.Message, result.ResultSet));
        }
        catch (HermesDbException ex)
        {
            _logger.LogWarning(ex, "HermesDB SQL failed (code={Code})", ex.Code);
            var pd = HermesDbProblemDetails.FromException(ex);
            return StatusCode(pd.Status ?? StatusCodes.Status500InternalServerError, pd);
        }
    }
}
