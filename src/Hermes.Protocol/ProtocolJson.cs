using System.Text.Json;
using Hermes.Core;

namespace Hermes.Protocol
{
    /// <summary>协议层 JSON 序列化配置。</summary>
    public static class ProtocolJson
    {
        public static readonly JsonSerializerOptions SerializerOptions = CreateOptions();

        private static JsonSerializerOptions CreateOptions()
        {
            JsonSerializerOptions options = new()
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = false
            };

            options.Converters.Add(new DbValueJsonConverter());
            return options;
        }
    }
}
