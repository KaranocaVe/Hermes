using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Sql
{
    /// <summary>
    /// SQL 执行器：将 AST 语句对接到底层 <see cref="IDatabase"/>（实验 3 的“语义/执行”落地）。
    /// </summary>
    public sealed class SqlExecutor
    {
        private readonly SqlParser _parser = new();

        /// <summary>
        /// 执行一段 SQL 脚本（可包含多条语句，以分号分隔）。
        /// <para/>
        /// 返回最后一条语句的执行结果（影响行数/结果集/消息）。
        /// </summary>
        public SqlExecutionResult Execute(string sql, IDatabase database)
        {
            IReadOnlyList<SqlStatement> statements = _parser.ParseScript(sql);
            SqlExecutionResult last = new(0, null, "OK");
            foreach (SqlStatement stmt in statements)
            {
                last = ExecuteStatement(stmt, database);
            }

            return last;
        }

        private static SqlExecutionResult ExecuteStatement(SqlStatement stmt, IDatabase db)
        {
            return stmt switch
            {
                CreateTableStatement s => ExecuteCreateTable(s, db),
                CreateIndexStatement s => ExecuteCreateIndex(s, db),
                InsertStatement s => ExecuteInsert(s, db),
                UpdateStatement s => ExecuteUpdate(s, db),
                DeleteStatement s => ExecuteDelete(s, db),
                SelectStatement s => ExecuteSelect(s, db),
                VacuumStatement => new SqlExecutionResult(0, null, $"VACUUM at offset {db.Vacuum()}"),
                SnapshotStatement => new SqlExecutionResult(0, null, $"SNAPSHOT at offset {db.Snapshot()}"),
                _ => throw new InvalidOperationException($"Unknown statement type {stmt.GetType().Name}.")
            };
        }

        private static SqlExecutionResult ExecuteCreateTable(CreateTableStatement stmt, IDatabase db)
        {
            if (stmt.IfNotExists && db.TableExists(stmt.TableName))
            {
                return new SqlExecutionResult(0, null, "OK");
            }

            ColumnSchema[] columns = stmt.Columns.Select(c => new ColumnSchema(c.Name, c.Type, c.Nullable)).ToArray();
            TableSchema schema = new TableSchema(stmt.TableName, columns, stmt.PrimaryKey);
            db.CreateTable(schema);
            return new SqlExecutionResult(0, null, "OK");
        }

        private static SqlExecutionResult ExecuteCreateIndex(CreateIndexStatement stmt, IDatabase db)
        {
            if (stmt.IfNotExists)
            {
                string name = string.IsNullOrWhiteSpace(stmt.IndexName) ? $"idx_{stmt.TableName}_{stmt.ColumnName}" : stmt.IndexName!;
                IReadOnlyList<IndexSchema> existing = db.ListIndexes(stmt.TableName);
                if (existing.Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return new SqlExecutionResult(0, null, "OK");
                }
            }

            db.CreateIndex(stmt.TableName, stmt.ColumnName, stmt.IndexName, stmt.Unique);
            return new SqlExecutionResult(0, null, "OK");
        }

        private static SqlExecutionResult ExecuteInsert(InsertStatement stmt, IDatabase db)
        {
            TableSchema schema = db.GetTableSchema(stmt.TableName);
            if (stmt.Columns.Length != stmt.Values.Length)
            {
                throw new InvalidOperationException("INSERT columns count does not match values count.");
            }

            DbValue[] values = new DbValue[schema.Columns.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = DbValue.Null;
            }

            for (int i = 0; i < stmt.Columns.Length; i++)
            {
                string col = stmt.Columns[i];
                int colIndex = schema.GetColumnIndex(col);
                values[colIndex] = EvaluateScalar(stmt.Values[i]);
            }

            int affected = db.Upsert(stmt.TableName, values);
            return new SqlExecutionResult(affected, null, "OK");
        }

        private static SqlExecutionResult ExecuteUpdate(UpdateStatement stmt, IDatabase db)
        {
            TableSchema schema = db.GetTableSchema(stmt.TableName);
            Dictionary<string, DbValue> assignments = stmt.Assignments.ToDictionary(a => a.Column, a => EvaluateScalar(a.Value), StringComparer.OrdinalIgnoreCase);
            Func<DbValue[], bool>? predicate = stmt.Where is null ? null : CompilePredicate(schema, stmt.Where);

            if (TryFindIndexSeek(schema, stmt.Where, out (string Column, DbValue Value) seek))
            {
                IReadOnlyCollection<DbValue> pks = ResolveSeekPks(db, stmt.TableName, schema, seek);
                int affected = db.UpdateByPks(stmt.TableName, pks, predicate, assignments);
                return new SqlExecutionResult(affected, null, "OK");
            }

            return new SqlExecutionResult(db.Update(stmt.TableName, predicate, assignments), null, "OK");
        }

        private static SqlExecutionResult ExecuteDelete(DeleteStatement stmt, IDatabase db)
        {
            TableSchema schema = db.GetTableSchema(stmt.TableName);
            Func<DbValue[], bool>? predicate = stmt.Where is null ? null : CompilePredicate(schema, stmt.Where);

            if (TryFindIndexSeek(schema, stmt.Where, out (string Column, DbValue Value) seek))
            {
                IReadOnlyCollection<DbValue> pks = ResolveSeekPks(db, stmt.TableName, schema, seek);
                int affected = db.DeleteByPks(stmt.TableName, pks, predicate);
                return new SqlExecutionResult(affected, null, "OK");
            }

            return new SqlExecutionResult(db.Delete(stmt.TableName, predicate), null, "OK");
        }

        private static SqlExecutionResult ExecuteSelect(SelectStatement stmt, IDatabase db)
        {
            TableSchema schema = db.GetTableSchema(stmt.TableName);
            Func<DbValue[], bool>? predicate = stmt.Where is null ? null : CompilePredicate(schema, stmt.Where);

            QueryResult result;
            if (TryFindIndexSeek(schema, stmt.Where, out (string Column, DbValue Value) seek))
            {
                IReadOnlyCollection<DbValue> pks = ResolveSeekPks(db, stmt.TableName, schema, seek);
                result = db.SelectByPks(stmt.TableName, pks, stmt.Columns, predicate, stmt.OrderBy, stmt.Limit);
            }
            else
            {
                result = db.Select(stmt.TableName, stmt.Columns, predicate, stmt.OrderBy, stmt.Limit);
            }

            return new SqlExecutionResult(0, result, "OK");
        }

        private static DbValue EvaluateScalar(SqlExpression expr)
        {
            return expr switch
            {
                SqlLiteralExpression lit => lit.Value,
                SqlUnaryExpression { Op: SqlUnaryOp.Plus, Operand: var op } => EvaluateScalar(op),
                SqlUnaryExpression { Op: SqlUnaryOp.Negate, Operand: var op } => Negate(EvaluateScalar(op)),
                _ => throw new InvalidOperationException("Only literal expressions are allowed here.")
            };

            static DbValue Negate(DbValue v)
            {
                return v.Kind switch
                {
                    DbValueKind.Int64 => DbValue.FromInt64(-v.AsInt64()),
                    DbValueKind.Double => DbValue.FromDouble(-v.AsDouble()),
                    _ => throw new InvalidOperationException("Unary '-' requires numeric literal.")
                };
            }
        }

        private static Func<DbValue[], bool> CompilePredicate(TableSchema schema, SqlExpression expr)
        {
            Func<DbValue[], bool?> compiled = ExpressionCompiler.Compile(schema, expr);
            return row => compiled(row) == true;
        }

        private static bool TryFindIndexSeek(TableSchema schema, SqlExpression? where, out (string Column, DbValue Value) seek)
        {
            seek = default;
            if (where is null)
            {
                return false;
            }

            if (where is SqlBinaryExpression { Op: SqlBinaryOp.And, Left: var l, Right: var r })
            {
                return TryFindIndexSeek(schema, l, out seek) || TryFindIndexSeek(schema, r, out seek);
            }

            if (where is SqlBinaryExpression { Op: SqlBinaryOp.Eq, Left: var left, Right: var right })
            {
                if (TryExtractColumnEqualsLiteral(schema, left, right, out seek) || TryExtractColumnEqualsLiteral(schema, right, left, out seek))
                {
                    return IsIndexed(schema, seek.Column);
                }
            }

            return false;
        }

        private static bool TryExtractColumnEqualsLiteral(TableSchema schema, SqlExpression colSide, SqlExpression litSide, out (string Column, DbValue Value) seek)
        {
            seek = default;
            if (colSide is not SqlIdentifierExpression col || litSide is not SqlLiteralExpression lit)
            {
                return false;
            }

            if (!schema.TryGetColumnIndex(col.Name, out int idx))
            {
                return false;
            }

            var colType = schema.Columns[idx].Type;
            DbValue converted = DbValueCoercion.ConvertTo(lit.Value, colType);
            seek = (col.Name, converted);
            return true;
        }

        private static bool IsIndexed(TableSchema schema, string column)
        {
            if (string.Equals(schema.PrimaryKey, column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return schema.Indexes.Any(i => string.Equals(i.Column, column, StringComparison.OrdinalIgnoreCase));
        }

        private static IReadOnlyCollection<DbValue> ResolveSeekPks(IDatabase db, string tableName, TableSchema schema, (string Column, DbValue Value) seek)
        {
            if (string.Equals(schema.PrimaryKey, seek.Column, StringComparison.OrdinalIgnoreCase))
            {
                return new[]
                {
                    seek.Value
                };
            }

            return db.FindPksByIndex(tableName, seek.Column, seek.Value);
        }
    }
}
