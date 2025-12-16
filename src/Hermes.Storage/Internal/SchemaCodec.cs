using Hermes.Core;

namespace Hermes.Storage;

/// <summary>
/// TableSchema 的二进制编解码（写入 WAL/快照用）。
/// <para/>
/// 约定：字符串使用 UTF8，数值使用 little-endian。
/// </summary>
internal static class SchemaCodec
{
    public static byte[] Encode(TableSchema schema)
    {
        using var ms = new MemoryStream();
        DbBinary.WriteString(ms, schema.Name);
        DbBinary.WriteString(ms, schema.PrimaryKey);
        DbBinary.WriteInt32(ms, schema.Columns.Count);
        foreach (var col in schema.Columns)
        {
            DbBinary.WriteString(ms, col.Name);
            ms.WriteByte((byte)col.Type);
            DbBinary.WriteBool(ms, col.Nullable);
        }

        DbBinary.WriteInt32(ms, schema.Indexes.Count);
        foreach (var index in schema.Indexes)
        {
            DbBinary.WriteString(ms, index.Name);
            DbBinary.WriteString(ms, index.Column);
            DbBinary.WriteBool(ms, index.Unique);
        }

        return ms.ToArray();
    }

    public static TableSchema Decode(ReadOnlySpan<byte> bytes)
    {
        using var ms = new MemoryStream(bytes.ToArray(), writable: false);
        var name = DbBinary.ReadString(ms);
        var pk = DbBinary.ReadString(ms);
        var colCount = DbBinary.ReadInt32(ms);
        var cols = new List<ColumnSchema>(colCount);
        for (var i = 0; i < colCount; i++)
        {
            var colName = DbBinary.ReadString(ms);
            var type = (ColumnType)ms.ReadByte();
            var nullable = DbBinary.ReadBool(ms);
            cols.Add(new ColumnSchema(colName, type, nullable));
        }

        var indexCount = DbBinary.ReadInt32(ms);
        var indexes = new List<IndexSchema>(indexCount);
        for (var i = 0; i < indexCount; i++)
        {
            var indexName = DbBinary.ReadString(ms);
            var columnName = DbBinary.ReadString(ms);
            var unique = DbBinary.ReadBool(ms);
            indexes.Add(new IndexSchema(indexName, columnName, unique));
        }

        return new TableSchema(name, cols, pk, indexes);
    }
}
