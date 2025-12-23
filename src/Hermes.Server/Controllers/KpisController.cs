using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// KPI 聚合 API：提供沙盘当前运行状态的关键指标（用于 HUD/仪表盘）。
    /// </summary>
    [ApiController, Route("api/kpis")]
    public sealed class KpisController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public KpisController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        /// <summary>返回当前 KPI 快照。</summary>
        [HttpGet]
        public ActionResult<SandboxKpiDto> Get()
        {
            return Ok(_sandbox.GetKpis());
        }
    }
}
