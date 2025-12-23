using Hermes.Core;
using Hermes.Sql;
using Hermes.Storage;
using Xunit;

namespace Hermes.Sql.Tests
{
    /// <summary>
    /// SQL 执行器的端到端测试：建表、写入、查询、更新、删除、索引等。
    /// </summary>
    public sealed class SqlExecutorTests
    {
        [Fact]
        public void Executor_CreateInsertSelectUpdateDelete_Works()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            SqlExecutor exec = new();

            exec.Execute("CREATE TABLE items (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("INSERT INTO items (id,v) VALUES (1,'a');", db);
            exec.Execute("INSERT INTO items (id,v) VALUES (2,'b');", db);

            SqlExecutionResult selected = exec.Execute("SELECT id,v FROM items WHERE id=2;", db);
            Assert.NotNull(selected.ResultSet);
            Assert.Single(selected.ResultSet!.Rows);
            Assert.Equal(2L, selected.ResultSet.Rows[0][0].AsInt64());
            Assert.Equal("b", selected.ResultSet.Rows[0][1].AsString());

            SqlExecutionResult updated = exec.Execute("UPDATE items SET v='bb' WHERE id=2;", db);
            Assert.Equal(1, updated.AffectedRows);

            SqlExecutionResult deleted = exec.Execute("DELETE FROM items WHERE id=1;", db);
            Assert.Equal(1, deleted.AffectedRows);
        }

        [Fact]
        public void Executor_CreateIndex_And_SelectByIndexedColumn_Works()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            SqlExecutor exec = new();

            exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("CREATE INDEX idx_t_v ON t (v);", db);
            exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);
            exec.Execute("INSERT INTO t (id,v) VALUES (2,'x');", db);
            exec.Execute("INSERT INTO t (id,v) VALUES (3,'y');", db);

            SqlExecutionResult result = exec.Execute("SELECT id FROM t WHERE v='x' ORDER BY id DESC LIMIT 1;", db);
            Assert.NotNull(result.ResultSet);
            Assert.Single(result.ResultSet!.Rows);
            Assert.Equal(2L, result.ResultSet.Rows[0][0].AsInt64());
        }

        [Fact]
        public void Executor_CreateTable_IfNotExists_IsIdempotent()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            SqlExecutor exec = new();

            exec.Execute("CREATE TABLE IF NOT EXISTS t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("CREATE TABLE IF NOT EXISTS t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);

            exec.Execute("INSERT INTO t (id,v) VALUES (1,'a');", db);
            SqlExecutionResult result = exec.Execute("SELECT v FROM t WHERE id=1;", db);
            Assert.Equal("a", result.ResultSet!.Rows[0][0].AsString());
        }

        [Fact]
        public void Executor_CreateIndex_IfNotExists_IsIdempotent()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            SqlExecutor exec = new();

            exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("CREATE INDEX IF NOT EXISTS idx_t_v ON t (v);", db);
            exec.Execute("CREATE INDEX IF NOT EXISTS idx_t_v ON t (v);", db);

            exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);
            exec.Execute("INSERT INTO t (id,v) VALUES (2,'x');", db);

            SqlExecutionResult result = exec.Execute("SELECT id FROM t WHERE v='x' ORDER BY id DESC LIMIT 1;", db);
            Assert.NotNull(result.ResultSet);
            Assert.Single(result.ResultSet!.Rows);
            Assert.Equal(2L, result.ResultSet.Rows[0][0].AsInt64());
        }

        [Fact]
        public void Executor_UniqueIndex_RejectsDuplicates()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            SqlExecutor exec = new();

            exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("CREATE UNIQUE INDEX ux_t_v ON t (v);", db);
            exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);

            Assert.Throws<InvalidOperationException>(() => exec.Execute("INSERT INTO t (id,v) VALUES (2,'x');", db));
        }

        [Fact]
        public void Executor_Snapshot_And_Vacuum_Statements_Work()
        {
            using TempDb tmp = new();
            using FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = tmp.DbPath
            });
            SqlExecutor exec = new();

            exec.Execute("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));", db);
            exec.Execute("INSERT INTO t (id,v) VALUES (1,'x');", db);

            SqlExecutionResult snap = exec.Execute("SNAPSHOT;", db);
            Assert.Contains("SNAPSHOT", snap.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            SqlExecutionResult vac = exec.Execute("VACUUM;", db);
            Assert.Contains("VACUUM", vac.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            SqlExecutionResult result = exec.Execute("SELECT * FROM t WHERE id=1;", db);
            Assert.Single(result.ResultSet!.Rows);
        }
    }
}
