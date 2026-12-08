# SpacePacker


[简体中文](README.md) | [English](README_en.md)

---

SpacePacker is a hardware-friendly, data-oriented **Tri-axial Branchless Spatial Quantization (TBSQ)** library for .NET, designed with high generality in mind and no additional external dependencies.  


The core idea is to use bitwise operations to compress 3D floating-point position data into a `ulong` supported by .NET, greatly saving memory bandwidth and improving cache hit rates.    
Built on this design, the library also embraces a fixed-point approach: within an acceptable error margin (configurable in the project), stable data replay can be achieved.   

*Tips: This project is extracted from the author's personal private library and is maintained separately under its own MIT license, and contains AI-assisted or AI-generated code.*

### Core Features

*   **Compact Memory Layout**: `QuantPos` is an 8-byte, explicitly laid out (`LayoutKind.Explicit`) value type that wraps the 63-bit compressed coordinates as a strong type, ready to be embedded in any data structure with zero overhead.
*   **Externalized-Sign Encoding**: The magnitude field is always a pure 20-bit magnitude, with the sign living outside the field at bits 60~62 of the packed value. Negative and positive values share the same range; non-negative data keeps the sign bits at 0 — a natural unsigned usage with per-axis codes that are monotonic and directly comparable. This is naturally friendly to bitwise operations.
*   **Variable Precision**: Codec profiles declare a decimal step `Step` (e.g. `0.001f`) as the primary precision parameter; the converter derives the multiplication scale from it exactly once, so each conversion performs zero divisions. The default profile covers `±1048.575` with an exact `0.001` step.
*   **Compiler Constant Inlining**: The core converter `Converter` is designed around a generic codec profile (`ICodecProfile`) pattern, enabling JIT/AOT compilers to inline profile constants at compile time for zero-overhead conversion.
*   **Pure .NET Build**: Relies only on the BCL. Works in any .NET environment (.NET / .NET Core / .NET Framework / Mono), and can also be integrated directly as source files.

### Platform Requirements

| Item | Version / Target |
|---|---|
| Language version | C# 8.0+ |
| Target frameworks | `netstandard2.0` (compatibility baseline) / `net10.0` (modern target, multi-targeted) |
| Recommended runtime | .NET 10 (current LTS, supported until Nov 2028; .NET 8 ended support in Nov 2026) |
| Compiling SDK | Any Roslyn that supports C# 8 (any .NET SDK from ~2019 onward) |
| Compatibility surface | .NET Framework 4.6.1+ / .NET Core 2.0+ / .NET 5+ / Mono / Xamarin / Unity 2021.2+ |

### Encoding Model

The 20-bit magnitude budget per axis follows a conservation law: `2^20 = max range × (1 / Step)` — range and precision trade off against each other (≈ 10⁶ dynamic range).

Packed value layout (63 effective bits + 1 reserved):

| Bits | Content | Notes |
|---|---|---|
| bit63 | Reserved | always 0 |
| bit62 / bit61 / bit60 | Z / Y / X sign | 1 = negative, 0 = positive |
| bit59\~40 / bit39\~20 / bit19\~0 | Z / Y / X magnitude | 20-bit unsigned code point each (0 ~ 1048575) |

| Encoding semantics | Notes | Range |
|---|---|---|
| Sign-magnitude model | field is a pure 20-bit magnitude, sign at bits 60~62; exact zero, symmetric positive/negative | ±(1048575 × Step) |
| Non-negative data (unsigned usage) | sign bits stay 0; per-axis codes monotonic, directly comparable | [0, 1048575 × Step] |

A custom codec profile only needs to implement the interface property:

```csharp
public struct MyCodecProfile : ICodecProfile
{
    public readonly float Step => 0.01f;   // range ±10485.75, step 0.01
}
```

### Design Trade-offs: A Fixed-Point Quantization Model

This library currently adopts a **decimal-scaled fixed-point** design: the stored value is a pure integer code point `round(|v| × 1/Step)`, where `Step` is the scale, and the conservation law `2^20 = max range × (1 / Step)` is exactly the fixed-point bit-budget equation — all bits go to resolution, none to an exponent. The trade-offs against IEEE 754:

| Dimension | IEEE 754 float32 | This design |
|---|---|---|
| Dynamic range | ~±3.4×10³⁸ | ±max range (default ±1048.575) |
| Error model | Constant relative error, absolute error scales with magnitude | Constant absolute error (≤ 0.5 × Step), relative error varies with magnitude |
| Value domain | Dense, with edge representations (NaN / ±0 / subnormals) | Uniform grid, pure code-point space |
| Overflow | ±∞ | Collapses to 0 |

What is traded away — the exponent dimension and relative-error invariance — buys three things:

1.  **State re-synchronization (cross-device consistency)**: floating-point computation drift between devices (hardware, compiler optimization, evaluation-order differences) collapses into the same code point as long as it stays within half a step — every pack/sync erases sub-step divergence, naturally suited to lockstep networking and replays.
2.  **Exact integer semantics**: equality, hashing, sorting and delta encoding on code points are all exact — no unreliable floating-point equality checks.
3.  **A clean representation space**: edge bit patterns such as NaN payloads, ±0 and subnormals never enter the stored state.


### Quick Example

```csharp
using SpacePacker;

// Pack: 3 floats -> 1 ulong
ulong packed = Converter.PackPosition<DefaultCodecProfile>(12.5f, -3.25f, 100f);

// Unpack: 1 ulong -> 3 floats
Converter.UnpackPosition<DefaultCodecProfile>(packed, out float x, out float y, out float z);
```

### Use Cases

Suitable for maintaining large numbers of entities under Unity DOTS, high-frequency physics network synchronization, lean persistent storage, or any project with extreme demands on memory bandwidth and cache hit rates

### TODO

*   TODO: **Tiled fixed-point** (tile ID + block-local coordinates) — large-world range extension. At k=20 each tile spans 1048.576 m and local code points exactly fill the 20-bit magnitude lane; zero changes to the existing format, outer wrapping only.
*   TODO: **Block shared exponent** (block floating point) — entity-level shared exponent with pure-magnitude storage; an alternative path to ×2^k range.
*   TODO: **Configurable overflow semantics** — better collapse semantics and invalid-input detection are needed to maintain data safety.
