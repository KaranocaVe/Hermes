using Bogus;
using Hermes.Core;
using Hermes.Storage;
using Xunit;

namespace Hermes.Storage.Tests;

public sealed class FileDatabaseStressTests
{
    [Fact]
    public async Task ConcurrentWritersAndReaders_AreSafe()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));
        db.CreateIndex("t", "v");

        const int writers = 6;
        const int rowsPerWriter = 150;
        const int readers = 4;

        var writerTasks = Enumerable.Range(0, writers).Select(w => Task.Run(() =>
        {
            for (var j = 0; j < rowsPerWriter; j++)
            {
                var pk = w * 100000 + j;
                db.Upsert("t", new[] { DbValue.FromInt64(pk), DbValue.FromString($"v{pk}") });
            }
        }));

        var readerTasks = Enumerable.Range(0, readers).Select(r => Task.Run(() =>
        {
            var rng = new Randomizer(1000 + r);
            for (var i = 0; i < 800; i++)
            {
                var pk = rng.Int(0, writers * 100000 + rowsPerWriter - 1);
                db.TryGetByPk("t", DbValue.FromInt64(pk), out _);
                db.Select("t", new[] { "id" }, row => row[0].AsInt64() == pk, null, 1);
            }
        }));

        await Task.WhenAll(writerTasks.Concat(readerTasks));

        var result = db.Select("t", new[] { "id", "v" }, null, new[] { new OrderByClause("id", Desc: false) }, null);
        Assert.Equal(writers * rowsPerWriter, result.Rows.Length);

        foreach (var row in result.Rows)
        {
            var id = row[0].AsInt64();
            Assert.Equal($"v{id}", row[1].AsString());

            var pks = db.FindPksByIndex("t", "v", DbValue.FromString($"v{id}"));
            Assert.Contains(DbValue.FromInt64(id), pks);
        }
    }
}
