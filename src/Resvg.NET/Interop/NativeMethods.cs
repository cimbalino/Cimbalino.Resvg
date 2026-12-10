using System.Runtime.InteropServices;

namespace Resvg.Interop;

/// <summary>P/Invoke declarations for the native <c>resvg_net</c> library.</summary>
internal static unsafe partial class NativeMethods
{
    internal const string LibraryName = "resvg_net";

    /// <summary>Must match <c>ABI_VERSION</c> in src/resvg_net/src/lib.rs.</summary>
    internal const uint ExpectedAbiVersion = 1;

    [LibraryImport(LibraryName, EntryPoint = "rvn_abi_version")]
    internal static partial uint AbiVersion();

    [LibraryImport(LibraryName, EntryPoint = "rvn_version")]
    internal static partial byte* Version();

    [LibraryImport(LibraryName, EntryPoint = "rvn_resvg_version")]
    internal static partial byte* ResvgVersion();

    [LibraryImport(LibraryName, EntryPoint = "rvn_last_error_message")]
    internal static partial byte* LastErrorMessage();

    [LibraryImport(LibraryName, EntryPoint = "rvn_fontdb_new")]
    internal static partial ResvgStatus FontDbNew(uint loadSystemFonts, out FontDatabaseHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "rvn_fontdb_load_font_data")]
    internal static partial ResvgStatus FontDbLoadFontData(FontDatabaseHandle db, byte* data, nuint length);

    [LibraryImport(LibraryName, EntryPoint = "rvn_fontdb_load_font_file", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial ResvgStatus FontDbLoadFontFile(FontDatabaseHandle db, string path);

    [LibraryImport(LibraryName, EntryPoint = "rvn_fontdb_free")]
    internal static partial void FontDbFree(nint db);

    [LibraryImport(LibraryName, EntryPoint = "rvn_document_parse")]
    internal static partial ResvgStatus DocumentParse(
        byte* data,
        nuint length,
        RvnOptions* options,
        FontDatabaseHandle fontDb,
        out SvgDocumentHandle document);

    /// <summary>Overload for parsing without a font database (the SafeHandle marshaller rejects null).</summary>
    [LibraryImport(LibraryName, EntryPoint = "rvn_document_parse")]
    internal static partial ResvgStatus DocumentParse(
        byte* data,
        nuint length,
        RvnOptions* options,
        nint noFontDb,
        out SvgDocumentHandle document);

    [LibraryImport(LibraryName, EntryPoint = "rvn_document_size")]
    internal static partial ResvgStatus DocumentSize(SvgDocumentHandle document, out float width, out float height);

    [LibraryImport(LibraryName, EntryPoint = "rvn_render")]
    internal static partial ResvgStatus Render(
        SvgDocumentHandle document,
        float* transform,
        uint width,
        uint height,
        uint stride,
        uint format,
        uint alpha,
        byte* buffer,
        nuint bufferLength);

    [LibraryImport(LibraryName, EntryPoint = "rvn_document_free")]
    internal static partial void DocumentFree(nint document);
}

/// <summary>Mirror of <c>RvnOptions</c> in src/resvg_net/src/lib.rs. Field order and types must match.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RvnOptions
{
    public float Dpi;
    public float FontSize;
    public nint FontFamily;
    public nint Languages;
    public uint ShapeRendering;
    public uint TextRendering;
    public uint ImageRendering;
    public float DefaultWidth;
    public float DefaultHeight;
    public nint StyleSheet;
    public nint ResourcesDir;
    public uint AllowExternalFiles;
}

internal sealed class FontDatabaseHandle : SafeHandle
{
    public FontDatabaseHandle()
        : base(nint.Zero, ownsHandle: true)
    {
    }

    public override bool IsInvalid => handle == nint.Zero;

    protected override bool ReleaseHandle()
    {
        NativeMethods.FontDbFree(handle);
        return true;
    }
}

internal sealed class SvgDocumentHandle : SafeHandle
{
    public SvgDocumentHandle()
        : base(nint.Zero, ownsHandle: true)
    {
    }

    public override bool IsInvalid => handle == nint.Zero;

    protected override bool ReleaseHandle()
    {
        NativeMethods.DocumentFree(handle);
        return true;
    }
}
