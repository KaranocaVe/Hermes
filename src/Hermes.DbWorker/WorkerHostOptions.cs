namespace Hermes.DbWorker;

public sealed record WorkerHostOptions
{
    public required string DatabasePath { get; init; }

    public required string PipeName { get; init; }

    public int MaxQueueSize { get; init; } = 1024;
}

