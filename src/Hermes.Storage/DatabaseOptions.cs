namespace Hermes.Storage;

public sealed record DatabaseOptions
{
    public required string DatabasePath { get; init; }

    public string? LockPath { get; init; }

    public int ProtocolVersion { get; init; } = 1;
}

