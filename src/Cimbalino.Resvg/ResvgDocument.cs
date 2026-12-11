using System.Buffers;
using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using Cimbalino.Resvg.Interop;

namespace Cimbalino.Resvg;

/// <summary>
/// A parsed SVG or SVGZ document that can be rendered to pixels.
/// </summary>
/// <remarks>
/// A document is immutable once loaded: it can be rendered any number of times, from any number
/// of threads at once. Dispose it to release its native memory promptly.
/// </remarks>
public sealed class ResvgDocument : IDisposable
{
    /// <summary>The largest width or height that can be rendered.</summary>
    public const int MaxRenderDimension = 16_384;

    /// <summary>The largest number of pixels (width × height) that can be rendered.</summary>
    public const long MaxRenderPixels = 1L << 26;

    private readonly SvgDocumentHandle _handle;

    private ResvgDocument(SvgDocumentHandle handle)
    {
        _handle = handle;
        Native.Check(NativeMethods.DocumentSize(handle, out var width, out var height));
        Width = width;
        Height = height;
    }

    /// <summary>Gets the document width in pixels, as defined by its <c>width</c> attribute or <c>viewBox</c>.</summary>
    public float Width { get; }

    /// <summary>Gets the document height in pixels, as defined by its <c>height</c> attribute or <c>viewBox</c>.</summary>
    public float Height { get; }

    /// <summary>Loads a document from SVG or SVGZ (gzip-compressed SVG) data.</summary>
    /// <param name="data">The file contents.</param>
    /// <param name="options">Loading options, or <see langword="null"/> for <see cref="ResvgOptions.Default"/>.</param>
    /// <returns>The loaded document.</returns>
    /// <exception cref="ResvgException">The data is not a valid SVG document.</exception>
    public static unsafe ResvgDocument Load(ReadOnlySpan<byte> data, ResvgOptions? options = null)
    {
        Native.EnsureLoaded();
        options ??= ResvgOptions.Default;

        var native = new RvnOptions
        {
            Dpi = options.Dpi,
            FontSize = options.DefaultFontSize,
            ShapeRendering = (uint)options.ShapeRendering,
            TextRendering = (uint)options.TextRendering,
            ImageRendering = (uint)options.ImageRendering,
            DefaultWidth = options.DefaultWidth,
            DefaultHeight = options.DefaultHeight,
            AllowExternalFiles = options.AllowExternalFiles ? 1u : 0u,
        };

        try
        {
            // Allocated inside the try so the finally frees whatever was converted if one throws.
            native.FontFamily = (nint)Utf8StringMarshaller.ConvertToUnmanaged(options.DefaultFontFamily);
            native.Languages = (nint)Utf8StringMarshaller.ConvertToUnmanaged(options.Languages is { Count: > 0 } languages ? string.Join(",", languages) : null);
            native.StyleSheet = (nint)Utf8StringMarshaller.ConvertToUnmanaged(options.StyleSheet);
            native.ResourcesDir = (nint)Utf8StringMarshaller.ConvertToUnmanaged(options.ResourcesDirectory);

            fixed (byte* ptr = data)
            {
                SvgDocumentHandle handle;
                Native.Check(options.FontDatabase is { } fonts
                    ? NativeMethods.DocumentParse(ptr, (nuint)data.Length, &native, fonts.Handle, out handle)
                    : NativeMethods.DocumentParse(ptr, (nuint)data.Length, &native, 0, out handle));

                try
                {
                    return new ResvgDocument(handle);
                }
                catch
                {
                    handle.Dispose();
                    throw;
                }
            }
        }
        finally
        {
            Utf8StringMarshaller.Free((byte*)native.FontFamily);
            Utf8StringMarshaller.Free((byte*)native.Languages);
            Utf8StringMarshaller.Free((byte*)native.StyleSheet);
            Utf8StringMarshaller.Free((byte*)native.ResourcesDir);
        }
    }

