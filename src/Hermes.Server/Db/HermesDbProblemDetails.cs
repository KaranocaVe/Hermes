using Hermes.Client;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Db
{
    /// <summary>
    /// 将 HermesDB 客户端异常映射为标准 <see cref="ProblemDetails"/>（HTTP 语义化错误）。
    /// </summary>
    public static class HermesDbProblemDetails
    {
        /// <summary>
        /// 把 <see cref="HermesDbException"/> 转换为 <see cref="ProblemDetails"/>，并设置合适的 HTTP status。
        /// </summary>
        public static ProblemDetails FromException(HermesDbException ex)
        {
            if (ex is null)
            {
                throw new ArgumentNullException(nameof(ex));
            }

            int status = ex.Code switch
            {
                "bad_request" => StatusCodes.Status400BadRequest,
                "unknown_request" => StatusCodes.Status400BadRequest,
                "not_found" => StatusCodes.Status404NotFound,
                "protocol_error" => StatusCodes.Status502BadGateway,
                "exception" => StatusCodes.Status500InternalServerError,
                _ => StatusCodes.Status500InternalServerError
            };

            return new ProblemDetails
            {
                Title = $"HermesDB 错误：{ex.Code}",
                Status = status,
                Detail = ex.Details is null ? ex.Message : $"{ex.Message}\n{ex.Details}",
                Type = $"urn:hermesdb:{ex.Code}"
            };
        }
    }
}
