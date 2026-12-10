namespace Cimbalino.Resvg.Tests;

public class FontTests
{
    /// <summary>A font file present on the CI images of each OS, with its family name.</summary>
    private static (string Path, string Family)? FindTestFont()
    {
        (string Path, string Family)[] candidates =
        [
            (@"C:\Windows\Fonts\arial.ttf", "Arial"),
            ("/System/Library/Fonts/Supplemental/Arial.ttf", "Arial"),
            ("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "DejaVu Sans"),
            ("/usr/share/fonts/dejavu-sans-fonts/DejaVuSans.ttf", "DejaVu Sans"),
        ];
        return candidates.Where(c => File.Exists(c.Path)).Select(c => ((string, string)?)c).FirstOrDefault();
    }

    [Fact]
    public void Text_is_not_drawn_without_a_font_database()
    {
        using var doc = ResvgDocument.Parse(TestSvgs.Text("Arial"), new ResvgOptions { FontDatabase = null });
        Assert.False(TestSvgs.HasVisiblePixels(doc.Render(200, 60)));
    }

    public enum FontSource
    {
        File,
        Memory,
        System,
    }

    [Theory]
    [InlineData(FontSource.File)]
    [InlineData(FontSource.Memory)]
    [InlineData(FontSource.System)]
    public void Text_is_drawn_with_a_font_database(FontSource source)
    {
        var font = FindTestFont();
        Assert.SkipWhen(font is null, "No known test font found on this machine.");

        using var fonts = source == FontSource.System ? null : new ResvgFontDatabase();
        if (source == FontSource.File)
        {
            fonts!.AddFontFile(font.Value.Path);
        }
        else if (source == FontSource.Memory)
        {
            fonts!.AddFont(File.ReadAllBytes(font.Value.Path));
        }

        var options = fonts is null ? ResvgOptions.Default : new ResvgOptions { FontDatabase = fonts };
        using var doc = ResvgDocument.Parse(TestSvgs.Text(font.Value.Family), options);

        Assert.True(TestSvgs.HasVisiblePixels(doc.Render(200, 60)));
    }

    [Fact]
    public void AddFont_rejects_data_that_is_not_a_font()
    {
        using var fonts = new ResvgFontDatabase();
        var ex = Assert.Throws<ResvgException>(() => fonts.AddFont([1, 2, 3, 4]));
        Assert.Equal(ResvgStatus.InvalidArgument, ex.Status);
    }

    [Fact]
    public void AddFontFile_reports_missing_files()
    {
        using var fonts = new ResvgFontDatabase();
        var ex = Assert.Throws<ResvgException>(() => fonts.AddFontFile(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ttf")));
        Assert.Equal(ResvgStatus.IOError, ex.Status);
    }

    [Fact]
    public void Fonts_cannot_be_added_once_the_database_is_in_use()
    {
        using var fonts = new ResvgFontDatabase();
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare, new ResvgOptions { FontDatabase = fonts });

        var ex = Assert.Throws<ResvgException>(() => fonts.AddFont([1, 2, 3, 4]));
        Assert.Equal(ResvgStatus.InvalidState, ex.Status);
    }

    [Fact]
    public void Shared_system_database_cannot_be_changed_or_disposed()
    {
        Assert.Throws<InvalidOperationException>(() => ResvgFontDatabase.System.AddFont([1, 2, 3, 4]));
        ResvgFontDatabase.System.Dispose();
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare);
        Assert.Equal(4, doc.Width);
    }

    [Fact]
    public void Documents_outlive_their_font_database()
    {
        var fonts = new ResvgFontDatabase();
        using var doc = ResvgDocument.Parse(TestSvgs.RedSquare, new ResvgOptions { FontDatabase = fonts });
        fonts.Dispose();
        Assert.Equal(255, TestSvgs.PixelBgra(doc.Render(4, 2), 0, 0).A);
    }
}

public sealed class ExternalFileTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("resvg-net-").FullName;

    public ExternalFileTests()
    {
        File.WriteAllText(Path.Combine(_directory, "red.svg"), TestSvgs.RedSquare);
        File.WriteAllText(
            Path.Combine(_directory, "main.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="4" height="2"><image href="red.svg" width="4" height="2"/></svg>""");
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void External_images_are_not_loaded_by_default()
    {
        using var doc = ResvgDocument.LoadFile(Path.Combine(_directory, "main.svg"), new ResvgOptions { ResourcesDirectory = _directory });
        Assert.False(TestSvgs.HasVisiblePixels(doc.Render(4, 2)));
    }

    [Fact]
    public void External_images_by_absolute_path_are_not_loaded_by_default()
    {
        var svg = $"""<svg xmlns="http://www.w3.org/2000/svg" width="4" height="2"><image href="{Path.Combine(_directory, "red.svg")}" width="4" height="2"/></svg>""";
        using var doc = ResvgDocument.Parse(svg);
        Assert.False(TestSvgs.HasVisiblePixels(doc.Render(4, 2)));
    }

    [Fact]
    public void External_images_load_when_allowed_relative_to_the_file()
    {
        using var doc = ResvgDocument.LoadFile(Path.Combine(_directory, "main.svg"), new ResvgOptions { AllowExternalFiles = true });
        Assert.Equal((0, 0, 255, 255), TestSvgs.PixelBgra(doc.Render(4, 2), 1, 1));
    }

    [Fact]
    public void Embedded_data_url_images_always_load()
    {
        var inner = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(TestSvgs.RedSquare));
        var svg = $"""<svg xmlns="http://www.w3.org/2000/svg" width="4" height="2"><image href="data:image/svg+xml;base64,{inner}" width="4" height="2"/></svg>""";
        using var doc = ResvgDocument.Parse(svg);
        Assert.Equal((0, 0, 255, 255), TestSvgs.PixelBgra(doc.Render(4, 2), 1, 1));
    }
}
