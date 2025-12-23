using Hermes.Server.Scenarios;
using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// 场景 API：列出可用场景，并加载场景到路网/沙盘运行时。
    /// </summary>
    [ApiController, Route("api/scenarios")]
    public sealed class ScenariosController : ControllerBase
    {
        private readonly IScenarioCatalog _catalog;
        private readonly ScenarioManager _manager;
        private readonly SandboxRuntime _sandbox;

        public ScenariosController(IScenarioCatalog catalog, ScenarioManager manager, SandboxRuntime sandbox)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        /// <summary>用于列表页展示的轻量场景摘要。</summary>
        public sealed record ScenarioSummary(int Id, string Name, string Description);

        /// <summary>加载场景后的响应（包含 bbox 与构建统计）。</summary>
        public sealed record LoadScenarioResponse(int ScenarioId, double[] Bbox, LoadScenarioStats Stats, string Message);

        /// <summary>列出所有可选场景。</summary>
        [HttpGet]
        public ActionResult<IReadOnlyList<ScenarioSummary>> List()
        {
            ScenarioSummary[] list = _catalog.List().Select(s => new ScenarioSummary(s.Id, s.Name, s.Description)).ToArray();
            return Ok(list);
        }

        /// <summary>加载指定场景，并用其数据重置沙盘运行时。</summary>
        [HttpPost("load/{scenarioId:int}")]
        public async Task<ActionResult<LoadScenarioResponse>> Load([FromRoute] int scenarioId, CancellationToken cancellationToken)
        {
            await _sandbox.PauseAsync(cancellationToken).ConfigureAwait(false);
            LoadScenarioResult result = await _manager.LoadAsync(scenarioId, cancellationToken).ConfigureAwait(false);
            ScenarioDefinition? scenario = _manager.CurrentScenario;
            if (scenario is not null)
            {
                await _sandbox.ResetFromScenarioAsync(scenario, cancellationToken).ConfigureAwait(false);
            }
            return Ok(new LoadScenarioResponse(result.ScenarioId, result.Bbox, result.Stats, result.Message));
        }
    }
}
