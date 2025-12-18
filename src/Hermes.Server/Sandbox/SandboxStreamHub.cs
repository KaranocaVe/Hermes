using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Hermes.Server.Sandbox;

/// <summary>轻量广播：用于 SSE 推送 snapshot/ping。</summary>
public sealed class SandboxStreamHub
{
    private readonly ConcurrentDictionary<Guid, Channel<string>> _subs = new();
    private readonly JsonSerializerOptions _jsonOptions;

    public SandboxStreamHub(IOptions<JsonOptions> jsonOptions)
    {
        if (jsonOptions is null)
        {
            throw new ArgumentNullException(nameof(jsonOptions));
        }

        _jsonOptions = jsonOptions.Value.JsonSerializerOptions;
    }

    public SandboxSubscription Subscribe(CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        _subs[id] = channel;
        cancellationToken.Register(() =>
        {
            if (_subs.TryRemove(id, out var ch))
            {
                ch.Writer.TryComplete();
            }
        });

        return new SandboxSubscription(id, channel.Reader);
    }

    public string FormatSnapshotEvent(SandboxSnapshotDto snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, _jsonOptions);
        return $"event: snapshot\ndata: {json}\n\n";
    }

    public string FormatPingEvent(long tsMs)
    {
        var json = JsonSerializer.Serialize(new { tsMs }, _jsonOptions);
        return $"event: ping\ndata: {json}\n\n";
    }

    public void PublishSnapshot(SandboxSnapshotDto snapshot)
    {
        PublishRaw(FormatSnapshotEvent(snapshot));
    }

    public void PublishPing(long tsMs)
    {
        PublishRaw(FormatPingEvent(tsMs));
    }

    private void PublishRaw(string ssePayload)
    {
        foreach (var ch in _subs.Values)
        {
            ch.Writer.TryWrite(ssePayload);
        }
    }
}

public sealed record SandboxSubscription(Guid Id, ChannelReader<string> Reader);
