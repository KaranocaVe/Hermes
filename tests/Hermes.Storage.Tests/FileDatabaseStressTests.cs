using Bogus;
using Hermes.Core;
using Hermes.Storage;
using Xunit;

namespace Hermes.Storage.Tests
{
    /// <summary>
    /// FileDatabase 压力/并发测试：覆盖多线程读写下的线程安全与一致性。
    /// </summary>
    public sealed class FileDatabaseStressTests
    {
        [Fact]
        public async Task ConcurrentWritersAndReaders_AreSafe()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            db.CreateTable(new TableSchema(
                "t",
                new[]
                {
                    new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                },
                "id"));
            db.CreateIndex("t", "v");

            const int writers = 6;
            const int rowsPerWriter = 150;
            const int readers = 4;

            IEnumerable<Task> writerTasks = Enumerable.Range(0, writers).Select(w => Task.Run(() =>
            {
                for (int j = 0; j < rowsPerWriter; j++)
                {
                    int pk = w * 100000 + j;
                    db.Upsert("t", new[]
                    {
                        DbValue.FromInt64(pk), DbValue.FromString($"v{pk}")
                    });
                }
            }));

            IEnumerable<Task> readerTasks = Enumerable.Range(0, readers).Select(r => Task.Run(() =>
            {
                Randomizer rng = new(1000 + r);
                for (int i = 0; i < 800; i++)
                {
                    int pk = rng.Int(0, writers * 100000 + rowsPerWriter - 1);
                    db.TryGetByPk("t", DbValue.FromInt64(pk), out _);
                    db.Select("t", new[]
                    {
                        "id"
                    }, row => row[0].AsInt64() == pk, null, 1);
                }
            }));

            await Task.WhenAll(writerTasks.Concat(readerTasks));

            QueryResult result = db.Select("t", new[]
            {
                "id", "v"
            }, null, new[]
            {
                new OrderByClause("id", false)
            }, null);
            Assert.Equal(writers * rowsPerWriter, result.Rows.Length);

            foreach (DbValue[] row in result.Rows)
            {
                long id = row[0].AsInt64();
                Assert.Equal($"v{id}", row[1].AsString());

                IReadOnlyCollection<DbValue> pks = db.FindPksByIndex("t", "v", DbValue.FromString($"v{id}"));
                Assert.Contains(DbValue.FromInt64(id), pks);
            }
        }
    }
}
