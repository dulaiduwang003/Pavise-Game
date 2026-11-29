namespace PaviseApp
{
    // ACE 压制使用空闲 CPU 优先级 极低 I/O 优先级 内存页优先级 1 和 EcoQoS
    // 对局中最多共享两个完整物理核 只有一个可用时使用一个
    internal static class AntiCheatModes
    {
        internal const SuppressionLevel Level = SuppressionLevel.Isolated;

        internal const int CoreLimit = 2;
    }
}
