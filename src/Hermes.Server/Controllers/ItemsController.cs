using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers;

[ApiController]
[Route("api/items")]
public sealed class ItemsController : ControllerBase
{
    private readonly SandboxRuntime _sandbox;

    public ItemsController(SandboxRuntime sandbox)
    {
        _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ItemDto>>> List(CancellationToken cancellationToken)
        => Ok(await _sandbox.ListItemsAsync().ConfigureAwait(false));

    [HttpGet("{itemId:int}")]
    public async Task<ActionResult<ItemDto>> Get([FromRoute] int itemId, CancellationToken cancellationToken)
    {
        var item = await _sandbox.GetItemAsync(itemId).ConfigureAwait(false);
        if (item is null)
        {
            return NotFound();
        }

        return Ok(item);
    }

    [HttpGet("{itemId:int}/status")]
    public async Task<ActionResult<IReadOnlyList<ItemStatusEventDto>>> Status([FromRoute] int itemId, CancellationToken cancellationToken)
        => Ok(await _sandbox.GetItemStatusAsync(itemId).ConfigureAwait(false));

    [HttpGet("{itemId:int}/route")]
    public async Task<ActionResult<RouteDto>> Route([FromRoute] int itemId, [FromQuery] string? plan, CancellationToken cancellationToken)
    {
        var route = await _sandbox.GetItemRouteAsync(itemId, plan).ConfigureAwait(false);
        if (route is null)
        {
            return NotFound();
        }

        return Ok(route);
    }

    [HttpGet("plan-tree")]
    public async Task<ActionResult<PlanTreeDto>> PlanTree(CancellationToken cancellationToken)
        => Ok(await _sandbox.GetPlanTreeAsync().ConfigureAwait(false));

    [HttpPost("{itemId:int}/cancel")]
    public async Task<ActionResult<SandboxSnapshotDto>> Cancel([FromRoute] int itemId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _sandbox.CancelItemAsync(itemId, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    public sealed record RerouteRequest(string? PlanType);

    [HttpPost("{itemId:int}/reroute")]
    public async Task<ActionResult<SandboxSnapshotDto>> Reroute([FromRoute] int itemId, [FromBody] RerouteRequest? request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _sandbox.RerouteItemAsync(itemId, request?.PlanType, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(title: "请求错误", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
