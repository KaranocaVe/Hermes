using System.Buffers.Binary;
using System.Text;

namespace Hermes.Storage
{
    /// <summary>
    /// 低层二进制读写工具（little-endian + UTF8）。
    /// <para/>
    /// 目标是让 WAL/快照编码保持“可控、可复现、无第三方依赖”，方便写报告与防相似度。
    /// </summary>
    internal static class DbBinary
    {
        public static void WriteUInt32(Stream stream, uint value)
        {
            Span<byte> buf = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(buf, value);
            stream.Write(buf);
        }

        public static void WriteInt32(Stream stream, int value)
        {
            Span<byte> buf = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(buf, value);
            stream.Write(buf);
        }

        public static void WriteInt64(Stream stream, long value)
        {
            Span<byte> buf = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(buf, value);
            stream.Write(buf);
        }

        public static void WriteDouble(Stream stream, double value)
        {
            Span<byte> buf = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(buf, BitConverter.DoubleToInt64Bits(value));
            stream.Write(buf);
        }

        public static void WriteBool(Stream stream, bool value)
        {
            stream.WriteByte(value ? (byte)1 : (byte)0);
        }

        public static void WriteGuid(Stream stream, Guid value)
        {
            Span<byte> buf = stackalloc byte[16];
            value.TryWriteBytes(buf);
            stream.Write(buf);
        }

        public static void WriteBytes(Stream stream, ReadOnlySpan<byte> bytes)
        {
            stream.Write(bytes);
        }

        public static void WriteString(Stream stream, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            WriteInt32(stream, bytes.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        public static uint ReadUInt32(Stream stream)
        {
            Span<byte> buf = stackalloc byte[4];
            if (stream.Read(buf) != 4)
            {
                throw new EndOfStreamException();
            }

            return BinaryPrimitives.ReadUInt32LittleEndian(buf);
        }

        public static int ReadInt32(Stream stream)
        {
            Span<byte> buf = stackalloc byte[4];
            if (stream.Read(buf) != 4)
            {
                throw new EndOfStreamException();
            }

            return BinaryPrimitives.ReadInt32LittleEndian(buf);
        }

        public static long ReadInt64(Stream stream)
        {
            Span<byte> buf = stackalloc byte[8];
            if (stream.Read(buf) != 8)
            {
                throw new EndOfStreamException();
            }

            return BinaryPrimitives.ReadInt64LittleEndian(buf);
        }

        public static double ReadDouble(Stream stream)
        {
            Span<byte> buf = stackalloc byte[8];
            if (stream.Read(buf) != 8)
            {
                throw new EndOfStreamException();
            }

            return BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(buf));
        }

        public static bool ReadBool(Stream stream)
        {
            int b = stream.ReadByte();
            if (b < 0)
            {
                throw new EndOfStreamException();
            }

            return b != 0;
        }

        public static Guid ReadGuid(Stream stream)
        {
            Span<byte> buf = stackalloc byte[16];
            if (stream.Read(buf) != 16)
            {
                throw new EndOfStreamException();
            }

            return new Guid(buf);
        }

        public static byte[] ReadBytes(Stream stream, int len)
        {
            byte[] buf = new byte[len];
            int read = 0;
            while (read < len)
            {
                int n = stream.Read(buf, read, len - read);
                if (n <= 0)
                {
                    throw new EndOfStreamException();
                }

                read += n;
            }

            return buf;
        }

        public static string ReadString(Stream stream)
        {
            int len = ReadInt32(stream);
            byte[] bytes = ReadBytes(stream, len);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
