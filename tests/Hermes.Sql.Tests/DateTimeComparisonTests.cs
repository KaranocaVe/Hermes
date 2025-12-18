using Hermes.Sql;
using Hermes.Storage;

namespace Hermes.Sql.Tests;

public sealed class DateTimeComparisonTests
{
    [Fact]
    public void Where_DateTime_CanCompareWithUnixMs_IntLiteral()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE t (id INT NOT NULL, ts DATETIME, PRIMARY KEY(id));", db);
        exec.Execute("INSERT INTO t (id, ts) VALUES (1, 1730000000000);", db);
        exec.Execute("INSERT INTO t (id, ts) VALUES (2, 1730000001000);", db);

        var ge = exec.Execute("SELECT id FROM t WHERE ts >= 1730000000500 ORDER BY id ASC;", db);
        Assert.NotNull(ge.ResultSet);
        Assert.Single(ge.ResultSet!.Rows);
        Assert.Equal(2L, ge.ResultSet.Rows[0][0].AsInt64());

        var lt = exec.Execute("SELECT id FROM t WHERE ts < 1730000000500 ORDER BY id ASC;", db);
        Assert.NotNull(lt.ResultSet);
        Assert.Single(lt.ResultSet!.Rows);
        Assert.Equal(1L, lt.ResultSet.Rows[0][0].AsInt64());
    }
}

