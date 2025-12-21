using Hermes.Server.Road;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    [ApiController, Route("api/roads")]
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
            RoadGraphBuildStats? stats = _store.CurrentStats;
            if (stats is null || _store.CurrentScenarioId is null)
            {
                return Problem(title: "请求错误", detail: "场景未加载。", statusCode: StatusCodes.Status400BadRequest);
            }

            if (!System.IO.File.Exists(stats.SourcePath))
            {
                return Problem(title: "未找到", detail: $"路网 GeoJSON 文件不存在：{stats.SourcePath}", statusCode: StatusCodes.Status404NotFound);
            }

            Response.Headers.CacheControl = "public, max-age=3600";
            return PhysicalFile(stats.SourcePath, "application/geo+json");
        }

        [HttpGet("stats")]
        public ActionResult<RoadGraphBuildStats> Stats()
        {
            RoadGraphBuildStats? stats = _store.CurrentStats;
            if (stats is null || _store.CurrentScenarioId is null)
            {
                return Problem(title: "请求错误", detail: "场景未加载。", statusCode: StatusCodes.Status400BadRequest);
            }

            return Ok(stats);
        }
    }
}
