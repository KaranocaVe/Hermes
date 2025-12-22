using System.IO;
using Hermes.Client;
using Hermes.Core;
using Hermes.Protocol;
using Microsoft.Extensions.Options;

namespace Hermes.Server.Db
{
    /// <summary>
    /// DbSession：作为单例复用一个 NamedPipe 连接，所有请求串行通过 DbWorker 执行（底层数据库也是串行一致性模型）。
    /// </summary>
    public sealed class HermesDbSession : IHermesDbSession, IAsyncDisposable
    {
        private readonly IOptionsMonitor<HermesDbOptions> _options;
        private DbClient? _client;
        private readonly SemaphoreSlim _clientLock = new(1, 1);

        public HermesDbSession(IOptionsMonitor<HermesDbOptions> options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public async Task<string> PingAsync(CancellationToken cancellationToken = default)
        {
            DbClient client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.PingAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBrokenPipe(ex))
            {
                await ResetClientAsync(client).ConfigureAwait(false);
                client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
                return await client.PingAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<ExecuteSqlResult> ExecuteSqlAsync(string sql, CancellationToken cancellationToken = default)
        {
            DbClient client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBrokenPipe(ex))
            {
                await ResetClientAsync(client).ConfigureAwait(false);
                client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
                return await client.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken cancellationToken = default)
        {
            DbClient client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.ListTablesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBrokenPipe(ex))
            {
                await ResetClientAsync(client).ConfigureAwait(false);
                client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
                return await client.ListTablesAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<TableSchema> GetTableSchemaAsync(string tableName, CancellationToken cancellationToken = default)
        {
            DbClient client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.GetTableSchemaAsync(tableName, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBrokenPipe(ex))
            {
                await ResetClientAsync(client).ConfigureAwait(false);
                client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
                return await client.GetTableSchemaAsync(tableName, cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<DatabaseStatus> GetDatabaseStatusAsync(CancellationToken cancellationToken = default)
        {
            DbClient client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.GetDatabaseStatusAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBrokenPipe(ex))
            {
                await ResetClientAsync(client).ConfigureAwait(false);
                client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
                return await client.GetDatabaseStatusAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<IReadOnlyList<WalFrameInfo>> DumpWalFramesAsync(int limit = 200, CancellationToken cancellationToken = default)
        {
            DbClient client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await client.DumpWalFramesAsync(limit, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBrokenPipe(ex))
            {
                await ResetClientAsync(client).ConfigureAwait(false);
                client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
                return await client.DumpWalFramesAsync(limit, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task<DbClient> GetClientAsync(CancellationToken cancellationToken)
        {
            if (_client is not null)
            {
                return _client;
            }

            await _clientLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_client is not null)
                {
                    return _client;
                }

                HermesDbOptions opt = _options.CurrentValue;
                _client = new DbClient(new DbClientOptions
                {
                    PipeName = opt.PipeName,
                    ServerName = opt.ServerName,
                    ConnectTimeout = TimeSpan.FromMilliseconds(Math.Max(1, opt.ConnectTimeoutMs))
                });
                return _client;
            }
            finally
            {
                _clientLock.Release();
            }
        }

        private async Task ResetClientAsync(DbClient client)
        {
            await _clientLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                if (_client != client)
                {
                    return;
                }

                _client = null;
            }
            finally
            {
                _clientLock.Release();
            }

            try
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        private static bool IsBrokenPipe(Exception ex)
        {
            return ex is IOException or EndOfStreamException or ObjectDisposedException;
        }

        public async ValueTask DisposeAsync()
        {
            if (_client is not null)
            {
                await _client.DisposeAsync().ConfigureAwait(false);
            }

            _clientLock.Dispose();
        }
    }
}
