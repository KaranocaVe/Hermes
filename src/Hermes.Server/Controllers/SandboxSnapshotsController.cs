using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    [ApiController, Route("api/sandbox/snapshots")]
    public sealed class SandboxSnapshotsController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public SandboxSnapshotsController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        public sealed record CreateSnapshotRequest(string? Name, string? Kind);

        [HttpPost]
        public async Task<ActionResult<SandboxSnapshotMetaDto>> Create([FromBody] CreateSnapshotRequest? request, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.CreateSnapshotAsync(request?.Name, request?.Kind, cancellationToken).ConfigureAwait(false));
        }

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<SandboxSnapshotMetaDto>>> List([FromQuery] int? scenarioId, [FromQuery] int? limit, CancellationToken cancellationToken)
        {
            int lim = limit is null ? 50 : Math.Clamp(limit.Value, 1, 200);
            IReadOnlyList<SandboxSnapshotMetaDto> list = await _sandbox.ListSnapshotsAsync(scenarioId, lim, cancellationToken).ConfigureAwait(false);
            return Ok(list);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<SandboxSnapshotRecordDto>> Get([FromRoute] string id, CancellationToken cancellationToken)
        {
            SandboxSnapshotRecordDto? record = await _sandbox.GetSnapshotRecordAsync(id, cancellationToken).ConfigureAwait(false);
            if (record is null)
            {
                return NotFound();
            }

            return Ok(record);
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete([FromRoute] string id, CancellationToken cancellationToken)
        {
            await _sandbox.DeleteSnapshotAsync(id, cancellationToken).ConfigureAwait(false);
            return NoContent();
        }

        public sealed record RestoreSnapshotRequest(bool? Resume, bool? ResetLogs);

        /// <summary>从持久化快照恢复沙盘状态，可选直接继续运行。</summary>
        [HttpPost("{id}/restore")]
        public async Task<ActionResult<SandboxSnapshotDto>> Restore([FromRoute] string id, [FromBody] RestoreSnapshotRequest? request, CancellationToken cancellationToken)
        {
            bool resume = request?.Resume ?? false;
            bool resetLogs = request?.ResetLogs ?? true;
            return Ok(await _sandbox.RestoreSnapshotAsync(id, resume, resetLogs, cancellationToken).ConfigureAwait(false));
        }
    }
}
