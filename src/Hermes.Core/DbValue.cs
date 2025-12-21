using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Hermes.Core
{
    /// <summary>
    /// HermesDB 使用的“强类型值”容器。
    /// <para/>
    /// 支持的类型：NULL / INT64 / DOUBLE / BOOL / STRING / DATETIME（以 Unix 毫秒表示）。
    /// </summary>
    public readonly struct DbValue : IEquatable<DbValue>, IComparable<DbValue>
    {
        private readonly long _int64;
        private readonly double _double;
        private readonly bool _bool;
        private readonly string? _string;

        /// <summary>当前值的类型。</summary>
        public DbValueKind Kind { get; }

        /// <summary>表示 NULL 的值。</summary>
        public static DbValue Null
        {
            get => default;
        }

        private DbValue(DbValueKind kind, long int64 = 0, double dbl = 0, bool boolean = false, string? str = null)
        {
            Kind = kind;
            _int64 = int64;
            _double = dbl;
            _bool = boolean;
            _string = str;
        }

        public static DbValue FromInt64(long value)
        {
            return new DbValue(DbValueKind.Int64, value);
        }

        public static DbValue FromDouble(double value)
        {
            return new DbValue(DbValueKind.Double, dbl: value);
        }

        public static DbValue FromBool(bool value)
        {
            return new DbValue(DbValueKind.Bool, boolean: value);
        }

        public static DbValue FromString(string value)
        {
            return new DbValue(DbValueKind.String, str: value ?? throw new ArgumentNullException(nameof(value)));
        }

        /// <summary>从 Unix 毫秒时间戳创建 DATETIME 值。</summary>
        public static DbValue FromDateTimeMs(long unixMs)
        {
            return new DbValue(DbValueKind.DateTime, unixMs);
        }

        public long AsInt64()
        {
            return Kind == DbValueKind.Int64 ? _int64 : throw new InvalidOperationException($"Value is {Kind}, not Int64.");
        }

        public double AsDouble()
        {
            return Kind == DbValueKind.Double ? _double : throw new InvalidOperationException($"Value is {Kind}, not Double.");
        }

        public bool AsBool()
        {
            return Kind == DbValueKind.Bool ? _bool : throw new InvalidOperationException($"Value is {Kind}, not Bool.");
        }

        public string AsString()
        {
            return Kind == DbValueKind.String ? _string ?? string.Empty : throw new InvalidOperationException($"Value is {Kind}, not String.");
        }

        public long AsDateTimeMs()
        {
            return Kind == DbValueKind.DateTime ? _int64 : throw new InvalidOperationException($"Value is {Kind}, not DateTime.");
        }

        public override string ToString()
        {
            return Kind switch
            {
                DbValueKind.Null => "NULL",
                DbValueKind.Int64 => _int64.ToString(CultureInfo.InvariantCulture),
                DbValueKind.Double => _double.ToString("R", CultureInfo.InvariantCulture),
                DbValueKind.Bool => _bool ? "TRUE" : "FALSE",
                DbValueKind.String => _string ?? string.Empty,
                DbValueKind.DateTime => DateTimeOffset.FromUnixTimeMilliseconds(_int64).ToString("O", CultureInfo.InvariantCulture),
                _ => throw new InvalidOperationException($"Unknown DbValueKind {Kind}.")
            };
        }

        public bool Equals(DbValue other)
        {
            if (Kind != other.Kind)
            {
                return false;
            }

            return Kind switch
            {
                DbValueKind.Null => true,
                DbValueKind.Int64 => _int64 == other._int64,
                DbValueKind.Double => BitConverter.DoubleToInt64Bits(_double) == BitConverter.DoubleToInt64Bits(other._double),
                DbValueKind.Bool => _bool == other._bool,
                DbValueKind.String => string.Equals(_string, other._string, StringComparison.Ordinal),
                DbValueKind.DateTime => _int64 == other._int64,
                _ => false
            };
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            return obj is DbValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind * 397;
                return Kind switch
                {
                    DbValueKind.Null => hash,
                    DbValueKind.Int64 => hash * 31 ^ _int64.GetHashCode(),
                    DbValueKind.Double => hash * 31 ^ BitConverter.DoubleToInt64Bits(_double).GetHashCode(),
                    DbValueKind.Bool => hash * 31 ^ _bool.GetHashCode(),
                    DbValueKind.String => hash * 31 ^ StringComparer.Ordinal.GetHashCode(_string ?? string.Empty),
                    DbValueKind.DateTime => hash * 31 ^ _int64.GetHashCode(),
                    _ => hash
                };
            }
        }

        public int CompareTo(DbValue other)
        {
            if (Kind == DbValueKind.Null && other.Kind == DbValueKind.Null)
            {
                return 0;
            }

            if (Kind == DbValueKind.Null)
            {
                return 1;
            }

            if (other.Kind == DbValueKind.Null)
            {
                return -1;
            }

            if (Kind != other.Kind)
            {
                throw new InvalidOperationException($"Cannot compare {Kind} and {other.Kind}.");
            }

            return Kind switch
            {
                DbValueKind.Int64 => _int64.CompareTo(other._int64),
                DbValueKind.Double => _double.CompareTo(other._double),
                DbValueKind.Bool => _bool.CompareTo(other._bool),
                DbValueKind.String => string.Compare(_string, other._string, StringComparison.Ordinal),
                DbValueKind.DateTime => _int64.CompareTo(other._int64),
                _ => throw new InvalidOperationException($"Unknown DbValueKind {Kind}.")
            };
        }
    }
}
