using System.Text;
using System.Text.Json;
using Hermes.Client;
using Hermes.Core;
using Hermes.DbWorker;
using Hermes.Protocol;
using Xunit;

namespace Hermes.Worker.Tests
{
    /// <summary>
    /// 协议与 Worker 稳健性测试：覆盖 JSON roundtrip、长度前缀边界、错误恢复等。
    /// </summary>
    public sealed class ProtocolAndWorkerRobustnessTests
    {
        [Fact]
        public void DbValueJson_RoundTrips_AllKinds()
        {
            DbValue[] values = new[]
            {
                DbValue.Null, DbValue.FromInt64(123), DbValue.FromDouble(1.25), DbValue.FromBool(true), DbValue.FromString("hi"), DbValue.FromDateTimeMs(1700000000000)
            };

            foreach (DbValue v in values)
            {
                string json = JsonSerializer.Serialize(v, ProtocolJson.SerializerOptions);
                DbValue back = JsonSerializer.Deserialize<DbValue>(json, ProtocolJson.SerializerOptions);
                Assert.Equal(v, back);
            }
        }

        [Fact]
        public async Task LengthPrefixedJsonStream_RejectsInvalidLengths()
        {
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                using MemoryStream ms = new();
                ms.Write(BitConverter.GetBytes(0));
                ms.Position = 0;
                await LengthPrefixedJsonStream.ReadAsync<DbRequest>(ms);
            });

            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                using MemoryStream ms = new();
                ms.Write(BitConverter.GetBytes(128 * 1024 * 1024 + 1));
                ms.Position = 0;
                await LengthPrefixedJsonStream.ReadAsync<DbRequest>(ms);
            });

            DbRequest req = new(Guid.NewGuid(), DbRequestKind.Ping);
            using (MemoryStream ms = new())
            {
                await LengthPrefixedJsonStream.WriteAsync(ms, req);
                ms.Position = 0;
                DbRequest back = await LengthPrefixedJsonStream.ReadAsync<DbRequest>(ms);
                Assert.Equal(req.RequestId, back.RequestId);
                Assert.Equal(req.Kind, back.Kind);
            }
        }

        [Fact]
        public async Task InvalidSql_ReturnsError_AndConnectionSurvives()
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

            HermesDbException ex = await Assert.ThrowsAsync<HermesDbException>(async () => await client.ExecuteSqlAsync("SELECT * FROM does_not_exist;", cts.Token));
            Assert.Equal("exception", ex.Code);

            await client.ExecuteSqlAsync("INSERT INTO t (id,v) VALUES (1,'a');", cts.Token);
            ExecuteSqlResult result = await client.ExecuteSqlAsync("SELECT * FROM t WHERE id=1;", cts.Token);
            Assert.NotNull(result.ResultSet);
            Assert.Single(result.ResultSet!.Rows);

            await client.ShutdownAsync(cts.Token);
            await hostTask;
        }

        private static async Task RetryAsync(Func<Task> action, CancellationToken token)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            Exception? last = null;
            while (DateTimeOffset.UtcNow < deadline && !token.IsCancellationRequested)
            {
                try
                {
                    await action();
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    await Task.Delay(100, token);
                }
            }

            throw last ?? new TimeoutException("Retry failed.");
        }
    }
}
