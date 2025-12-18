using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/vehicles")]
public sealed class VehiclesController : ControllerBase
{
    private readonly SandboxRuntime _sandbox;

    public VehiclesController(SandboxRuntime sandbox)
    {
        _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<VehicleDto>>> List(CancellationToken cancellationToken)
        => Ok(await _sandbox.ListVehiclesAsync().ConfigureAwait(false));
}

