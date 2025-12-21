using Hermes.Server.Scenarios;
using Hermes.Server.Sandbox;

namespace Hermes.Server.Demo
{
    /// <summary>用于“答辩稳”的一键导演模式：自动按剧本推动沙盘，减少现场手动操作与误触。</summary>
    public sealed class SandboxDemoDirector : IAsyncDisposable
    {
        private readonly IScenarioCatalog _catalog;
        private readonly ScenarioManager _scenarios;
        private readonly SandboxRuntime _sandbox;
        private readonly ILogger<SandboxDemoDirector> _logger;
        private readonly object _gate = new();
        private readonly SemaphoreSlim _mutex = new(1, 1);

        private CancellationTokenSource? _cts;
        private Task? _task;
        private DemoStatus _status = DemoStatus.Idle();

        public SandboxDemoDirector(IScenarioCatalog catalog, ScenarioManager scenarios, SandboxRuntime sandbox, ILogger<SandboxDemoDirector> logger)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _scenarios = scenarios ?? throw new ArgumentNullException(nameof(scenarios));
            _sandbox = sandbox ?? throw new ArgumentNullException(nameof(sandbox));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public DemoStatus GetStatus()
        {
            lock (_gate)
            {
                return _status;
            }
        }

        public async Task<DemoStartResult> StartAsync(int scenarioId = 1, CancellationToken cancellationToken = default)
        {
            if (_catalog.Get(scenarioId) is null)
            {
                throw new InvalidOperationException($"场景不存在：{scenarioId}");
            }

            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_task is not null && !_task.IsCompleted)
                {
                    throw new InvalidOperationException("导演模式已在运行。");
                }

                _cts?.Cancel();
                _cts?.Dispose();
                _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                long startedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                lock (_gate)
                {
                    _status = new DemoStatus(
                        true,
                        scenarioId,
                        "chengdu-rainy-night-v1",
                        "启动中…",
                        startedAt,
                        startedAt,
                        null,
                        null,
                        null);
                }

                CancellationToken token = _cts.Token;

                // 关键：先把“场景与沙盘”准备好（让前端能立即展示），再后台推进导演脚本。
                UpdateStage("载入场景…");
                await _sandbox.PauseAsync(token).ConfigureAwait(false);
                LoadScenarioResult load = await _scenarios.LoadAsync(scenarioId, token).ConfigureAwait(false);
                ScenarioDefinition scenario = _scenarios.CurrentScenario ?? throw new InvalidOperationException("场景加载失败：CurrentScenario 为空。");
                await _sandbox.ResetFromScenarioAsync(scenario, token).ConfigureAwait(false);

                UpdateStage("创建导演基线快照…");
                SandboxSnapshotMetaDto baseline = await _sandbox.CreateSnapshotAsync("导演基线", "director", token).ConfigureAwait(false);
                UpdateStatus(s => s with
                {
                    BaselineSnapshotId = baseline.Id,
                    LastSnapshotId = baseline.Id
                });

                UpdateStage("开始运行（×16）…");
                await _sandbox.SetSpeedAsync(16, token).ConfigureAwait(false);
                await _sandbox.StartAsync(token).ConfigureAwait(false);

                long startSim = _sandbox.GetSnapshot().SimTimeMs;
                _task = Task.Run(() => RunScriptAsync(startSim, token), token);

