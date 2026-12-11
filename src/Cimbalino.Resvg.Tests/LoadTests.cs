using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace Cimbalino.Resvg.Tests;

public class LoadTests
{
    [Fact]
    public void Library_reports_versions()
    {
        var expected = typeof(LoadTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "ResvgVersion").Value;
        Assert.Equal(expected, ResvgLibrary.ResvgVersion);
        Assert.False(string.IsNullOrWhiteSpace(ResvgLibrary.Version));
    }

    [Fact]
    public void Parse_reads_size_from_width_and_height()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        Assert.Equal(4, doc.Width);
        Assert.Equal(2, doc.Height);
    }

    [Fact]
    public void Parse_reads_size_from_viewBox()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.TallBlue);
        Assert.Equal(10, doc.Width);
        Assert.Equal(20, doc.Height);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not svg")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"0\" height=\"0\"/>")]
    public void Parse_rejects_invalid_documents(string svg)
    {
        var ex = Assert.Throws<ResvgException>(() => ResvgDocument.Parse(svg));
        Assert.Equal(ResvgStatus.ParseError, ex.Status);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact]
    public void Load_rejects_non_utf8_data()
    {
        var ex = Assert.Throws<ResvgException>(() => ResvgDocument.Load(new byte[] { 0xFF, 0xFE, 0x3C, 0x00 }));
        Assert.Equal(ResvgStatus.ParseError, ex.Status);
    }

    [Fact]
    public void Load_accepts_svgz()
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(TestSvgs.RedSquare));
        }

        using var doc = ResvgDocument.Load(compressed.ToArray());
        Assert.Equal(4, doc.Width);
    }

    [Fact]
    public void Load_accepts_utf8_byte_order_mark()
    {
        var data = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(TestSvgs.RedSquare)).ToArray();
        using var doc = ResvgDocument.Load(data);
        Assert.Equal(4, doc.Width);
    }

    [Fact]
    public void Load_reads_non_seekable_stream_from_current_position()
    {
        var bytes = Encoding.UTF8.GetBytes("JUNK" + TestSvgs.RedSquare);
        using var inner = new MemoryStream(bytes, writable: false);
        inner.Position = 4;
        using var stream = new NonSeekableStream(inner);

        using var doc = ResvgDocument.Load(stream);
        Assert.Equal(4, doc.Width);
    }

    [Fact]
    public void Load_reads_memory_stream_from_current_position()
    {
        var stream = new MemoryStream();
        stream.Write(Encoding.UTF8.GetBytes("JUNK" + TestSvgs.RedSquare));
        stream.Position = 4;

        using var doc = ResvgDocument.Load(stream);
        Assert.Equal(4, doc.Width);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void Load_reads_large_non_seekable_stream()
    {
        // Larger than the initial read buffer, so it has to grow several times.
        using var stream = new NonSeekableStream(new MemoryStream(LargeSvg(), writable: false));

        using var doc = ResvgDocument.Load(stream);
        Assert.Equal(4, doc.Width);
    }

    [Fact]
    public void Load_reads_file_stream_from_current_position()
    {
        var path = Path.Combine(Path.GetTempPath(), $"resvg-net-{Guid.NewGuid():N}.svg");
        File.WriteAllBytes(path, [.. "JUNK"u8, .. LargeSvg()]);
        try
        {
            using var stream = File.OpenRead(path);
            stream.Position = 4;

            using var doc = ResvgDocument.Load(stream);
            Assert.Equal(4, doc.Width);
            Assert.Equal(stream.Length, stream.Position);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_reads_memory_stream_from_current_position()
    {
        var stream = new MemoryStream();
        stream.Write(Encoding.UTF8.GetBytes("JUNK" + TestSvgs.RedSquare));
        stream.Position = 4;

        using var doc = await ResvgDocument.LoadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(4, doc.Width);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public async Task LoadAsync_reads_large_non_seekable_stream()
    {
        using var stream = new NonSeekableStream(new MemoryStream(LargeSvg(), writable: false));

        using var doc = await ResvgDocument.LoadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(4, doc.Width);
    }

    [Fact]
    public async Task LoadAsync_rejects_invalid_documents()
    {
        using var stream = new NonSeekableStream(new MemoryStream("not svg"u8.ToArray(), writable: false));

        var ex = await Assert.ThrowsAsync<ResvgException>(() => ResvgDocument.LoadAsync(stream, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(ResvgStatus.ParseError, ex.Status);
    }

    [Fact]
    public async Task LoadAsync_honours_cancellation()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(TestSvgs.RedSquare));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ResvgDocument.LoadAsync(stream, cancellationToken: cts.Token));
    }

    [Fact]
    public void LoadFile_reads_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"resvg-net-{Guid.NewGuid():N}.svg");
        File.WriteAllText(path, TestSvgs.RedSquare);
        try
        {
            using var doc = ResvgDocument.LoadFile(path);
            Assert.Equal(2, doc.Height);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Options_change_unit_conversion()
    {
        const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="1in" height="1in"/>""";
        using var at96 = ResvgDocument.Parse(svg);
        using var at192 = ResvgDocument.Parse(svg, new ResvgOptions { Dpi = 192 });
        Assert.Equal(96, at96.Width);
        Assert.Equal(192, at192.Width);
    }

    /// <summary>A valid SVG of about 100 KB: <see cref="TestSvgs.RedSquare"/> after a long comment.</summary>
    private static byte[] LargeSvg() => Encoding.UTF8.GetBytes($"<!--{new string('x', 100_000)}-->{TestSvgs.RedSquare}");

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
