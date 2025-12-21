using System.Diagnostics;
using Hermes.Client;
using Hermes.DbWorker;
using Hermes.Protocol;
using Xunit;

namespace Hermes.Worker.Tests
{
    public sealed class WorkerHostTests
    {
        [Fact]
        public async Task InProcessHost_PingAndSqlWork()
        {
            using TempDb tmp = new();
            string pipeName = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];

            await using WorkerHost host = new(new WorkerHostOptions
            {
                DatabasePath = tmp.DbPath,
                PipeName = pipeName
            });
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
            Task hostTask = host.RunAsync(cts.Token);

            await using DbClient client = new(new DbClientOptions
            {
                PipeName = pipeName,
                ConnectTimeout = TimeSpan.FromSeconds(5)
            });
            await RetryAsync(() => client.PingAsync(cts.Token), cts.Token);

            await client.ExecuteSqlAsync("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", cts.Token);
            await client.ExecuteSqlAsync("INSERT INTO t (id,v) VALUES (1,'a');", cts.Token);
            ExecuteSqlResult result = await client.ExecuteSqlAsync("SELECT * FROM t WHERE id=1;", cts.Token);
            Assert.NotNull(result.ResultSet);
            Assert.Single(result.ResultSet!.Rows);

            await client.ShutdownAsync(cts.Token);
            await hostTask;
        }

        [Fact]
        public async Task SeparateProcess_Works_And_EnforcesDbLock()
        {
            using TempDb tmp = new();
            string pipe1 = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];
            string pipe2 = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];
            string logFile = Path.Combine(tmp.Root, "dbworker.jsonl");
            string workerDll = Path.Combine(AppContext.BaseDirectory, "Hermes.DbWorker.dll");
            Assert.True(File.Exists(workerDll));

            Process p1 = StartWorker(workerDll, tmp.DbPath, pipe1, "--log-json", "--log-file", logFile);
            try
            {
                await using DbClient client = new(new DbClientOptions
                {
                    PipeName = pipe1,
                    ConnectTimeout = TimeSpan.FromSeconds(5)
                });
                await RetryAsync(() => client.PingAsync(CancellationToken.None), CancellationToken.None);
                await client.ExecuteSqlAsync("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", CancellationToken.None);

                Process p2 = StartWorker(workerDll, tmp.DbPath, pipe2);
                try
                {
                    bool exited = await WaitForExitAsync(p2, TimeSpan.FromSeconds(3));
                    Assert.True(exited);
                    Assert.NotEqual(0, p2.ExitCode);
                }
                finally
                {
                    if (!p2.HasExited)
                    {
                        p2.Kill(entireProcessTree: true);
                    }
                }

                await client.ShutdownAsync(CancellationToken.None);
                Assert.True(await WaitForExitAsync(p1, TimeSpan.FromSeconds(5)));

                Assert.True(File.Exists(logFile));
                string content = File.ReadAllText(logFile);
                Assert.Contains("Hermes.DbWorker 已启动并监听", content, StringComparison.Ordinal);
            }
            finally
            {
                if (!p1.HasExited)
                {
                    p1.Kill(entireProcessTree: true);
                }

                await WaitForExitAsync(p1, TimeSpan.FromSeconds(3));
            }
        }

        [Fact]
        public async Task MultipleClients_CanWriteConcurrently()
        {
            using TempDb tmp = new();
            string pipeName = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];
            await using WorkerHost host = new(new WorkerHostOptions
            {
                DatabasePath = tmp.DbPath,
                PipeName = pipeName
            });
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
            Task hostTask = host.RunAsync(cts.Token);

            await using DbClient setup = new(new DbClientOptions
            {
                PipeName = pipeName,
                ConnectTimeout = TimeSpan.FromSeconds(5)
            });
            await RetryAsync(() => setup.PingAsync(cts.Token), cts.Token);
            await setup.ExecuteSqlAsync("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", cts.Token);

            IEnumerable<Task> tasks = Enumerable.Range(0, 5).Select(async i =>
            {
                await using DbClient client = new(new DbClientOptions
                {
                    PipeName = pipeName,
                    ConnectTimeout = TimeSpan.FromSeconds(5)
                });
                for (int j = 0; j < 20; j++)
                {
                    int id = i * 100 + j;
                    await client.ExecuteSqlAsync($"INSERT INTO t (id,v) VALUES ({id},'v{id}');", cts.Token);
                }
            });

            await Task.WhenAll(tasks);

            ExecuteSqlResult result = await setup.ExecuteSqlAsync("SELECT id FROM t ORDER BY id ASC;", cts.Token);
            Assert.NotNull(result.ResultSet);
            Assert.Equal(100, result.ResultSet!.Rows.Length);

            await setup.ShutdownAsync(cts.Token);
            await hostTask;
        }

        private static Process StartWorker(string workerDll, string dbPath, string pipeName, params string[] extraArgs)
        {
            ProcessStartInfo psi = new("dotnet")
            {
                ArgumentList =
                {
                    workerDll,
                    "--db",
                    dbPath,
                    "--pipe",
                    pipeName
                },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            foreach (string arg in extraArgs)
            {
                psi.ArgumentList.Add(arg);
            }

            Process? p = Process.Start(psi);
            if (p is null)
            {
                throw new InvalidOperationException("启动 DbWorker 进程失败。");
            }

            return p;
        }

        private static async Task<bool> WaitForExitAsync(Process p, TimeSpan timeout)
        {
            using CancellationTokenSource cts = new(timeout);
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        private static async Task RetryAsync(Func<Task> action, CancellationToken token)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            Exception? last = null;
            while (DateTimeOffset.UtcNow < deadline && !token.IsCancellationRequested)
            {
                try
                {
                    await action().ConfigureAwait(false);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    await Task.Delay(100, token).ConfigureAwait(false);
                }
            }

            throw last ?? new TimeoutException("Retry failed.");
        }
    }
}
