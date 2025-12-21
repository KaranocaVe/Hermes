using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Hermes.Protocol
{
    /// <summary>
    /// 基于 Stream 的长度前缀 JSON 协议（4 字节 little-endian 长度 + UTF8 JSON payload）。
    /// 用于 NamedPipe 的消息边界处理。
    /// </summary>
    public static class LengthPrefixedJsonStream
    {
        public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancellationToken = default)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(message, ProtocolJson.SerializerOptions);
            byte[] lenBuf = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(lenBuf, json.Length);

            await stream.WriteAsync(lenBuf.AsMemory(0, lenBuf.Length), cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellationToken = default)
        {
            byte[] lenBuf = await ReadExactAsync(stream, 4, cancellationToken).ConfigureAwait(false);
            int len = BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
            if (len <= 0 || len > 128 * 1024 * 1024)
            {
                throw new InvalidDataException($"Invalid message length {len}.");
            }

            byte[] payload = await ReadExactAsync(stream, len, cancellationToken).ConfigureAwait(false);
            T? message = JsonSerializer.Deserialize<T>(payload, ProtocolJson.SerializerOptions);
            if (message is null)
            {
                throw new JsonException($"Failed to deserialize {typeof(T).Name}.");
            }

            return message;
        }

        private static async Task<byte[]> ReadExactAsync(Stream stream, int len, CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[len];
            int read = 0;
            while (read < len)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(read, len - read), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    throw new EndOfStreamException();
                }

                read += n;
            }

            return buffer;
        }
    }
}
