namespace Resvg.Tests;

internal static class TestSvgs
{
    public const string RedSquare =
        """<svg xmlns="http://www.w3.org/2000/svg" width="4" height="2"><rect width="4" height="2" fill="#ff0000"/></svg>""";

    /// <summary>Solid #ff8000 at 50% opacity.</summary>
    public const string HalfTransparentOrange =
        """<svg xmlns="http://www.w3.org/2000/svg" width="2" height="2"><rect width="2" height="2" fill="#ff8000" fill-opacity="0.5"/></svg>""";

    /// <summary>A 10x20 document filled with blue.</summary>
    public const string TallBlue =
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 20"><rect width="10" height="20" fill="#0000ff"/></svg>""";

    public static string Text(string fontFamily) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="200" height="60"><text x="10" y="45" font-family="{fontFamily}" font-size="40" fill="black">Hello</text></svg>""";

    public static (byte B, byte G, byte R, byte A) PixelBgra(SvgBitmap bitmap, int x, int y)
    {
        var i = (y * bitmap.Stride) + (x * 4);
        var p = bitmap.Pixels;
        return bitmap.Format == SvgPixelFormat.Bgra8888
            ? (p[i], p[i + 1], p[i + 2], p[i + 3])
            : (p[i + 2], p[i + 1], p[i], p[i + 3]);
    }

    public static bool HasVisiblePixels(SvgBitmap bitmap)
    {
        for (var i = 3; i < bitmap.Pixels.Length; i += 4)
        {
            if (bitmap.Pixels[i] != 0)
            {
                return true;
            }
        }

        return false;
    }
}
