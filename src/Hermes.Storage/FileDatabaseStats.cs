namespace Hermes.Storage
{
    /// <summary>FileDatabase 的运行时状态（用于诊断/管理界面）。</summary>
    public sealed record FileDatabaseStats(
        string DatabasePath,
        string LockPath,
        long SizeBytes,
        long LastSnapshotOffset,
        int TableCount);
}

