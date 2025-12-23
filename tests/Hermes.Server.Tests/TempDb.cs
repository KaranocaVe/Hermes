namespace Hermes.Server.Tests
{
    /// <summary>
    /// 测试辅助：创建临时目录与 db 文件路径，并在 Dispose 时清理。
    /// </summary>
    public sealed class TempDb : IDisposable
    {
        public TempDb()
        {
            Root = Path.Combine(Path.GetTempPath(), "hermes_server_test_" + Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(Root);
            DbPath = Path.Combine(Root, "hermes.db");
        }

        public string Root { get; }

        public string DbPath { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, true);
                }
            }
            catch
            {
            }
        }
    }
}
