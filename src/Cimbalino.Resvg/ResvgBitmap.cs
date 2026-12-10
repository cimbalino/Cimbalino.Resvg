namespace Cimbalino.Resvg;

/// <summary>The channel order of rendered pixels.</summary>
public enum ResvgPixelFormat
{
    /// <summary>Bytes in memory are R, G, B, A.</summary>
    Rgba8888 = 0,

    /// <summary>Bytes in memory are B, G, R, A, the layout of Windows 32-bit DIBs, <c>HBITMAP</c>s and WIC's <c>32bppPBGRA</c>.</summary>
    Bgra8888 = 1,
}

/// <summary>How the alpha channel relates to the colour channels of rendered pixels.</summary>
public enum ResvgAlphaMode
{
    /// <summary>Colour channels are multiplied by alpha. This is what most graphics APIs expect, including Windows thumbnails.</summary>
    Premultiplied = 0,

    /// <summary>Colour channels are independent of alpha (also called unassociated or non-premultiplied), as stored in PNG files.</summary>
    Straight = 1,
}

/// <summary>A rendered image: tightly packed rows of 32-bit pixels.</summary>
public sealed class ResvgBitmap
{
    internal ResvgBitmap(byte[] pixels, int width, int height, ResvgPixelFormat format, ResvgAlphaMode alphaMode)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Format = format;
        AlphaMode = alphaMode;
    }

    /// <summary>Gets the pixel data, <see cref="Height"/> rows of <see cref="Stride"/> bytes, top row first.</summary>
    public byte[] Pixels { get; }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the number of bytes in a row (always <c>Width * 4</c>).</summary>
    public int Stride => Width * 4;

    /// <summary>Gets the channel order.</summary>
    public ResvgPixelFormat Format { get; }

    /// <summary>Gets the alpha representation.</summary>
    public ResvgAlphaMode AlphaMode { get; }
}
