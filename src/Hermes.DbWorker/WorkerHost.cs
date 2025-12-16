using System.IO.Pipes;
using System.Threading.Channels;
using Hermes.Protocol;
using Hermes.Sql;
using Hermes.Storage;

namespace Hermes.DbWorker;

public sealed class WorkerHost : IAsyncDisposable
{
    private readonly WorkerHostOptions _options;
    private readonly FileDatabase _db;
    private readonly SqlExecutor _sql = new();
    private readonly Channel<WorkItem> _queue;
    private readonly CancellationTokenSource _shutdown = new();

    public WorkerHost(WorkerHostOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _db = new FileDatabase(new DatabaseOptions { DatabasePath = _options.DatabasePath });
        _queue = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(_options.MaxQueueSize)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        var token = linked.Token;

        var consumer = Task.Run(() => ConsumeAsync(token), token);
        var server = Task.Run(() => AcceptLoopAsync(token), token);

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
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(_options.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            try
            {
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                _ = Task.Run(() => HandleConnectionAsync(server, cancellationToken), cancellationToken);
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

    private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        await using var _ = pipe.ConfigureAwait(false);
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
                var error = new DbResponse(Guid.Empty, false, new DbError("protocol_error", ex.Message, ex.ToString()));
                await LengthPrefixedJsonStream.WriteAsync(pipe, error, cancellationToken).ConfigureAwait(false);
                break;
            }

            var tcs = new TaskCompletionSource<DbResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _queue.Writer.WriteAsync(new WorkItem(request, tcs), cancellationToken).ConfigureAwait(false);
            var response = await tcs.Task.ConfigureAwait(false);

            var writeToken = request.Kind == DbRequestKind.Shutdown ? CancellationToken.None : cancellationToken;
            await LengthPrefixedJsonStream.WriteAsync(pipe, response, writeToken).ConfigureAwait(false);

            if (request.Kind == DbRequestKind.Shutdown)
            {
                _shutdown.Cancel();
                break;
            }
        }
    }

    private async Task ConsumeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var response = Handle(work.Request);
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
                _ => new DbResponse(request.RequestId, false, new DbError("unknown_request", $"Unknown request kind {request.Kind}.")),
            };
        }
        catch (Exception ex)
        {
            return new DbResponse(request.RequestId, false, new DbError("exception", ex.Message, ex.ToString()));
        }
    }

    private DbResponse ExecuteSql(DbRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Sql))
        {
            return new DbResponse(request.RequestId, false, new DbError("bad_request", "SQL is required."));
        }

        var result = _sql.Execute(request.Sql, _db);
        return new DbResponse(
            request.RequestId,
            true,
            ExecuteSql: new ExecuteSqlResult(result.AffectedRows, result.ResultSet, result.Message));
    }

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
