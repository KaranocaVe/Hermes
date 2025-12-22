using Hermes.Core;

namespace Hermes.Storage
{
    /// <summary>
    /// 二级索引（列值 -> 主键集合）。
    /// <para/>
    /// unique 索引通过在 Add/HasUniqueConflict 中检查集合大小来保证唯一性。
    /// </summary>
    internal sealed class SecondaryIndex
    {
        // value -> {pk1, pk2, ...}
        private readonly Dictionary<DbValue, HashSet<DbValue>> _map = new();

        public SecondaryIndex(IndexSchema schema, int columnIndex)
        {
            Schema = schema;
            ColumnIndex = columnIndex;
        }

        public IndexSchema Schema { get; }

        public int ColumnIndex { get; }

        public void Add(DbValue pk, DbValue value)
        {
            if (_map.TryGetValue(value, out HashSet<DbValue>? existing))
            {
                if (Schema.Unique && existing.Count > 0 && !(existing.Count == 1 && existing.Contains(pk)))
                {
                    throw new InvalidOperationException($"Unique index '{Schema.Name}' violation on column '{Schema.Column}' for value '{value}'.");
                }

                existing.Add(pk);
                return;
            }

            _map[value] = new HashSet<DbValue>
            {
                pk
            };
        }

        public void Remove(DbValue pk, DbValue value)
        {
            if (!_map.TryGetValue(value, out HashSet<DbValue>? set))
            {
                return;
            }

            set.Remove(pk);
            if (set.Count == 0)
            {
                _map.Remove(value);
            }
        }

        public IReadOnlyCollection<DbValue> Find(DbValue value)
        {
            return _map.TryGetValue(value, out HashSet<DbValue>? set) ? set : Array.Empty<DbValue>();
        }

        public bool HasUniqueConflict(DbValue pk, DbValue value)
        {
            if (!Schema.Unique)
            {
                return false;
            }

            if (!_map.TryGetValue(value, out HashSet<DbValue>? set) || set.Count == 0)
            {
                return false;
            }

            if (set.Count == 1 && set.Contains(pk))
            {
                return false;
            }

            return true;
        }

        public void Clear()
        {
            _map.Clear();
        }
    }
}
