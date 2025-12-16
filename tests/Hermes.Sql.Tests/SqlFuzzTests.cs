using Bogus;
using Hermes.Sql;
using Hermes.Storage;
using Xunit;

namespace Hermes.Sql.Tests;

public sealed class SqlFuzzTests
{
    [Fact]
    public void RandomSqlSequence_RemainsConsistent_AcrossReopenSnapshotAndVacuum()
    {
        using var tmp = new TempDb();
        var rng = new Randomizer(54321);
        var expected = new Dictionary<long, string?>();
        var exec = new SqlExecutor();

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("CREATE INDEX idx_t_v ON t (v);", db);

            for (var step = 1; step <= 250; step++)
            {
                ApplyRandomSql(exec, db, rng, expected);

                if (step % 50 == 0)
                {
                    AssertConsistent(exec, db, expected);
                    db.Snapshot();
                }

                if (step % 120 == 0)
                {
                    db.Vacuum();
                }

                if (step % 80 == 0)
                {
                    AssertConsistent(exec, db, expected);
                }
            }

            AssertConsistent(exec, db, expected);
        }

        using (var reopened = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            AssertConsistent(exec, reopened, expected);
        }
    }

    private static void ApplyRandomSql(SqlExecutor exec, FileDatabase db, Randomizer rng, Dictionary<long, string?> expected)
    {
        var pk = rng.Int(0, 59);
        var op = rng.Int(0, 9);

        switch (op)
        {
            case 0 or 1 or 2 or 3:
            {
                var v = rng.Double() < 0.2 ? null : $"s{rng.Int(0, 5)}";
                var valueSql = v is null ? "NULL" : $"'{v}'";
                exec.Execute($"INSERT INTO t (id,v) VALUES ({pk},{valueSql});", db);
                expected[pk] = v;
                break;
            }
            case 4:
            {
                var v = rng.Double() < 0.2 ? null : $"s{rng.Int(0, 5)}";
                var valueSql = v is null ? "NULL" : $"'{v}'";
                var res = exec.Execute($"UPDATE t SET v={valueSql} WHERE id={pk};", db);
                if (expected.ContainsKey(pk) && res.AffectedRows == 1)
                {
                    expected[pk] = v;
                }

                break;
            }
            case 5:
            {
                var res = exec.Execute($"DELETE FROM t WHERE id={pk};", db);
                if (res.AffectedRows == 1)
                {
                    expected.Remove(pk);
                }

                break;
            }
            case 6:
            {
                var res = exec.Execute($"SELECT id,v FROM t WHERE id={pk};", db);
                if (expected.TryGetValue(pk, out var v))
                {
                    Assert.NotNull(res.ResultSet);
                    Assert.Single(res.ResultSet!.Rows);
                    Assert.Equal(pk, res.ResultSet.Rows[0][0].AsInt64());
                    if (v is null)
                    {
                        Assert.Equal(Hermes.Core.DbValueKind.Null, res.ResultSet.Rows[0][1].Kind);
                    }
                    else
                    {
                        Assert.Equal(v, res.ResultSet.Rows[0][1].AsString());
                    }
                }
                else
                {
                    Assert.NotNull(res.ResultSet);
                    Assert.Empty(res.ResultSet!.Rows);
                }

                break;
            }
            default:
            {
                var v = $"s{rng.Int(0, 5)}";
                var res = exec.Execute($"SELECT id FROM t WHERE v='{v}' ORDER BY id ASC;", db);
                Assert.NotNull(res.ResultSet);
                var expectedIds = expected.Where(kvp => kvp.Value == v).Select(kvp => kvp.Key).OrderBy(x => x).ToArray();
                var actualIds = res.ResultSet!.Rows.Select(r => r[0].AsInt64()).ToArray();
                Assert.Equal(expectedIds, actualIds);
                break;
            }
        }
    }

    private static void AssertConsistent(SqlExecutor exec, FileDatabase db, Dictionary<long, string?> expected)
    {
        var res = exec.Execute("SELECT id,v FROM t ORDER BY id ASC;", db);
        Assert.NotNull(res.ResultSet);

        var expectedRows = expected.OrderBy(kvp => kvp.Key).ToArray();
        Assert.Equal(expectedRows.Length, res.ResultSet!.Rows.Length);

        for (var i = 0; i < expectedRows.Length; i++)
        {
            var (id, v) = expectedRows[i];
            Assert.Equal(id, res.ResultSet.Rows[i][0].AsInt64());
            if (v is null)
            {
                Assert.Equal(Hermes.Core.DbValueKind.Null, res.ResultSet.Rows[i][1].Kind);
            }
            else
            {
                Assert.Equal(v, res.ResultSet.Rows[i][1].AsString());
            }
        }
    }
}
