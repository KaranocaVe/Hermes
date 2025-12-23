using Hermes.Server.Road;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// 路网 API：提供当前场景对应的 GeoJSON 与构建统计信息。
    /// </summary>
    [ApiController, Route("api/roads")]
    public sealed class RoadsController : ControllerBase
    {
        private readonly RoadGraphStore _store;

        public RoadsController(RoadGraphStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>返回当前场景的路网 GeoJSON（文件直出，带短缓存）。</summary>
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

        /// <summary>返回当前路网构建统计（节点/边数量等）。</summary>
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