                return new DemoStartResult(load.ScenarioId, load.Bbox, load.Stats, GetStatus(), "导演模式已启动");
            }
            finally
            {
                _mutex.Release();
            }
        }

        public async Task<DemoStatus> StopAsync(CancellationToken cancellationToken = default)
        {
            Task? toAwait = null;
            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_task is null || _task.IsCompleted)
                {
                    UpdateStatus(s => s with
                    {
                        Running = false,
                        Stage = "已停止",
                        LastActionAtMs = NowMs()
                    });
                    return GetStatus();
                }

                _cts?.Cancel();
                toAwait = _task;
            }
            finally
            {
                _mutex.Release();
            }

            if (toAwait is not null)
            {
                try
                {
                    await toAwait.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                UpdateStatus(s => s with
                {
                    Running = false,
                    Stage = "已停止",
                    LastActionAtMs = NowMs()
                });
                return GetStatus();
            }
            finally
            {
                _mutex.Release();
            }
        }

        private async Task RunScriptAsync(long startSim, CancellationToken cancellationToken)
        {
            try
            {
                // 目标：让观众看到“道路事件 → 重算路线 → 新订单 → 时间旅行恢复”。
                await WaitUntilSimMsAsync(startSim + 12_000, cancellationToken).ConfigureAwait(false);
                UpdateStage("触发事件：交通拥堵（限速）…");
                await _sandbox.TriggerNetworkEventAsync(2002, 120_000, cancellationToken).ConfigureAwait(false);

                await WaitUntilSimMsAsync(startSim + 22_000, cancellationToken).ConfigureAwait(false);
                UpdateStage("触发事件：暴雨积水（封路）…");
                await _sandbox.TriggerNetworkEventAsync(2001, 300_000, cancellationToken).ConfigureAwait(false);

                await WaitUntilSimMsAsync(startSim + 28_000, cancellationToken).ConfigureAwait(false);
                UpdateStage("创建快照：暴雨后（可恢复）…");
                SandboxSnapshotMetaDto pivot = await _sandbox.CreateSnapshotAsync("导演-暴雨后", "director", cancellationToken).ConfigureAwait(false);
                UpdateStatus(s => s with
                {
                    LastSnapshotId = pivot.Id
                });

                await WaitUntilSimMsAsync(startSim + 36_000, cancellationToken).ConfigureAwait(false);
                UpdateStage("触发事件：医疗急单波次…");
                await _sandbox.TriggerNetworkEventAsync(2003, null, cancellationToken).ConfigureAwait(false);

                await WaitUntilSimMsAsync(startSim + 44_000, cancellationToken).ConfigureAwait(false);
                UpdateStage("触发事件：应急通道（医疗优先）…");
                await _sandbox.TriggerNetworkEventAsync(2004, 180_000, cancellationToken).ConfigureAwait(false);

                await WaitUntilSimMsAsync(startSim + 58_000, cancellationToken).ConfigureAwait(false);
                UpdateStage("时间旅行：恢复到“暴雨后”快照…");
                await _sandbox.RestoreSnapshotAsync(pivot.Id, true, true, cancellationToken).ConfigureAwait(false);

                UpdateStage("导演模式完成");
                lock (_gate)
                {
                    _status = _status with
                    {
                        Running = false,
                        Stage = "已完成",
                        LastActionAtMs = NowMs()
                    };
                }
            }
            catch (OperationCanceledException)
            {
                lock (_gate)
                {
                    _status = _status with
                    {
                        Running = false,
                        Stage = "已取消",
                        LastActionAtMs = NowMs()
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Demo director failed.");
                lock (_gate)
                {
                    _status = _status with
                    {
                        Running = false,
                        Stage = "失败",
                        LastActionAtMs = NowMs(),
                        LastError = ex.Message
                    };
                }
            }
        }

        private void UpdateStage(string stage)
        {
            UpdateStatus(s => s with
            {
                Stage = stage,
                LastActionAtMs = NowMs()
            });
        }

        private void UpdateStatus(Func<DemoStatus, DemoStatus> update)
        {
            lock (_gate)
            {
                _status = update(_status);
            }
        }

        private async Task WaitUntilSimMsAsync(long targetSimMs, CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SandboxSnapshotDto snap = _sandbox.GetSnapshot();
                if (snap.SimTimeMs >= targetSimMs)
                {
                    return;
                }
                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }
        }

        private static long NowMs()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
            finally
            {
                _cts?.Dispose();
                _mutex.Dispose();
            }
        }
    }

    public sealed record DemoStartResult(int ScenarioId, double[] Bbox, LoadScenarioStats Stats, DemoStatus Status, string Message);

    public sealed record DemoStatus(
        bool Running,
        int ScenarioId,
        string ScriptName,
        string Stage,
        long? StartedAtMs,
        long? LastActionAtMs,
        string? BaselineSnapshotId,
        string? LastSnapshotId,
        string? LastError)
    {
        public static DemoStatus Idle()
        {
            return new DemoStatus(
                false,
                0,
                "none",
                "空闲",
                null,
                null,
                null,
                null,
                null);
        }
    }
}
