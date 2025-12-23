using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// Item（订单/物资）查询与操作 API：列表、详情、状态事件、路线，以及取消/重算路线等动作。
    /// </summary>
    [ApiController, Route("api/items")]
    public sealed class ItemsController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public ItemsController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        /// <summary>列出当前场景内的所有 items（按业务字段排序由后端决定）。</summary>
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<ItemDto>>> List(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.ListItemsAsync().ConfigureAwait(false));
        }

        /// <summary>获取单个 item 的详情；不存在则返回 404。</summary>
        [HttpGet("{itemId:int}")]
        public async Task<ActionResult<ItemDto>> Get([FromRoute] int itemId, CancellationToken cancellationToken)
        {
            ItemDto? item = await _sandbox.GetItemAsync(itemId).ConfigureAwait(false);
            if (item is null)
            {
                return NotFound();
            }

            return Ok(item);
        }

        /// <summary>获取 item 的状态变更事件（用于时间线/回放/解释性 UI）。</summary>
        [HttpGet("{itemId:int}/status")]
        public async Task<ActionResult<IReadOnlyList<ItemStatusEventDto>>> Status([FromRoute] int itemId, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.GetItemStatusAsync(itemId).ConfigureAwait(false));
        }

        /// <summary>
        /// 获取 item 当前路线（支持指定 plan：FASTEST/CHEAPEST/BEST/AIR_ONLY 等）。
        /// </summary>
        [HttpGet("{itemId:int}/route")]
        public async Task<ActionResult<RouteDto>> Route([FromRoute] int itemId, [FromQuery] string? plan, CancellationToken cancellationToken)
        {
            RouteDto? route = await _sandbox.GetItemRouteAsync(itemId, plan).ConfigureAwait(false);
            if (route is null)
            {
                return NotFound();
            }

            return Ok(route);
        }

        /// <summary>返回当前调度计划树（用于 UI 展示/解释性调试）。</summary>
        [HttpGet("plan-tree")]
        public async Task<ActionResult<PlanTreeDto>> PlanTree(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.GetPlanTreeAsync().ConfigureAwait(false));
        }

        /// <summary>取消指定 item，并返回最新快照。</summary>
        [HttpPost("{itemId:int}/cancel")]
        public async Task<ActionResult<SandboxSnapshotDto>> Cancel([FromRoute] int itemId, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.CancelItemAsync(itemId, cancellationToken).ConfigureAwait(false));
        }

        /// <summary>重算路线请求参数。</summary>
        public sealed record RerouteRequest(string? PlanType);

        /// <summary>触发指定 item 的重算路线（可选传 planType）。</summary>
        [HttpPost("{itemId:int}/reroute")]
        public async Task<ActionResult<SandboxSnapshotDto>> Reroute([FromRoute] int itemId, [FromBody] RerouteRequest? request, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.RerouteItemAsync(itemId, request?.PlanType, cancellationToken).ConfigureAwait(false));
        }
    }
}
