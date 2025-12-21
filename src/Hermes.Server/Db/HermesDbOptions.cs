namespace Hermes.Server.Db
{
    /// <summary>HermesDB（DbWorker）连接配置。</summary>
    public sealed record HermesDbOptions
    {
        /// <summary>NamedPipe 名称（DbWorker 默认 <c>hermesdb</c>）。</summary>
        public string PipeName { get; init; } = "hermesdb";

        /// <summary>服务端名称（Windows 下为机器名；本机一般用 <c>.</c>）。</summary>
        public string ServerName { get; init; } = ".";

        /// <summary>连接超时（毫秒）。</summary>
        public int ConnectTimeoutMs { get; init; } = 5000;
    }
}
