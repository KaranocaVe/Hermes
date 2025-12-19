using Hermes.Server.Demo;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/demo")]
public sealed class DemoController : ControllerBase
{
    private readonly SandboxDemoDirector _director;

    public DemoController(SandboxDemoDirector director)
    {
        _director = director ?? throw new ArgumentNullException(nameof(director));
    }

    [HttpGet("status")]
    public ActionResult<DemoStatus> Status()
        => Ok(_director.GetStatus());

    public sealed record StartRequest(int? ScenarioId);

    [HttpPost("start")]
    public async Task<ActionResult<DemoStartResult>> Start([FromBody] StartRequest? request, CancellationToken cancellationToken)
    {
        try
        {
            var scenarioId = request?.ScenarioId ?? 1;
            return Ok(await _director.StartAsync(scenarioId, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("stop")]
    public async Task<ActionResult<DemoStatus>> Stop(CancellationToken cancellationToken)
        => Ok(await _director.StopAsync(cancellationToken).ConfigureAwait(false));
}

