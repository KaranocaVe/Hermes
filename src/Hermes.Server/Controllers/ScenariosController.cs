using Hermes.Server.Scenarios;
using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/scenarios")]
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

    public sealed record ScenarioSummary(int Id, string Name, string Description);

    public sealed record LoadScenarioResponse(int ScenarioId, double[] Bbox, LoadScenarioStats Stats, string Message);

    [HttpGet]
    public ActionResult<IReadOnlyList<ScenarioSummary>> List()
    {
        var list = _catalog.List().Select(s => new ScenarioSummary(s.Id, s.Name, s.Description)).ToArray();
        return Ok(list);
    }

    [HttpPost("load/{scenarioId:int}")]
    public async Task<ActionResult<LoadScenarioResponse>> Load([FromRoute] int scenarioId, CancellationToken cancellationToken)
    {
        try
        {
            await _sandbox.PauseAsync(cancellationToken).ConfigureAwait(false);
            var result = await _manager.LoadAsync(scenarioId, cancellationToken).ConfigureAwait(false);
            var scenario = _manager.CurrentScenario;
            if (scenario is not null)
            {
                await _sandbox.ResetFromScenarioAsync(scenario, cancellationToken).ConfigureAwait(false);
            }
            return Ok(new LoadScenarioResponse(result.ScenarioId, result.Bbox, result.Stats, result.Message));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "BadRequest", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