    /// <summary>Loads a document from a stream of SVG or SVGZ data. The stream is read to its end.</summary>
    /// <param name="stream">The stream to read.</param>
    /// <param name="options">Loading options, or <see langword="null"/> for <see cref="ResvgOptions.Default"/>.</param>
    /// <returns>The loaded document.</returns>
    /// <exception cref="ResvgException">The data is not a valid SVG document.</exception>
    public static ResvgDocument Load(Stream stream, ResvgOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (TryGetMemoryStreamBuffer(stream, out var data))
        {
            return Load(data, options);
        }

        var buffer = RentReadBuffer(stream);
        var length = 0;
        try
        {
            int read;
            while ((read = stream.Read(buffer, length, buffer.Length - length)) > 0)
            {
                length += read;
                if (length == buffer.Length)
                {
                    buffer = GrowReadBuffer(buffer);
                }
            }

            return Load(buffer.AsSpan(0, length), options);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Asynchronously loads a document from a stream of SVG or SVGZ data. The stream is read to its end.</summary>
    /// <param name="stream">The stream to read.</param>
    /// <param name="options">Loading options, or <see langword="null"/> for <see cref="ResvgOptions.Default"/>.</param>
    /// <param name="cancellationToken">A token to cancel reading the stream.</param>
    /// <returns>The loaded document.</returns>
    /// <remarks>Only reading the stream is asynchronous; the document is parsed on the calling thread once it has been read.</remarks>
    /// <exception cref="ResvgException">The data is not a valid SVG document.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ResvgDocument> LoadAsync(Stream stream, ResvgOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetMemoryStreamBuffer(stream, out var data))
        {
            return Load(data, options);
        }

        var buffer = RentReadBuffer(stream);
        var length = 0;
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                length += read;
                if (length == buffer.Length)
                {
                    buffer = GrowReadBuffer(buffer);
                }
            }

            return Load(buffer.AsSpan(0, length), options);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Loads a document from an SVG or SVGZ file.</summary>
    /// <param name="path">The file path.</param>
    /// <param name="options">
    /// Loading options, or <see langword="null"/> for <see cref="ResvgOptions.Default"/>. When
    /// <see cref="ResvgOptions.AllowExternalFiles"/> is enabled and no <see cref="ResvgOptions.ResourcesDirectory"/>
    /// is set, relative image paths are resolved against the file's directory.
    /// </param>
    /// <returns>The loaded document.</returns>
    /// <exception cref="ResvgException">The file is not a valid SVG document.</exception>
    public static ResvgDocument LoadFile(string path, ResvgOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= ResvgOptions.Default;
        if (options.AllowExternalFiles && options.ResourcesDirectory is null)
        {
            options = options with { ResourcesDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) };
        }

        return Load(File.ReadAllBytes(path), options);
    }

