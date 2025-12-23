using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>
    /// 节点（站点/仓/医院等）查询 API。
    /// </summary>
    [ApiController, Route("api/nodes")]
    public sealed class NodesController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public NodesController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        /// <summary>列出当前场景的所有节点。</summary>
        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<NodeDto>>> List(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.ListNodesAsync().ConfigureAwait(false));
        }
    }
}
