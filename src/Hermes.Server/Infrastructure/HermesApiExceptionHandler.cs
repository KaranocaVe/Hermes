using Hermes.Client;
using Hermes.Server.Db;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Infrastructure
{
    /// <summary>
    /// 统一把后端常见异常映射为 ProblemDetails（RFC7807），避免控制器里重复 try/catch。
    /// <para/>
    /// 目标：演示/联调阶段“错误信息可读 + 中文为主 + 可定位（traceId）”。
    /// </summary>
    public sealed class HermesApiExceptionHandler : IExceptionHandler
    {
        private readonly ILogger<HermesApiExceptionHandler> _logger;
        private readonly IHostEnvironment _env;

        public HermesApiExceptionHandler(ILogger<HermesApiExceptionHandler> logger, IHostEnvironment env)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _env = env ?? throw new ArgumentNullException(nameof(env));
        }

        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            if (httpContext.Response.HasStarted)
            {
                return false;
            }

            (int statusCode, ProblemDetails problem) = Map(exception);
            problem.Extensions["traceId"] = httpContext.TraceIdentifier;
            problem.Instance = httpContext.Request.Path;

            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = "application/problem+json";

            // 若客户端已断开，写响应可能会再次抛异常；这里尽量“吞掉”并返回已处理，避免把取消当成 500。
            try
            {
                await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }

            return true;
        }

        private (int StatusCode, ProblemDetails Problem) Map(Exception ex)
        {
            if (ex is HermesDbException dbEx)
            {
                _logger.LogWarning(dbEx, "HermesDB request failed (code={Code})", dbEx.Code);
                ProblemDetails pd = HermesDbProblemDetails.FromException(dbEx);
                return (pd.Status ?? StatusCodes.Status500InternalServerError, pd);
            }

            if (ex is InvalidOperationException or ArgumentException or ArgumentOutOfRangeException)
            {
                return (StatusCodes.Status400BadRequest, new ProblemDetails
                {
                    Title = "请求错误",
                    Status = StatusCodes.Status400BadRequest,
                    Detail = ex.Message,
                    Type = "urn:hermes:bad_request"
                });
            }

            if (ex is OperationCanceledException)
            {
                return (499, new ProblemDetails
                {
                    Title = "请求已取消",
                    Status = 499,
                    Detail = "客户端已取消请求。",
                    Type = "urn:hermes:client_closed_request"
                });
            }

            _logger.LogError(ex, "Unhandled exception.");
            return (StatusCodes.Status500InternalServerError, new ProblemDetails
            {
                Title = "服务器错误",
                Status = StatusCodes.Status500InternalServerError,
                Detail = _env.IsDevelopment() ? ex.Message : "服务器内部错误，请查看服务端日志。",
                Type = "urn:hermes:internal_server_error"
            });
        }
    }
}
