using Hermes.Core;

namespace Hermes.Storage;

internal static class RowCodec
{
    public static byte[] Encode(TableSchema schema, DbValue[] values)
    {
        if (values.Length != schema.Columns.Count)
        {
            throw new ArgumentException($"Row has {values.Length} values but schema expects {schema.Columns.Count}.", nameof(values));
        }

        using var ms = new MemoryStream();
        DbBinary.WriteInt32(ms, values.Length);

        var bitmapLen = (values.Length + 7) / 8;
        var bitmap = new byte[bitmapLen];
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i].Kind == DbValueKind.Null)
            {
                bitmap[i / 8] |= (byte)(1 << (i % 8));
            }
        }

        DbBinary.WriteInt32(ms, bitmapLen);
        DbBinary.WriteBytes(ms, bitmap);

        for (var i = 0; i < values.Length; i++)
        {
            if (values[i].Kind == DbValueKind.Null)
            {
                continue;
            }

            var colType = schema.Columns[i].Type;
            var converted = DbValueCoercion.ConvertTo(values[i], colType);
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
        using var ms = new MemoryStream(bytes.ToArray(), writable: false);
        var count = DbBinary.ReadInt32(ms);
        if (count != schema.Columns.Count)
        {
            throw new InvalidDataException($"Row has {count} values but schema expects {schema.Columns.Count}.");
        }

        var bitmapLen = DbBinary.ReadInt32(ms);
        var bitmap = DbBinary.ReadBytes(ms, bitmapLen);
        var values = new DbValue[count];

        for (var i = 0; i < count; i++)
        {
            var isNull = (bitmap[i / 8] & (1 << (i % 8))) != 0;
            if (isNull)
            {
                values[i] = DbValue.Null;
                continue;
            }

            var colType = schema.Columns[i].Type;
            values[i] = colType switch
            {
                ColumnType.Int64 => DbValue.FromInt64(DbBinary.ReadInt64(ms)),
                ColumnType.Double => DbValue.FromDouble(DbBinary.ReadDouble(ms)),
                ColumnType.Bool => DbValue.FromBool(DbBinary.ReadBool(ms)),
                ColumnType.String => DbValue.FromString(DbBinary.ReadString(ms)),
                ColumnType.DateTime => DbValue.FromDateTimeMs(DbBinary.ReadInt64(ms)),
                _ => throw new InvalidOperationException($"Unknown ColumnType {colType}."),
            };
        }

        return values;
    }
}

