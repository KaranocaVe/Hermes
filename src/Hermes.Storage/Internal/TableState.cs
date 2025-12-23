using Hermes.Core;

namespace Hermes.Storage
{
    /// <summary>
    /// 单表的内存态：主键 -> 行数据 + 二级索引结构。
    /// <para/>
    /// 约束：
    /// <list type="bullet">
    /// <item><description>主键不可为 NULL</description></item>
    /// <item><description>列类型会在 Upsert 时做转换/校验（由 DbValueCoercion 驱动）</description></item>
    /// <item><description>支持唯一索引约束（Unique = true）</description></item>
    /// </list>
    /// </summary>
    internal sealed class TableState
    {
        private readonly Dictionary<DbValue, DbValue[]> _rows = new();
        private readonly Dictionary<string, SecondaryIndex> _secondaryIndexes = new(StringComparer.OrdinalIgnoreCase);

        public TableState(uint tableId, TableSchema schema)
        {
            TableId = tableId;
            Schema = schema;
        }

        public uint TableId { get; }

        public TableSchema Schema { get; private set; }

        public IReadOnlyDictionary<string, SecondaryIndex> SecondaryIndexes
        {
            get => _secondaryIndexes;
        }

        public IReadOnlyList<IndexSchema> ListIndexes()
        {
            return Schema.Indexes;
        }

        public DbValue[]? TryGetByPk(DbValue pk)
        {
            return _rows.TryGetValue(pk, out DbValue[]? row) ? row : null;
        }

        public IReadOnlyCollection<DbValue> FindPksByIndex(string column, DbValue value)
        {
            return _secondaryIndexes.TryGetValue(column, out SecondaryIndex? index) ? index.Find(value) : Array.Empty<DbValue>();
        }

        public List<DbValue[]> GetAllRows()
        {
            return _rows.Values.ToList();
        }

        public IEnumerable<KeyValuePair<DbValue, DbValue[]>> EnumerateRows()
        {
            return _rows;
        }

        public int Upsert(DbValue[] row)
        {
            if (row.Length != Schema.Columns.Count)
            {
                throw new ArgumentException($"Row has {row.Length} values but schema expects {Schema.Columns.Count}.", nameof(row));
            }

            DbValue[] normalized = NormalizeRow(row);
            DbValue pk = normalized[Schema.PrimaryKeyIndex];
            if (pk.Kind == DbValueKind.Null)
            {
                throw new InvalidOperationException("Primary key cannot be NULL.");
            }

            // 先校验唯一约束（避免写入后再回滚索引状态）。
            ValidateUniqueConstraints(pk, normalized);

            if (_rows.TryGetValue(pk, out DbValue[]? existing))
            {
                // 更新前先从二级索引中移除旧值，再写入新值（保证索引一致性）。
                UpdateSecondaryIndexes(pk, existing, true);
            }

            _rows[pk] = normalized;
            UpdateSecondaryIndexes(pk, normalized, false);
            return 1;
        }

        public int Delete(DbValue pk)
        {
            if (!_rows.TryGetValue(pk, out DbValue[]? existing))
            {
                return 0;
            }

            UpdateSecondaryIndexes(pk, existing, true);
            _rows.Remove(pk);
            return 1;
        }

        public int Truncate()
        {
            int removed = _rows.Count;
            if (removed == 0)
            {
                return 0;
            }

            _rows.Clear();
            foreach (SecondaryIndex index in _secondaryIndexes.Values)
            {
                index.Clear();
            }

            return removed;
        }

        public void CreateSecondaryIndex(IndexSchema indexSchema)
        {
            if (_secondaryIndexes.TryGetValue(indexSchema.Column, out SecondaryIndex? existing))
            {
                if (existing.Schema.Unique == indexSchema.Unique && string.Equals(existing.Schema.Name, indexSchema.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                throw new InvalidOperationException($"Index already exists on column '{indexSchema.Column}' in table '{Schema.Name}'.");
            }

            int colIndex = Schema.GetColumnIndex(indexSchema.Column);
            SecondaryIndex index = new(indexSchema, colIndex);
            foreach ((DbValue pk, DbValue[] row) in _rows)
            {
                index.Add(pk, row[colIndex]);
            }

            _secondaryIndexes[indexSchema.Column] = index;

            if (!Schema.Indexes.Contains(indexSchema))
            {
                IndexSchema[] updated = Schema.Indexes.Concat(new[]
                {
                    indexSchema
                }).ToArray();
                Schema = new TableSchema(Schema.Name, Schema.Columns, Schema.PrimaryKey, updated);
            }
        }

        private DbValue[] NormalizeRow(DbValue[] row)
        {
            DbValue[] normalized = new DbValue[row.Length];
            for (int i = 0; i < row.Length; i++)
            {
                if (row[i].Kind == DbValueKind.Null)
                {
                    if (!Schema.Columns[i].Nullable)
                    {
                        throw new InvalidOperationException($"Column '{Schema.Columns[i].Name}' cannot be NULL.");
                    }

                    normalized[i] = DbValue.Null;
                    continue;
                }

                normalized[i] = DbValueCoercion.ConvertTo(row[i], Schema.Columns[i].Type);
            }

            return normalized;
        }

        private void UpdateSecondaryIndexes(DbValue pk, DbValue[] row, bool remove)
        {
            foreach (SecondaryIndex index in _secondaryIndexes.Values)
            {
                DbValue value = row[index.ColumnIndex];
                if (remove)
                {
                    index.Remove(pk, value);
                }
                else
                {
                    index.Add(pk, value);
                }
            }
        }

        private void ValidateUniqueConstraints(DbValue pk, DbValue[] normalizedRow)
        {
            foreach (SecondaryIndex index in _secondaryIndexes.Values)
            {
                if (!index.Schema.Unique)
                {
                    continue;
                }

                DbValue value = normalizedRow[index.ColumnIndex];
                if (index.HasUniqueConflict(pk, value))
                {
                    throw new InvalidOperationException($"Unique index '{index.Schema.Name}' violation on column '{index.Schema.Column}' for value '{value}'.");
                }
            }
        }
    }
}
