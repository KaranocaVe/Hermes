using Hermes.Storage;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Compact;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace Hermes.DbWorker
{
    /// <summary>
    /// DbWorker 进程入口：
    /// <list type="bullet">
    /// <item><description>启动 NamedPipe 服务并对外提供 SQL 执行能力</description></item>
    /// <item><description>通过 Serilog 输出结构化日志（Console + 可选 File）</description></item>
    /// <item><description>支持 dump 子命令，用于查看底层 WAL 帧（写报告/排查用）</description></item>
    /// </list>
    /// </summary>
    internal static class Program
    {
        public static async Task<int> Main(string[] args)
        {
            if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase) || args.Contains("help", StringComparer.OrdinalIgnoreCase))
            {
                PrintHelp();
                return 0;
            }

            if (args.Length > 0 && string.Equals(args[0], "dump", StringComparison.OrdinalIgnoreCase))
            {
                string dbPath = GetOption(args, "--db") ?? "hermes.db";
                using FileDatabase db = new(new DatabaseOptions
                {
                    DatabasePath = dbPath
                });
                foreach (FrameInfo frame in db.DumpFrames().OrderBy(f => f.Offset))
                {
                    Console.WriteLine($"{frame.Offset,12}  {frame.Type,-12}  table={frame.TableId,4}  payload={frame.PayloadLength,6}");
                }

                return 0;
            }

            string pipeName = GetOption(args, "--pipe") ?? "hermesdb";
            string dbFile = GetOption(args, "--db") ?? "hermes.db";

            string logLevelText = GetOption(args, "--log-level") ?? Environment.GetEnvironmentVariable("HERMES_LOG_LEVEL") ?? "Information";
            if (!Enum.TryParse<LogLevel>(logLevelText, true, out LogLevel logLevel))
            {
                Console.Error.WriteLine($"无效的 --log-level 参数：'{logLevelText}'。");
                return 2;
            }

            bool logJson = HasFlag(args, "--log-json") || string.Equals(Environment.GetEnvironmentVariable("HERMES_LOG_JSON"), "1", StringComparison.OrdinalIgnoreCase);
            bool includeScopes = !HasFlag(args, "--no-scopes");
            string? logFile = GetOption(args, "--log-file") ?? Environment.GetEnvironmentVariable("HERMES_LOG_FILE");

            if (!string.IsNullOrWhiteSpace(logFile))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logFile)) ?? ".");
            }

            // Serilog 配置：按需输出普通文本或 JSON（compact），并且可同时写到文件。
            const string template = "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {SourceContext} {Message:lj} {Properties:j}{NewLine}{Exception}";

            LogEventLevel serilogLevel = ToSerilogLevel(logLevel);
            LoggerConfiguration loggerConfig = new LoggerConfiguration()
                .MinimumLevel.Is(serilogLevel)
                .Enrich.WithProperty("processId", Environment.ProcessId);

            if (includeScopes)
            {
                loggerConfig = loggerConfig.Enrich.FromLogContext();
            }

            if (logJson)
            {
                RenderedCompactJsonFormatter formatter = new();
                loggerConfig = loggerConfig.WriteTo.Console(formatter);
                if (!string.IsNullOrWhiteSpace(logFile))
                {
                    loggerConfig = loggerConfig.WriteTo.File(formatter, logFile, shared: true);
                }
            }
            else
            {
                loggerConfig = loggerConfig.WriteTo.Console(outputTemplate: template);
                if (!string.IsNullOrWhiteSpace(logFile))
                {
                    loggerConfig = loggerConfig.WriteTo.File(logFile, outputTemplate: template, shared: true);
                }
            }

            Logger serilogLogger = loggerConfig.CreateLogger();
            using SerilogLoggerFactory loggerFactory = new(serilogLogger, true);
            ILogger logger = loggerFactory.CreateLogger("Hermes.DbWorker");

            using CancellationTokenSource cts = new();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            try
            {
                await using WorkerHost host = new(new WorkerHostOptions
                {
                    DatabasePath = dbFile,
                    PipeName = pipeName,
                    LoggerFactory = loggerFactory
                });

                logger.LogInformation("Hermes.DbWorker 已启动并监听（pipe={PipeName}, db={DatabasePath}, logLevel={LogLevel}, json={Json}, file={LogFile}）",
                    pipeName,
                    dbFile,
                    logLevel,
                    logJson,
                    logFile);

                await host.RunAsync(cts.Token).ConfigureAwait(false);
                return 0;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "致命错误");
                return 1;
            }
        }

        private static LogEventLevel ToSerilogLevel(LogLevel level)
        {
            return level switch
            {
                LogLevel.Trace => LogEventLevel.Verbose,
                LogLevel.Debug => LogEventLevel.Debug,
                LogLevel.Information => LogEventLevel.Information,
                LogLevel.Warning => LogEventLevel.Warning,
                LogLevel.Error => LogEventLevel.Error,
                LogLevel.Critical => LogEventLevel.Fatal,
                LogLevel.None => LogEventLevel.Fatal,
                _ => LogEventLevel.Information
            };
        }

        private static string? GetOption(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (i + 1 >= args.Length)
                {
                    return null;
                }

                return args[i + 1];
            }

            return null;
        }

        private static bool HasFlag(string[] args, string name)
        {
            return args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Hermes.DbWorker");
            Console.WriteLine();
            Console.WriteLine("启动服务：");
            Console.WriteLine("  Hermes.DbWorker [--db <路径>] [--pipe <名称>] [--log-level <级别>] [--log-json] [--log-file <路径>] [--no-scopes]");
            Console.WriteLine();
            Console.WriteLine("日志：");
            Console.WriteLine("  --log-level <Trace|Debug|Information|Warning|Error|Critical>（默认：Information）");
            Console.WriteLine("  --log-json         输出 JSON 日志（compact）");
            Console.WriteLine("  --log-file <路径>  同时写入日志文件");
            Console.WriteLine("  --no-scopes        禁用日志作用域（LogScope）");
            Console.WriteLine();
            Console.WriteLine("Dump 帧（底层存储调试/写报告用）：");
            Console.WriteLine("  Hermes.DbWorker dump --db <路径>");
        }
    }
}
