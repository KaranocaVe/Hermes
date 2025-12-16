using System.Text.Json;
using Hermes.Core;

namespace Hermes.Protocol;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions SerializerOptions = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
        };

        options.Converters.Add(new DbValueJsonConverter());
        return options;
    }
}

