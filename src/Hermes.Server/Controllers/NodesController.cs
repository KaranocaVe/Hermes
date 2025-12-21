using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    [ApiController, Route("api/nodes")]
    public sealed class NodesController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public NodesController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<NodeDto>>> List(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.ListNodesAsync().ConfigureAwait(false));
        }
    }
}
