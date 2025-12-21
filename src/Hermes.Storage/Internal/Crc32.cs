namespace Hermes.Storage
{
    /// <summary>
    /// CRC32（IEEE）实现，用于：
    /// <list type="bullet">
    /// <item><description>文件头 CRC 校验</description></item>
    /// <item><description>WAL 帧 payload 校验（检测尾部损坏/半写入）</description></item>
    /// </list>
    /// </summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        public static uint Compute(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                crc = crc >> 8 ^ Table[(crc ^ b) & 0xFF];
            }

            return ~crc;
        }

        private static uint[] BuildTable()
        {
            const uint poly = 0xEDB88320u;
            uint[] table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int j = 0; j < 8; j++)
                {
                    crc = (crc & 1) != 0 ? crc >> 1 ^ poly : crc >> 1;
                }

                table[i] = crc;
            }

            return table;
        }
    }
}
