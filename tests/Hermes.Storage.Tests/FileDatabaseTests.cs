using Hermes.Core;
using Hermes.Storage;
using Xunit;

namespace Hermes.Storage.Tests;

public sealed class FileDatabaseTests
{
    [Fact]
    public void CreateTable_PersistsSchema()
    {
        using var tmp = new TempDb();
        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.CreateTable(new TableSchema(
                "t",
                new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
                "id"));
        }

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            Assert.True(db.TableExists("t"));
            var schema = db.GetTableSchema("t");
            Assert.Equal("id", schema.PrimaryKey, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(2, schema.Columns.Count);
        }
    }

    [Fact]
    public void Upsert_And_TryGetByPk_Works()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));

        db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("a") });

        Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out var row));
        Assert.Equal("a", row[1].AsString());
    }

    [Fact]
    public void Update_Delete_Works()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));

        db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("a") });
        db.Upsert("t", new[] { DbValue.FromInt64(2), DbValue.FromString("b") });

        var updated = db.Update("t", row => row[0].AsInt64() == 2, new Dictionary<string, DbValue> { ["v"] = DbValue.FromString("bb") });
        Assert.Equal(1, updated);
        Assert.True(db.TryGetByPk("t", DbValue.FromInt64(2), out var row2));
        Assert.Equal("bb", row2[1].AsString());

        var deleted = db.Delete("t", row => row[0].AsInt64() == 1);
        Assert.Equal(1, deleted);
        Assert.False(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
    }

    [Fact]
    public void SecondaryIndex_Query_Works_And_Persists()
    {
        using var tmp = new TempDb();
        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.CreateTable(new TableSchema(
                "t",
                new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
                "id"));

            db.CreateIndex("t", "v");
            db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("x") });
            db.Upsert("t", new[] { DbValue.FromInt64(2), DbValue.FromString("x") });

            var pks = db.FindPksByIndex("t", "v", DbValue.FromString("x")).OrderBy(v => v.AsInt64()).ToArray();
            Assert.Equal(new[] { 1L, 2L }, pks.Select(p => p.AsInt64()).ToArray());
        }

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            var pks = db.FindPksByIndex("t", "v", DbValue.FromString("x")).OrderBy(v => v.AsInt64()).ToArray();
            Assert.Equal(new[] { 1L, 2L }, pks.Select(p => p.AsInt64()).ToArray());
        }
    }

    [Fact]
    public void UniqueIndex_EnforcesUniqueness()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));

        db.CreateIndex("t", "v", unique: true);
        db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("x") });

        var ex = Assert.Throws<InvalidOperationException>(() => db.Upsert("t", new[] { DbValue.FromInt64(2), DbValue.FromString("x") }));
        Assert.Contains("Unique index", ex.Message, StringComparison.OrdinalIgnoreCase);

        Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
        Assert.False(db.TryGetByPk("t", DbValue.FromInt64(2), out _));
    }

    [Fact]
    public void Upsert_NormalizesPrimaryKeyType()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));

        db.Upsert("t", new[] { DbValue.FromString("1"), DbValue.FromString("a") });
        Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out var row));
        Assert.Equal("a", row[1].AsString());
    }

    [Fact]
    public void Snapshot_And_Recover_Works()
    {
        using var tmp = new TempDb();
        long snapshotOffset;
        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.CreateTable(new TableSchema(
                "t",
                new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
                "id"));

            db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("a") });
            snapshotOffset = db.Snapshot();
            db.Upsert("t", new[] { DbValue.FromInt64(2), DbValue.FromString("b") });
        }

        Assert.True(snapshotOffset >= 0);

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(2), out _));
        }
    }

    [Fact]
    public void Vacuum_RewritesFile_And_KeepsData()
    {
        using var tmp = new TempDb();
        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.CreateTable(new TableSchema(
                "t",
                new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
                "id"));

            for (var i = 0; i < 50; i++)
            {
                db.Upsert("t", new[] { DbValue.FromInt64(i), DbValue.FromString($"v{i}") });
            }

            db.Snapshot();
        }

        var before = new FileInfo(tmp.DbPath).Length;

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.Vacuum();
        }

        var after = new FileInfo(tmp.DbPath).Length;
        Assert.True(after > 0);
        Assert.True(File.Exists(tmp.DbPath + ".bak"));
        Assert.True(after <= before);

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(49), out var row));
            Assert.Equal("v49", row[1].AsString());
        }
    }

    [Fact]
    public void CorruptedTail_IsIgnored_OnRecovery()
    {
        using var tmp = new TempDb();
        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.CreateTable(new TableSchema(
                "t",
                new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
                "id"));

            db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("a") });
        }

        using (var fs = new FileStream(tmp.DbPath, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            fs.Write(new byte[] { 1, 2, 3, 4, 5, 6, 7 });
        }

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out var row));
            Assert.Equal("a", row[1].AsString());
        }
    }

    [Fact]
    public void UncommittedBatch_IsNotApplied()
    {
        using var tmp = new TempDb();
        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.CreateTable(new TableSchema(
                "t",
                new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
                "id"));
        }

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("a") });
        }

        var len = new FileInfo(tmp.DbPath).Length;
        Assert.True(len > 29);
        using (var fs = new FileStream(tmp.DbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            fs.SetLength(fs.Length - 29);
        }

        using (var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath }))
        {
            Assert.False(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
        }
    }

    [Fact]
    public void OrderBy_And_Limit_Work()
    {
        using var tmp = new TempDb();
        using var db = new FileDatabase(new DatabaseOptions { DatabasePath = tmp.DbPath });
        db.CreateTable(new TableSchema(
            "t",
            new[] { new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true) },
            "id"));

        db.Upsert("t", new[] { DbValue.FromInt64(1), DbValue.FromString("b") });
        db.Upsert("t", new[] { DbValue.FromInt64(2), DbValue.FromString("a") });
        db.Upsert("t", new[] { DbValue.FromInt64(3), DbValue.FromString("c") });

        var result = db.Select("t", new[] { "id", "v" }, null, new[] { new OrderByClause("v", Desc: false) }, limit: 2);
        Assert.Equal(2, result.Rows.Length);
        Assert.Equal(2L, result.Rows[0][0].AsInt64());
        Assert.Equal(1L, result.Rows[1][0].AsInt64());
    }
}
