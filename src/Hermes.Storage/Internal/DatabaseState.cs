using Hermes.Core;

namespace Hermes.Storage
{
    /// <summary>
    /// 数据库的内存态：表名/表号 -> TableState 的映射。
    /// <para/>
    /// 注意：这只是内存视图；持久化由 FileDatabase 的 WAL/快照负责。
    /// </summary>
    internal sealed class DatabaseState
    {
        private readonly Dictionary<uint, TableState> _tablesById = new();
        private readonly Dictionary<string, TableState> _tablesByName = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<uint, TableState> TablesById
        {
            get => _tablesById;
        }

        public IReadOnlyDictionary<string, TableState> TablesByName
        {
            get => _tablesByName;
        }

        public IReadOnlyList<string> ListTables()
        {
            return _tablesByName.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public bool TableExists(string tableName)
        {
            return _tablesByName.ContainsKey(tableName);
        }

        public TableState GetTable(string tableName)
        {
            if (!_tablesByName.TryGetValue(tableName, out TableState? table))
            {
                throw new KeyNotFoundException($"Table '{tableName}' does not exist.");
            }

            return table;
        }

        public TableState GetTable(uint tableId)
        {
            if (!_tablesById.TryGetValue(tableId, out TableState? table))
            {
                throw new KeyNotFoundException($"Table id '{tableId}' does not exist.");
            }

            return table;
        }

        public uint NextTableId()
        {
            return _tablesById.Count == 0 ? 1u : _tablesById.Keys.Max() + 1u;
        }

        public TableState CreateTable(string name, TableSchema schema)
        {
            uint tableId = NextTableId();
            return CreateTableInternal(tableId, schema);
        }

        public TableState CreateTableInternal(uint tableId, TableSchema schema)
        {
            if (_tablesByName.ContainsKey(schema.Name))
            {
                throw new InvalidOperationException($"Table '{schema.Name}' already exists.");
            }

            TableState table = new(tableId, schema);
            _tablesById[tableId] = table;
            _tablesByName[schema.Name] = table;
            return table;
        }
    }
}
