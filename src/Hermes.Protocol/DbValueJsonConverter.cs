using System.Text.Json;
using System.Text.Json.Serialization;
using Hermes.Core;

namespace Hermes.Protocol
{
    /// <summary>DbValue 的 JSON 转换器（跨进程传输用）。</summary>
    public sealed class DbValueJsonConverter : JsonConverter<DbValue>
    {
        public override DbValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("Expected object for DbValue.");
            }

            DbValueKind? kind = null;
            JsonElement? valueElement = null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException("Expected property name.");
                }

                string? prop = reader.GetString();
                reader.Read();

                if (string.Equals(prop, "kind", StringComparison.OrdinalIgnoreCase))
                {
                    kind = reader.TokenType switch
                    {
                        JsonTokenType.String => ParseKind(reader.GetString() ?? string.Empty),
                        JsonTokenType.Number => (DbValueKind)reader.GetInt32(),
                        _ => throw new JsonException("Invalid DbValue kind.")
                    };
                }
                else if (string.Equals(prop, "value", StringComparison.OrdinalIgnoreCase))
                {
                    valueElement = JsonElement.ParseValue(ref reader);
                }
                else
                {
                    reader.Skip();
                }
            }

            if (kind is null)
            {
                throw new JsonException("DbValue missing kind.");
            }

            if (kind == DbValueKind.Null)
            {
                return DbValue.Null;
            }

            if (valueElement is null)
            {
                throw new JsonException("DbValue missing value.");
            }

            JsonElement value = valueElement.Value;
            return kind.Value switch
            {
                DbValueKind.Int64 => DbValue.FromInt64(value.GetInt64()),
                DbValueKind.Double => DbValue.FromDouble(value.GetDouble()),
                DbValueKind.Bool => DbValue.FromBool(value.GetBoolean()),
                DbValueKind.String => DbValue.FromString(value.GetString() ?? string.Empty),
                DbValueKind.DateTime => DbValue.FromDateTimeMs(value.GetInt64()),
                _ => throw new JsonException($"Unsupported DbValue kind {kind}.")
            };
        }

        public override void Write(Utf8JsonWriter writer, DbValue value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", KindToString(value.Kind));

            if (value.Kind != DbValueKind.Null)
            {
                writer.WritePropertyName("value");
                switch (value.Kind)
                {
                    case DbValueKind.Int64:
                        writer.WriteNumberValue(value.AsInt64());
                        break;
                    case DbValueKind.Double:
                        writer.WriteNumberValue(value.AsDouble());
                        break;
                    case DbValueKind.Bool:
                        writer.WriteBooleanValue(value.AsBool());
                        break;
                    case DbValueKind.String:
                        writer.WriteStringValue(value.AsString());
                        break;
                    case DbValueKind.DateTime:
                        writer.WriteNumberValue(value.AsDateTimeMs());
                        break;
                    default:
                        throw new JsonException($"Unsupported DbValue kind {value.Kind}.");
                }
            }

            writer.WriteEndObject();
        }

        private static DbValueKind ParseKind(string s)
        {
            return s.ToLowerInvariant() switch
            {
                "null" => DbValueKind.Null,
                "int64" => DbValueKind.Int64,
                "double" => DbValueKind.Double,
                "bool" => DbValueKind.Bool,
                "string" => DbValueKind.String,
                "datetime" => DbValueKind.DateTime,
                _ => throw new JsonException($"Unknown DbValue kind '{s}'.")
            };
        }

        private static string KindToString(DbValueKind kind)
        {
            return kind switch
            {
                DbValueKind.Null => "null",
                DbValueKind.Int64 => "int64",
                DbValueKind.Double => "double",
                DbValueKind.Bool => "bool",
                DbValueKind.String => "string",
                DbValueKind.DateTime => "datetime",
                _ => "unknown"
            };
        }
    }
}
