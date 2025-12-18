using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace Hermes.Server.Sandbox;

/// <summary>轻量广播：用于 SSE 推送 snapshot/ping。</summary>
public sealed class SandboxStreamHub
{
    private readonly ConcurrentDictionary<Guid, Channel<string>> _subs = new();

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

    public void PublishSnapshot(SandboxSnapshotDto snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot);
        var payload = $"event: snapshot\ndata: {json}\n\n";
        PublishRaw(payload);
    }

    public void PublishPing(long tsMs)
    {
        var json = JsonSerializer.Serialize(new { tsMs });
        var payload = $"event: ping\ndata: {json}\n\n";
        PublishRaw(payload);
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
