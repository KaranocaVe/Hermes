using Hermes.Server.Road;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/roads")]
public sealed class RoadsController : ControllerBase
{
    private readonly RoadGraphStore _store;

    public RoadsController(RoadGraphStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    [HttpGet]
    public IActionResult GeoJson()
    {
        var stats = _store.CurrentStats;
        if (stats is null || _store.CurrentScenarioId is null)
        {
            return Problem(title: "BadRequest", detail: "Scenario not loaded.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (!System.IO.File.Exists(stats.SourcePath))
        {
            return Problem(title: "NotFound", detail: $"Road GeoJSON not found: {stats.SourcePath}", statusCode: StatusCodes.Status404NotFound);
        }

        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(stats.SourcePath, "application/geo+json");
    }

    [HttpGet("stats")]
    public ActionResult<RoadGraphBuildStats> Stats()
    {
        var stats = _store.CurrentStats;
        if (stats is null || _store.CurrentScenarioId is null)
        {
            return Problem(title: "BadRequest", detail: "Scenario not loaded.", statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(stats);
    }
}

