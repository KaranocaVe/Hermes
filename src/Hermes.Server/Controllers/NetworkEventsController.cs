using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// 网络事件 API：列出事件、触发/撤销事件，以及创建区域型道路封控等。
    /// </summary>
    [ApiController, Route("api/network-events")]
    public sealed class NetworkEventsController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public NetworkEventsController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        /// <summary>列出当前场景的所有网络事件（包含激活状态）。</summary>
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<NetworkEventDto>>> List(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.ListNetworkEventsAsync().ConfigureAwait(false));
        }

        /// <summary>触发事件请求参数（可选持续时间）。</summary>
        public sealed record TriggerRequest(long? DurationMs);

        /// <summary>触发/撤销事件的响应（包含受影响 item 与重算结果）。</summary>
        public sealed record TriggerResponse(int[] AffectedItemIds, int[] ReroutedItemIds, int[] CreatedItemIds);

        /// <summary>创建“矩形区域道路封控”请求参数。</summary>
        public sealed record CreateBoxRoadClosureRequest(double[] Bbox, long? DurationMs);

        /// <summary>创建“矩形区域道路封控”的响应。</summary>
        public sealed record CreateBoxRoadClosureResponse(int EventId, int[] AffectedItemIds, int[] ReroutedItemIds, int[] CreatedItemIds);

        /// <summary>触发指定事件（可选 durationMs），返回受影响与重算统计。</summary>
        [HttpPost("{id:int}/trigger")]
        public async Task<ActionResult<TriggerResponse>> Trigger([FromRoute] int id, [FromBody] TriggerRequest? request, CancellationToken cancellationToken)
        {
            TriggerEventResult result = await _sandbox.TriggerNetworkEventAsync(id, request?.DurationMs, cancellationToken).ConfigureAwait(false);
            return Ok(new TriggerResponse(result.AffectedItemIds, result.ReroutedItemIds, result.CreatedItemIds));
        }

        /// <summary>撤销指定事件（如果事件已激活）。</summary>
        [HttpPost("{id:int}/deactivate")]
        public async Task<ActionResult<TriggerResponse>> Deactivate([FromRoute] int id, CancellationToken cancellationToken)
        {
            TriggerEventResult result = await _sandbox.DeactivateNetworkEventAsync(id, cancellationToken).ConfigureAwait(false);
            return Ok(new TriggerResponse(result.AffectedItemIds, result.ReroutedItemIds, result.CreatedItemIds));
        }

        /// <summary>快捷创建一个矩形范围的道路封控事件。</summary>
        [HttpPost("box/road-closure")]
        public async Task<ActionResult<CreateBoxRoadClosureResponse>> CreateBoxRoadClosure([FromBody] CreateBoxRoadClosureRequest request, CancellationToken cancellationToken)
        {
            CreateNetworkEventResult result = await _sandbox.CreateBoxRoadClosureAsync(request.Bbox, request.DurationMs, cancellationToken).ConfigureAwait(false);
            return Ok(new CreateBoxRoadClosureResponse(result.EventId, result.AffectedItemIds, result.ReroutedItemIds, result.CreatedItemIds));
        }
    }
}
