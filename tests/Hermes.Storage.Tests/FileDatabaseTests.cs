using Hermes.Core;
using Hermes.Storage;
using Xunit;

namespace Hermes.Storage.Tests
{
    /// <summary>
    /// FileDatabase 单元测试：覆盖建表、CRUD、索引、快照/清理等基础能力。
    /// </summary>
    public sealed class FileDatabaseTests
    {
        [Fact]
        public void CreateTable_PersistsSchema()
        {
            using TempDb tmp = new();
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));
            }

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                Assert.True(db.TableExists("t"));
                TableSchema schema = db.GetTableSchema("t");
                Assert.Equal("id", schema.PrimaryKey, StringComparer.OrdinalIgnoreCase);
                Assert.Equal(2, schema.Columns.Count);
            }
        }

        [Fact]
        public void Upsert_And_TryGetByPk_Works()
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

            db.Upsert("t", new[]
            {
                DbValue.FromInt64(1), DbValue.FromString("a")
            });

            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out DbValue[] row));
            Assert.Equal("a", row[1].AsString());
        }

        [Fact]
        public void Update_Delete_Works()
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

            db.Upsert("t", new[]
            {
                DbValue.FromInt64(1), DbValue.FromString("a")
            });
            db.Upsert("t", new[]
            {
                DbValue.FromInt64(2), DbValue.FromString("b")
            });

            int updated = db.Update("t", row => row[0].AsInt64() == 2, new Dictionary<string, DbValue>
            {
                ["v"] = DbValue.FromString("bb")
            });
            Assert.Equal(1, updated);
            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(2), out DbValue[] row2));
            Assert.Equal("bb", row2[1].AsString());

            int deleted = db.Delete("t", row => row[0].AsInt64() == 1);
            Assert.Equal(1, deleted);
            Assert.False(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
        }

        [Fact]
        public void Delete_AllRows_Truncates_And_ClearsIndexes_And_Persists()
        {
            using TempDb tmp = new();
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));
                db.CreateIndex("t", "v");
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(1), DbValue.FromString("x")
                });
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(2), DbValue.FromString("x")
                });

                int deleted = db.Delete("t", predicate: null);
                Assert.Equal(2, deleted);
                Assert.False(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
                Assert.False(db.TryGetByPk("t", DbValue.FromInt64(2), out _));
                Assert.Empty(db.FindPksByIndex("t", "v", DbValue.FromString("x")));
                Assert.Contains(db.DumpFrames(), f => f.Type == FrameType.TruncateTable);
            }

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                Assert.False(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
                Assert.False(db.TryGetByPk("t", DbValue.FromInt64(2), out _));
                Assert.Empty(db.FindPksByIndex("t", "v", DbValue.FromString("x")));
            }
        }

        [Fact]
        public void SecondaryIndex_Query_Works_And_Persists()
        {
            using TempDb tmp = new();
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));

                db.CreateIndex("t", "v");
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(1), DbValue.FromString("x")
                });
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(2), DbValue.FromString("x")
                });

                DbValue[] pks = db.FindPksByIndex("t", "v", DbValue.FromString("x")).OrderBy(v => v.AsInt64()).ToArray();
                Assert.Equal(new[]
                {
                    1L, 2L
                }, pks.Select(p => p.AsInt64()).ToArray());
            }

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                DbValue[] pks = db.FindPksByIndex("t", "v", DbValue.FromString("x")).OrderBy(v => v.AsInt64()).ToArray();
                Assert.Equal(new[]
                {
                    1L, 2L
                }, pks.Select(p => p.AsInt64()).ToArray());
            }
        }

        [Fact]
        public void UniqueIndex_EnforcesUniqueness()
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

            db.CreateIndex("t", "v", unique: true);
            db.Upsert("t", new[]
            {
                DbValue.FromInt64(1), DbValue.FromString("x")
            });

            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => db.Upsert("t", new[]
            {
                DbValue.FromInt64(2), DbValue.FromString("x")
            }));
            Assert.Contains("Unique index", ex.Message, StringComparison.OrdinalIgnoreCase);

            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
            Assert.False(db.TryGetByPk("t", DbValue.FromInt64(2), out _));
        }

        [Fact]
        public void Upsert_NormalizesPrimaryKeyType()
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

            db.Upsert("t", new[]
            {
                DbValue.FromString("1"), DbValue.FromString("a")
            });
            Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out DbValue[] row));
            Assert.Equal("a", row[1].AsString());
        }

        [Fact]
        public void Snapshot_And_Recover_Works()
        {
            using TempDb tmp = new();
            long snapshotOffset;
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));

                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(1), DbValue.FromString("a")
                });
                snapshotOffset = db.Snapshot();
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(2), DbValue.FromString("b")
                });
            }

            Assert.True(snapshotOffset >= 0);

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
                Assert.True(db.TryGetByPk("t", DbValue.FromInt64(2), out _));
            }
        }

        [Fact]
        public void Vacuum_RewritesFile_And_KeepsData()
        {
            using TempDb tmp = new();
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));

                for (int i = 0; i < 50; i++)
                {
                    db.Upsert("t", new[]
                    {
                        DbValue.FromInt64(i), DbValue.FromString($"v{i}")
                    });
                }

                db.Snapshot();
            }

            long before = new FileInfo(tmp.DbPath).Length;

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.Vacuum();
            }

            long after = new FileInfo(tmp.DbPath).Length;
            Assert.True(after > 0);
            Assert.True(File.Exists(tmp.DbPath + ".bak"));
            Assert.True(after <= before);

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                Assert.True(db.TryGetByPk("t", DbValue.FromInt64(49), out DbValue[] row));
                Assert.Equal("v49", row[1].AsString());
            }
        }

        [Fact]
        public void CorruptedTail_IsIgnored_OnRecovery()
        {
            using TempDb tmp = new();
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));

                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(1), DbValue.FromString("a")
                });
            }

            using (FileStream fs = new(tmp.DbPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                fs.Write(new byte[]
                {
                    1, 2, 3, 4, 5, 6, 7
                });
            }

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                Assert.True(db.TryGetByPk("t", DbValue.FromInt64(1), out DbValue[] row));
                Assert.Equal("a", row[1].AsString());
            }
        }

        [Fact]
        public void UncommittedBatch_IsNotApplied()
        {
            using TempDb tmp = new();
            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.CreateTable(new TableSchema(
                    "t",
                    new[]
                    {
                        new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                    },
                    "id"));
            }

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                db.Upsert("t", new[]
                {
                    DbValue.FromInt64(1), DbValue.FromString("a")
                });
            }

            long len = new FileInfo(tmp.DbPath).Length;
            Assert.True(len > 29);
            using (FileStream fs = new(tmp.DbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                fs.SetLength(fs.Length - 29);
            }

            using (FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                Assert.False(db.TryGetByPk("t", DbValue.FromInt64(1), out _));
            }
        }

        [Fact]
        public void OrderBy_And_Limit_Work()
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

            db.Upsert("t", new[]
            {
                DbValue.FromInt64(1), DbValue.FromString("b")
            });
            db.Upsert("t", new[]
            {
                DbValue.FromInt64(2), DbValue.FromString("a")
            });
            db.Upsert("t", new[]
            {
                DbValue.FromInt64(3), DbValue.FromString("c")
            });

            QueryResult result = db.Select("t", new[]
            {
                "id", "v"
            }, null, new[]
            {
                new OrderByClause("v", false)
            }, 2);
            Assert.Equal(2, result.Rows.Length);
            Assert.Equal(2L, result.Rows[0][0].AsInt64());
            Assert.Equal(1L, result.Rows[1][0].AsInt64());
        }
    }
}
