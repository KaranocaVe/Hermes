using Microsoft.Extensions.Logging;

namespace Hermes.Storage
{
    /// <summary>打开/创建数据库文件时的配置。</summary>
    public sealed record DatabaseOptions
    {
        /// <summary>数据库文件路径（例如：<c>./hermes.db</c>）。</summary>
        public required string DatabasePath { get; init; }

        /// <summary>锁文件路径（默认：<c>{DatabasePath}.lock</c>）。</summary>
        public string? LockPath { get; init; }

        /// <summary>预留：协议版本。</summary>
        public int ProtocolVersion { get; init; } = 1;

        /// <summary>可选：注入 ILoggerFactory 以记录打开、恢复、快照、Vacuum 等日志。</summary>
        public ILoggerFactory? LoggerFactory { get; init; }
    }
}
