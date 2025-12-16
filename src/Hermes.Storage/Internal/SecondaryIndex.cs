using Hermes.Core;

namespace Hermes.Storage;

internal sealed class SecondaryIndex
{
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
        if (_map.TryGetValue(value, out var existing))
        {
            if (Schema.Unique && existing.Count > 0 && !(existing.Count == 1 && existing.Contains(pk)))
            {
                throw new InvalidOperationException($"Unique index '{Schema.Name}' violation on column '{Schema.Column}' for value '{value}'.");
            }

            existing.Add(pk);
            return;
        }

        _map[value] = new HashSet<DbValue> { pk };
    }

    public void Remove(DbValue pk, DbValue value)
    {
        if (!_map.TryGetValue(value, out var set))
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
        return _map.TryGetValue(value, out var set) ? set : Array.Empty<DbValue>();
    }

    public bool HasUniqueConflict(DbValue pk, DbValue value)
    {
        if (!Schema.Unique)
        {
            return false;
        }

        if (!_map.TryGetValue(value, out var set) || set.Count == 0)
        {
            return false;
        }

        if (set.Count == 1 && set.Contains(pk))
        {
            return false;
        }

        return true;
    }
}
