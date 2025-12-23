using Hermes.Core;

namespace Hermes.Storage
{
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
            using MemoryStream ms = new();
            DbBinary.WriteInt32(ms, state.TablesById.Count);
            foreach (TableState table in state.TablesById.Values.OrderBy(t => t.TableId))
            {
                // 快照里既存 schema 又存全量行数据；恢复时直接重建内存态。
                DbBinary.WriteUInt32(ms, table.TableId);
                byte[] schemaBytes = SchemaCodec.Encode(table.Schema);
                DbBinary.WriteInt32(ms, schemaBytes.Length);
                DbBinary.WriteBytes(ms, schemaBytes);

                List<DbValue[]> rows = table.GetAllRows();
                DbBinary.WriteInt32(ms, rows.Count);
                foreach (DbValue[] row in rows)
                {
                    byte[] rowBytes = RowCodec.Encode(table.Schema, row);
                    DbBinary.WriteInt32(ms, rowBytes.Length);
                    DbBinary.WriteBytes(ms, rowBytes);
                }
            }

            return ms.ToArray();
        }

        public static DatabaseState Decode(ReadOnlySpan<byte> bytes)
        {
            using MemoryStream ms = new(bytes.ToArray(), false);
            int tableCount = DbBinary.ReadInt32(ms);
            DatabaseState state = new();
            for (int i = 0; i < tableCount; i++)
            {
                uint tableId = DbBinary.ReadUInt32(ms);
                int schemaLen = DbBinary.ReadInt32(ms);
                byte[] schemaBytes = DbBinary.ReadBytes(ms, schemaLen);
                TableSchema schema = SchemaCodec.Decode(schemaBytes);
                TableState table = state.CreateTableInternal(tableId, schema);

                int rowCount = DbBinary.ReadInt32(ms);
                for (int r = 0; r < rowCount; r++)
                {
                    int rowLen = DbBinary.ReadInt32(ms);
                    byte[] rowBytes = DbBinary.ReadBytes(ms, rowLen);
                    DbValue[] row = RowCodec.Decode(schema, rowBytes);
                    table.Upsert(row);
                }

                // 索引需要在数据写入后重建（否则索引映射为空）。
                foreach (IndexSchema index in schema.Indexes)
                {
                    table.CreateSecondaryIndex(index);
                }
            }

            return state;
        }
    }
}
