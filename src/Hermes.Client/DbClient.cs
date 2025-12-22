using System.IO.Pipes;
using Hermes.Core;
using Hermes.Protocol;

namespace Hermes.Client
{
    /// <summary>
    /// HermesDB 客户端：通过 NamedPipe 调用独立 DbWorker 进程。
    /// </summary>
    public sealed class DbClient : IAsyncDisposable
    {
        private readonly DbClientOptions _options;
        private NamedPipeClientStream? _pipe;
        private readonly SemaphoreSlim _ioLock = new(1, 1);

        public DbClient(DbClientOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>建立到 DbWorker 的连接（可重复调用）。</summary>
        public async Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            if (_pipe is not null)
            {
                return;
            }

            NamedPipeClientStream pipe = new(_options.ServerName, _options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.ConnectTimeout);
            await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
            _pipe = pipe;
        }

        /// <summary>Ping DbWorker，返回 "pong"。</summary>
        public async Task<string> PingAsync(CancellationToken cancellationToken = default)
        {
            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.Ping), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "Ping failed.");

            return response.Pong ?? string.Empty;
        }

        /// <summary>执行 SQL 脚本，返回结果集/影响行数。</summary>
        public async Task<ExecuteSqlResult> ExecuteSqlAsync(string sql, CancellationToken cancellationToken = default)
        {
            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.ExecuteSql, sql), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "SQL execution failed.");

            return response.ExecuteSql ?? new ExecuteSqlResult(0, null, null);
        }

        /// <summary>列出数据库中所有表名。</summary>
        public async Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken cancellationToken = default)
        {
            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.ListTables), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "ListTables failed.");

            return response.Tables ?? Array.Empty<string>();
        }

        /// <summary>获取指定表的 schema（列/主键/索引）。</summary>
        public async Task<TableSchema> GetTableSchemaAsync(string tableName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name is required.", nameof(tableName));
            }

            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.GetTableSchema, TableName: tableName), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "GetTableSchema failed.");

            return response.TableSchema ?? throw new HermesDbException("protocol_error", "Missing tableSchema in response.");
        }

        /// <summary>获取数据库状态（文件大小/快照偏移/表数量等）。</summary>
        public async Task<DatabaseStatus> GetDatabaseStatusAsync(CancellationToken cancellationToken = default)
        {
            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.GetDatabaseStatus), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "GetDatabaseStatus failed.");

            return response.DatabaseStatus ?? throw new HermesDbException("protocol_error", "Missing databaseStatus in response.");
        }

        /// <summary>调试：枚举 WAL 帧元信息。</summary>
        public async Task<IReadOnlyList<WalFrameInfo>> DumpWalFramesAsync(int limit = 200, CancellationToken cancellationToken = default)
        {
            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.DumpWalFrames, Limit: limit), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "DumpWalFrames failed.");

            return response.WalFrames ?? Array.Empty<WalFrameInfo>();
        }

        /// <summary>请求 DbWorker 优雅退出。</summary>
        public async Task ShutdownAsync(CancellationToken cancellationToken = default)
        {
            DbResponse response = await SendAsync(new DbRequest(Guid.NewGuid(), DbRequestKind.Shutdown), cancellationToken).ConfigureAwait(false);
            ThrowIfError(response, "Shutdown failed.");
        }

        private async Task<DbResponse> SendAsync(DbRequest request, CancellationToken cancellationToken)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (_pipe is null)
            {
                throw new InvalidOperationException("Pipe not connected.");
            }

            await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await LengthPrefixedJsonStream.WriteAsync(_pipe, request, cancellationToken).ConfigureAwait(false);
                return await LengthPrefixedJsonStream.ReadAsync<DbResponse>(_pipe, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _ioLock.Release();
            }
        }

        private static void ThrowIfError(DbResponse response, string fallbackMessage)
        {
            if (response.Success)
            {
                return;
            }

            DbError? err = response.Error;
            throw new HermesDbException(err?.Code ?? "unknown", err?.Message ?? fallbackMessage, err?.Details);
        }

        public async ValueTask DisposeAsync()
        {
            if (_pipe is not null)
            {
                await _pipe.DisposeAsync().ConfigureAwait(false);
            }

            _ioLock.Dispose();
        }
    }
}
