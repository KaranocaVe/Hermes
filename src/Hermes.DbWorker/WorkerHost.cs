using System.Diagnostics;
using System.IO.Pipes;
using System.Threading.Channels;
using Hermes.Core;
using Hermes.Protocol;
using Hermes.Sql;
using Hermes.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hermes.DbWorker
{
    /// <summary>
    /// DbWorker 宿主：对外提供 NamedPipe 服务，对内通过有界队列（Channel）串行执行请求，确保文件型数据库操作一致性。
    /// </summary>
    public sealed class WorkerHost : IAsyncDisposable
    {
        private readonly WorkerHostOptions _options;
        private readonly ILogger<WorkerHost> _logger;
        private readonly FileDatabase _db;
        private readonly SqlExecutor _sql = new();
        private readonly Channel<WorkItem> _queue;
        private readonly CancellationTokenSource _shutdown = new();
        private long _nextConnectionId;
        private readonly DateTimeOffset _startedAtUtc = DateTimeOffset.UtcNow;

        public WorkerHost(WorkerHostOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _logger = _options.LoggerFactory?.CreateLogger<WorkerHost>() ?? NullLogger<WorkerHost>.Instance;
            _db = new FileDatabase(new DatabaseOptions
            {
                DatabasePath = _options.DatabasePath,
                LoggerFactory = _options.LoggerFactory
            });
            _queue = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(_options.MaxQueueSize)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
        }

        /// <summary>
        /// 启动 WorkerHost：开始接受 NamedPipe 连接，并在后台串行消费请求队列。
        /// </summary>
        public async Task RunAsync(CancellationToken cancellationToken = default)
        {
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
            CancellationToken token = linked.Token;

            _logger.LogInformation("WorkerHost starting (pipe={PipeName}, db={DatabasePath}, maxQueue={MaxQueue})", _options.PipeName, _options.DatabasePath, _options.MaxQueueSize);

            Task consumer = Task.Run(() => ConsumeAsync(token), token);
            Task server = Task.Run(() => AcceptLoopAsync(token), token);

            await Task.WhenAny(consumer, server).ConfigureAwait(false);
            _shutdown.Cancel();
            _queue.Writer.TryComplete();

            try
            {
                await Task.WhenAll(consumer, server).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            _logger.LogInformation("WorkerHost stopped");
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                NamedPipeServerStream server = new(_options.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                try
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                    long connectionId = Interlocked.Increment(ref _nextConnectionId);
                    _logger.LogInformation("Client connected (connectionId={ConnectionId})", connectionId);

                    _ = Task.Run(() => HandleConnectionAsync(connectionId, server, cancellationToken), cancellationToken)
                        .ContinueWith(t =>
                        {
                            if (t.Exception is not null)
                            {
                                _logger.LogError(t.Exception, "Connection handler faulted (connectionId={ConnectionId})", connectionId);
                            }
                        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                }
                catch (OperationCanceledException)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    break;
                }
                catch
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }
        }

        private async Task HandleConnectionAsync(long connectionId, NamedPipeServerStream pipe, CancellationToken cancellationToken)
        {
            using IDisposable? scope = _logger.BeginScope(new Dictionary<string, object?>
            {
                ["connectionId"] = connectionId
            });
            await using NamedPipeServerStream _ = pipe;
            while (pipe.IsConnected && !cancellationToken.IsCancellationRequested)
            {
                DbRequest request;
                try
                {
                    request = await LengthPrefixedJsonStream.ReadAsync<DbRequest>(pipe, cancellationToken).ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Protocol read error");
                    DbResponse error = new(Guid.Empty, false, new DbError("protocol_error", ex.Message, ex.ToString()));
                    await LengthPrefixedJsonStream.WriteAsync(pipe, error, cancellationToken).ConfigureAwait(false);
                    break;
                }

                TaskCompletionSource<DbResponse> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    await _queue.Writer.WriteAsync(new WorkItem(request, tcs), cancellationToken).ConfigureAwait(false);
                }
                catch (ChannelClosedException)
                {
                    break;
                }
                DbResponse response = await tcs.Task.ConfigureAwait(false);

                CancellationToken writeToken = request.Kind == DbRequestKind.Shutdown ? CancellationToken.None : cancellationToken;
                try
                {
                    await LengthPrefixedJsonStream.WriteAsync(pipe, response, writeToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is EndOfStreamException or IOException)
                {
                    break;
                }

                if (request.Kind == DbRequestKind.Shutdown)
                {
                    _shutdown.Cancel();
                    break;
                }
            }

            _logger.LogInformation("Client disconnected");
        }

        private async Task ConsumeAsync(CancellationToken cancellationToken)
        {
            try
            {
                await foreach (WorkItem work in _queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    using IDisposable? scope = _logger.BeginScope(new Dictionary<string, object?>
                    {
                        ["requestId"] = work.Request.RequestId,
                        ["requestKind"] = work.Request.Kind.ToString()
                    });

                    Stopwatch sw = Stopwatch.StartNew();
                    _logger.LogDebug("Handling request");
                    DbResponse response = Handle(work.Request);
                    sw.Stop();
                    _logger.LogDebug("Handled request (success={Success}, elapsedMs={ElapsedMs})", response.Success, sw.ElapsedMilliseconds);
                    work.Completion.TrySetResult(response);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private DbResponse Handle(DbRequest request)
        {
            try
            {
                return request.Kind switch
                {
                    DbRequestKind.Ping => new DbResponse(request.RequestId, true, Pong: "pong"),
                    DbRequestKind.ExecuteSql => ExecuteSql(request),
                    DbRequestKind.Shutdown => new DbResponse(request.RequestId, true, Message: "bye"),
                    DbRequestKind.ListTables => new DbResponse(request.RequestId, true, Tables: _db.ListTables().ToArray()),
                    DbRequestKind.GetTableSchema => GetTableSchema(request),
                    DbRequestKind.GetDatabaseStatus => GetDatabaseStatus(request),
                    DbRequestKind.DumpWalFrames => DumpWalFrames(request),
                    _ => new DbResponse(request.RequestId, false, new DbError("unknown_request", $"未知请求类型：{request.Kind}"))
                };
            }
            catch (Exception ex)
            {
                if (IsBenignException(ex))
                {
                    _logger.LogDebug(ex, "Request failed (benign)");
                }
                else
                {
                    _logger.LogError(ex, "Request failed");
                }
                return new DbResponse(request.RequestId, false, new DbError("exception", ex.Message, ex.ToString()));
            }
        }

        private static bool IsBenignException(Exception ex)
        {
            return ex is InvalidOperationException && ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase);
        }

        private DbResponse ExecuteSql(DbRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Sql))
            {
                return new DbResponse(request.RequestId, false, new DbError("bad_request", "SQL 不能为空。"));
            }

            SqlExecutionResult result = _sql.Execute(request.Sql, _db);
            return new DbResponse(
                request.RequestId,
                true,
                ExecuteSql: new ExecuteSqlResult(result.AffectedRows, result.ResultSet, result.Message));
        }

        private DbResponse GetTableSchema(DbRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.TableName))
            {
                return new DbResponse(request.RequestId, false, new DbError("bad_request", "必须提供 tableName。"));
            }

            TableSchema schema;
            try
            {
                schema = _db.GetTableSchema(request.TableName);
            }
            catch (KeyNotFoundException)
            {
                return new DbResponse(request.RequestId, false, new DbError("not_found", $"表不存在：{request.TableName}"));
            }

            return new DbResponse(request.RequestId, true, TableSchema: schema);
        }

        private DbResponse GetDatabaseStatus(DbRequest request)
        {
            FileDatabaseStats stats = _db.GetStats();
            return new DbResponse(request.RequestId, true, DatabaseStatus: new DatabaseStatus(
                Environment.ProcessId,
                _startedAtUtc,
                stats.DatabasePath,
                stats.LockPath,
                stats.SizeBytes,
                stats.LastSnapshotOffset,
                stats.TableCount));
        }

        private DbResponse DumpWalFrames(DbRequest request)
        {
            int limit = request.Limit ?? 200;
            if (limit <= 0)
            {
                limit = 200;
            }

            limit = Math.Min(limit, 2000);

            FrameInfo[] frames = _db.DumpFrames().OrderBy(f => f.Offset).ToArray();
            if (frames.Length > limit)
            {
                frames = frames[^limit..];
            }

            WalFrameInfo[] result = frames
                .Select(f => new WalFrameInfo(f.Offset, f.Type.ToString(), f.TableId, f.PayloadLength))
                .ToArray();

            return new DbResponse(request.RequestId, true, WalFrames: result);
        }

        /// <summary>释放资源并触发关闭。</summary>
        public async ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            _queue.Writer.TryComplete();
            _db.Dispose();
            _shutdown.Dispose();
            await Task.CompletedTask.ConfigureAwait(false);
        }

        private sealed record WorkItem(DbRequest Request, TaskCompletionSource<DbResponse> Completion);
    }
}
