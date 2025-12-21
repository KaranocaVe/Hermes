using System.Threading.Channels;
using Hermes.Server.Db;

namespace Hermes.Server.Sandbox
{
    /// <summary>后台串行执行沙盘相关的 SQL 写操作，避免 tick 被 I/O 阻塞。</summary>
    public sealed class SandboxDbWriter : BackgroundService
    {
        private readonly record struct DbWriteRequest(string Sql, TaskCompletionSource? Barrier);

        private readonly IHermesDbSession _db;
        private readonly ILogger<SandboxDbWriter> _logger;
        private readonly Channel<DbWriteRequest> _queue;

        public SandboxDbWriter(IHermesDbSession db, ILogger<SandboxDbWriter> logger)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _queue = Channel.CreateBounded<DbWriteRequest>(new BoundedChannelOptions(2000)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
        }

        public ValueTask EnqueueAsync(string sql, CancellationToken cancellationToken = default)
        {
            return _queue.Writer.WriteAsync(new DbWriteRequest(sql, null), cancellationToken);
        }

        public bool TryEnqueue(string sql)
        {
            return _queue.Writer.TryWrite(new DbWriteRequest(sql, null));
        }

        /// <summary>等待队列中已入队的写入全部执行完。</summary>
        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await _queue.Writer.WriteAsync(new DbWriteRequest(string.Empty, tcs), cancellationToken).ConfigureAwait(false);
            await tcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (DbWriteRequest req in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                if (req.Barrier is not null)
                {
                    req.Barrier.TrySetResult();
                    continue;
                }

                try
                {
                    await _db.ExecuteSqlAsync(req.Sql, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Sandbox DB write failed.");
                }
            }
        }
    }
}
