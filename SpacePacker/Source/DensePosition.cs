using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SpacePacker
{
    public enum Axis : byte
    {
        X = 0, Y = 1, Z = 2,
    }

    /// <summary>
    /// 高密度坐标模板
    /// 位布局：bit0~19/20~39/40~59 为 X/Y/Z 幅值通道（各 20 位纯幅值），
    /// bit60/61/62 为 X/Y/Z 符号位，bit63 保留恒 0。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 8)]
    public struct DensePosition
    {
        [FieldOffset(0)]
        private ulong Position;

        private const uint mask = 0xFFFFF;                  // 每轴 20 位幅值通道掩码
        private const int SignBase = 60;                    // 符号位起始：X=60, Y=61, Z=62
        private const ulong PayloadMask = (1UL << 63) - 1;  // 63 位有效负载（bit63 保留恒 0）

        /// <summary>
        /// 获取原始 64 位坐标镜像
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong GetRawPositionBits() => Position;

        // --- 底层：位运算逻辑 (Raw Bitwise) ---

        /// <summary>
        /// 获取指定轴的 21 位合成视图原始值（bit0~19 幅值，bit20 符号），
        /// 与 Converter.ToRaw 输出同构，可直接交给 Converter.ToFloat 解码。
        /// 纯幅值读取可用 GetSingleRawPos(axis) &amp; 0xFFFFF。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint GetSingleRawPos(Axis axis)
        {
            int offset = 20 * (int)axis;
            return (uint)((Position >> offset) & mask) | (GetSign(axis) << 20);
        }

        /// <summary>
        /// 对某一轴全量覆写（幅值 + 符号随值走）。
        /// rawValue 为 21 位合成视图（bit0~19 幅值，bit20 符号），与 Converter.ToRaw 输出同构；
        /// 超出 21 位合成视图范围的值将被整体拒绝（无操作，符号位亦不动）。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetRawPos(Axis axis, uint rawValue)
        {
            //mask diffusion!：超出 21 位合成视图范围时整体拒绝（符号位亦不动）
            uint gate = (uint)(((long)rawValue - (1L << 21)) >> 63);
            ulong gate64 = 0UL - (gate & 1UL); // 门控 64 位扩散：全 1 / 全 0

            int shift = 20 * (int)axis;
            int signBit = SignBase + (int)axis;

            // 清理目标轴的幅值通道与符号位，再一次性写入新值
            Position &= ~(((ulong)mask << shift) & gate64);
            Position &= ~((1UL << signBit) & gate64);
            Position |= (((ulong)(rawValue & mask)) << shift) & gate64;
            Position |= (((ulong)((rawValue >> 20) & 1u)) << signBit) & gate64;
        }

        /// <summary>
        /// 读取指定轴符号位（bit60+(int)axis）：0 = 正, 1 = 负
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint GetSign(Axis axis)
        {
            return (uint)((Position >> (SignBase + (int)axis)) & 1UL);
        }

        /// <summary>
        /// 写入指定轴符号位（不触碰幅值通道）：仅最低位有效，1 = 负, 0 = 正。
        /// 适用于位级符号操作（单轴翻转 / 整体镜像）。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetSign(Axis axis, uint sign)
        {
            int bit = SignBase + (int)axis;
            ulong flag = (ulong)(sign & 1u) << bit;
            Position &= ~(1UL << bit);
            Position |= flag;
        }

        /// <summary>
        /// [Dangerious!!]全量写入Position数据，且不做任何校验（bit63 保留位将被强制清除）
        /// </summary>
        /// <param name="positionData"></param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void UpdateRawPosition(ulong positionData)
        {
            Position = positionData & PayloadMask;
        }
    }
}
