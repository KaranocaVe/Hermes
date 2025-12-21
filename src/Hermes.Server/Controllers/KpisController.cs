using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    [ApiController, Route("api/kpis")]
    public sealed class KpisController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;

        public KpisController(SandboxRuntime sandbox)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
        }

        [HttpGet]
        public ActionResult<SandboxKpiDto> Get()
        {
            return Ok(_sandbox.GetKpis());
        }
    }
}
