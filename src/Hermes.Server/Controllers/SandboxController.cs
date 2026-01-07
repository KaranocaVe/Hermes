using Hermes.Server.Sandbox;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    [ApiController, Route("api/sandbox")]
    public sealed class SandboxController : ControllerBase
    {
        private readonly SandboxRuntime _sandbox;
        private readonly SandboxStreamHub _stream;
        private readonly ILogger<SandboxController> _logger;

        public SandboxController(SandboxRuntime sandbox, SandboxStreamHub stream, ILogger<SandboxController> logger)
        {
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        [HttpPost("start")]
        public async Task<ActionResult<SandboxSnapshotDto>> Start(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.StartAsync(cancellationToken).ConfigureAwait(false));
        }

        [HttpPost("pause")]
        public async Task<ActionResult<SandboxSnapshotDto>> Pause(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.PauseAsync(cancellationToken).ConfigureAwait(false));
        }

        [HttpPost("step")]
        public async Task<ActionResult<SandboxSnapshotDto>> Step(CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.StepAsync(cancellationToken).ConfigureAwait(false));
        }

        public sealed record SetSpeedRequest(double TimeScale);

        [HttpPost("speed")]
        public async Task<ActionResult<SandboxSnapshotDto>> Speed([FromBody] SetSpeedRequest request, CancellationToken cancellationToken)
        {
            return Ok(await _sandbox.SetSpeedAsync(request.TimeScale, cancellationToken).ConfigureAwait(false));
        }

        public sealed record AdHocRouteRequest(double[] Start, double[] End, string? PlanType);

        /// <summary>
        /// 手动算路：给定起点/终点坐标，立即返回一条路线折线（用于“地图选点算路”交互）。
        /// </summary>
        [HttpPost("ad-hoc-route")]
        public async Task<ActionResult<RouteDto>> AdHocRoute([FromBody] AdHocRouteRequest request, CancellationToken cancellationToken)
        {
            try
            {
                RouteDto? route = await _sandbox.GetAdHocRouteAsync(request.Start, request.End, request.PlanType).ConfigureAwait(false);
                if (route is null)
                {
                    return Problem(title: "未找到", detail: "未找到可达路径（可能被封路事件阻断，或起终点附近无路网可吸附）。", statusCode: StatusCodes.Status404NotFound);
                }

                return Ok(route);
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

        [HttpGet("routing-settings")]
        public ActionResult<SandboxRoutingSettingsDto> RoutingSettings()
        {
            return Ok(_sandbox.GetRoutingSettings());
        }

        public sealed record SetRoutingSettingsRequest(int BestDistancePenaltySecondsPerKm);

        [HttpPost("routing-settings")]
        public ActionResult<SandboxRoutingSettingsDto> SetRoutingSettings([FromBody] SetRoutingSettingsRequest request)
        {
            return Ok(_sandbox.SetBestDistancePenaltySecondsPerKm(request.BestDistancePenaltySecondsPerKm));
        }

        [HttpGet("dispatch-settings")]
        public ActionResult<SandboxDispatchSettingsDto> DispatchSettings()
        {
            return Ok(_sandbox.GetDispatchSettings());
        }

        public sealed record SetDispatchSettingsRequest(double MaxAirWeightKg, double AirOnlyMinDeclaredValue, double AirOnlyMinValueDensity, bool RecomputeCreatedItems = true);

        [HttpPost("dispatch-settings")]
        public ActionResult<SandboxDispatchSettingsDto> SetDispatchSettings([FromBody] SetDispatchSettingsRequest request)
        {
            return Ok(_sandbox.SetDispatchSettings(
                request.MaxAirWeightKg,
                request.AirOnlyMinDeclaredValue,
                request.AirOnlyMinValueDensity,
                request.RecomputeCreatedItems));
        }

        [HttpGet("snapshot")]
        public ActionResult<SandboxSnapshotDto> Snapshot()
        {
            return Ok(_sandbox.GetSnapshot());
        }

        /// <summary>SSE：推送 snapshot/ping。</summary>
        [HttpGet("stream")]
        public async Task Stream(CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "no-cache";
            Response.Headers.Connection = "keep-alive";
            Response.Headers["X-Accel-Buffering"] = "no";
            Response.ContentType = "text/event-stream";

            CancellationToken token = HttpContext.RequestAborted;
            SandboxSubscription sub = _stream.Subscribe(token);

            // initial snapshot
            await Response.WriteAsync(_stream.FormatSnapshotEvent(_sandbox.GetSnapshot()), token).ConfigureAwait(false);
            await Response.Body.FlushAsync(token).ConfigureAwait(false);

            try
            {
                await foreach (string msg in sub.Reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    await Response.WriteAsync(msg, token).ConfigureAwait(false);
                    await Response.Body.FlushAsync(token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "SSE stream aborted.");
            }
        }
    }
}
