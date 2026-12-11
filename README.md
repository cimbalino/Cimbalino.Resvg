# Cimbalino.Resvg

Unofficial .NET bindings for [resvg](https://github.com/linebender/resvg), a fast and safe SVG renderer written in Rust.

Cimbalino.Resvg renders SVG and SVGZ files to raw RGBA or BGRA pixel buffers. It has no UI framework dependency, so the pixels can go into anything: a Windows `HBITMAP`, WIC, WPF, WinUI, SkiaSharp, ImageSharp, or a PNG encoder.

- Renders in-process, with no browser engine
- Native binaries for Windows, Linux and macOS, on x64 and ARM64
- Safe for untrusted files: never touches the network, does not read files from disk unless you allow it, and limits decompressed SVGZ and render sizes
- Thread-safe documents; trimming and Native AOT compatible
- Targets .NET 8 and later

> This project is not affiliated with the resvg authors.

## Install

```shell
dotnet add package Cimbalino.Resvg
```

### Packages

| Package | Contents |
|---|---|
| `Cimbalino.Resvg` | The .NET API. Depends on the three packages below, so it works on every supported OS out of the box. |
| `Cimbalino.Resvg.NativeAssets.Windows` | Native library for `win-x64` and `win-arm64` |
| `Cimbalino.Resvg.NativeAssets.Linux` | Native library for `linux-x64` and `linux-arm64` (glibc 2.35 or later) |
| `Cimbalino.Resvg.NativeAssets.macOS` | Native library for `osx-x64` and `osx-arm64` (macOS 11 or later) |

All four packages always have the same version.

If your app only runs on some of these, exclude the others by referencing them directly with `ExcludeAssets="all"`:

```xml
<PackageReference Include="Cimbalino.Resvg" Version="0.1.0" />
<PackageReference Include="Cimbalino.Resvg.NativeAssets.Linux" Version="0.1.0" ExcludeAssets="all" />
<PackageReference Include="Cimbalino.Resvg.NativeAssets.macOS" Version="0.1.0" ExcludeAssets="all" />
```

Apps built for a specific runtime identifier (`-r win-x64`, for example) only copy that runtime's library anyway; excluding packages also keeps other platforms' binaries out of builds that have no runtime identifier.

## Usage

```csharp
using Cimbalino.Resvg;

using var document = ResvgDocument.LoadFile("image.svg");

// Render at the document's own size.
ResvgBitmap bitmap = document.Render((int)document.Width, (int)document.Height);

// Or scale to fit a 256x256 box, keeping the aspect ratio (handy for thumbnails).
ResvgBitmap thumbnail = document.RenderToFit(256, 256);

// bitmap.Pixels holds Height rows of Stride bytes: premultiplied BGRA by default.
```

Documents can also be loaded from bytes (`Load`), SVG markup (`Parse`) or a stream (`Load`, or `LoadAsync` to read the stream asynchronously).

### Rendering into your own buffer

Render straight into memory you own, such as a DIB section, a `WriteableBitmap` back buffer, or a pooled array. Choose the channel order and alpha representation you need:

```csharp
document.Render(
    destination: buffer,            // Span<byte>
    width: 200,
    height: 100,
    stride: 200 * 4,
    format: ResvgPixelFormat.Rgba8888,
    alphaMode: ResvgAlphaMode.Straight,
    transform: document.GetFitTransform(200, 100));
```

To fit a thumbnail into your own buffer, either get the fitted size first (to allocate a buffer of exactly that size, such as a DIB section) or render into a buffer of the maximum size and use the size it returns:

```csharp
System.Drawing.Size size = document.GetFitSize(256, 256);

// Or: a pooled buffer of 256 * 256 * 4 bytes is always large enough.
byte[] pixels = ArrayPool<byte>.Shared.Rent(256 * 256 * 4);
System.Drawing.Size rendered = document.RenderToFit(pixels, 256, 256); // rows of rendered.Width * 4 bytes
```

`transform` is a `System.Numerics.Matrix3x2` that maps document coordinates to pixels, so scales, translations and rotations can be combined with the usual operators.

### Text and fonts

Text is drawn with the system fonts by default (`ResvgFontDatabase.System`). They are scanned once per process, and only when a document with text is first loaded.

Use your own fonts, for consistent output across machines:

```csharp
using var fonts = new ResvgFontDatabase();
fonts.AddFontFile("Inter.ttf");

using var document = ResvgDocument.LoadFile("image.svg", new ResvgOptions { FontDatabase = fonts });
```

A font database can be shared by any number of documents. Fonts must be added before it is first used.

### External images

By default only images embedded as `data:` URLs are rendered. `<image>` elements that point to files are ignored, so a document cannot read arbitrary files. For trusted documents, opt in:

```csharp
var options = new ResvgOptions { AllowExternalFiles = true };
using var document = ResvgDocument.LoadFile("image.svg", options); // relative paths resolve against the file's folder
```

## Supported SVG

resvg renders static SVG 1.1, plus parts of SVG 2, with very high accuracy. Scripts, animations and `<foreignObject>` are not supported. See the [resvg documentation](https://github.com/linebender/resvg#svg-support) for details.

## Building from source

Requirements:

- .NET SDK 11 (see `global.json`)
- Rust, installed with [rustup](https://rustup.rs) (`winget install --id Rustlang.Rustup -e` on Windows). The toolchain version and targets pinned in `rust-toolchain.toml` are installed automatically on the first build.
- On Windows, the MSVC C++ build tools (Visual Studio "Desktop development with C++" workload)

Open `src/Cimbalino.Resvg.slnx` in Visual Studio or Rider, or run:

```shell
dotnet test --solution src/Cimbalino.Resvg.slnx
```

Building the library runs `cargo build` for your machine's platform and copies the native library next to the managed assembly. Rust code can be debugged in Visual Studio using native or mixed-mode debugging; set `CargoProfile=dev` for an unoptimised native build.

Release packages are produced by CI, which builds the native library on each platform, then packs `Cimbalino.Resvg` and the `Cimbalino.Resvg.NativeAssets.*` packages together with `-p:NativeArtifactsDir=<folder>` (one subfolder per runtime identifier). The native asset projects only pack prebuilt libraries; local builds and tests use the library cargo builds for your machine.

## License

Cimbalino.Resvg is licensed under the [MIT license](LICENSE.txt). resvg and its dependencies are licensed under their own terms, listed in `THIRD-PARTY-NOTICES.txt` in each `Cimbalino.Resvg.NativeAssets.*` package.