    /// <summary>Loads a document from SVG markup.</summary>
    /// <param name="svg">The SVG markup.</param>
    /// <param name="options">Loading options, or <see langword="null"/> for <see cref="ResvgOptions.Default"/>.</param>
    /// <returns>The loaded document.</returns>
    /// <exception cref="ResvgException">The markup is not a valid SVG document.</exception>
    public static ResvgDocument Parse(string svg, ResvgOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(svg);
        var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(svg.Length));
        try
        {
            var length = Encoding.UTF8.GetBytes(svg, buffer);
            return Load(buffer.AsSpan(0, length), options);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Gets a transform that scales the document to fit a <paramref name="width"/> × <paramref name="height"/> area.
    /// </summary>
    /// <param name="width">The width of the area.</param>
    /// <param name="height">The height of the area.</param>
    /// <param name="preserveAspectRatio">
    /// <see langword="true"/> to scale uniformly and center the document (the default);
    /// <see langword="false"/> to stretch it to fill the area.
    /// </param>
    /// <returns>The transform to pass to a Render method.</returns>
    public Matrix3x2 GetFitTransform(float width, float height, bool preserveAspectRatio = true)
    {
        var scaleX = width / Width;
        var scaleY = height / Height;
        if (!preserveAspectRatio)
        {
            return Matrix3x2.CreateScale(scaleX, scaleY);
        }

        var scale = Math.Min(scaleX, scaleY);
        return Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation((width - (Width * scale)) / 2, (height - (Height * scale)) / 2);
    }

    /// <summary>Renders the document into a caller-owned pixel buffer.</summary>
    /// <param name="destination">
    /// The buffer: <paramref name="height"/> rows of <paramref name="stride"/> bytes. Each row's first
    /// <c>width * 4</c> bytes are overwritten, transparent where nothing is drawn; any padding is left untouched.
    /// </param>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="stride">The number of bytes from one row to the next; at least <c>width * 4</c>.</param>
    /// <param name="format">The channel order to write.</param>
    /// <param name="alphaMode">Whether to write premultiplied or straight alpha.</param>
    /// <param name="transform">
    /// Maps document coordinates to image pixels, or <see langword="null"/> to draw the document at its own
    /// size at the top-left corner. See <see cref="GetFitTransform"/>.
    /// </param>
    /// <exception cref="ArgumentException">The dimensions are invalid or the buffer is too small.</exception>
    public unsafe void Render(
        Span<byte> destination,
        int width,
        int height,
        int stride,
        ResvgPixelFormat format = ResvgPixelFormat.Bgra8888,
        ResvgAlphaMode alphaMode = ResvgAlphaMode.Premultiplied,
        Matrix3x2? transform = null)
    {
        ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
        ValidateSize(width, height);
        if (stride < width * 4)
        {
            throw new ArgumentOutOfRangeException(nameof(stride), stride, "The stride must be at least width * 4.");
        }

        var required = ((long)stride * (height - 1)) + (width * 4L);
        if (destination.Length < required)
        {
            throw new ArgumentException($"The destination buffer holds {destination.Length} bytes, but {required} are required.", nameof(destination));
        }

        var values = stackalloc float[6];
        if (transform is { } m)
        {
            values[0] = m.M11;
            values[1] = m.M12;
            values[2] = m.M21;
            values[3] = m.M22;
            values[4] = m.M31;
            values[5] = m.M32;
        }

        fixed (byte* buffer = destination)
        {
            Native.Check(NativeMethods.Render(
                _handle,
                transform is null ? null : values,
                (uint)width,
                (uint)height,
                (uint)stride,
                (uint)format,
                (uint)alphaMode,
                buffer,
                (nuint)destination.Length));
        }
    }

    /// <summary>Renders the document into a new bitmap.</summary>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="format">The channel order.</param>
    /// <param name="alphaMode">Whether to produce premultiplied or straight alpha.</param>
    /// <param name="transform">
    /// Maps document coordinates to image pixels, or <see langword="null"/> to draw the document at its own
    /// size at the top-left corner. See <see cref="GetFitTransform"/>.
    /// </param>
    /// <returns>The rendered bitmap.</returns>
    public ResvgBitmap Render(
        int width,
        int height,
        ResvgPixelFormat format = ResvgPixelFormat.Bgra8888,
        ResvgAlphaMode alphaMode = ResvgAlphaMode.Premultiplied,
        Matrix3x2? transform = null)
    {
        ValidateSize(width, height);
        var pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        Render(pixels, width, height, width * 4, format, alphaMode, transform);
        return new ResvgBitmap(pixels, width, height, format, alphaMode);
    }

    /// <summary>
    /// Renders the document scaled to fit within <paramref name="maxWidth"/> × <paramref name="maxHeight"/>,
    /// keeping its aspect ratio. The bitmap has the scaled size, so it may be smaller than the maximum in one
    /// dimension. Useful for thumbnails.
    /// </summary>
    /// <param name="maxWidth">The largest width in pixels.</param>
    /// <param name="maxHeight">The largest height in pixels.</param>
    /// <param name="format">The channel order.</param>
    /// <param name="alphaMode">Whether to produce premultiplied or straight alpha.</param>
    /// <returns>The rendered bitmap.</returns>
    public ResvgBitmap RenderToFit(
        int maxWidth,
        int maxHeight,
        ResvgPixelFormat format = ResvgPixelFormat.Bgra8888,
        ResvgAlphaMode alphaMode = ResvgAlphaMode.Premultiplied)
    {
        var size = GetFitSize(maxWidth, maxHeight);
        return Render(size.Width, size.Height, format, alphaMode, GetFitTransform(size.Width, size.Height, preserveAspectRatio: false));
    }

    /// <summary>
    /// Renders the document scaled to fit within <paramref name="maxWidth"/> × <paramref name="maxHeight"/>,
    /// keeping its aspect ratio, into a caller-owned pixel buffer. The image has the size that
    /// <see cref="GetFitSize"/> returns, drawn at the buffer's top-left corner.
    /// </summary>
    /// <param name="destination">
    /// The buffer: as many rows of <paramref name="stride"/> bytes as the fitted height. A buffer of
    /// <c>maxWidth * maxHeight * 4</c> bytes is always large enough when <paramref name="stride"/> is not given.
    /// </param>
    /// <param name="maxWidth">The largest width in pixels.</param>
    /// <param name="maxHeight">The largest height in pixels.</param>
    /// <param name="stride">
    /// The number of bytes from one row to the next, or <see langword="null"/> for tightly packed rows
    /// (the fitted width × 4).
    /// </param>
    /// <param name="format">The channel order to write.</param>
    /// <param name="alphaMode">Whether to write premultiplied or straight alpha.</param>
    /// <returns>The size of the rendered image.</returns>
    /// <exception cref="ArgumentException">The dimensions are invalid or the buffer is too small.</exception>
    public Size RenderToFit(
        Span<byte> destination,
        int maxWidth,
        int maxHeight,
        int? stride = null,
        ResvgPixelFormat format = ResvgPixelFormat.Bgra8888,
        ResvgAlphaMode alphaMode = ResvgAlphaMode.Premultiplied)
    {
        var size = GetFitSize(maxWidth, maxHeight);
        Render(
            destination,
            size.Width,
            size.Height,
            stride ?? size.Width * 4,
            format,
            alphaMode,
            GetFitTransform(size.Width, size.Height, preserveAspectRatio: false));
        return size;
    }

    /// <summary>
    /// Gets the size that the <c>RenderToFit</c> methods render at: the document scaled to fit within
    /// <paramref name="maxWidth"/> × <paramref name="maxHeight"/>, keeping its aspect ratio. Use it to allocate
    /// a buffer of the exact size, such as a DIB section, before rendering.
    /// </summary>
    /// <param name="maxWidth">The largest width in pixels.</param>
    /// <param name="maxHeight">The largest height in pixels.</param>
    /// <returns>The fitted size, at least 1 × 1 pixel.</returns>
    /// <remarks>
    /// The maximum is only a bound, so it may exceed <see cref="MaxRenderDimension"/>: only the fitted size has to be
    /// within the render limits, which the <c>RenderToFit</c> methods check.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxWidth"/> or <paramref name="maxHeight"/> is not positive.</exception>
    public Size GetFitSize(int maxWidth, int maxHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHeight);

        // In double precision: the maximum can be as large as int.MaxValue, which a float cannot hold exactly.
        var scale = Math.Min(maxWidth / (double)Width, maxHeight / (double)Height);
        return new Size(
            (int)Math.Clamp(Math.Round(Width * scale), 1, maxWidth),
            (int)Math.Clamp(Math.Round(Height * scale), 1, maxHeight));
    }

