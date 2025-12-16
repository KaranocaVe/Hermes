using System.Collections.ObjectModel;

namespace Hermes.Core;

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

        var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Columns.Count; i++)
        {
            var col = Columns[i];
            if (string.IsNullOrWhiteSpace(col.Name))
            {
                throw new ArgumentException("Column name is required.", nameof(columns));
            }

            if (!dict.TryAdd(col.Name, i))
            {
                throw new ArgumentException($"Duplicate column '{col.Name}'.", nameof(columns));
            }
        }

        if (!dict.TryGetValue(PrimaryKey, out var pkIndex))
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

    public IReadOnlyList<ColumnSchema> Columns { get; }

    public string PrimaryKey { get; }

    public int PrimaryKeyIndex { get; }

    public IReadOnlyList<IndexSchema> Indexes { get; }

    public bool TryGetColumnIndex(string columnName, out int index) => _columnIndex.TryGetValue(columnName, out index);

    public int GetColumnIndex(string columnName)
    {
        if (!TryGetColumnIndex(columnName, out var index))
        {
            throw new KeyNotFoundException($"Column '{columnName}' does not exist in table '{Name}'.");
        }

        return index;
    }
}

