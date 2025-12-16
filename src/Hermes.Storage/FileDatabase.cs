using System.Threading;
using Hermes.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hermes.Storage;

/// <summary>
/// HermesDB 的单文件实现（实验 2：多表文件存储 + 多进程一致性）。
/// <para/>
/// 存储模型：
/// <list type="bullet">
/// <item><description>文件头（<c>HDB1</c>）记录最新快照偏移。</description></item>
/// <item><description>追加写 WAL 帧：<c>FrameLen | FrameType | TableId | Payload | Crc32</c>。</description></item>
/// <item><description>原子批提交：每次逻辑写入都包裹在 <c>BatchBegin</c> + frames + <c>BatchCommit</c> 中。</description></item>
/// </list>
/// <para/>
/// 并发模型：
/// <list type="bullet">
/// <item><description>跨进程：通过独占 <c>.lock</c> 文件保证同一 DB 只能被一个进程写入（典型“多进程互斥”演示点）。</description></item>
/// <item><description>进程内：通过 <see cref="ReaderWriterLockSlim"/> 保护内存态与文件追加写。</description></item>
/// </list>
/// </summary>
public sealed class FileDatabase : IDatabase
{
    private readonly string _dbPath;
    private readonly string _lockPath;
    private readonly ILogger<FileDatabase> _logger;
    private FileStream _lockStream;
    private FileStream _dbStream;
    private StorageFileHeader _header;
    private FrameWriter _writer;
    private readonly ReaderWriterLockSlim _rwLock = new(LockRecursionPolicy.NoRecursion);
    private DatabaseState _state;

