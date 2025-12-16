using Hermes.Core;

namespace Hermes.Storage;

internal sealed class DatabaseState
{
    private readonly Dictionary<uint, TableState> _tablesById = new();
    private readonly Dictionary<string, TableState> _tablesByName = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<uint, TableState> TablesById => _tablesById;

    public IReadOnlyDictionary<string, TableState> TablesByName => _tablesByName;

    public IReadOnlyList<string> ListTables() => _tablesByName.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

    public bool TableExists(string tableName) => _tablesByName.ContainsKey(tableName);

    public TableState GetTable(string tableName)
    {
        if (!_tablesByName.TryGetValue(tableName, out var table))
        {
            throw new KeyNotFoundException($"Table '{tableName}' does not exist.");
        }

        return table;
    }

    public TableState GetTable(uint tableId)
    {
        if (!_tablesById.TryGetValue(tableId, out var table))
        {
            throw new KeyNotFoundException($"Table id '{tableId}' does not exist.");
        }

        return table;
    }

    public uint NextTableId() => _tablesById.Count == 0 ? 1u : _tablesById.Keys.Max() + 1u;

    public TableState CreateTable(string name, TableSchema schema)
    {
        var tableId = NextTableId();
        return CreateTableInternal(tableId, schema);
    }

    public TableState CreateTableInternal(uint tableId, TableSchema schema)
    {
        if (_tablesByName.ContainsKey(schema.Name))
        {
            throw new InvalidOperationException($"Table '{schema.Name}' already exists.");
        }

        var table = new TableState(tableId, schema);
        _tablesById[tableId] = table;
        _tablesByName[schema.Name] = table;
        return table;
    }
}

