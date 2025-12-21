using Microsoft.Extensions.Logging;

namespace Hermes.DbWorker
{
    /// <summary>DbWorker 进程宿主配置。</summary>
    public sealed record WorkerHostOptions
    {
        /// <summary>数据库文件路径。</summary>
        public required string DatabasePath { get; init; }

        /// <summary>NamedPipe 名称。</summary>
        public required string PipeName { get; init; }

        /// <summary>内部请求队列最大长度（生产者-消费者模型）。</summary>
        public int MaxQueueSize { get; init; } = 1024;

        /// <summary>可选：注入 ILoggerFactory。</summary>
        public ILoggerFactory? LoggerFactory { get; init; }
    }
}
