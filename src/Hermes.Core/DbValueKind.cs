namespace Hermes.Core
{
    /// <summary>DbValue 的内部类型枚举。</summary>
    public enum DbValueKind : byte
    {
        Null = 0,
        Int64 = 1,
        Double = 2,
        Bool = 3,
        String = 4,
        DateTime = 5
    }
}
