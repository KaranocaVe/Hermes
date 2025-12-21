using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/network-events")]
public sealed class NetworkEventsController : ControllerBase
{
    private readonly SandboxRuntime _sandbox;

    public NetworkEventsController(SandboxRuntime sandbox)
    {
        _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<NetworkEventDto>>> List(CancellationToken cancellationToken)
        => Ok(await _sandbox.ListNetworkEventsAsync().ConfigureAwait(false));

    public sealed record TriggerRequest(long? DurationMs);

    public sealed record TriggerResponse(int[] AffectedItemIds, int[] ReroutedItemIds, int[] CreatedItemIds);

    public sealed record CreateBoxRoadClosureRequest(double[] Bbox, long? DurationMs);

    public sealed record CreateBoxRoadClosureResponse(int EventId, int[] AffectedItemIds, int[] ReroutedItemIds, int[] CreatedItemIds);

    [HttpPost("{id:int}/trigger")]
    public async Task<ActionResult<TriggerResponse>> Trigger([FromRoute] int id, [FromBody] TriggerRequest? request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _sandbox.TriggerNetworkEventAsync(id, request?.DurationMs, cancellationToken).ConfigureAwait(false);
            return Ok(new TriggerResponse(result.AffectedItemIds, result.ReroutedItemIds, result.CreatedItemIds));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("{id:int}/deactivate")]
    public async Task<ActionResult<TriggerResponse>> Deactivate([FromRoute] int id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _sandbox.DeactivateNetworkEventAsync(id, cancellationToken).ConfigureAwait(false);
            return Ok(new TriggerResponse(result.AffectedItemIds, result.ReroutedItemIds, result.CreatedItemIds));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("box/road-closure")]
    public async Task<ActionResult<CreateBoxRoadClosureResponse>> CreateBoxRoadClosure([FromBody] CreateBoxRoadClosureRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _sandbox.CreateBoxRoadClosureAsync(request.Bbox, request.DurationMs, cancellationToken).ConfigureAwait(false);
            return Ok(new CreateBoxRoadClosureResponse(result.EventId, result.AffectedItemIds, result.ReroutedItemIds, result.CreatedItemIds));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
