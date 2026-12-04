namespace AmoyFeels.Text;

/// <summary>
/// Public hook exposing the FreeType interop layout self-check. The native struct views in
/// FreeTypeNative must match the C headers byte-for-byte on every ABI; this validates that
/// and throws on the first drift. TextAbiSmoke calls it (the structs themselves are internal).
/// </summary>
public static class TextNativeAbi
{
    /// <summary>Throws InvalidOperationException if any FreeType field offset drifted from the headers.</summary>
    public static void VerifyNativeLayouts() => FreeTypeNative.VerifyLayouts();

    /// <summary>True when the running ABI treats C `long` as 8 bytes (LP64); false on Windows (LLP64).</summary>
    public static bool NativeLongIs64 => FreeTypeNative.Long64;
}
