using Hermes.Server.Scenarios;

namespace Hermes.Server.Road
{
    /// <summary>
    /// RoadGraph 的缓存与加载器：按 Scenario 的路网文件路径构图，并提供“开箱即用”的路径兜底策略。
    /// <para/>
    /// 说明：答辩/演示场景里，经常会遇到“运行目录不同 / publish 输出目录没有仓库结构 / docker 镜像内无 data 目录”。
    /// 因此这里会在找不到配置路径时，回退到发布产物自带的 <c>Assets/roads</c> 小路网。
    /// </summary>
    public sealed class RoadGraphStore
    {
        private readonly RoadGraphBuilder _builder;
        private readonly ILogger<RoadGraphStore> _logger;
        private readonly SemaphoreSlim _lock = new(1, 1);

        public RoadGraphStore(RoadGraphBuilder builder, ILogger<RoadGraphStore> logger)
        {
            _builder = builder ?? throw new ArgumentNullException(nameof(builder));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public int? CurrentScenarioId { get; private set; }

        public RoadGraph? CurrentGraph { get; private set; }

        public RoadGraphBuildStats? CurrentStats { get; private set; }

        public async Task<RoadGraphBuildStats> LoadAsync(ScenarioDefinition scenario, CancellationToken cancellationToken = default)
        {
            if (scenario is null)
            {
                throw new ArgumentNullException(nameof(scenario));
            }

            await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (CurrentScenarioId == scenario.Id && CurrentGraph is not null && CurrentStats is not null)
                {
                    return CurrentStats;
                }

                string path = ResolvePathWithFallback(scenario.RoadGeoJsonPath);
                _logger.LogInformation("Building road graph (scenario={ScenarioId}, path={Path})", scenario.Id, path);

                RoadGraphBuildResult result = await _builder.BuildFromGeoJsonAsync(path, scenario.Bbox, cancellationToken).ConfigureAwait(false);
                CurrentScenarioId = scenario.Id;
                CurrentGraph = result.Graph;
                CurrentStats = result.Stats;
                _logger.LogInformation("Road graph ready (nodes={Nodes}, edges={Edges}, used={Used}, skipped={Skipped})",
                    result.Stats.Nodes, result.Stats.Edges, result.Stats.FeaturesUsed, result.Stats.FeaturesSkipped);
                return result.Stats;
            }
            finally
            {
                _lock.Release();
            }
        }

        private static string ResolvePathWithFallback(string path)
        {
            try
            {
                return ResolvePath(path);
            }
            catch (FileNotFoundException)
            {
                string fileName = Path.GetFileName(path);
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    throw;
                }

                // 运行在 publish/docker 镜像中时，仓库目录结构可能不存在；优先尝试发布产物中的 Assets。
                string[] candidates = new[]
                {
                    Path.Combine("Assets", "roads", fileName), Path.Combine("src", "Hermes.Server", "Assets", "roads", fileName)
                };

                foreach (string candidate in candidates)
                {
                    try
                    {
                        return ResolvePath(candidate);
                    }
                    catch (FileNotFoundException)
                    {
                    }
                }

                throw;
            }
        }

        private static string ResolvePath(string path)
        {
            if (Path.IsPathRooted(path) && File.Exists(path))
            {
                return path;
            }

            // 1) 相对 cwd：本机开发/脚本启动最常见。
            string cwd = Directory.GetCurrentDirectory();
            string fromCwd = Path.GetFullPath(Path.Combine(cwd, path));
            if (File.Exists(fromCwd))
            {
                return fromCwd;
            }

            // 运行于 dotnet publish 输出目录时，配置/资源通常随 dll 一起放在 BaseDirectory。
            // 2) 相对 BaseDirectory：publish/docker 最常见。
            string baseDir = AppContext.BaseDirectory;
            string fromBase = Path.GetFullPath(Path.Combine(baseDir, path));
            if (File.Exists(fromBase))
            {
                return fromBase;
            }

            // 尝试向上找 Hermes.sln，便于测试/不同启动目录。
            // 3) 相对仓库根目录：便于在 IDE/测试中从任意子目录启动。
            DirectoryInfo? dir = new(cwd);
            while (dir is not null)
            {
                string sln = Path.Combine(dir.FullName, "Hermes.sln");
                if (File.Exists(sln))
                {
                    string fromRoot = Path.GetFullPath(Path.Combine(dir.FullName, path));
                    if (File.Exists(fromRoot))
                    {
                        return fromRoot;
                    }

                    break;
                }

                dir = dir.Parent;
            }

            throw new FileNotFoundException($"无法解析路网文件路径：{path}（cwd={cwd}, baseDir={baseDir}）");
        }
    }
}
