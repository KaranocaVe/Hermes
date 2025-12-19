using Hermes.Server.Scenarios;

namespace Hermes.Server.Road;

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

            var path = ResolvePathWithFallback(scenario.RoadGeoJsonPath);
            _logger.LogInformation("Building road graph (scenario={ScenarioId}, path={Path})", scenario.Id, path);

            var result = await _builder.BuildFromGeoJsonAsync(path, scenario.Bbox, cancellationToken).ConfigureAwait(false);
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
            var fileName = Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw;
            }

            var fallback = Path.Combine("src", "Hermes.Server", "Assets", "roads", fileName);
            return ResolvePath(fallback);
        }
    }

    private static string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path) && File.Exists(path))
        {
            return path;
        }

        var cwd = Directory.GetCurrentDirectory();
        var fromCwd = Path.GetFullPath(Path.Combine(cwd, path));
        if (File.Exists(fromCwd))
        {
            return fromCwd;
        }

        // 尝试向上找 Hermes.sln，便于测试/不同启动目录。
        var dir = new DirectoryInfo(cwd);
        while (dir is not null)
        {
            var sln = Path.Combine(dir.FullName, "Hermes.sln");
            if (File.Exists(sln))
            {
                var fromRoot = Path.GetFullPath(Path.Combine(dir.FullName, path));
                if (File.Exists(fromRoot))
                {
                    return fromRoot;
                }

                break;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"无法解析路网文件路径：{path}（当前工作目录={cwd}）");
    }
}
