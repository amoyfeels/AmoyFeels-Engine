// macOS TCC / permission interop for AmoyFeels.
//
// Every symbol in this file was verified on the build machine (macOS 27.2 arm64)
// via runtime dlsym probes against the real frameworks — on-disk framework stubs
// live in the dyld shared cache and show no symbols to nm, so runtime resolution
// is the source of truth:
//   ApplicationServices : AXIsProcessTrusted, AXIsProcessTrustedWithOptions,
//                         kAXTrustedCheckOptionPrompt (data)
//   CoreGraphics        : CGPreflightScreenCaptureAccess, CGRequestScreenCaptureAccess,
//                         CGPreflightListenEventAccess, CGRequestListenEventAccess
//   CoreFoundation      : CFStringCreateWithCString, CFDictionaryCreate, CFRelease,
//                         kCFBooleanTrue (data), kCFTypeDictionary*CallBacks (data)
//   AVFoundation        : AVMediaTypeAudio (data), AVMediaTypeVideo (data),
//                         class "AVCaptureDevice" (objc)
//   libobjc             : objc_getClass, sel_registerName, objc_msgSend
//
// Data symbols (constants) cannot be imported as functions; they are resolved at
// runtime with NativeLibrary.GetExport + Marshal.ReadIntPtr (AOT-safe, no
// reflection). objc_msgSend is called through explicit per-signature imports —
// never reflection dispatch.

using System.Runtime.InteropServices;

namespace AmoyFeels;

internal static unsafe partial class TccNative
{
    private const uint KCFStringEncodingUTF8 = 0x08000100;

    // ---- ApplicationServices (HIServices): Accessibility trust ----

    [LibraryImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    internal static partial byte AXIsProcessTrusted();

    [LibraryImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    internal static partial byte AXIsProcessTrustedWithOptions(nint options);

    // ---- CoreGraphics: screen recording + input monitoring ----

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    internal static partial byte CGPreflightScreenCaptureAccess();

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    internal static partial byte CGRequestScreenCaptureAccess();

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    internal static partial byte CGPreflightListenEventAccess();

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    internal static partial byte CGRequestListenEventAccess();

    // ---- CoreFoundation: strings and the AX options dictionary ----

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    internal static partial nint CFStringCreateWithCString(nint alloc, byte* cStr, uint encoding);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    internal static partial nint CFDictionaryCreate(
        nint alloc, nint* keys, nint* values, nint numValues, nint keyCallBacks, nint valueCallBacks);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    internal static partial void CFRelease(nint cf);

    // ---- Objective-C runtime (explicit signatures, no reflection dispatch) ----

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    internal static partial nint ObjcGetClass(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    internal static partial nint SelRegisterName(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_Ptr(nint receiver, nint sel);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_Ptr_Ptr(nint receiver, nint sel, nint arg1);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_Long_Ptr(nint receiver, nint sel, nint arg1);

    // ---- Runtime-resolved data symbols (cached, macOS only) ----

    private static readonly nint KcfBooleanTrue = ResolveRef(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", "kCFBooleanTrue");
    private static readonly nint KcfTypeDictKeyCallbacks = ResolveAddress(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", "kCFTypeDictionaryKeyCallBacks");
    private static readonly nint KcfTypeDictValueCallbacks = ResolveAddress(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", "kCFTypeDictionaryValueCallBacks");
    private static readonly nint KaxTrustedCheckOptionPrompt = ResolveRef(
        "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", "kAXTrustedCheckOptionPrompt");

    /// <summary>AVMediaTypeAudio CFString constant (verified present on this OS).</summary>
    internal static nint AVMediaTypeAudio => s_avAudio ??= ResolveRef(
        "/System/Library/Frameworks/AVFoundation.framework/AVFoundation", "AVMediaTypeAudio");

    /// <summary>AVMediaTypeVideo CFString constant (verified present on this OS).</summary>
    internal static nint AVMediaTypeVideo => s_avVideo ??= ResolveRef(
        "/System/Library/Frameworks/AVFoundation.framework/AVFoundation", "AVMediaTypeVideo");

    private static nint? s_avAudio;
    private static nint? s_avVideo;

    /// <summary>Dereferences a CFTypeRef variable (dlsym returns the variable's address).</summary>
    private static nint ResolveRef(string library, string symbol) =>
        Marshal.ReadIntPtr(ResolveAddress(library, symbol));

    private static nint ResolveAddress(string library, string symbol)
    {
        if (!OperatingSystem.IsMacOS())
            return 0;
        var handle = NativeLibrary.Load(library);
        return NativeLibrary.GetExport(handle, symbol);
    }

    /// <summary>Creates a temporary CFString (caller must CFRelease).</summary>
    internal static nint CfString(string value)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(value + "\0");
        fixed (byte* p = bytes)
            return CFStringCreateWithCString(0, p, KCFStringEncodingUTF8);
    }

    /// <summary>
    /// Builds the AXIsProcessTrustedWithOptions dictionary {"prompt": true} using
    /// kCFBooleanTrue. Returns 0 on non-macOS. Caller must CFRelease the result.
    /// </summary>
    internal static nint CreateAxCredentialPromptOptions()
    {
        if (!OperatingSystem.IsMacOS() || KaxTrustedCheckOptionPrompt == 0 || KcfBooleanTrue == 0)
            return 0;

        var key = KaxTrustedCheckOptionPrompt;
        var value = KcfBooleanTrue;
        return CFDictionaryCreate(0, &key, &value, 1, KcfTypeDictKeyCallbacks, KcfTypeDictValueCallbacks);
    }

    /// <summary>
    /// Best-effort "is this CFString constant usable". Resolved lazily; 0 when the
    /// symbol is absent (older/newer OS), letting callers degrade to the
    /// Settings-fallback path instead of crashing.
    /// </summary>
    internal static bool HasAvMediaTypes => OperatingSystem.IsMacOS() && AVMediaTypeAudio != 0 && AVMediaTypeVideo != 0;

    /// <summary>
    /// Queries AVCaptureDevice authorizationStatusForMediaType: via the objc
    /// runtime. Returns AVAuthorizationStatus as int (0 not determined,
    /// 1 restricted, 2 denied, 3 authorized), or -1 when unavailable.
    /// </summary>
    internal static int QueryAvAuthorization(nint mediaType)
    {
        if (!OperatingSystem.IsMacOS() || mediaType == 0)
            return -1;

        var cls = stackalloc byte[32];
        WriteName(cls, 32, "AVCaptureDevice");
        var selBuf = stackalloc byte[64];
        WriteName(selBuf, 64, "authorizationStatusForMediaType:");

        var c = ObjcGetClass(cls);
        if (c == 0)
            return -1;
        var s = SelRegisterName(selBuf);
        return checked((int)MsgSend_Long_Ptr(c, s, mediaType));
    }

    /// <summary>Opens a URL via /usr/bin/open (no AppKit dependency, works in any process).</summary>
    internal static void OpenUrl(string url)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/open", url)
        {
            UseShellExecute = false,
        })?.Dispose();
    }

    private static void WriteName(byte* buf, int capacity, string name)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(name);
        if (bytes.Length + 1 > capacity)
            throw new ArgumentException($"Native name '{name}' exceeds buffer capacity {capacity}.", nameof(name));
        for (var i = 0; i < bytes.Length; i++)
            buf[i] = bytes[i];
        buf[bytes.Length] = 0;
    }
}
