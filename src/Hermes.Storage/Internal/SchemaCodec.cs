using Hermes.Core;

namespace Hermes.Storage
{
    /// <summary>
    /// TableSchema 的二进制编解码（写入 WAL/快照用）。
    /// <para/>
    /// 约定：字符串使用 UTF8，数值使用 little-endian。
    /// </summary>
    internal static class SchemaCodec
    {
        public static byte[] Encode(TableSchema schema)
        {
            using MemoryStream ms = new();
            DbBinary.WriteString(ms, schema.Name);
            DbBinary.WriteString(ms, schema.PrimaryKey);
            DbBinary.WriteInt32(ms, schema.Columns.Count);
            foreach (ColumnSchema col in schema.Columns)
            {
                DbBinary.WriteString(ms, col.Name);
                ms.WriteByte((byte)col.Type);
                DbBinary.WriteBool(ms, col.Nullable);
            }

            DbBinary.WriteInt32(ms, schema.Indexes.Count);
            foreach (IndexSchema index in schema.Indexes)
            {
                DbBinary.WriteString(ms, index.Name);
                DbBinary.WriteString(ms, index.Column);
                DbBinary.WriteBool(ms, index.Unique);
            }

            return ms.ToArray();
        }

        public static TableSchema Decode(ReadOnlySpan<byte> bytes)
        {
            using MemoryStream ms = new(bytes.ToArray(), false);
            string name = DbBinary.ReadString(ms);
            string pk = DbBinary.ReadString(ms);
            int colCount = DbBinary.ReadInt32(ms);
            List<ColumnSchema> cols = new(colCount);
            for (int i = 0; i < colCount; i++)
            {
                string colName = DbBinary.ReadString(ms);
                ColumnType type = (ColumnType)ms.ReadByte();
                bool nullable = DbBinary.ReadBool(ms);
                cols.Add(new ColumnSchema(colName, type, nullable));
            }

            int indexCount = DbBinary.ReadInt32(ms);
            List<IndexSchema> indexes = new(indexCount);
            for (int i = 0; i < indexCount; i++)
            {
                string indexName = DbBinary.ReadString(ms);
                string columnName = DbBinary.ReadString(ms);
                bool unique = DbBinary.ReadBool(ms);
                indexes.Add(new IndexSchema(indexName, columnName, unique));
            }

            return new TableSchema(name, cols, pk, indexes);
        }
    }
}
