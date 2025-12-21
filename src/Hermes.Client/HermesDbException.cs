namespace Hermes.Client
{
    /// <summary>
    /// DbWorker 返回的结构化错误（带错误码与可选详情）。
    /// </summary>
    public sealed class HermesDbException : Exception
    {
        public HermesDbException(string code, string message, string? details = null, Exception? innerException = null)
            : base(message, innerException)
        {
            Code = code;
            Details = details;
        }

        public string Code { get; }

        public string? Details { get; }
    }
}
