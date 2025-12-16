using System.Diagnostics;
using Hermes.Client;
using Hermes.DbWorker;
using Xunit;

namespace Hermes.Worker.Tests;

public sealed class WorkerHostTests
{
    [Fact]
    public async Task InProcessHost_PingAndSqlWork()
    {
        using var tmp = new TempDb();
        var pipeName = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];

        await using var host = new WorkerHost(new WorkerHostOptions { DatabasePath = tmp.DbPath, PipeName = pipeName });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var hostTask = host.RunAsync(cts.Token);

        await using var client = new DbClient(new DbClientOptions { PipeName = pipeName, ConnectTimeout = TimeSpan.FromSeconds(5) });
        await RetryAsync(() => client.PingAsync(cts.Token), cts.Token);

        await client.ExecuteSqlAsync("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", cts.Token);
        await client.ExecuteSqlAsync("INSERT INTO t (id,v) VALUES (1,'a');", cts.Token);
        var result = await client.ExecuteSqlAsync("SELECT * FROM t WHERE id=1;", cts.Token);
        Assert.NotNull(result.ResultSet);
        Assert.Single(result.ResultSet!.Rows);

        await client.ShutdownAsync(cts.Token);
        await hostTask;
    }

    [Fact]
    public async Task SeparateProcess_Works_And_EnforcesDbLock()
    {
        using var tmp = new TempDb();
        var pipe1 = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];
        var pipe2 = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];
        var logFile = Path.Combine(tmp.Root, "dbworker.jsonl");
        var workerDll = Path.Combine(AppContext.BaseDirectory, "Hermes.DbWorker.dll");
        Assert.True(File.Exists(workerDll));

        var p1 = StartWorker(workerDll, tmp.DbPath, pipe1, "--log-json", "--log-file", logFile);
        try
        {
            await using var client = new DbClient(new DbClientOptions { PipeName = pipe1, ConnectTimeout = TimeSpan.FromSeconds(5) });
            await RetryAsync(() => client.PingAsync(CancellationToken.None), CancellationToken.None);
            await client.ExecuteSqlAsync("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", CancellationToken.None);

            var p2 = StartWorker(workerDll, tmp.DbPath, pipe2);
            try
            {
                var exited = await WaitForExitAsync(p2, TimeSpan.FromSeconds(3));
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
            var content = File.ReadAllText(logFile);
            Assert.Contains("Hermes.DbWorker listening", content, StringComparison.Ordinal);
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
        using var tmp = new TempDb();
        var pipeName = "hermes_test_" + Guid.NewGuid().ToString("N")[..12];
        await using var host = new WorkerHost(new WorkerHostOptions { DatabasePath = tmp.DbPath, PipeName = pipeName });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var hostTask = host.RunAsync(cts.Token);

        await using var setup = new DbClient(new DbClientOptions { PipeName = pipeName, ConnectTimeout = TimeSpan.FromSeconds(5) });
        await RetryAsync(() => setup.PingAsync(cts.Token), cts.Token);
        await setup.ExecuteSqlAsync("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", cts.Token);

        var tasks = Enumerable.Range(0, 5).Select(async i =>
        {
            await using var client = new DbClient(new DbClientOptions { PipeName = pipeName, ConnectTimeout = TimeSpan.FromSeconds(5) });
            for (var j = 0; j < 20; j++)
            {
                var id = i * 100 + j;
                await client.ExecuteSqlAsync($"INSERT INTO t (id,v) VALUES ({id},'v{id}');", cts.Token);
            }
        });

        await Task.WhenAll(tasks);

        var result = await setup.ExecuteSqlAsync("SELECT id FROM t ORDER BY id ASC;", cts.Token);
        Assert.NotNull(result.ResultSet);
        Assert.Equal(100, result.ResultSet!.Rows.Length);

        await setup.ShutdownAsync(cts.Token);
        await hostTask;
    }

    private static Process StartWorker(string workerDll, string dbPath, string pipeName, params string[] extraArgs)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { workerDll, "--db", dbPath, "--pipe", pipeName },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (var arg in extraArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        var p = Process.Start(psi);
        if (p is null)
        {
            throw new InvalidOperationException("Failed to start worker process.");
        }

        return p;
    }

    private static async Task<bool> WaitForExitAsync(Process p, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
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
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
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
