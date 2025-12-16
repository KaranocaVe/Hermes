using Bogus;
using Hermes.Core;
using Hermes.Storage;
using Xunit;

namespace Hermes.Storage.Tests;

public sealed class FileDatabaseFuzzTests
{
    [Fact]
    public void RandomizedOperations_StayConsistent_AcrossReopenSnapshotAndVacuum()
    {
        using var tmp = new TempDb();
        var rng = new Randomizer(12345);
        var expected = new Dictionary<long, string?>();

        using (var db = CreateDb(tmp.DbPath))
        {
            for (var step = 1; step <= 400; step++)
            {
                ApplyRandomOp(db, rng, expected);

                if (step % 60 == 0)
                {
                    AssertConsistent(db, expected);
                }

                if (step % 100 == 0)
                {
                    db.Snapshot();
                }

                if (step % 175 == 0)
                {
                    db.Vacuum();
                }

                if (step % 80 == 0)
                {
                    AssertConsistent(db, expected);
                }
            }

            AssertConsistent(db, expected);
        }

        using (var reopened = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            AssertConsistent(reopened, expected);
        }
    }

    private static FileDatabase CreateDb(string path)
    {
        var db = new FileDatabase(new DatabaseOptions { DatabasePath = path });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));
        db.CreateIndex("t", "v");
        return db;
    }

    private static void ApplyRandomOp(FileDatabase db, Randomizer rng, Dictionary<long, string?> expected)
    {
        var pk = rng.Int(0, 49);
        var op = rng.Int(0, 9);

        switch (op)
        {
            case 0 or 1 or 2 or 3 or 4:
            {
                var value = rng.Double() < 0.2 ? null : $"s{rng.Int(0, 7)}";
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(pk),
                    value is null ? DbValue.Null : DbValue.FromString(value),
                });
                expected[pk] = value;
                break;
            }
            case 5:
            {
                var value = rng.Double() < 0.2 ? null : $"s{rng.Int(0, 7)}";
                var affected = db.UpdateByPks("t", new[] { DbValue.FromInt64(pk) }, null, new Dictionary<string, DbValue>
                {
                    ["v"] = value is null ? DbValue.Null : DbValue.FromString(value),
                });
                if (affected == 1 && expected.ContainsKey(pk))
                {
                    expected[pk] = value;
                }

                break;
            }
            case 6:
            {
                var affected = db.DeleteByPks("t", new[] { DbValue.FromInt64(pk) }, null);
                if (affected == 1)
                {
                    expected.Remove(pk);
                }

                break;
            }
            default:
            {
                var result = db.Select("t", new[] { "id", "v" }, row => row[0].AsInt64() == pk, null, 1);
                if (expected.TryGetValue(pk, out var value))
                {
                    Assert.Single(result.Rows);
                    Assert.Equal(pk, result.Rows[0][0].AsInt64());
                    if (value is null)
                    {
                        Assert.Equal(DbValueKind.Null, result.Rows[0][1].Kind);
                    }
                    else
                    {
                        Assert.Equal(value, result.Rows[0][1].AsString());
                    }
                }
                else
                {
                    Assert.Empty(result.Rows);
                }

                break;
            }
        }
    }

    private static void AssertConsistent(FileDatabase db, Dictionary<long, string?> expected)
    {
        var result = db.Select("t", new[] { "id", "v" }, null, new[] { new OrderByClause("id", Desc: false) }, null);
        var expectedRows = expected.OrderBy(kvp => kvp.Key).ToArray();

        Assert.Equal(expectedRows.Length, result.Rows.Length);
        for (var i = 0; i < expectedRows.Length; i++)
        {
            var (pk, value) = expectedRows[i];
            Assert.Equal(pk, result.Rows[i][0].AsInt64());
            if (value is null)
            {
                Assert.Equal(DbValueKind.Null, result.Rows[i][1].Kind);
            }
            else
            {
                Assert.Equal(value, result.Rows[i][1].AsString());
            }
        }

        var sample = new[] { "s0", "s3", "s7" };
        foreach (var s in sample)
        {
            var expectedPks = expected.Where(kvp => kvp.Value == s).Select(kvp => kvp.Key).OrderBy(x => x).ToArray();
            var actualPks = db.FindPksByIndex("t", "v", DbValue.FromString(s)).Select(v => v.AsInt64()).OrderBy(x => x).ToArray();
            Assert.Equal(expectedPks, actualPks);
        }
    }
}
