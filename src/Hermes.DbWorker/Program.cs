using Hermes.Storage;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Compact;

namespace Hermes.DbWorker;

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
            var dbPath = GetOption(args, "--db") ?? "hermes.db";
            using var db = new FileDatabase(new DatabaseOptions { DatabasePath = dbPath });
            foreach (var frame in db.DumpFrames().OrderBy(f => f.Offset))
            {
                Console.WriteLine($"{frame.Offset,12}  {frame.Type,-12}  table={frame.TableId,4}  payload={frame.PayloadLength,6}");
            }

            return 0;
        }

        var pipeName = GetOption(args, "--pipe") ?? "hermesdb";
        var dbFile = GetOption(args, "--db") ?? "hermes.db";

        var logLevelText = GetOption(args, "--log-level") ?? Environment.GetEnvironmentVariable("HERMES_LOG_LEVEL") ?? "Information";
        if (!Enum.TryParse<LogLevel>(logLevelText, ignoreCase: true, out var logLevel))
        {
            Console.Error.WriteLine($"Invalid --log-level '{logLevelText}'.");
            return 2;
        }

        var logJson = HasFlag(args, "--log-json") || string.Equals(Environment.GetEnvironmentVariable("HERMES_LOG_JSON"), "1", StringComparison.OrdinalIgnoreCase);
        var includeScopes = !HasFlag(args, "--no-scopes");
        var logFile = GetOption(args, "--log-file") ?? Environment.GetEnvironmentVariable("HERMES_LOG_FILE");

        if (!string.IsNullOrWhiteSpace(logFile))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logFile)) ?? ".");
        }

        // Serilog 配置：按需输出普通文本或 JSON（compact），并且可同时写到文件。
        const string template = "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {SourceContext} {Message:lj} {Properties:j}{NewLine}{Exception}";

        var serilogLevel = ToSerilogLevel(logLevel);
        var loggerConfig = new LoggerConfiguration()
            .MinimumLevel.Is(serilogLevel)
            .Enrich.WithProperty("processId", Environment.ProcessId);

        if (includeScopes)
        {
            loggerConfig = loggerConfig.Enrich.FromLogContext();
        }

        if (logJson)
        {
            var formatter = new RenderedCompactJsonFormatter();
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

        var serilogLogger = loggerConfig.CreateLogger();
        using var loggerFactory = new SerilogLoggerFactory(serilogLogger, dispose: true);
        var logger = loggerFactory.CreateLogger("Hermes.DbWorker");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            await using var host = new WorkerHost(new WorkerHostOptions
            {
                DatabasePath = dbFile,
                PipeName = pipeName,
                LoggerFactory = loggerFactory,
            });

            logger.LogInformation("Hermes.DbWorker listening (pipe={PipeName}, db={DatabasePath}, logLevel={LogLevel}, json={Json}, file={LogFile})",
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
            logger.LogError(ex, "Fatal error");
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
            _ => LogEventLevel.Information,
        };
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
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

    private static bool HasFlag(string[] args, string name) => args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    private static void PrintHelp()
    {
        Console.WriteLine("Hermes.DbWorker");
        Console.WriteLine();
        Console.WriteLine("Run server:");
        Console.WriteLine("  Hermes.DbWorker [--db <path>] [--pipe <name>] [--log-level <level>] [--log-json] [--log-file <path>] [--no-scopes]");
        Console.WriteLine();
        Console.WriteLine("Logging:");
        Console.WriteLine("  --log-level <Trace|Debug|Information|Warning|Error|Critical> (default: Information)");
        Console.WriteLine("  --log-json      Output JSON logs");
        Console.WriteLine("  --log-file <path>  Also write logs to a file");
        Console.WriteLine("  --no-scopes     Disable log scopes");
        Console.WriteLine();
        Console.WriteLine("Dump frames:");
        Console.WriteLine("  Hermes.DbWorker dump --db <path>");
    }
}
