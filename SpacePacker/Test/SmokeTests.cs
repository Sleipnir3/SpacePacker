using System;
using System.Diagnostics;

namespace SpacePacker.Test
{
    // 无符号模式测试编码配置（真双模式：字段为 20 位纯幅值，不使用符号位）
    public struct UnsignedCodecProfile : ICodecProfile
    {
        public readonly bool EnableSymbol => false;
        public readonly float Step => 0.001f;
    }

    /// <summary>
    /// 冒烟测试入口（控制台程序）。
    /// 将本文件与 Source 下两个源码文件一起编译为控制台程序即可运行：
    /// 全部通过时输出 ALL PASS 并以退出码 0 结束，否则输出 FAIL 并以退出码 1 结束。
    /// </summary>
    public static class SmokeTests
    {
        public static int Main()
        {
            // 捕获 Debug.WriteLine 输出，验证一次性初始化日志
            var listener = new TextWriterTraceListener(Console.Out);
            Trace.Listeners.Add(listener);

            const uint ComposedSignBit = 1u << 20;   // ToRaw 合成视图符号位（bit20）
            const uint FieldMask = 0xFFFFF;          // 20 位幅值通道
            const ulong SignsMask = 0x7UL << 60;     // 打包值符号通道 bit60~62
            const ulong MirrorBits = 0x7000000000000000UL; // 三轴符号整体翻转掩码

            // === 符号-幅值模式（默认编码配置，量程 ±1048.575） ===

            // 1. 正负坐标往返
            float ox = 12.5f, oy = -3.25f, oz = 100f;
            ulong packed = Converter.PackPosition<DefaultCodecProfile>(ox, oy, oz);
            Converter.UnpackPosition<DefaultCodecProfile>(packed, out float x, out float y, out float z);
            Console.WriteLine($"packed=0x{packed:X16}");
            Console.WriteLine($"in : ({ox}, {oy}, {oz})");
            Console.WriteLine($"out: ({x}, {y}, {z})");
            if (Math.Abs(x - ox) > 0.001f || Math.Abs(y - oy) > 0.001f || Math.Abs(z - oz) > 0.001f)
            { Console.WriteLine("FAIL: round-trip precision"); return 1; }

            // 1b. bit63 保留恒 0；符号位于 bit60~62（负 Y 应置 bit61，X/Z 为正不置位）
            if ((packed & (1UL << 63)) != 0) { Console.WriteLine("FAIL: bit63 must stay 0"); return 1; }
            if ((packed & (1UL << 61)) == 0) { Console.WriteLine("FAIL: Y sign bit (bit61) not set"); return 1; }
            if ((packed & (1UL << 60)) != 0 || (packed & (1UL << 62)) != 0)
            { Console.WriteLine("FAIL: X/Z sign bits should be 0"); return 1; }

            // 2. 零点精确性（零向量打包恒 0x0）
            ulong zeroPacked = Converter.PackPosition<DefaultCodecProfile>(0f, 0f, 0f);
            if (zeroPacked != 0UL) { Console.WriteLine($"FAIL: zero encodes to 0x{zeroPacked:X}"); return 1; }
            Converter.UnpackPosition<DefaultCodecProfile>(zeroPacked, out float zx, out float zy, out float zz);
            if (zx != 0f || zy != 0f || zz != 0f) { Console.WriteLine("FAIL: zero decode"); return 1; }
            Console.WriteLine("zero: exact OK");

            // 3. 合成视图符号位位置：负数幅值通道 1500，符号在 bit20
            uint negRaw = Converter.ToRaw<DefaultCodecProfile>(-1.5f);
            if ((negRaw & ComposedSignBit) == 0) { Console.WriteLine("FAIL: sign bit (bit20) not set"); return 1; }
            if ((negRaw & FieldMask) != 1500u) { Console.WriteLine($"FAIL: magnitude = {negRaw & FieldMask}, expect 1500"); return 1; }
            float negBack = Converter.ToFloat<DefaultCodecProfile>(negRaw);
            if (Math.Abs(negBack - (-1.5f)) > 0.001f) { Console.WriteLine($"FAIL: negative round-trip {negBack}"); return 1; }
            Console.WriteLine($"sign bit OK: -1.5 -> 0x{negRaw:X6} -> {negBack}");

            // 4. -0f 归一化为 +0；微小负值（四舍五入后幅值为 0）同样归一为 +0
            if (Converter.ToRaw<DefaultCodecProfile>(-0f) != 0u) { Console.WriteLine("FAIL: -0f normalize"); return 1; }
            if (Converter.ToRaw<DefaultCodecProfile>(-0.0004f) != 0u) { Console.WriteLine("FAIL: tiny negative normalize"); return 1; }

            // 5. 边界：±1048.575（幅值满刻度 0xFFFFF）可表示，±1048.6 越界塌缩为 0
            uint maxRaw = Converter.ToRaw<DefaultCodecProfile>(1048.575f);
            if ((maxRaw & FieldMask) != FieldMask || (maxRaw & ComposedSignBit) != 0)
            { Console.WriteLine($"FAIL: +max = 0x{maxRaw:X6}, expect mag=0xFFFFF sign=0"); return 1; }
            uint minRaw = Converter.ToRaw<DefaultCodecProfile>(-1048.575f);
            if ((minRaw & FieldMask) != FieldMask || (minRaw & ComposedSignBit) == 0)
            { Console.WriteLine($"FAIL: -max = 0x{minRaw:X6}, expect mag=0xFFFFF sign=1"); return 1; }
            if (Converter.ToRaw<DefaultCodecProfile>(1048.6f) != 0u) { Console.WriteLine("FAIL: +overflow should collapse to 0"); return 1; }
            if (Converter.ToRaw<DefaultCodecProfile>(-1048.6f) != 0u) { Console.WriteLine("FAIL: -overflow should collapse to 0"); return 1; }
            float maxBack = Converter.ToFloat<DefaultCodecProfile>(maxRaw);
            float minBack = Converter.ToFloat<DefaultCodecProfile>(minRaw);
            if (Math.Abs(maxBack - 1048.575f) > 0.001f || Math.Abs(minBack + 1048.575f) > 0.001f)
            { Console.WriteLine($"FAIL: boundary round-trip ({maxBack}, {minBack})"); return 1; }
            Console.WriteLine($"boundary OK: ±1048.575 -> 0x{maxRaw:X6} / 0x{minRaw:X6}");

            // === 无符号模式（真双模式：字段为 20 位纯幅值，符号位不使用） ===

            // 6. 正数往返与上限一致；负输入塌缩为 0
            float ux = 500.123f;
            uint uRaw = Converter.ToRaw<UnsignedCodecProfile>(ux);
            float uBack = Converter.ToFloat<UnsignedCodecProfile>(uRaw);
            if (Math.Abs(uBack - ux) > 0.001f) { Console.WriteLine($"FAIL: unsigned round-trip {uBack}"); return 1; }
            if (uRaw != Converter.ToRaw<DefaultCodecProfile>(ux)) { Console.WriteLine("FAIL: unsigned/signed positive encode mismatch"); return 1; }
            if ((uRaw & ComposedSignBit) != 0) { Console.WriteLine("FAIL: unsigned mode must not set sign"); return 1; }
            uint uNeg = Converter.ToRaw<UnsignedCodecProfile>(-1.5f);
            if (uNeg != 0u) { Console.WriteLine($"FAIL: unsigned negative should collapse, got 0x{uNeg:X5}"); return 1; }
            if (Converter.ToRaw<UnsignedCodecProfile>(1048.575f) == 0u) { Console.WriteLine("FAIL: unsigned max should be representable"); return 1; }
            if (Converter.ToRaw<UnsignedCodecProfile>(1048.6f) != 0u) { Console.WriteLine("FAIL: unsigned overflow should collapse"); return 1; }
            if (Converter.PackPosition<UnsignedCodecProfile>(-1f, -1f, -1f) != 0UL)
            { Console.WriteLine("FAIL: unsigned all-negative pack should be 0"); return 1; }
            if ((Converter.PackPosition<UnsignedCodecProfile>(ux, ux, ux) & SignsMask) != 0)
            { Console.WriteLine("FAIL: unsigned pack must not set sign bits"); return 1; }
            Console.WriteLine($"unsigned OK: {ux} -> 0x{uRaw:X5} -> {uBack}");

            // === DensePosition 回归 ===

            // 7. 位操作 + 8 字节布局
            var data = new DensePosition();
            data.UpdateRawPosition(packed);
            if (data.GetRawPositionBits() != packed) { Console.WriteLine("FAIL: UpdateRawPosition/GetRawPositionBits"); return 1; }

            // 7b. 幅值通道 + 符号位分别读取后重新合成，可完整还原
            uint magX = data.GetSingleRawPos(Axis.X);
            uint signX = data.GetSign(Axis.X);
            if (Converter.ToFloat<DefaultCodecProfile>(magX | (signX << 20)) != x)
            { Console.WriteLine("FAIL: GetRawPos/GetSign X"); return 1; }

            // 7c. SetRawPos 只写幅值通道、不触碰符号位；SetSign 只写符号位、不触碰幅值通道
            data.SetRawPos(Axis.Y, 0x100000); // 超出 20 位 -> 无操作
            if (data.GetRawPositionBits() != packed) { Console.WriteLine("FAIL: SetRawPos out-of-range guard"); return 1; }
            data.SetRawPos(Axis.Y, 42000u); // 42f 的幅值刻度
            if (data.GetSign(Axis.Y) != 1u || data.GetSingleRawPos(Axis.Y) != 42000u)
            { Console.WriteLine("FAIL: SetRawPos must keep Y sign and write mag=42000"); return 1; }
            data.SetSign(Axis.Y, 0u);
            if (data.GetSingleRawPos(Axis.Y) != 42000u || data.GetSign(Axis.Y) != 0u)
            { Console.WriteLine("FAIL: SetSign must keep magnitude"); return 1; }
            Converter.UnpackPosition<DefaultCodecProfile>(data.GetRawPositionBits(), out float x2, out float y2, out float z2);
            if (x2 != x || z2 != z || Math.Abs(y2 - 42f) > 0.001f)
            { Console.WriteLine($"FAIL: SetRawPos/SetSign -> ({x2},{y2},{z2})"); return 1; }

            // 7d. 符号翻转：幅值不变、数值取反
            uint zMag = data.GetSingleRawPos(Axis.Z);
            uint zSign = data.GetSign(Axis.Z);
            data.SetSign(Axis.Z, 1u - zSign);
            if (data.GetSingleRawPos(Axis.Z) != zMag || data.GetSign(Axis.Z) == zSign)
            { Console.WriteLine("FAIL: Z sign flip"); return 1; }
            Converter.UnpackPosition<DefaultCodecProfile>(data.GetRawPositionBits(), out _, out _, out float z3);
            if (Math.Abs(z3 + 100f) > 0.001f) { Console.WriteLine($"FAIL: Z flip decode {z3}"); return 1; }

            // 7e. 镜像技巧：整体翻转三轴符号（一条异或），原始坐标 -> 取反坐标
            ulong mirrored = packed ^ MirrorBits;
            Converter.UnpackPosition<DefaultCodecProfile>(mirrored, out float mx, out float my, out float mz);
            if (Math.Abs(mx + ox) > 0.001f || Math.Abs(my + oy) > 0.001f || Math.Abs(mz + oz) > 0.001f)
            { Console.WriteLine($"FAIL: mirror -> ({mx},{my},{mz})"); return 1; }

            // 7f. UpdateRawPosition 保留 bit60~62 符号通道、强制清除保留位 bit63
            data.UpdateRawPosition(0xFFFFFFFFFFFFFFFFUL);
            if (data.GetRawPositionBits() != 0x7FFFFFFFFFFFFFFFUL)
            { Console.WriteLine($"FAIL: UpdateRawPosition mask: 0x{data.GetRawPositionBits():X16}"); return 1; }

            int size = System.Runtime.InteropServices.Marshal.SizeOf<DensePosition>();
            Console.WriteLine($"sizeof(DensePosition) = {size}");
            if (size != 8) { Console.WriteLine("FAIL: size != 8"); return 1; }

            listener.Flush();
            Console.WriteLine("ALL PASS");
            return 0;
        }
    }
}
