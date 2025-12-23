using Hermes.Server.Demo;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// Demo 编排 API：控制沙盘自动演示流程（start/stop/status）。
    /// </summary>
    [ApiController, Route("api/demo")]
    public sealed class DemoController : ControllerBase
    {
        private readonly SandboxDemoDirector _director;

        public DemoController(SandboxDemoDirector director)
        {
            _director = director ?? throw new ArgumentNullException(nameof(director));
        }

        /// <summary>返回当前 demo 运行状态。</summary>
        [HttpGet("status")]
        public ActionResult<DemoStatus> Status()
        {
            return Ok(_director.GetStatus());
        }

        /// <summary>启动 demo 请求参数。</summary>
        public sealed record StartRequest(int? ScenarioId);

        /// <summary>启动 demo；若未指定场景则默认加载场景 1。</summary>
        [HttpPost("start")]
        public async Task<ActionResult<DemoStartResult>> Start([FromBody] StartRequest? request, CancellationToken cancellationToken)
        {
            int scenarioId = request?.ScenarioId ?? 1;
            return Ok(await _director.StartAsync(scenarioId, cancellationToken).ConfigureAwait(false));
        }

        /// <summary>停止 demo 并回收相关后台任务。</summary>
        [HttpPost("stop")]
        public async Task<ActionResult<DemoStatus>> Stop(CancellationToken cancellationToken)
        {
            return Ok(await _director.StopAsync(cancellationToken).ConfigureAwait(false));
        }
    }
}
