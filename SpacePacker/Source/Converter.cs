using System.Runtime.CompilerServices;

namespace SpacePacker
{
    /// <summary>
    /// 定义编码配置：精度（步长）与符号模式
    /// </summary>
    public interface ICodecProfile
    {
        /// <summary>
        /// 十进制步长（精度主参数），如 0.001f
        /// </summary>
        float Step { get; }

        /// <summary>
        /// true: (1+20) 符号-幅值模式（字段 20 位全幅值 + 独立符号位，量程 ±(2^20-1) × Step，零点精确）；
        /// false: 20 位无符号幅值模式（量程 [0, (2^20-1)] × Step，负输入塌缩为 0）。
        /// 符号位不占用字段：字段恒为 20 位纯幅值，符号存放于打包值的 bit60~62。
        /// </summary>
        bool EnableSymbol { get; }
    }

    /// <summary>
    /// 默认编码配置：符号-幅值模式，步长 0.001，量程 ±1048.575，零点精确
    /// </summary>
    public struct DefaultCodecProfile : ICodecProfile
    {
        public readonly bool EnableSymbol => true;
        public readonly float Step => 0.001f;
    }

    /// <summary>
    /// 转换器
    /// 位布局：bit0~19/20~39/40~59 为 X/Y/Z 幅值通道（各 20 位纯幅值），
    /// bit60/61/62 为 X/Y/Z 符号位，bit63 保留恒 0。
    /// </summary>
    public static class Converter
    {
        // 20 位幅值字段掩码（字段恒为纯幅值，符号位于字段之外）
        private const uint FieldMask = 0xFFFFF;
        // 幅值上限：字段可表示的最大刻度数（2^20 - 1）
        private const uint MaxMagnitude = 0xFFFFF;
        // ToRaw 合成视图（bit0~19 幅值 + bit20 符号）中的符号位
        private const uint ComposedSignBit = 1u << 20;

        /// <summary>
        /// 配置派生缓存：每个 T 仅初始化一次（CLR 保证线程安全）。
        /// 由十进制步长 Step 派生出乘法用的 Scale，避免每次转换做除法。
        /// SignMode 为 static readonly：JIT 按泛型实例化常量折叠，双模式分派零运行时分支。
        /// </summary>
        private static class ProfileCache<T> where T : struct, ICodecProfile
        {
            /// <summary>
            /// 刻度密度（每 1.0 单位的刻度数）= 1 / Step
            /// </summary>
            public static readonly float Scale = Initialize();

            /// <summary>
            /// 符号模式开关
            /// </summary>
            public static readonly bool SignMode = default(T).EnableSymbol;

            private static float Initialize()
            {
                T profile = default;
                float scale = 1f / profile.Step;
                float maxRange = MaxMagnitude * profile.Step;
                System.Diagnostics.Debug.WriteLine(
                    $"[SpacePacker] CodecProfile<{typeof(T).Name}> 初始化: " +
                    $"EnableSymbol={profile.EnableSymbol}, Step={profile.Step}, " +
                    $"Scale={scale}, MaxMagnitude={MaxMagnitude}, MaxRange={maxRange}");
                return scale;
            }
        }

        // --- 核心单值转换 ---

        /// <summary>
        /// 将浮点坐标量化为幅值刻度，返回 21 位合成视图：bit0~19 幅值，bit20 符号（无符号模式恒 0）。
        /// 量化采用四舍五入（+0.5 后截断），最大量化误差为半个步长。
        /// 无分支直算：越界与非法输入通过掩码扩散（mask diffusion）塌缩为 0，避免 CPU 分支预测中断。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ToRaw<T>(float value) where T : struct, ICodecProfile
        {
            float scale = ProfileCache<T>.Scale;

            float abs = value < 0f ? -value : value;
            uint mag = (uint)(abs * scale + 0.5f);

            //mask diffusion!：幅值越界时 gate 全 0，塌缩为 0
            uint gate = (uint)(((long)mag - ((long)MaxMagnitude + 1)) >> 63);
            mag &= gate;

            if (ProfileCache<T>.SignMode)
            {
                // 符号-幅值模式：符号置于合成视图 bit20；幅值为 0 时清零（唯一零表示，-0f 归一为 +0）
                uint neg = value < 0f ? 1u : 0u;
                uint sign = neg & (mag != 0u ? 1u : 0u);
                return mag | (sign << 20);
            }
            else
            {
                // 无符号模式：负输入与越界同样塌缩为 0
                uint pos = value < 0f ? 0u : 1u;
                return mag & (0u - pos);
            }
        }

        /// <summary>
        /// 将 21 位合成视图（bit0~19 幅值，bit20 符号）还原为浮点坐标。
        /// 无符号模式下 bit20 恒 0，等效于纯幅值解码。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ToFloat<T>(uint rawValue) where T : struct, ICodecProfile
        {
            T profile = default;

            // 解码直接乘 Step，往返精度最佳
            float v = (rawValue & FieldMask) * profile.Step;
            return (rawValue & ComposedSignBit) != 0 ? -v : v;
        }

        /// <summary>
        /// 将 3D 坐标打包：bit0~59 为三轴幅值通道（20位/轴），bit60/61/62 为 X/Y/Z 符号位，bit63 保留恒 0
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong PackPosition<T>(float x, float y, float z) where T : struct, ICodecProfile
        {
            uint rx = ToRaw<T>(x);
            uint ry = ToRaw<T>(y);
            uint rz = ToRaw<T>(z);
            // 幅值通道：bit0~19 / bit20~39 / bit40~59
            ulong packed = (ulong)(rx & FieldMask)
                         | ((ulong)(ry & FieldMask) << 20)
                         | ((ulong)(rz & FieldMask) << 40);
            // 符号通道：合成视图 bit20 -> 打包值 bit60/61/62
            packed |= ((ulong)(rx & ComposedSignBit) << 40)
                    | ((ulong)(ry & ComposedSignBit) << 41)
                    | ((ulong)(rz & ComposedSignBit) << 42);
            return packed;
        }

        /// <summary>
        /// 将 60+3 位原始位串解包并还原为 3D 浮点坐标
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UnpackPosition<T>(ulong rawValue, out float x, out float y, out float z) where T : struct, ICodecProfile
        {
            // 三轴符号一次取出（bit60~62），与各自幅值通道重新合并为合成视图
            uint signs = (uint)((rawValue >> 60) & 0x7u);
            x = ToFloat<T>((uint)(rawValue & FieldMask) | ((signs & 1u) << 20));
            y = ToFloat<T>((uint)((rawValue >> 20) & FieldMask) | (((signs >> 1) & 1u) << 20));
            z = ToFloat<T>((uint)((rawValue >> 40) & FieldMask) | (((signs >> 2) & 1u) << 20));
        }
    }
}
