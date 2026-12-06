using System.Runtime.InteropServices;
using AmoyFeels.Numerics;

namespace AmoyFeels.Render;

/// <summary>
/// The 64-byte parameter block handed to <see cref="Material2D"/> fragments through push
/// constants — GLSL reads it as <c>vec4 params[4]</c> at offsets 64..127 of the push block
/// (see <see cref="Shaders2D"/> for the full custom-material contract).
///
/// Declared as a mutable FIELD on <see cref="Material2D"/> so callers can write
/// <c>material.Params[i] = new float4(...)</c> directly. Values are snapshotted when the
/// batch flushes the material's sprites (per draw run), not at queue time.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct MaterialParams
{
    /// <summary>Byte size of the block — must match GLSL's vec4 params[4].</summary>
    public const int SizeBytes = 64;

    /// <summary>Slot 0 (GLSL: pc.params[0]).</summary>
    public float4 P0;

    /// <summary>Slot 1 (GLSL: pc.params[1]).</summary>
    public float4 P1;

    /// <summary>Slot 2 (GLSL: pc.params[2]).</summary>
    public float4 P2;

    /// <summary>Slot 3 (GLSL: pc.params[3]).</summary>
    public float4 P3;

    /// <summary>Gets or sets one of the four vec4 slots (0..3). Out-of-range throws.</summary>
    public float4 this[int index]
    {
        readonly get => index switch
        {
            0 => P0,
            1 => P1,
            2 => P2,
            3 => P3,
            _ => throw new ArgumentOutOfRangeException(nameof(index), index, "MaterialParams has 4 slots (0..3)."),
        };
        set
        {
            switch (index)
            {
                case 0: P0 = value; break;
                case 1: P1 = value; break;
                case 2: P2 = value; break;
                case 3: P3 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(index), index, "MaterialParams has 4 slots (0..3).");
            }
        }
    }
}
