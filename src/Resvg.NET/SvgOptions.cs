namespace Resvg;

/// <summary>The default anti-aliasing of shapes, used when a shape's <c>shape-rendering</c> is <c>auto</c>.</summary>
public enum ShapeRendering
{
    /// <summary>Favour speed: no anti-aliasing.</summary>
    OptimizeSpeed = 0,

    /// <summary>Favour sharp edges: no anti-aliasing.</summary>
    CrispEdges = 1,

    /// <summary>Favour geometric precision: anti-aliased (the default).</summary>
    GeometricPrecision = 2,
}

/// <summary>The default text quality, used when an element's <c>text-rendering</c> is <c>auto</c>.</summary>
public enum TextRendering
{
    /// <summary>Favour speed: no anti-aliasing.</summary>
    OptimizeSpeed = 0,

    /// <summary>Favour legibility (the default).</summary>
    OptimizeLegibility = 1,

    /// <summary>Favour geometric precision.</summary>
    GeometricPrecision = 2,
}

/// <summary>The default scaling quality of raster images, used when an element's <c>image-rendering</c> is <c>auto</c>.</summary>
public enum ImageRendering
{
    /// <summary>Smooth, high-quality scaling (the default).</summary>
    OptimizeQuality = 0,

    /// <summary>Fast, nearest-neighbour scaling.</summary>
    OptimizeSpeed = 1,
}

/// <summary>Options used when loading an SVG document.</summary>
public sealed record SvgOptions
{
    /// <summary>Gets the default options.</summary>
    public static SvgOptions Default { get; } = new();

    /// <summary>
    /// Gets the fonts used for text. Defaults to <see cref="FontDatabase.System"/>;
    /// set to <see langword="null"/> to skip text entirely.
    /// </summary>
    public FontDatabase? FontDatabase { get; init; } = FontDatabase.System;

    /// <summary>Gets the DPI used to convert physical units (such as <c>mm</c> or <c>in</c>) into pixels. Defaults to 96.</summary>
    public float Dpi { get; init; } = 96;

    /// <summary>Gets the font family used when the document does not specify one. Defaults to <c>Times New Roman</c>.</summary>
    public string? DefaultFontFamily { get; init; }

    /// <summary>Gets the font size used when the document does not specify one. Defaults to 12.</summary>
    public float DefaultFontSize { get; init; } = 12;

    /// <summary>Gets the languages, such as <c>en</c> or <c>en-US</c>, used to evaluate <c>systemLanguage</c>. Defaults to <c>en</c>.</summary>
    public IReadOnlyList<string>? Languages { get; init; }

    /// <summary>Gets the default shape anti-aliasing.</summary>
    public ShapeRendering ShapeRendering { get; init; } = ShapeRendering.GeometricPrecision;

    /// <summary>Gets the default text quality.</summary>
    public TextRendering TextRendering { get; init; } = TextRendering.OptimizeLegibility;

    /// <summary>Gets the default raster image scaling quality.</summary>
    public ImageRendering ImageRendering { get; init; } = ImageRendering.OptimizeQuality;

    /// <summary>
    /// Gets the viewport size assumed when the document uses relative <c>width</c>/<c>height</c>
    /// and has no <c>viewBox</c>. Defaults to 100 x 100.
    /// </summary>
    public float DefaultWidth { get; init; } = 100;

    /// <summary>Gets the viewport height. See <see cref="DefaultWidth"/>.</summary>
    public float DefaultHeight { get; init; } = 100;

    /// <summary>Gets a CSS style sheet applied to the document, which can be used to override its styles.</summary>
    public string? StyleSheet { get; init; }

    /// <summary>
    /// Gets a value indicating whether <c>&lt;image&gt;</c> elements may load files from disk.
    /// </summary>
    /// <remarks>
    /// Off by default: only images embedded as <c>data:</c> URLs are rendered. Enable this only for
    /// trusted documents, because a document can otherwise reference any file the process can read.
    /// Network URLs are never loaded.
    /// </remarks>
    public bool AllowExternalFiles { get; init; }

    /// <summary>
    /// Gets the directory that relative <c>&lt;image&gt;</c> paths are resolved against when
    /// <see cref="AllowExternalFiles"/> is enabled. <see cref="SvgDocument.LoadFile"/> uses the
    /// document's own directory when this is not set.
    /// </summary>
    public string? ResourcesDirectory { get; init; }
}