    /// <summary>Releases the native document.</summary>
    public void Dispose() => _handle.Dispose();

    /// <summary>Gets the unread part of a <see cref="MemoryStream"/>'s buffer without copying it, and moves the stream to its end.</summary>
    private static bool TryGetMemoryStreamBuffer(Stream stream, out ArraySegment<byte> data)
    {
        if (stream is MemoryStream memory && memory.TryGetBuffer(out var buffer))
        {
            var start = (int)memory.Position;
            memory.Position = memory.Length;
            data = buffer[start..];
            return true;
        }

        data = default;
        return false;
    }

    /// <summary>
    /// Rents a buffer for reading <paramref name="stream"/> to its end: one byte larger than the remaining length
    /// when it is known, so the read that reports the end does not have to grow it.
    /// </summary>
    private static byte[] RentReadBuffer(Stream stream)
    {
        var remaining = stream.CanSeek ? Math.Max(0, stream.Length - stream.Position) : 0;
        return ArrayPool<byte>.Shared.Rent((int)Math.Clamp(remaining + 1, 4096, Array.MaxLength));
    }

    /// <summary>Rents a buffer twice the size of a full <paramref name="buffer"/>, copies it over and returns the old one.</summary>
    private static byte[] GrowReadBuffer(byte[] buffer)
    {
        if (buffer.Length >= Array.MaxLength)
        {
            throw new IOException("The stream is too large to load.");
        }

        var larger = ArrayPool<byte>.Shared.Rent((int)Math.Min((long)buffer.Length * 2, Array.MaxLength));
        buffer.CopyTo(larger, 0);
        ArrayPool<byte>.Shared.Return(buffer);
        return larger;
    }

    private static void ValidateSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaxRenderDimension);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaxRenderDimension);
        if ((long)width * height > MaxRenderPixels)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"{width}x{height} exceeds the maximum of {MaxRenderPixels} pixels.");
        }
    }
}