    public FileDatabase(DatabaseOptions options)
    {
        _dbPath = options.DatabasePath ?? throw new ArgumentNullException(nameof(options));
        _lockPath = options.LockPath ?? (_dbPath + ".lock");
        _logger = options.LoggerFactory?.CreateLogger<FileDatabase>() ?? NullLogger<FileDatabase>.Instance;

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_dbPath)) ?? ".");
        // 跨进程互斥：只有一个 DbWorker/进程能持有该锁（避免多进程同时写文件导致不一致）。
        _lockStream = new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        _dbStream = new FileStream(_dbPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        if (_dbStream.Length == 0)
        {
            _header = StorageFileHeader.CreateNew();
            _header.Write(_dbStream);
        }
        else
        {
            _header = StorageFileHeader.Read(_dbStream);
        }

        _writer = new FrameWriter(_dbStream);
        _state = new DatabaseState();
        _logger.LogInformation("Opening database {DatabasePath}", _dbPath);
        Recover();
        _logger.LogInformation("Database ready {DatabasePath} (tables={TableCount}, sizeBytes={SizeBytes}, lastSnapshotOffset={LastSnapshotOffset})",
            _dbPath,
            _state.TablesByName.Count,
            _dbStream.Length,
            _header.LastSnapshotOffset);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListTables()
    {
        _rwLock.EnterReadLock();
        try
        {
            return _state.ListTables();
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public bool TableExists(string tableName)
    {
        _rwLock.EnterReadLock();
        try
        {
            return _state.TableExists(tableName);
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public TableSchema GetTableSchema(string tableName)
    {
        _rwLock.EnterReadLock();
        try
        {
            return _state.GetTable(tableName).Schema;
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<IndexSchema> ListIndexes(string tableName)
    {
        _rwLock.EnterReadLock();
        try
        {
            return _state.GetTable(tableName).ListIndexes();
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public void CreateTable(TableSchema schema)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.CreateTable(schema.Name, schema);
            var batchId = Guid.NewGuid();
            AppendBatch(batchId, new[]
            {
                new FrameRecord(0, FrameType.CreateTable, table.TableId, EncodeBatchPayload(batchId, SchemaCodec.Encode(schema))),
            });
            _logger.LogInformation("CreateTable {Table} (tableId={TableId})", schema.Name, table.TableId);
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public void CreateIndex(string tableName, string columnName, string? indexName = null, bool unique = false)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.GetTable(tableName);
            if (!table.Schema.TryGetColumnIndex(columnName, out _))
            {
                throw new InvalidOperationException($"Column '{columnName}' does not exist in table '{tableName}'.");
            }

            var name = string.IsNullOrWhiteSpace(indexName) ? $"idx_{tableName}_{columnName}" : indexName!;
            var schema = new IndexSchema(name, columnName, unique);
            table.CreateSecondaryIndex(schema);

            var batchId = Guid.NewGuid();
            using var ms = new MemoryStream();
            DbBinary.WriteString(ms, name);
            DbBinary.WriteString(ms, columnName);
            DbBinary.WriteBool(ms, unique);

            AppendBatch(batchId, new[]
            {
                new FrameRecord(0, FrameType.CreateIndex, table.TableId, EncodeBatchPayload(batchId, ms.ToArray())),
            });
            _logger.LogInformation("CreateIndex {IndexName} on {Table}({Column}) unique={Unique}", name, tableName, columnName, unique);
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public int Upsert(string tableName, DbValue[] rowValues)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.GetTable(tableName);
            var affected = table.Upsert(rowValues);
            var rowBytes = RowCodec.Encode(table.Schema, rowValues);

            var batchId = Guid.NewGuid();
            AppendBatch(batchId, new[]
            {
                new FrameRecord(0, FrameType.UpsertRow, table.TableId, EncodeBatchPayload(batchId, rowBytes)),
            });

            return affected;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public int Update(string tableName, Func<DbValue[], bool>? predicate, IReadOnlyDictionary<string, DbValue> assignments)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.GetTable(tableName);
            if (assignments.Count == 0)
            {
                return 0;
            }

            var setColumns = assignments
                .Select(kvp => (Index: table.Schema.GetColumnIndex(kvp.Key), Value: kvp.Value))
                .ToArray();

            var updatedRows = new List<DbValue[]>();
            foreach (var (_, row) in table.EnumerateRows().ToArray())
            {
                if (predicate is not null && !predicate(row))
                {
                    continue;
                }

                var copy = (DbValue[])row.Clone();
                foreach (var (index, value) in setColumns)
                {
                    copy[index] = value;
                }

                updatedRows.Add(copy);
            }

            if (updatedRows.Count == 0)
            {
                return 0;
            }

            var batchId = Guid.NewGuid();
            var frames = new List<FrameRecord>(updatedRows.Count);
            foreach (var row in updatedRows)
            {
                table.Upsert(row);
                frames.Add(new FrameRecord(0, FrameType.UpsertRow, table.TableId, EncodeBatchPayload(batchId, RowCodec.Encode(table.Schema, row))));
            }

            AppendBatch(batchId, frames);
            return updatedRows.Count;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public int Delete(string tableName, Func<DbValue[], bool>? predicate)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.GetTable(tableName);
            var pks = new List<DbValue>();
            foreach (var (pk, row) in table.EnumerateRows().ToArray())
            {
                if (predicate is null || predicate(row))
                {
                    pks.Add(pk);
                }
            }

            if (pks.Count == 0)
            {
                return 0;
            }

            var batchId = Guid.NewGuid();
            var frames = new List<FrameRecord>(pks.Count);
            foreach (var pk in pks)
            {
                if (table.Delete(pk) == 1)
                {
                    using var ms = new MemoryStream();
                    EncodeDbValue(ms, pk);
                    frames.Add(new FrameRecord(0, FrameType.DeleteRow, table.TableId, EncodeBatchPayload(batchId, ms.ToArray())));
                }
            }

            AppendBatch(batchId, frames);
            return pks.Count;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public bool TryGetByPk(string tableName, DbValue pk, out DbValue[] rowValues)
    {
        _rwLock.EnterReadLock();
        try
        {
            var table = _state.GetTable(tableName);
            var row = table.TryGetByPk(pk);
            if (row is null)
            {
                rowValues = Array.Empty<DbValue>();
                return false;
            }

            rowValues = (DbValue[])row.Clone();
            return true;
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<DbValue> FindPksByIndex(string tableName, string columnName, DbValue value)
    {
        _rwLock.EnterReadLock();
        try
        {
            return _state.GetTable(tableName).FindPksByIndex(columnName, value);
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public int UpdateByPks(string tableName, IReadOnlyCollection<DbValue> pks, Func<DbValue[], bool>? predicate, IReadOnlyDictionary<string, DbValue> assignments)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.GetTable(tableName);
            if (assignments.Count == 0 || pks.Count == 0)
            {
                return 0;
            }

            var setColumns = assignments
                .Select(kvp => (Index: table.Schema.GetColumnIndex(kvp.Key), Value: kvp.Value))
                .ToArray();

            var updatedRows = new List<DbValue[]>();
            foreach (var pk in pks)
            {
                var row = table.TryGetByPk(pk);
                if (row is null)
                {
                    continue;
                }

                if (predicate is not null && !predicate(row))
                {
                    continue;
                }

                var copy = (DbValue[])row.Clone();
                foreach (var (index, value) in setColumns)
                {
                    copy[index] = value;
                }

                updatedRows.Add(copy);
            }

            if (updatedRows.Count == 0)
            {
                return 0;
            }

            var batchId = Guid.NewGuid();
            var frames = new List<FrameRecord>(updatedRows.Count);
            foreach (var row in updatedRows)
            {
                table.Upsert(row);
                frames.Add(new FrameRecord(0, FrameType.UpsertRow, table.TableId, EncodeBatchPayload(batchId, RowCodec.Encode(table.Schema, row))));
            }

            AppendBatch(batchId, frames);
            return updatedRows.Count;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public int DeleteByPks(string tableName, IReadOnlyCollection<DbValue> pks, Func<DbValue[], bool>? predicate)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var table = _state.GetTable(tableName);
            if (pks.Count == 0)
            {
                return 0;
            }

            var batchId = Guid.NewGuid();
            var frames = new List<FrameRecord>();
            var deleted = 0;

            foreach (var pk in pks)
            {
                var row = table.TryGetByPk(pk);
                if (row is null)
                {
                    continue;
                }

                if (predicate is not null && !predicate(row))
                {
                    continue;
                }

                if (table.Delete(pk) == 1)
                {
                    deleted++;
                    using var ms = new MemoryStream();
                    EncodeDbValue(ms, pk);
                    frames.Add(new FrameRecord(0, FrameType.DeleteRow, table.TableId, EncodeBatchPayload(batchId, ms.ToArray())));
                }
            }

            if (deleted == 0)
            {
                return 0;
            }

            AppendBatch(batchId, frames);
            return deleted;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public QueryResult Select(
        string tableName,
        string[]? columns,
        Func<DbValue[], bool>? predicate,
        OrderByClause[]? orderBy,
        int? limit)
    {
        _rwLock.EnterReadLock();
        try
        {
            var table = _state.GetTable(tableName);
            var selectedColumns = columns is null || columns.Length == 0
                ? table.Schema.Columns.Select(c => c.Name).ToArray()
                : columns;

            var selectedIndexes = selectedColumns.Select(table.Schema.GetColumnIndex).ToArray();
            IEnumerable<DbValue[]> rows = table.EnumerateRows().Select(kvp => kvp.Value);

            if (predicate is not null)
            {
                rows = rows.Where(predicate);
            }

            if (orderBy is not null && orderBy.Length > 0)
            {
                IOrderedEnumerable<DbValue[]>? ordered = null;
                foreach (var clause in orderBy)
                {
                    var idx = table.Schema.GetColumnIndex(clause.Column);
                    ordered = ordered is null
                        ? (clause.Desc ? rows.OrderByDescending(r => r[idx]) : rows.OrderBy(r => r[idx]))
                        : (clause.Desc ? ordered.ThenByDescending(r => r[idx]) : ordered.ThenBy(r => r[idx]));
                }

                rows = ordered ?? rows;
            }

            if (limit is not null)
            {
                rows = rows.Take(limit.Value);
            }

            var resultRows = rows
                .Select(r => selectedIndexes.Select(i => r[i]).ToArray())
                .ToArray();

            return new QueryResult(selectedColumns, resultRows);
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public QueryResult SelectByPks(
        string tableName,
        IReadOnlyCollection<DbValue> pks,
        string[]? columns,
        Func<DbValue[], bool>? predicate,
        OrderByClause[]? orderBy,
        int? limit)
    {
        _rwLock.EnterReadLock();
        try
        {
            var table = _state.GetTable(tableName);
            var selectedColumns = columns is null || columns.Length == 0
                ? table.Schema.Columns.Select(c => c.Name).ToArray()
                : columns;

            var selectedIndexes = selectedColumns.Select(table.Schema.GetColumnIndex).ToArray();
            var rows = new List<DbValue[]>();
            foreach (var pk in pks)
            {
                var row = table.TryGetByPk(pk);
                if (row is null)
                {
                    continue;
                }

                if (predicate is not null && !predicate(row))
                {
                    continue;
                }

                rows.Add(row);
            }

            IEnumerable<DbValue[]> enumerable = rows;
            if (orderBy is not null && orderBy.Length > 0)
            {
                IOrderedEnumerable<DbValue[]>? ordered = null;
                foreach (var clause in orderBy)
                {
                    var idx = table.Schema.GetColumnIndex(clause.Column);
                    ordered = ordered is null
                        ? (clause.Desc ? enumerable.OrderByDescending(r => r[idx]) : enumerable.OrderBy(r => r[idx]))
                        : (clause.Desc ? ordered.ThenByDescending(r => r[idx]) : ordered.ThenBy(r => r[idx]));
                }

                enumerable = ordered ?? enumerable;
            }

            if (limit is not null)
            {
                enumerable = enumerable.Take(limit.Value);
            }

            var resultRows = enumerable
                .Select(r => selectedIndexes.Select(i => r[i]).ToArray())
                .ToArray();

            return new QueryResult(selectedColumns, resultRows);
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public long Snapshot()
    {
        _rwLock.EnterWriteLock();
        try
        {
            var batchId = Guid.NewGuid();
            var payload = SnapshotCodec.Encode(_state);
            var offsets = AppendBatch(batchId, new[]
            {
                new FrameRecord(0, FrameType.Snapshot, 0, EncodeBatchPayload(batchId, payload)),
            });

            _header.LastSnapshotOffset = offsets.BeginOffset;
            _header.Write(_dbStream);
            _logger.LogInformation("Snapshot created at offset {Offset}", offsets.BeginOffset);
            return offsets.BeginOffset;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public long Vacuum()
    {
        _rwLock.EnterWriteLock();
        try
        {
            var tmpPath = _dbPath + ".tmp";
            if (File.Exists(tmpPath))
            {
                File.Delete(tmpPath);
            }

            using (var tmpStream = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                var header = StorageFileHeader.CreateNew();
                header.Write(tmpStream);

                var writer = new FrameWriter(tmpStream);
                tmpStream.Position = StorageFileHeader.HeaderSize;

                var batchId = Guid.NewGuid();
                var beginPayload = EncodeGuid(batchId);
                var beginOffset = writer.AppendFrame(FrameType.BatchBegin, 0, beginPayload);

                var snapshotPayload = EncodeBatchPayload(batchId, SnapshotCodec.Encode(_state));
                writer.AppendFrame(FrameType.Snapshot, 0, snapshotPayload);

                var commitPayload = EncodeGuid(batchId);
                writer.AppendFrame(FrameType.BatchCommit, 0, commitPayload);

                tmpStream.Flush();
                header.LastSnapshotOffset = beginOffset;
                header.Write(tmpStream);
                tmpStream.Flush();
            }

            _dbStream.Dispose();
            var backup = _dbPath + ".bak";
            if (File.Exists(backup))
            {
                File.Delete(backup);
            }

            if (File.Exists(_dbPath))
            {
                File.Move(_dbPath, backup);
            }

            File.Move(tmpPath, _dbPath);

            _dbStream = new FileStream(_dbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            _header = StorageFileHeader.Read(_dbStream);
            _writer = new FrameWriter(_dbStream);
            _state = new DatabaseState();
            Recover();
            _logger.LogInformation("Vacuum completed (backup={BackupPath})", backup);
            return _header.LastSnapshotOffset;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    /// <inheritdoc />
    public IEnumerable<FrameInfo> DumpFrames()
    {
        _rwLock.EnterReadLock();
        try
        {
            using var fs = new FileStream(_dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var scanner = new FrameScanner(fs);
            return scanner.EnumerateFrameInfo(StorageFileHeader.HeaderSize).ToArray();
        }
        finally
        {
            _rwLock.ExitReadLock();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _rwLock.Dispose();
        _dbStream.Dispose();
        _lockStream.Dispose();
    }

    private void Recover()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _dbStream.Position = 0;
        _header = StorageFileHeader.Read(_dbStream);

        long startOffset = StorageFileHeader.HeaderSize;
        // 有快照则从快照开始恢复，否则从 Header 后开始恢复。
        if (_header.LastSnapshotOffset >= StorageFileHeader.HeaderSize && _header.LastSnapshotOffset < _dbStream.Length)
        {
            startOffset = _header.LastSnapshotOffset;
        }

        _dbStream.Position = startOffset;
        var scanner = new FrameScanner(_dbStream);
        // 只回放已提交批次；尾部未提交内容自动忽略（崩溃安全）。
        var pending = new Dictionary<Guid, List<FrameRecord>>();
        var framesRead = 0;
        var batchesCommitted = 0;
        var framesApplied = 0;

        while (scanner.TryReadNext(out var frame) && frame is not null)
        {
            framesRead++;
            if (frame.Type == FrameType.BatchBegin)
            {
                var batchId = DecodeGuid(frame.Payload.Span);
                pending[batchId] = new List<FrameRecord>();
                continue;
            }

            if (frame.Type == FrameType.BatchCommit)
            {
                var batchId = DecodeGuid(frame.Payload.Span);
                if (!pending.TryGetValue(batchId, out var frames))
                {
                    continue;
                }

                batchesCommitted++;
                foreach (var item in frames)
                {
                    ApplyFrame(item);
                    framesApplied++;
                }

                pending.Remove(batchId);
                continue;
            }

            if (frame.Payload.Length < 16)
            {
                continue;
            }

            // 每个 payload 前 16 字节都是 batchId，用于把帧归属到对应的 BatchBegin。
            var id = DecodeGuid(frame.Payload.Span[..16]);
            if (!pending.TryGetValue(id, out var list))
            {
                continue;
            }

            list.Add(frame);
        }

        sw.Stop();
        _logger.LogInformation("Recover complete (startOffset={StartOffset}, framesRead={FramesRead}, batchesCommitted={BatchesCommitted}, framesApplied={FramesApplied}, elapsedMs={ElapsedMs})",
            startOffset,
            framesRead,
            batchesCommitted,
            framesApplied,
            sw.ElapsedMilliseconds);
    }

    private BatchAppendResult AppendBatch(Guid batchId, IEnumerable<FrameRecord> frames)
    {
        _dbStream.Position = _dbStream.Length;
        // BatchBegin/Commit 是恢复时识别原子性的最小边界（简易事务语义）。
        var beginPayload = EncodeGuid(batchId);
        var beginOffset = _writer.AppendFrame(FrameType.BatchBegin, 0, beginPayload);

        long lastOffset = -1;
        foreach (var frame in frames)
        {
            lastOffset = _writer.AppendFrame(frame.Type, frame.TableId, frame.Payload.Span);
        }

        var commitPayload = EncodeGuid(batchId);
        _writer.AppendFrame(FrameType.BatchCommit, 0, commitPayload);
        _dbStream.Flush();

        return new BatchAppendResult(beginOffset, lastOffset);
    }

    private sealed record BatchAppendResult(long BeginOffset, long LastFrameOffset);

    private void ApplyFrame(FrameRecord frame)
    {
        // 所有数据帧 payload 都包含 batchId 前缀（16 字节），这里统一剥离后再解码。
        var payload = frame.Payload.Span[16..];

        switch (frame.Type)
        {
            case FrameType.CreateTable:
            {
                var schema = SchemaCodec.Decode(payload);
                _state.CreateTableInternal(frame.TableId, schema);
                break;
            }
            case FrameType.CreateIndex:
            {
                var table = _state.GetTable(frame.TableId);
                using var ms = new MemoryStream(payload.ToArray(), writable: false);
                var name = DbBinary.ReadString(ms);
                var col = DbBinary.ReadString(ms);
                var unique = DbBinary.ReadBool(ms);
                table.CreateSecondaryIndex(new IndexSchema(name, col, unique));
                break;
            }
            case FrameType.UpsertRow:
            {
                var table = _state.GetTable(frame.TableId);
                var row = RowCodec.Decode(table.Schema, payload);
                table.Upsert(row);
                break;
            }
            case FrameType.DeleteRow:
            {
                var table = _state.GetTable(frame.TableId);
                using var ms = new MemoryStream(payload.ToArray(), writable: false);
                var pk = DecodeDbValue(ms, table.Schema.Columns[table.Schema.PrimaryKeyIndex].Type);
                table.Delete(pk);
                break;
            }
            case FrameType.Snapshot:
            {
                _state = SnapshotCodec.Decode(payload);
                break;
            }
            default:
                throw new InvalidOperationException($"Unknown frame type {frame.Type}.");
        }
    }

    private static byte[] EncodeGuid(Guid id)
    {
        using var ms = new MemoryStream();
        DbBinary.WriteGuid(ms, id);
        return ms.ToArray();
    }

    private static Guid DecodeGuid(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16)
        {
            throw new InvalidDataException("Invalid GUID payload.");
        }

        return new Guid(bytes[..16]);
    }

    private static byte[] EncodeBatchPayload(Guid batchId, byte[] payload)
    {
        var combined = new byte[16 + payload.Length];
        batchId.TryWriteBytes(combined.AsSpan(0, 16));
        Buffer.BlockCopy(payload, 0, combined, 16, payload.Length);
        return combined;
    }

    private static void EncodeDbValue(Stream stream, DbValue value)
    {
        stream.WriteByte((byte)value.Kind);
        switch (value.Kind)
        {
            case DbValueKind.Null:
                return;
            case DbValueKind.Int64:
                DbBinary.WriteInt64(stream, value.AsInt64());
                return;
            case DbValueKind.Double:
                DbBinary.WriteDouble(stream, value.AsDouble());
                return;
            case DbValueKind.Bool:
                DbBinary.WriteBool(stream, value.AsBool());
                return;
            case DbValueKind.String:
                DbBinary.WriteString(stream, value.AsString());
                return;
            case DbValueKind.DateTime:
                DbBinary.WriteInt64(stream, value.AsDateTimeMs());
                return;
            default:
                throw new InvalidOperationException($"Unknown DbValueKind {value.Kind}.");
        }
    }

    private static DbValue DecodeDbValue(Stream stream, ColumnType expectedType)
    {
        var kind = (DbValueKind)stream.ReadByte();
        if (kind == DbValueKind.Null)
        {
            return DbValue.Null;
        }

        return expectedType switch
        {
            ColumnType.Int64 => DbValue.FromInt64(DbBinary.ReadInt64(stream)),
            ColumnType.Double => DbValue.FromDouble(DbBinary.ReadDouble(stream)),
            ColumnType.Bool => DbValue.FromBool(DbBinary.ReadBool(stream)),
            ColumnType.String => DbValue.FromString(DbBinary.ReadString(stream)),
            ColumnType.DateTime => DbValue.FromDateTimeMs(DbBinary.ReadInt64(stream)),
            _ => throw new InvalidOperationException($"Unknown ColumnType {expectedType}."),
        };
    }
}
