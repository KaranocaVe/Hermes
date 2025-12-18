using Hermes.Core;
using Hermes.Sql;
using Hermes.Storage;
using Xunit;

namespace Hermes.Sql.Tests;

public sealed class SqlExecutorTests
{
    [Fact]
    public void Executor_CreateInsertSelectUpdateDelete_Works()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE items (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
        exec.Execute("INSERT INTO items (id,v) VALUES (1,'a');", db);
        exec.Execute("INSERT INTO items (id,v) VALUES (2,'b');", db);

        var selected = exec.Execute("SELECT id,v FROM items WHERE id=2;", db);
        Assert.NotNull(selected.ResultSet);
        Assert.Single(selected.ResultSet!.Rows);
        Assert.Equal(2L, selected.ResultSet.Rows[0][0].AsInt64());
        Assert.Equal("b", selected.ResultSet.Rows[0][1].AsString());

        var updated = exec.Execute("UPDATE items SET v='bb' WHERE id=2;", db);
        Assert.Equal(1, updated.AffectedRows);

        var deleted = exec.Execute("DELETE FROM items WHERE id=1;", db);
        Assert.Equal(1, deleted.AffectedRows);
    }

    [Fact]
    public void Executor_CreateIndex_And_SelectByIndexedColumn_Works()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
        exec.Execute("CREATE INDEX idx_t_v ON t (v);", db);
        exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);
        exec.Execute("INSERT INTO t (id,v) VALUES (2,'x');", db);
        exec.Execute("INSERT INTO t (id,v) VALUES (3,'y');", db);

        var result = exec.Execute("SELECT id FROM t WHERE v='x' ORDER BY id DESC LIMIT 1;", db);
        Assert.NotNull(result.ResultSet);
        Assert.Single(result.ResultSet!.Rows);
        Assert.Equal(2L, result.ResultSet.Rows[0][0].AsInt64());
    }

    [Fact]
    public void Executor_CreateTable_IfNotExists_IsIdempotent()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE IF NOT EXISTS t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
        exec.Execute("CREATE TABLE IF NOT EXISTS t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);

        exec.Execute("INSERT INTO t (id,v) VALUES (1,'a');", db);
        var result = exec.Execute("SELECT v FROM t WHERE id=1;", db);
        Assert.Equal("a", result.ResultSet!.Rows[0][0].AsString());
    }

    [Fact]
    public void Executor_CreateIndex_IfNotExists_IsIdempotent()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
        exec.Execute("CREATE INDEX IF NOT EXISTS idx_t_v ON t (v);", db);
        exec.Execute("CREATE INDEX IF NOT EXISTS idx_t_v ON t (v);", db);

        exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);
        exec.Execute("INSERT INTO t (id,v) VALUES (2,'x');", db);

        var result = exec.Execute("SELECT id FROM t WHERE v='x' ORDER BY id DESC LIMIT 1;", db);
        Assert.NotNull(result.ResultSet);
        Assert.Single(result.ResultSet!.Rows);
        Assert.Equal(2L, result.ResultSet.Rows[0][0].AsInt64());
    }

    [Fact]
    public void Executor_UniqueIndex_RejectsDuplicates()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
        exec.Execute("CREATE UNIQUE INDEX ux_t_v ON t (v);", db);
        exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);

        Assert.Throws<InvalidOperationException>(() => exec.Execute("INSERT INTO t (id,v) VALUES (2,'x');", db));
    }

    [Fact]
    public void Executor_Snapshot_And_Vacuum_Statements_Work()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        var exec = new SqlExecutor();

        exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
        exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);

        var snap = exec.Execute("SNAPSHOT;", db);
        Assert.Contains("SNAPSHOT", snap.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var vac = exec.Execute("VACUUM;", db);
        Assert.Contains("VACUUM", vac.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var result = exec.Execute("SELECT * FROM t WHERE id=1;", db);
        Assert.Single(result.ResultSet!.Rows);
    }
}
