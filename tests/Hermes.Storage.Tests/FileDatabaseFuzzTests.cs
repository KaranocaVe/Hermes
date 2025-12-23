using Bogus;
using Hermes.Core;
using Hermes.Storage;
using Xunit;

namespace Hermes.Storage.Tests
{
    /// <summary>
    /// FileDatabase fuzz 测试：随机操作序列下验证一致性（跨 reopen/snapshot/vacuum），确保可复现。
    /// </summary>
    public sealed class FileDatabaseFuzzTests
    {
        [Fact]
        public void RandomizedOperations_StayConsistent_AcrossReopenSnapshotAndVacuum()
        {
            using TempDb tmp = new();
            Randomizer rng = new(12345);
            Dictionary<long, string?> expected = new();

            using (FileDatabase db = CreateDb(tmp.DbPath))
            {
                for (int step = 1; step <= 400; step++)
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

            using (FileDatabase reopened = new(new DatabaseOptions
                {
                    DatabasePath = tmp.DbPath
                }))
            {
                AssertConsistent(reopened, expected);
            }
        }

        private static FileDatabase CreateDb(string path)
        {
            FileDatabase db = new(new DatabaseOptions
            {
                DatabasePath = path
            });
            db.CreateTable(new TableSchema(
                "t",
                new[]
                {
                    new ColumnSchema("id", ColumnType.Int64, false), new ColumnSchema("v", ColumnType.String, true)
                },
                "id"));
            db.CreateIndex("t", "v");
            return db;
        }

        private static void ApplyRandomOp(FileDatabase db, Randomizer rng, Dictionary<long, string?> expected)
        {
            int pk = rng.Int(0, 49);
            int op = rng.Int(0, 9);

            switch (op)
            {
                case 0 or 1 or 2 or 3 or 4:
                {
                    string? value = rng.Double() < 0.2 ? null : $"s{rng.Int(0, 7)}";
                    db.Upsert("t", new[]
                    {
                        DbValue.FromInt64(pk), value is null ? DbValue.Null : DbValue.FromString(value)
                    });
                    expected[pk] = value;
                    break;
                }

                case 5:
                {
                    string? value = rng.Double() < 0.2 ? null : $"s{rng.Int(0, 7)}";
                    int affected = db.UpdateByPks("t", new[]
                    {
                        DbValue.FromInt64(pk)
                    }, null, new Dictionary<string, DbValue>
                    {
                        ["v"] = value is null ? DbValue.Null : DbValue.FromString(value)
                    });
                    if (affected == 1 && expected.ContainsKey(pk))
                    {
                        expected[pk] = value;
                    }

                    break;
                }

                case 6:
                {
                    int affected = db.DeleteByPks("t", new[]
                    {
                        DbValue.FromInt64(pk)
                    }, null);
                    if (affected == 1)
                    {
                        expected.Remove(pk);
                    }

                    break;
                }

                default:
                {
                    QueryResult result = db.Select("t", new[]
                    {
                        "id", "v"
                    }, row => row[0].AsInt64() == pk, null, 1);
                    if (expected.TryGetValue(pk, out string? value))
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
            QueryResult result = db.Select("t", new[]
            {
                "id", "v"
            }, null, new[]
            {
                new OrderByClause("id", false)
            }, null);
            KeyValuePair<long, string?>[] expectedRows = expected.OrderBy(kvp => kvp.Key).ToArray();

            Assert.Equal(expectedRows.Length, result.Rows.Length);
            for (int i = 0; i < expectedRows.Length; i++)
            {
                (long pk, string? value) = expectedRows[i];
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

            string[] sample = new[]
            {
                "s0", "s3", "s7"
            };
            foreach (string s in sample)
            {
                long[] expectedPks = expected.Where(kvp => kvp.Value == s).Select(kvp => kvp.Key).OrderBy(x => x).ToArray();
                long[] actualPks = db.FindPksByIndex("t", "v", DbValue.FromString(s)).Select(v => v.AsInt64()).OrderBy(x => x).ToArray();
                Assert.Equal(expectedPks, actualPks);
            }
        }
    }
}
