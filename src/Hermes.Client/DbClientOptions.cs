namespace Hermes.Client
{
    /// <summary>DbClient 连接配置。</summary>
    public sealed record DbClientOptions
    {
        /// <summary>NamedPipe 名称（默认 DbWorker 使用 <c>hermesdb</c>）。</summary>
        public required string PipeName { get; init; }

        /// <summary>服务端名称（Windows 下为机器名；本机一般用 <c>.</c>）。</summary>
        public string ServerName { get; init; } = ".";

        /// <summary>连接超时。</summary>
        public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    }
}
