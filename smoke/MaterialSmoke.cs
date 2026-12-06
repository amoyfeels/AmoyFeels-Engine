#:package Ahwoo.Brutal.ShaderC@2026.10.3
// MaterialSmoke — headless verification of the M7 materials & effects layer
// (AmoyFeels.Render): shader compilation, the custom-material contract, MaterialParams,
// the SPIR-V gate, and blend/effect defaults. No window, no GPU, no devices: ShaderC is
// CPU-side and Spirv.Validate is pure. The GPU paths (blend pipelines, palette draws,
// flash/desaturate) are covered by Render2DSmoke + the demo selftest's fx markers.
//
// Note on FromSpirv: Material2D.FromSpirv / Renderer.CreateMaterialFromSpirv call
// Spirv.Validate BEFORE any GPU work — the garbage-rejection tested here is the exact
// gate the shipping (precompiled-shader) path uses.
//
// Run from the repo root:  dotnet run smoke/MaterialSmoke.cs

#:project ../src/AmoyFeels.Render/AmoyFeels.Render.csproj
#:property AllowUnsafeBlocks=true

using System.Runtime.CompilerServices;
using AmoyFeels.Render;
using AmoyFeels.Numerics;
using Brutal.ShaderCApi;

RunChecks();

static unsafe void RunChecks()
{
    var passed = 0;
    var failed = 0;

    void Check(bool ok, string name)
    {
        if (ok)
        {
            passed++;
            Console.WriteLine($"  ok  {name}");
        }
        else
        {
            failed++;
            Console.WriteLine($"FAIL  {name}");
        }
    }

    byte[] CompileFragment(ReadOnlySpan<byte> glsl)
    {
        using var compiler = ShaderC.CreateCompiler();
        using var options = ShaderC.CreateCompilerOptions();
        using var spirv = compiler.Compile(glsl, ShaderKind.FragmentShader, "shader"u8, "main"u8, options);
        return new ReadOnlySpan<byte>(spirv.GetBytes(), (int)spirv.GetLength()).ToArray();
    }

    // ---- 1. A custom fragment following the Shaders2D contract compiles to real SPIR-V.
    ReadOnlySpan<byte> customFragment =
        """
        #version 450

        layout(set = 0, binding = 0) uniform sampler2D uTexture;

        layout(location = 0) in vec2 vUv;
        layout(location = 1) in vec4 vColor;
        layout(location = 2) in vec2 vEffects;

        layout(location = 0) out vec4 outColor;

        layout(push_constant) uniform Push
        {
            mat4 proj;
            vec4 params[4];
        } pc;

        void main()
        {
            vec4 c = texture(uTexture, vUv) * vColor;
            outColor = vec4(c.rgb * pc.params[0].rgb, c.a);
        }
        """u8;

    var customSpirv = CompileFragment(customFragment);
    Check(customSpirv.Length > 0 && customSpirv.Length % 4 == 0, $"custom fragment compiles ({customSpirv.Length} B SPIR-V)");
    Spirv.Validate(customSpirv);
    Check(true, "compiled custom fragment passes Spirv.Validate");

    // ---- 2. The built-in palette-swap shader compiles and keeps its two-texture contract.
    var paletteSpirv = CompileFragment(BuiltInMaterials.PaletteSwapFragmentGlsl);
    Check(paletteSpirv.Length > 0, $"palette-swap fragment compiles ({paletteSpirv.Length} B SPIR-V)");
    Spirv.Validate(paletteSpirv);
    Check(BuiltInMaterials.PaletteSwapFragmentGlsl.IndexOf("set = 1"u8) >= 0
        && BuiltInMaterials.PaletteSwapFragmentGlsl.IndexOf("uPalette"u8) >= 0,
        "palette fragment samples the second texture at set 1 (uPalette)");
    Check(BuiltInMaterials.PaletteSwapFragmentGlsl.IndexOf("params[4]"u8) >= 0,
        "palette fragment declares the MaterialParams push block");

    // ---- 3. Bad GLSL fails loudly with the compiler's own message (customer DX).
    var threw = false;
    var message = "";
    try
    {
        CompileFragment("void main() { this is not glsl }"u8);
    }
    catch (Exception e)
    {
        threw = true;
        message = e.Message;
    }
    Check(threw && message.Length > 0, "broken GLSL throws ShaderC's exception (message non-empty)");

    // ---- 4. The SPIR-V gate rejects garbage before any GPU work (FromSpirv's first step).
    static bool Rejects(ReadOnlySpan<byte> code)
    {
        try
        {
            Spirv.Validate(code);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    Check(Rejects(ReadOnlySpan<byte>.Empty), "Spirv.Validate rejects empty input");
    Check(Rejects("not spirv at all, just text"u8), "Spirv.Validate rejects non-SPIR-V bytes");
    Check(Rejects([0x03, 0x02, 0x23, 0x07]), "Spirv.Validate rejects a truncated module (4-byte magic only)");
    Check(Rejects([0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]), "Spirv.Validate rejects wrong magic");

    // ---- 5. MaterialParams: layout size + the 4-slot indexer contract.
    Check(MaterialParams.SizeBytes == 64, "MaterialParams.SizeBytes is 64 (GLSL vec4 params[4])");
    Check(Unsafe.SizeOf<MaterialParams>() == MaterialParams.SizeBytes, "MaterialParams blittable size matches SizeBytes");

    var p = new MaterialParams();
    p[0] = new float4(1, 2, 3, 4);
    p[1] = new float4(5, 6, 7, 8);
    p[2] = new float4(9, 10, 11, 12);
    p[3] = new float4(13, 14, 15, 16);
    Check(p[0] == new float4(1, 2, 3, 4) && p[1] == new float4(5, 6, 7, 8)
        && p[2] == new float4(9, 10, 11, 12) && p[3] == new float4(13, 14, 15, 16),
        "MaterialParams indexer round-trips all 4 slots");
    Check(p.P0 == p[0] && p.P3 == p[3], "MaterialParams fields and indexer agree");

    static bool OutOfRange(Action act)
    {
        try
        {
            act();
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return true;
        }
    }

    Check(OutOfRange(() => { _ = p[4]; }), "MaterialParams getter rejects slot 4");
    Check(OutOfRange(() => { _ = p[-1]; }), "MaterialParams getter rejects slot -1");
    Check(OutOfRange(() => p[4] = new float4(0, 0, 0, 0)), "MaterialParams setter rejects slot 4");

    // ---- 6. Blend modes + effect defaults (zeroed Sprite2D = today's behaviour).
    Check((int)BlendMode.Alpha == 0 && (int)BlendMode.Additive == 1 && (int)BlendMode.Multiply == 2,
        "BlendMode has Alpha/Additive/Multiply in order");
    var s = new Sprite2D();
    Check(s.Blend == BlendMode.Alpha && s.Flash == 0f && s.Desaturate == 0f,
        "Sprite2D zero-defaults: Blend=Alpha, Flash=0, Desaturate=0");

    Console.WriteLine();
    if (failed > 0)
    {
        Console.WriteLine($"MaterialSmoke FAILED ({failed} of {passed + failed} checks)");
        Environment.Exit(1);
    }

    Console.WriteLine($"MaterialSmoke OK ({passed} checks)");
}
