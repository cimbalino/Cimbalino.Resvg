using System.Numerics;

namespace Cimbalino.Resvg.Tests;

public class RenderTests
{
    [Theory]
    [InlineData(ResvgPixelFormat.Bgra8888, new byte[] { 0, 0, 255, 255 })]
    [InlineData(ResvgPixelFormat.Rgba8888, new byte[] { 255, 0, 0, 255 })]
    public void Render_writes_requested_channel_order(ResvgPixelFormat format, byte[] expected)
    {
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        var bitmap = doc.Render(4, 2, format);

        Assert.Equal(format, bitmap.Format);
        Assert.Equal(16, bitmap.Stride);
        Assert.Equal(expected, bitmap.Pixels[..4]);
        Assert.Equal(expected, bitmap.Pixels[^4..]);
    }

    [Fact]
    public void Render_writes_premultiplied_or_straight_alpha()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.HalfTransparentOrange);

        var premultiplied = TestSvgs.PixelBgra(doc.Render(2, 2, ResvgPixelFormat.Bgra8888, ResvgAlphaMode.Premultiplied), 0, 0);
        var straight = TestSvgs.PixelBgra(doc.Render(2, 2, ResvgPixelFormat.Bgra8888, ResvgAlphaMode.Straight), 0, 0);

        // #ff8000 at alpha 128.
        Assert.InRange(premultiplied.A, 127, 128);
        Assert.InRange(premultiplied.R, 127, 128);
        Assert.InRange(premultiplied.G, 63, 65);
        Assert.Equal(0, premultiplied.B);

        Assert.Equal(premultiplied.A, straight.A);
        Assert.Equal(255, straight.R);
        Assert.InRange(straight.G, 127, 129);
        Assert.Equal(0, straight.B);
    }

    [Fact]
    public void Render_into_span_respects_stride_and_keeps_padding()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        const int stride = 24;
        var buffer = Enumerable.Repeat((byte)0xAA, (stride * 1) + 16).ToArray();

        doc.Render(buffer, 4, 2, stride);

        Assert.Equal(new byte[] { 0, 0, 255, 255 }, buffer[..4]);
        Assert.All(buffer[16..24], b => Assert.Equal(0xAA, b));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, buffer[24..28]);
    }

    [Fact]
    public void Render_overwrites_previous_buffer_contents_with_transparency()
    {
        using var doc = ResvgDocument.Parse("""<svg xmlns="http://www.w3.org/2000/svg" width="2" height="1"/>""");
        var buffer = Enumerable.Repeat((byte)0x55, 8).ToArray();

        doc.Render(buffer, 2, 1, 8);

        Assert.All(buffer, b => Assert.Equal(0, b));
    }

    [Fact]
    public void GetFitTransform_scales_uniformly_and_centers()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);

        var transform = doc.GetFitTransform(40, 40);
        var bitmap = doc.Render(40, 40, transform: transform);

        // 10x20 scaled by 2 to 20x40, centred: x in [10, 30).
        Assert.Equal(0, TestSvgs.PixelBgra(bitmap, 5, 20).A);
        Assert.Equal((255, 0, 0, 255), TestSvgs.PixelBgra(bitmap, 20, 20));
        Assert.Equal(0, TestSvgs.PixelBgra(bitmap, 35, 20).A);
    }

    [Fact]
    public void GetFitTransform_can_stretch()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        var bitmap = doc.Render(40, 40, transform: doc.GetFitTransform(40, 40, preserveAspectRatio: false));
        Assert.Equal(255, TestSvgs.PixelBgra(bitmap, 1, 20).A);
        Assert.Equal(255, TestSvgs.PixelBgra(bitmap, 38, 20).A);
    }

    [Fact]
    public void Render_applies_custom_transform()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        var bitmap = doc.Render(8, 4, transform: Matrix3x2.CreateTranslation(4, 2));
        Assert.Equal(0, TestSvgs.PixelBgra(bitmap, 0, 0).A);
        Assert.Equal(255, TestSvgs.PixelBgra(bitmap, 5, 3).A);
    }

    [Theory]
    [InlineData(100, 100, 50, 100)]
    [InlineData(256, 64, 32, 64)]
    [InlineData(1, 1, 1, 1)]
    public void RenderToFit_keeps_aspect_ratio(int maxWidth, int maxHeight, int expectedWidth, int expectedHeight)
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        var bitmap = doc.RenderToFit(maxWidth, maxHeight);

        Assert.Equal(expectedWidth, bitmap.Width);
        Assert.Equal(expectedHeight, bitmap.Height);
        Assert.Equal(bitmap.Width * bitmap.Height * 4, bitmap.Pixels.Length);
        Assert.Equal((255, 0, 0, 255), TestSvgs.PixelBgra(bitmap, bitmap.Width / 2, bitmap.Height / 2));
    }

    [Theory]
    [InlineData(100, 100, 50, 100)]
    [InlineData(256, 64, 32, 64)]
    [InlineData(1, 1, 1, 1)]
    public void GetFitSize_matches_RenderToFit(int maxWidth, int maxHeight, int expectedWidth, int expectedHeight)
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        var size = doc.GetFitSize(maxWidth, maxHeight);

        Assert.Equal(new System.Drawing.Size(expectedWidth, expectedHeight), size);
        var bitmap = doc.RenderToFit(maxWidth, maxHeight);
        Assert.Equal((bitmap.Width, bitmap.Height), (size.Width, size.Height));
    }

    [Theory]
    [InlineData(100_000, 64, 32, 64)]
    [InlineData(32, int.MaxValue, 32, 64)]
    [InlineData(int.MaxValue, int.MaxValue, 1_073_741_824, int.MaxValue)]
    public void GetFitSize_accepts_maximums_beyond_the_render_limits(int maxWidth, int maxHeight, int expectedWidth, int expectedHeight)
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        Assert.Equal(new System.Drawing.Size(expectedWidth, expectedHeight), doc.GetFitSize(maxWidth, maxHeight));
    }

    [Fact]
    public void RenderToFit_accepts_maximums_beyond_the_render_limits()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);

        var bitmap = doc.RenderToFit(100_000, 64);
        Assert.Equal((32, 64), (bitmap.Width, bitmap.Height));

        var buffer = new byte[32 * 64 * 4];
        Assert.Equal(new System.Drawing.Size(32, 64), doc.RenderToFit(buffer, int.MaxValue, 64));
    }

    [Fact]
    public void RenderToFit_rejects_fitted_sizes_beyond_the_render_limits()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        Assert.Equal(new System.Drawing.Size(50_000, 100_000), doc.GetFitSize(100_000, 100_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.RenderToFit(100_000, 100_000));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    public void GetFitSize_rejects_non_positive_maximums(int maxWidth, int maxHeight)
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.GetFitSize(maxWidth, maxHeight));
    }

    [Fact]
    public void RenderToFit_into_buffer_matches_bitmap()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        var expected = doc.RenderToFit(64, 64);
        var buffer = new byte[64 * 64 * 4];

        var size = doc.RenderToFit(buffer, 64, 64);

        Assert.Equal((expected.Width, expected.Height), (size.Width, size.Height));
        Assert.Equal(expected.Pixels, buffer.AsSpan(0, expected.Pixels.Length).ToArray());
    }

    [Fact]
    public void RenderToFit_into_buffer_uses_given_stride()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        var expected = doc.RenderToFit(64, 64);
        const int stride = 64 * 4;
        var buffer = new byte[stride * 64];
        buffer.AsSpan().Fill(0xCD);

        var size = doc.RenderToFit(buffer, 64, 64, stride);

        var rowBytes = size.Width * 4;
        for (var y = 0; y < size.Height; y++)
        {
            Assert.Equal(expected.Pixels.AsSpan(y * rowBytes, rowBytes).ToArray(), buffer.AsSpan(y * stride, rowBytes).ToArray());
            Assert.All(buffer.AsSpan((y * stride) + rowBytes, stride - rowBytes).ToArray(), b => Assert.Equal(0xCD, b));
        }
    }

    [Fact]
    public void RenderToFit_into_buffer_rejects_small_buffers()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        Assert.Throws<ArgumentException>(() => doc.RenderToFit(new byte[(32 * 64 * 4) - 1], 64, 64));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    [InlineData(ResvgDocument.MaxRenderDimension + 1, 1)]
    [InlineData(ResvgDocument.MaxRenderDimension, ResvgDocument.MaxRenderDimension)]
    public void Render_rejects_invalid_sizes(int width, int height)
    {
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.Render(width, height));
    }

    [Fact]
    public void Render_rejects_small_buffers_and_strides()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        Assert.Throws<ArgumentException>(() => doc.Render(new byte[31], 4, 2, 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.Render(new byte[64], 4, 2, 15));
    }

    [Fact]
    public void Render_after_dispose_throws()
    {
        var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        doc.Dispose();
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => doc.Render(4, 2));
    }

    [Fact]
    public void Render_is_thread_safe()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        var expected = doc.RenderToFit(64, 64).Pixels;

        Parallel.For(0, 64, _ => Assert.Equal(expected, doc.RenderToFit(64, 64).Pixels));
    }
}
