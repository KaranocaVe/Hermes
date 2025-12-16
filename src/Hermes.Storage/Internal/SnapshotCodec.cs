using Hermes.Core;

namespace Hermes.Storage;

internal static class SnapshotCodec
{
    public static byte[] Encode(DatabaseState state)
    {
        using var ms = new MemoryStream();
        DbBinary.WriteInt32(ms, state.TablesById.Count);
        foreach (var table in state.TablesById.Values.OrderBy(t => t.TableId))
        {
            DbBinary.WriteUInt32(ms, table.TableId);
            var schemaBytes = SchemaCodec.Encode(table.Schema);
            DbBinary.WriteInt32(ms, schemaBytes.Length);
            DbBinary.WriteBytes(ms, schemaBytes);

            var rows = table.GetAllRows();
            DbBinary.WriteInt32(ms, rows.Count);
            foreach (var row in rows)
            {
                var rowBytes = RowCodec.Encode(table.Schema, row);
                DbBinary.WriteInt32(ms, rowBytes.Length);
                DbBinary.WriteBytes(ms, rowBytes);
            }
        }

        return ms.ToArray();
    }

    public static DatabaseState Decode(ReadOnlySpan<byte> bytes)
    {
        using var ms = new MemoryStream(bytes.ToArray(), writable: false);
        var tableCount = DbBinary.ReadInt32(ms);
        var state = new DatabaseState();
        for (var i = 0; i < tableCount; i++)
        {
            var tableId = DbBinary.ReadUInt32(ms);
            var schemaLen = DbBinary.ReadInt32(ms);
            var schemaBytes = DbBinary.ReadBytes(ms, schemaLen);
            var schema = SchemaCodec.Decode(schemaBytes);
            var table = state.CreateTableInternal(tableId, schema);

            var rowCount = DbBinary.ReadInt32(ms);
            for (var r = 0; r < rowCount; r++)
            {
                var rowLen = DbBinary.ReadInt32(ms);
                var rowBytes = DbBinary.ReadBytes(ms, rowLen);
                var row = RowCodec.Decode(schema, rowBytes);
                table.Upsert(row);
            }

            foreach (var index in schema.Indexes)
            {
                table.CreateSecondaryIndex(index);
            }
        }

        return state;
    }
}

