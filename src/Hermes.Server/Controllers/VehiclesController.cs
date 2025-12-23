using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// 车辆查询与故障注入 API：用于演示“车辆故障→重算→恢复”等链路。
    /// </summary>
    [ApiController, Route("api/vehicles")]
    public sealed class VehiclesController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public VehiclesController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        /// <summary>列出当前场景的车辆列表。</summary>
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<VehicleDto>>> List(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.ListVehiclesAsync().ConfigureAwait(false));
        }

        /// <summary>车辆故障注入请求参数。</summary>
        public sealed record FaultRequest(string? Reason);

        /// <summary>将车辆置为故障状态，并返回最新快照。</summary>
        [HttpPost("{vehicleId:int}/fault")]
        public async Task<ActionResult<SandboxSnapshotDto>> Fault([FromRoute] int vehicleId, [FromBody] FaultRequest? request, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.SetVehicleFaultAsync(vehicleId, request?.Reason, cancellationToken).ConfigureAwait(false));
        }

        /// <summary>恢复车辆到可用状态，并返回最新快照。</summary>
        [HttpPost("{vehicleId:int}/recover")]
        public async Task<ActionResult<SandboxSnapshotDto>> Recover([FromRoute] int vehicleId, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.RecoverVehicleAsync(vehicleId, cancellationToken).ConfigureAwait(false));
        }
    }
}
