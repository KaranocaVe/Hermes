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

    public sealed record FaultRequest(string? Reason);

    [HttpPost("{vehicleId:int}/fault")]
    public async Task<ActionResult<SandboxSnapshotDto>> Fault([FromRoute] int vehicleId, [FromBody] FaultRequest? request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _sandbox.SetVehicleFaultAsync(vehicleId, request?.Reason, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("{vehicleId:int}/recover")]
    public async Task<ActionResult<SandboxSnapshotDto>> Recover([FromRoute] int vehicleId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _sandbox.RecoverVehicleAsync(vehicleId, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
