using System.Collections.ObjectModel;

namespace Hermes.Core
{
    /// <summary>
    /// 表结构定义：表名、列列表、主键列、索引列表。
    /// </summary>
    public sealed class TableSchema
    {
        private readonly IReadOnlyDictionary<string, int> _columnIndex;

        public TableSchema(
            string name,
            IReadOnlyList<ColumnSchema> columns,
            string primaryKey,
            IReadOnlyList<IndexSchema>? indexes = null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Table name is required.", nameof(name));
            }

            if (columns is null || columns.Count == 0)
            {
                throw new ArgumentException("At least one column is required.", nameof(columns));
            }

            Name = name;
            Columns = new ReadOnlyCollection<ColumnSchema>(columns.ToArray());
            PrimaryKey = primaryKey ?? throw new ArgumentNullException(nameof(primaryKey));
            Indexes = new ReadOnlyCollection<IndexSchema>((indexes ?? Array.Empty<IndexSchema>()).ToArray());

            Dictionary<string, int> dict = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Columns.Count; i++)
            {
                ColumnSchema col = Columns[i];
                if (string.IsNullOrWhiteSpace(col.Name))
                {
                    throw new ArgumentException("Column name is required.", nameof(columns));
                }

                if (!dict.TryAdd(col.Name, i))
                {
                    throw new ArgumentException($"Duplicate column '{col.Name}'.", nameof(columns));
                }
            }

            if (!dict.TryGetValue(PrimaryKey, out int pkIndex))
            {
                throw new ArgumentException($"Primary key column '{PrimaryKey}' does not exist in table '{Name}'.", nameof(primaryKey));
            }

            if (Columns[pkIndex].Nullable)
            {
                throw new ArgumentException("Primary key column must be NOT NULL.", nameof(primaryKey));
            }

            PrimaryKeyIndex = pkIndex;
            _columnIndex = new ReadOnlyDictionary<string, int>(dict);
        }

        public string Name { get; }

        /// <summary>列定义列表（按列序）。</summary>
        public IReadOnlyList<ColumnSchema> Columns { get; }

        /// <summary>主键列名（大小写不敏感）。</summary>
        public string PrimaryKey { get; }

        /// <summary>主键列在 <see cref="Columns"/> 中的索引。</summary>
        public int PrimaryKeyIndex { get; }

        /// <summary>二级索引定义列表。</summary>
        public IReadOnlyList<IndexSchema> Indexes { get; }

        /// <summary>尝试获取列索引（大小写不敏感）。</summary>
        public bool TryGetColumnIndex(string columnName, out int index)
        {
            return _columnIndex.TryGetValue(columnName, out index);
        }

        /// <summary>获取列索引，不存在则抛异常。</summary>
        public int GetColumnIndex(string columnName)
        {
            if (!TryGetColumnIndex(columnName, out int index))
            {
                throw new KeyNotFoundException($"Column '{columnName}' does not exist in table '{Name}'.");
            }

            return index;
        }
    }
}
