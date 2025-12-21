using System;
using System.Globalization;

namespace Hermes.Core
{
    /// <summary>
    /// DbValue 的类型转换工具（用于把 SQL 字面量/输入值转换为列类型）。
    /// </summary>
    public static class DbValueCoercion
    {
        /// <summary>
        /// 尝试把 <paramref name="value"/> 转换到 <paramref name="targetType"/>，成功返回 <c>true</c>。
        /// </summary>
        public static bool TryConvertTo(DbValue value, ColumnType targetType, out DbValue converted)
        {
            if (value.Kind == DbValueKind.Null)
            {
                converted = DbValue.Null;
                return true;
            }

            converted = targetType switch
            {
                ColumnType.Int64 => ConvertToInt64(value),
                ColumnType.Double => ConvertToDouble(value),
                ColumnType.Bool => ConvertToBool(value),
                ColumnType.String => ConvertToString(value),
                ColumnType.DateTime => ConvertToDateTime(value),
                _ => throw new ArgumentOutOfRangeException(nameof(targetType), targetType, "Unknown ColumnType.")
            };

            return converted.Kind != DbValueKind.Null || value.Kind == DbValueKind.Null;
        }

        /// <summary>
        /// 把 <paramref name="value"/> 转换到 <paramref name="targetType"/>，失败则抛异常。
        /// </summary>
        public static DbValue ConvertTo(DbValue value, ColumnType targetType)
        {
            if (!TryConvertTo(value, targetType, out DbValue converted))
            {
                throw new InvalidOperationException($"Cannot convert {value.Kind} to {targetType}.");
            }

            return converted;
        }

        private static DbValue ConvertToInt64(DbValue value)
        {
            return value.Kind switch
            {
                DbValueKind.Int64 => value,
                DbValueKind.Double => DbValue.FromInt64(checked((long)value.AsDouble())),
                DbValueKind.Bool => DbValue.FromInt64(value.AsBool() ? 1 : 0),
                DbValueKind.String => long.TryParse(value.AsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)
                    ? DbValue.FromInt64(l)
                    : throw new InvalidOperationException($"Cannot convert STRING '{value.AsString()}' to INT64."),
                DbValueKind.DateTime => DbValue.FromInt64(value.AsDateTimeMs()),
                _ => throw new InvalidOperationException($"Cannot convert {value.Kind} to INT64.")
            };
        }

        private static DbValue ConvertToDouble(DbValue value)
        {
            return value.Kind switch
            {
                DbValueKind.Double => value,
                DbValueKind.Int64 => DbValue.FromDouble(value.AsInt64()),
                DbValueKind.Bool => DbValue.FromDouble(value.AsBool() ? 1.0 : 0.0),
                DbValueKind.String => double.TryParse(value.AsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
                    ? DbValue.FromDouble(d)
                    : throw new InvalidOperationException($"Cannot convert STRING '{value.AsString()}' to DOUBLE."),
                DbValueKind.DateTime => DbValue.FromDouble(value.AsDateTimeMs()),
                _ => throw new InvalidOperationException($"Cannot convert {value.Kind} to DOUBLE.")
            };
        }

        private static DbValue ConvertToBool(DbValue value)
        {
            return value.Kind switch
            {
                DbValueKind.Bool => value,
                DbValueKind.Int64 => DbValue.FromBool(value.AsInt64() != 0),
                DbValueKind.Double => DbValue.FromBool(Math.Abs(value.AsDouble()) > double.Epsilon),
                DbValueKind.String => bool.TryParse(value.AsString(), out bool b)
                    ? DbValue.FromBool(b)
                    : throw new InvalidOperationException($"Cannot convert STRING '{value.AsString()}' to BOOL."),
                _ => throw new InvalidOperationException($"Cannot convert {value.Kind} to BOOL.")
            };
        }

        private static DbValue ConvertToString(DbValue value)
        {
            return DbValue.FromString(value.ToString());
        }

        private static DbValue ConvertToDateTime(DbValue value)
        {
            return value.Kind switch
            {
                DbValueKind.DateTime => value,
                DbValueKind.Int64 => DbValue.FromDateTimeMs(value.AsInt64()),
                DbValueKind.String => DateTimeOffset.TryParse(value.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset dto)
                    ? DbValue.FromDateTimeMs(dto.ToUnixTimeMilliseconds())
                    : throw new InvalidOperationException($"Cannot convert STRING '{value.AsString()}' to DATETIME."),
                _ => throw new InvalidOperationException($"Cannot convert {value.Kind} to DATETIME.")
            };
        }
    }
}
