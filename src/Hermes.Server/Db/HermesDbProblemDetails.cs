using Hermes.Client;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Db
{
    public static class HermesDbProblemDetails
    {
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
