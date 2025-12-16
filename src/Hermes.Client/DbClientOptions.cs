namespace Hermes.Client;

public sealed record DbClientOptions
{
    public required string PipeName { get; init; }

    public string ServerName { get; init; } = ".";

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
}

