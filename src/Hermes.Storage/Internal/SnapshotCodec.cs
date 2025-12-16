using Hermes.Core;

namespace Hermes.Storage;

/// <summary>
/// 全库快照编解码：把当前内存态（所有表 schema + 全量行数据）序列化到一个 payload 中。
/// <para/>
/// 用于：
/// <list type="bullet">
/// <item><description>SNAPSHOT：追加写一个 Snapshot 帧，更新 Header.LastSnapshotOffset。</description></item>
/// <item><description>VACUUM：重写新文件，仅写入一个快照批次，达到压缩/加速启动的目的。</description></item>
/// </list>
/// </summary>
internal static class SnapshotCodec
{
    public static byte[] Encode(DatabaseState state)
    {
        using var ms = new MemoryStream();
        DbBinary.WriteInt32(ms, state.TablesById.Count);
        foreach (var table in state.TablesById.Values.OrderBy(t => t.TableId))
        {
            // 快照里既存 schema 又存全量行数据；恢复时直接重建内存态。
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

            // 索引需要在数据写入后重建（否则索引映射为空）。
            foreach (var index in schema.Indexes)
            {
                table.CreateSecondaryIndex(index);
            }
        }

        return state;
    }
}
