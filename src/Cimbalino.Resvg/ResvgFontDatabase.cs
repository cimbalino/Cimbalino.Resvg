using Cimbalino.Resvg.Interop;

namespace Cimbalino.Resvg;

/// <summary>
/// A set of fonts used to render text in SVG documents.
/// </summary>
/// <remarks>
/// <para>
/// Fonts can be added until the database is first used to load a document; after that it is
/// frozen and shared, so a single instance can be used by any number of documents and threads.
/// </para>
/// <para>
/// When system fonts are included, scanning them is deferred until a document that actually
/// contains text is loaded, so documents without text never pay for it.
/// </para>
/// </remarks>
public sealed class ResvgFontDatabase : IDisposable
{
    private static readonly Lazy<ResvgFontDatabase> SystemInstance = new(() => new ResvgFontDatabase(includeSystemFonts: true, isShared: true));

    private readonly bool _isShared;

    /// <summary>Initializes a new instance of the <see cref="ResvgFontDatabase"/> class.</summary>
    /// <param name="includeSystemFonts"><see langword="true"/> to make the fonts installed on the system available.</param>
    public ResvgFontDatabase(bool includeSystemFonts = false)
        : this(includeSystemFonts, isShared: false)
    {
    }

    private ResvgFontDatabase(bool includeSystemFonts, bool isShared)
    {
        Native.EnsureLoaded();
        Native.Check(NativeMethods.FontDbNew(includeSystemFonts ? 1u : 0u, out var handle));
        Handle = handle;
        _isShared = isShared;
    }

    /// <summary>
    /// Gets a shared database containing the system fonts. This is the default for <see cref="ResvgOptions.FontDatabase"/>.
    /// Disposing it has no effect.
    /// </summary>
    public static ResvgFontDatabase System => SystemInstance.Value;

    internal FontDatabaseHandle Handle { get; }

    /// <summary>Adds a TrueType, OpenType or font collection file from memory.</summary>
    /// <param name="fontData">The font file contents.</param>
    /// <exception cref="ResvgException">The data is not a supported font, or the database is already in use.</exception>
    public unsafe void AddFont(ReadOnlySpan<byte> fontData)
    {
        ThrowIfShared();
        fixed (byte* data = fontData)
        {
            Native.Check(NativeMethods.FontDbLoadFontData(Handle, data, (nuint)fontData.Length));
        }
    }

    /// <summary>Adds a TrueType, OpenType or font collection file.</summary>
    /// <param name="path">The path of the font file.</param>
    /// <exception cref="ResvgException">The file cannot be read or is not a supported font, or the database is already in use.</exception>
    public void AddFontFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ThrowIfShared();
        Native.Check(NativeMethods.FontDbLoadFontFile(Handle, Path.GetFullPath(path)));
    }

    /// <summary>Releases the native font database. Documents already loaded with it are not affected.</summary>
    public void Dispose()
    {
        if (!_isShared)
        {
            Handle.Dispose();
        }
    }

    private void ThrowIfShared()
    {
        if (_isShared)
        {
            throw new InvalidOperationException("Fonts cannot be added to the shared system font database. Create a new ResvgFontDatabase instead.");
        }
    }
}
