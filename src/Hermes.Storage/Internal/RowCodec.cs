using Hermes.Core;

namespace Hermes.Storage
{
    /// <summary>
    /// 行数据的二进制编解码（写入 WAL/快照用）。
    /// <para/>
    /// 编码格式：
    /// <list type="bullet">
    /// <item><description><c>count(i32)</c></description></item>
    /// <item><description><c>nullBitmapLen(i32) + nullBitmap(bytes)</c>，bitmap 的第 i 位为 1 表示该列为 NULL</description></item>
    /// <item><description>按列顺序写入非 NULL 的值（类型由 schema.Columns[i].Type 决定）</description></item>
    /// </list>
    /// </summary>
    internal static class RowCodec
    {
        public static byte[] Encode(TableSchema schema, DbValue[] values)
        {
            if (values.Length != schema.Columns.Count)
            {
                throw new ArgumentException($"Row has {values.Length} values but schema expects {schema.Columns.Count}.", nameof(values));
            }

            using MemoryStream ms = new();
            DbBinary.WriteInt32(ms, values.Length);

            // NULL 位图：第 i 位为 1 表示 values[i] 为 NULL（便于解码时跳过具体类型读写）。
            int bitmapLen = (values.Length + 7) / 8;
            byte[] bitmap = new byte[bitmapLen];
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i].Kind == DbValueKind.Null)
                {
                    bitmap[i / 8] |= (byte)(1 << i % 8);
                }
            }

            DbBinary.WriteInt32(ms, bitmapLen);
            DbBinary.WriteBytes(ms, bitmap);

            for (int i = 0; i < values.Length; i++)
            {
                if (values[i].Kind == DbValueKind.Null)
                {
                    continue;
                }

                ColumnType colType = schema.Columns[i].Type;
                DbValue converted = DbValueCoercion.ConvertTo(values[i], colType);
                switch (colType)
                {
                    case ColumnType.Int64:
                        DbBinary.WriteInt64(ms, converted.AsInt64());
                        break;
                    case ColumnType.Double:
                        DbBinary.WriteDouble(ms, converted.AsDouble());
                        break;
                    case ColumnType.Bool:
                        DbBinary.WriteBool(ms, converted.AsBool());
                        break;
                    case ColumnType.String:
                        DbBinary.WriteString(ms, converted.AsString());
                        break;
                    case ColumnType.DateTime:
                        DbBinary.WriteInt64(ms, converted.AsDateTimeMs());
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown ColumnType {colType}.");
                }
            }

            return ms.ToArray();
        }

        public static DbValue[] Decode(TableSchema schema, ReadOnlySpan<byte> bytes)
        {
            using MemoryStream ms = new(bytes.ToArray(), false);
            int count = DbBinary.ReadInt32(ms);
            if (count != schema.Columns.Count)
            {
                throw new InvalidDataException($"Row has {count} values but schema expects {schema.Columns.Count}.");
            }

            int bitmapLen = DbBinary.ReadInt32(ms);
            byte[] bitmap = DbBinary.ReadBytes(ms, bitmapLen);
            DbValue[] values = new DbValue[count];

            for (int i = 0; i < count; i++)
            {
                bool isNull = (bitmap[i / 8] & 1 << i % 8) != 0;
                if (isNull)
                {
                    values[i] = DbValue.Null;
                    continue;
                }

                ColumnType colType = schema.Columns[i].Type;
                values[i] = colType switch
                {
                    ColumnType.Int64 => DbValue.FromInt64(DbBinary.ReadInt64(ms)),
                    ColumnType.Double => DbValue.FromDouble(DbBinary.ReadDouble(ms)),
                    ColumnType.Bool => DbValue.FromBool(DbBinary.ReadBool(ms)),
                    ColumnType.String => DbValue.FromString(DbBinary.ReadString(ms)),
                    ColumnType.DateTime => DbValue.FromDateTimeMs(DbBinary.ReadInt64(ms)),
                    _ => throw new InvalidOperationException($"Unknown ColumnType {colType}.")
                };
            }

            return values;
        }
    }
}
