using Hermes.Storage;

namespace Hermes.DbWorker;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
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

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        await using var host = new WorkerHost(new WorkerHostOptions
        {
            DatabasePath = dbFile,
            PipeName = pipeName,
        });

        Console.WriteLine($"Hermes.DbWorker listening on pipe '{pipeName}', db '{dbFile}'.");
        await host.RunAsync(cts.Token).ConfigureAwait(false);
        return 0;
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

    private static void PrintHelp()
    {
        Console.WriteLine("Hermes.DbWorker");
        Console.WriteLine();
        Console.WriteLine("Run server:");
        Console.WriteLine("  Hermes.DbWorker --db <path> --pipe <name>");
        Console.WriteLine();
        Console.WriteLine("Dump frames:");
        Console.WriteLine("  Hermes.DbWorker dump --db <path>");
    }
}

