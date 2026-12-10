//! C ABI over [resvg](https://github.com/linebender/resvg) consumed by the Cimbalino.Resvg
//! managed bindings through P/Invoke.
//!
//! Conventions:
//! - Every export is prefixed with `rvn_` and returns an [`RvnStatus`] unless noted.
//! - Objects are opaque heap handles created by `*_new`/`*_parse` and released by `*_free`.
//! - Strings are UTF-8 and NUL-terminated.
//! - No panic crosses the FFI boundary: each export runs inside `catch_unwind` and
//!   reports [`RvnStatus::Panic`] instead, so a malformed file cannot take the host down.
//! - On failure, a description is kept per thread and returned by [`rvn_last_error_message`].

#![deny(unsafe_op_in_unsafe_fn)]

mod error;
mod fonts;
mod pixels;

use std::ffi::{CStr, c_char};
use std::io::Read;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::PathBuf;

use resvg::{tiny_skia, usvg};

pub use error::RvnStatus;
use error::{Error, set_last_error};
pub use fonts::FontDatabase;
pub use pixels::{AlphaMode, PixelFormat};

/// Bumped whenever an export or struct layout changes; the managed side refuses to
/// run against a native library with a different value.
pub const ABI_VERSION: u32 = 1;

/// Version of resvg this library is built against. `resvg_version_is_in_sync` checks it
/// against Cargo.lock and `ResvgVersion` in src/Directory.Build.props.
const RESVG_VERSION: &CStr = c"0.51.0";
const WRAPPER_VERSION: &str = concat!(env!("CARGO_PKG_VERSION"), "\0");

/// Largest width or height accepted for rendering.
pub const MAX_DIMENSION: u32 = 16_384;
/// Largest pixel count accepted for rendering (256 MiB of RGBA).
pub const MAX_PIXELS: u64 = 1 << 26;
/// Largest decompressed size accepted for gzip-compressed (svgz) input.
pub const MAX_DECOMPRESSED_SIZE: u64 = 64 * 1024 * 1024;

/// A parsed SVG document. Immutable, so it can be rendered from several threads at once.
pub struct Document {
    tree: usvg::Tree,
}

const _: () = {
    const fn assert_send_sync<T: Send + Sync>() {}
    assert_send_sync::<Document>();
    assert_send_sync::<FontDatabase>();
};

/// Parsing options. `#[repr(C)]` mirror of `RvnOptions` in the managed interop layer.
#[repr(C)]
pub struct RvnOptions {
    /// Target DPI used for unit conversion. `<= 0` keeps the default (96).
    pub dpi: f32,
    /// Default font size. `<= 0` keeps the default (12).
    pub font_size: f32,
    /// Default font family, or null for the default.
    pub font_family: *const c_char,
    /// Comma-separated languages for `systemLanguage` (e.g. `en,en-US`), or null for `en`.
    pub languages: *const c_char,
    /// 0 = OptimizeSpeed, 1 = CrispEdges, 2 = GeometricPrecision (default).
    pub shape_rendering: u32,
    /// 0 = OptimizeSpeed, 1 = OptimizeLegibility (default), 2 = GeometricPrecision.
    pub text_rendering: u32,
    /// 0 = OptimizeQuality (default), 1 = OptimizeSpeed.
    pub image_rendering: u32,
    /// Viewport size assumed when the document has relative size and no viewBox.
    /// `<= 0` keeps the default (100).
    pub default_width: f32,
    pub default_height: f32,
    /// CSS injected into the document, or null.
    pub style_sheet: *const c_char,
    /// Directory relative `<image>` paths are resolved against, or null.
    pub resources_dir: *const c_char,
    /// Non-zero to let `<image>` load files from disk. Off by default: only `data:` URLs load.
    pub allow_external_files: u32,
}

/// Runs `f`, converting both errors and panics into a status code.
fn ffi_guard(f: impl FnOnce() -> Result<(), Error>) -> RvnStatus {
    match catch_unwind(AssertUnwindSafe(f)) {
        Ok(Ok(())) => RvnStatus::Ok,
        Ok(Err(error)) => {
            let status = error.status();
            set_last_error(&error.to_string());
            status
        }
        Err(payload) => {
            let message = payload
                .downcast_ref::<&str>()
                .map(|s| (*s).to_owned())
                .or_else(|| payload.downcast_ref::<String>().cloned())
                .unwrap_or_else(|| "unknown panic".to_owned());
            set_last_error(&format!("internal error: {message}"));
            RvnStatus::Panic
        }
    }
}

/// Reads an optional UTF-8 C string.
///
/// # Safety
/// `ptr` must be null or point to a NUL-terminated string.
unsafe fn opt_str<'a>(ptr: *const c_char, name: &str) -> Result<Option<&'a str>, Error> {
    if ptr.is_null() {
        return Ok(None);
    }
    // SAFETY: guaranteed by the caller.
    let s = unsafe { CStr::from_ptr(ptr) };
    s.to_str()
        .map(Some)
        .map_err(|_| Error::InvalidArgument(format!("{name} is not valid UTF-8")))
}

/// Builds usvg options from the FFI struct. Returns the options and whether
/// external files may be loaded.
///
/// # Safety
/// `opts` must be null or point to a valid [`RvnOptions`] whose strings are valid.
unsafe fn to_usvg_options(opts: *const RvnOptions) -> Result<(usvg::Options, bool), Error> {
    let mut out = usvg::Options::default();
    if opts.is_null() {
        return Ok((out, false));
    }
    // SAFETY: guaranteed by the caller.
    let o = unsafe { &*opts };

    out.dpi = positive_or(o.dpi, out.dpi);
    out.font_size = positive_or(o.font_size, out.font_size);
    // SAFETY: the strings are guaranteed by the caller.
    unsafe {
        if let Some(family) = opt_str(o.font_family, "font_family")? {
            out.font_family = family.to_owned();
        }
        if let Some(languages) = opt_str(o.languages, "languages")? {
            out.languages = languages
                .split(',')
                .map(str::trim)
                .filter(|l| !l.is_empty())
                .map(str::to_owned)
                .collect();
        }
        if let Some(css) = opt_str(o.style_sheet, "style_sheet")? {
            out.style_sheet = Some(css.to_owned());
        }
        if let Some(dir) = opt_str(o.resources_dir, "resources_dir")? {
            out.resources_dir = Some(PathBuf::from(dir));
        }
    }

    out.shape_rendering = match o.shape_rendering {
        0 => usvg::ShapeRendering::OptimizeSpeed,
        1 => usvg::ShapeRendering::CrispEdges,
        2 => usvg::ShapeRendering::GeometricPrecision,
        v => {
            return Err(Error::InvalidArgument(format!(
                "unknown shape_rendering {v}"
            )));
        }
    };
    out.text_rendering = match o.text_rendering {
        0 => usvg::TextRendering::OptimizeSpeed,
        1 => usvg::TextRendering::OptimizeLegibility,
        2 => usvg::TextRendering::GeometricPrecision,
        v => {
            return Err(Error::InvalidArgument(format!(
                "unknown text_rendering {v}"
            )));
        }
    };
    out.image_rendering = match o.image_rendering {
        0 => usvg::ImageRendering::OptimizeQuality,
        1 => usvg::ImageRendering::OptimizeSpeed,
        v => {
            return Err(Error::InvalidArgument(format!(
                "unknown image_rendering {v}"
            )));
        }
    };

    out.default_size = usvg::Size::from_wh(
        positive_or(o.default_width, out.default_size.width()),
        positive_or(o.default_height, out.default_size.height()),
    )
    .ok_or_else(|| Error::InvalidArgument("invalid default size".to_owned()))?;

    Ok((out, o.allow_external_files != 0))
}

/// Returns `value` when it is positive and finite, otherwise `default`.
fn positive_or(value: f32, default: f32) -> f32 {
    if value > 0.0 && value.is_finite() {
        value
    } else {
        default
    }
}

/// Decompresses gzip (svgz) input, refusing output larger than [`MAX_DECOMPRESSED_SIZE`].
fn decompress_svgz(data: &[u8]) -> Result<Vec<u8>, Error> {
    let mut out = Vec::with_capacity(data.len().saturating_mul(4));
    flate2::read::GzDecoder::new(data)
        .take(MAX_DECOMPRESSED_SIZE + 1)
        .read_to_end(&mut out)
        .map_err(|e| Error::Parse(format!("malformed gzip data: {e}")))?;
    if out.len() as u64 > MAX_DECOMPRESSED_SIZE {
        return Err(Error::Parse(format!(
            "decompressed SVG exceeds {MAX_DECOMPRESSED_SIZE} bytes"
        )));
    }
    Ok(out)
}

/// Parses an SVG (or gzip-compressed svgz) document.
pub fn parse_document(
    data: &[u8],
    options: &usvg::Options,
    allow_external_files: bool,
    fonts: Option<&FontDatabase>,
) -> Result<Document, Error> {
    let decompressed;
    let data = if data.starts_with(&[0x1f, 0x8b]) {
        decompressed = decompress_svgz(data)?;
        &decompressed[..]
    } else {
        data
    };
    // Tolerate a UTF-8 byte order mark, which the XML parser rejects.
    let data = data.strip_prefix(b"\xEF\xBB\xBF").unwrap_or(data);
    let text = std::str::from_utf8(data)
        .map_err(|_| Error::Parse("SVG data is not valid UTF-8".to_owned()))?;

    let mut image_href = usvg::ImageHrefResolver::default();
    if !allow_external_files {
        image_href.resolve_string = Box::new(|_, _, _| None);
    }

    let resolver = fonts.map(FontDatabase::resolver);
    let mut resolvers = usvg::Resolvers {
        image_href,
        ..Default::default()
    };
    if let Some(resolver) = resolver.as_deref() {
        resolvers.font = resolver;
    }

    let tree =
        usvg::Tree::from_str(text, options, &resolvers).map_err(|e| Error::Parse(e.to_string()))?;
    Ok(Document { tree })
}

impl Document {
    /// The document size in pixels.
    pub fn size(&self) -> (f32, f32) {
        let size = self.tree.size();
        (size.width(), size.height())
    }

    /// Renders into `dest`, which holds `height` rows of `stride` bytes.
    #[allow(clippy::too_many_arguments)]
    pub fn render(
        &self,
        transform: tiny_skia::Transform,
        width: u32,
        height: u32,
        stride: usize,
        format: PixelFormat,
        alpha: AlphaMode,
        dest: &mut [u8],
    ) -> Result<(), Error> {
        if width == 0 || height == 0 {
            return Err(Error::InvalidArgument(
                "width and height must be positive".to_owned(),
            ));
        }
        if width > MAX_DIMENSION
            || height > MAX_DIMENSION
            || u64::from(width) * u64::from(height) > MAX_PIXELS
        {
            return Err(Error::InvalidArgument(format!(
                "{width}x{height} exceeds the maximum render size \
                 ({MAX_DIMENSION} per side, {MAX_PIXELS} pixels)"
            )));
        }
        let row_bytes = width as usize * 4;
        if stride < row_bytes {
            return Err(Error::InvalidArgument(format!(
                "stride {stride} is smaller than width * 4 ({row_bytes})"
            )));
        }
        let required = stride * (height as usize - 1) + row_bytes;
        if dest.len() < required {
            return Err(Error::BufferTooSmall {
                required,
                actual: dest.len(),
            });
        }
        if !transform.is_finite() {
            return Err(Error::InvalidArgument(
                "transform must be finite".to_owned(),
            ));
        }

        if stride == row_bytes {
            // Tightly packed: render straight into the caller's buffer.
            let dest = &mut dest[..required];
            dest.fill(0);
            let mut pixmap = tiny_skia::PixmapMut::from_bytes(dest, width, height)
                .ok_or_else(|| Error::InvalidArgument("cannot wrap buffer".to_owned()))?;
            resvg::render(&self.tree, transform, &mut pixmap);
            pixels::convert_in_place(dest, format, alpha);
        } else {
            let mut pixmap = tiny_skia::Pixmap::new(width, height)
                .ok_or_else(|| Error::InvalidArgument("cannot allocate pixmap".to_owned()))?;
            resvg::render(&self.tree, transform, &mut pixmap.as_mut());
            for (src_row, dst_row) in pixmap
                .data()
                .chunks_exact(row_bytes)
                .zip(dest.chunks_mut(stride))
            {
                let dst_row = &mut dst_row[..row_bytes];
                dst_row.copy_from_slice(src_row);
                pixels::convert_in_place(dst_row, format, alpha);
            }
        }
        Ok(())
    }
}

// ---------------------------------------------------------------------------
// Exports
// ---------------------------------------------------------------------------

/// Returns [`ABI_VERSION`].
#[unsafe(no_mangle)]
pub extern "C" fn rvn_abi_version() -> u32 {
    ABI_VERSION
}

/// Returns the wrapper version as a static NUL-terminated string.
#[unsafe(no_mangle)]
pub extern "C" fn rvn_version() -> *const c_char {
    WRAPPER_VERSION.as_ptr().cast()
}

/// Returns the bundled resvg version as a static NUL-terminated string.
#[unsafe(no_mangle)]
pub extern "C" fn rvn_resvg_version() -> *const c_char {
    RESVG_VERSION.as_ptr()
}

/// Returns the message of the last error raised on the calling thread, or null.
/// The pointer stays valid until the next failing call on the same thread.
#[unsafe(no_mangle)]
pub extern "C" fn rvn_last_error_message() -> *const c_char {
    error::last_error_ptr()
}

/// Creates an empty font database. When `load_system_fonts` is non-zero, the
/// system fonts are scanned the first time a document needs a font.
///
/// # Safety
/// `out` must be a valid pointer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_fontdb_new(
    load_system_fonts: u32,
    out: *mut *mut FontDatabase,
) -> RvnStatus {
    // SAFETY: guaranteed by the caller.
    ffi_guard(|| unsafe { write_out(out, FontDatabase::new(load_system_fonts != 0)) })
}

/// Adds a font (TTF/OTF/TTC) from memory. Fails once the database has been used.
///
/// # Safety
/// `db` must be a live handle; `data` must point to `len` readable bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_fontdb_load_font_data(
    db: *const FontDatabase,
    data: *const u8,
    len: usize,
) -> RvnStatus {
    ffi_guard(|| {
        // SAFETY: guaranteed by the caller.
        let (db, data) = unsafe { (handle(db, "db")?, bytes(data, len)?) };
        db.load_font_data(data.to_vec())
    })
}

/// Adds a font file. Fails once the database has been used.
///
/// # Safety
/// `db` must be a live handle; `path` a NUL-terminated UTF-8 string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_fontdb_load_font_file(
    db: *const FontDatabase,
    path: *const c_char,
) -> RvnStatus {
    ffi_guard(|| {
        // SAFETY: guaranteed by the caller.
        let (db, path) = unsafe { (handle(db, "db")?, req_str(path, "path")?) };
        db.load_font_file(path)
    })
}

/// Releases a font database. Documents parsed with it stay valid. Null is ignored.
///
/// # Safety
/// `db` must be null or a handle from [`rvn_fontdb_new`] not yet freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_fontdb_free(db: *mut FontDatabase) {
    // SAFETY: guaranteed by the caller.
    unsafe { free_box(db) }
}

/// Parses SVG or svgz data.
///
/// `options` and `fontdb` may be null. Without a font database, text is not rendered.
///
/// # Safety
/// `data` must point to `len` readable bytes, `options` must be null or valid,
/// `fontdb` must be null or a live handle, and `out` must be a valid pointer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_document_parse(
    data: *const u8,
    len: usize,
    options: *const RvnOptions,
    fontdb: *const FontDatabase,
    out: *mut *mut Document,
) -> RvnStatus {
    ffi_guard(|| {
        // SAFETY: guaranteed by the caller.
        let (data, (opts, allow_external), fonts) = unsafe {
            (
                bytes(data, len)?,
                to_usvg_options(options)?,
                fontdb.as_ref(),
            )
        };
        let doc = parse_document(data, &opts, allow_external, fonts)?;
        // SAFETY: guaranteed by the caller.
        unsafe { write_out(out, doc) }
    })
}

/// Gets the document size in pixels.
///
/// # Safety
/// `doc` must be a live handle; `width` and `height` valid pointers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_document_size(
    doc: *const Document,
    width: *mut f32,
    height: *mut f32,
) -> RvnStatus {
    ffi_guard(|| {
        if width.is_null() || height.is_null() {
            return Err(Error::InvalidArgument("width/height is null".to_owned()));
        }
        // SAFETY: guaranteed by the caller.
        let doc = unsafe { handle(doc, "doc")? };
        let (w, h) = doc.size();
        // SAFETY: checked non-null; valid per the contract.
        unsafe {
            *width = w;
            *height = h;
        }
        Ok(())
    })
}

/// Renders a document into a caller-owned buffer of `height` rows of `stride` bytes.
///
/// `transform` is null (identity) or 6 floats `[sx, ky, kx, sy, tx, ty]` mapping
/// document pixels to buffer pixels. The buffer is fully overwritten (transparent
/// where nothing is drawn). `format`: 0 = RGBA, 1 = BGRA. `alpha`: 0 = premultiplied,
/// 1 = straight.
///
/// # Safety
/// `doc` must be a live handle, `transform` null or 6 readable floats, and `buffer`
/// must point to `buffer_len` writable bytes.
#[unsafe(no_mangle)]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn rvn_render(
    doc: *const Document,
    transform: *const f32,
    width: u32,
    height: u32,
    stride: u32,
    format: u32,
    alpha: u32,
    buffer: *mut u8,
    buffer_len: usize,
) -> RvnStatus {
    ffi_guard(|| {
        // SAFETY: guaranteed by the caller.
        let doc = unsafe { handle(doc, "doc")? };
        let transform = if transform.is_null() {
            tiny_skia::Transform::identity()
        } else {
            // SAFETY: points to 6 floats per the contract.
            let t = unsafe { std::slice::from_raw_parts(transform, 6) };
            tiny_skia::Transform::from_row(t[0], t[1], t[2], t[3], t[4], t[5])
        };
        let format = PixelFormat::try_from(format)?;
        let alpha = AlphaMode::try_from(alpha)?;
        if buffer.is_null() {
            return Err(Error::InvalidArgument("buffer is null".to_owned()));
        }
        // SAFETY: non-null and `buffer_len` writable bytes per the contract.
        let dest = unsafe { std::slice::from_raw_parts_mut(buffer, buffer_len) };
        doc.render(
            transform,
            width,
            height,
            stride as usize,
            format,
            alpha,
            dest,
        )
    })
}

/// Releases a document. Null is ignored.
///
/// # Safety
/// `doc` must be null or a handle from [`rvn_document_parse`] not yet freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rvn_document_free(doc: *mut Document) {
    // SAFETY: guaranteed by the caller.
    unsafe { free_box(doc) }
}

/// Reads a required UTF-8 C string.
///
/// # Safety
/// `ptr` must be null or point to a NUL-terminated string.
unsafe fn req_str<'a>(ptr: *const c_char, name: &str) -> Result<&'a str, Error> {
    // SAFETY: guaranteed by the caller.
    unsafe { opt_str(ptr, name) }?.ok_or_else(|| Error::InvalidArgument(format!("{name} is null")))
}

/// Moves `value` to the heap and hands ownership to the caller through `out`.
///
/// # Safety
/// `out` must be null or valid for writes.
unsafe fn write_out<T>(out: *mut *mut T, value: T) -> Result<(), Error> {
    if out.is_null() {
        return Err(Error::InvalidArgument("out is null".to_owned()));
    }
    // SAFETY: non-null, and valid for writes per the contract.
    unsafe { *out = Box::into_raw(Box::new(value)) };
    Ok(())
}

/// Releases a handle created by [`write_out`]. Null is ignored.
///
/// # Safety
/// `ptr` must be null or a handle from [`write_out`] not yet freed.
unsafe fn free_box<T>(ptr: *mut T) {
    if !ptr.is_null() {
        // SAFETY: guaranteed by the caller.
        let _ = catch_unwind(AssertUnwindSafe(|| drop(unsafe { Box::from_raw(ptr) })));
    }
}

/// # Safety
/// `ptr` must be null or point to a live `T`.
unsafe fn handle<'a, T>(ptr: *const T, name: &str) -> Result<&'a T, Error> {
    // SAFETY: guaranteed by the caller.
    unsafe { ptr.as_ref() }.ok_or_else(|| Error::InvalidArgument(format!("{name} is null")))
}

/// # Safety
/// `data` must be null (only when `len` is 0) or point to `len` readable bytes.
unsafe fn bytes<'a>(data: *const u8, len: usize) -> Result<&'a [u8], Error> {
    if len == 0 {
        return Ok(&[]);
    }
    if data.is_null() {
        return Err(Error::InvalidArgument("data is null".to_owned()));
    }
    // SAFETY: guaranteed by the caller.
    Ok(unsafe { std::slice::from_raw_parts(data, len) })
}

#[cfg(test)]
mod tests {
    use super::*;

    const RED_SQUARE: &str = r##"<svg xmlns="http://www.w3.org/2000/svg" width="4" height="2"><rect width="4" height="2" fill="#ff0000"/></svg>"##;

    fn parse(svg: &[u8]) -> Result<Document, Error> {
        parse_document(svg, &usvg::Options::default(), false, None)
    }

    #[test]
    fn resvg_version_is_in_sync() {
        let version = RESVG_VERSION.to_str().unwrap();
        // Strip CRs so the check also passes on checkouts with CRLF line endings.
        let lock = include_str!("../../../Cargo.lock").replace('\r', "");
        assert!(
            lock.contains(&format!("name = \"resvg\"\nversion = \"{version}\"")),
            "Cargo.lock does not resolve resvg {version}"
        );
        let props = include_str!("../../Directory.Build.props");
        assert!(
            props.contains(&format!("<ResvgVersion>{version}</ResvgVersion>")),
            "src/Directory.Build.props does not declare ResvgVersion {version}"
        );
    }

    #[test]
    fn parses_size() {
        let doc = parse(RED_SQUARE.as_bytes()).unwrap();
        assert_eq!(doc.size(), (4.0, 2.0));
    }

    #[test]
    fn renders_bgra_with_stride() {
        let doc = parse(RED_SQUARE.as_bytes()).unwrap();
        let stride = 4 * 4 + 8; // padded rows
        let mut buf = vec![0xAA; stride * 2];
        doc.render(
            tiny_skia::Transform::identity(),
            4,
            2,
            stride,
            PixelFormat::Bgra8888,
            AlphaMode::Premultiplied,
            &mut buf,
        )
        .unwrap();
        assert_eq!(&buf[0..4], &[0, 0, 255, 255]);
        // Padding bytes are left alone.
        assert_eq!(&buf[16..24], &[0xAA; 8]);
    }

    #[test]
    fn accepts_svgz_and_bom() {
        use std::io::Write;
        let mut gz = flate2::write::GzEncoder::new(Vec::new(), flate2::Compression::default());
        gz.write_all(RED_SQUARE.as_bytes()).unwrap();
        assert!(parse(&gz.finish().unwrap()).is_ok());

        let with_bom = [b"\xEF\xBB\xBF".as_slice(), RED_SQUARE.as_bytes()].concat();
        assert!(parse(&with_bom).is_ok());
    }

    #[test]
    fn rejects_invalid_input() {
        assert!(matches!(parse(b"not svg"), Err(Error::Parse(_))));
        assert!(matches!(parse(&[0xff, 0xfe]), Err(Error::Parse(_))));
        assert!(matches!(parse(&[0x1f, 0x8b, 0, 0]), Err(Error::Parse(_))));
    }

    #[test]
    fn rejects_oversized_svgz() {
        use std::io::Write;
        let mut gz = flate2::write::GzEncoder::new(Vec::new(), flate2::Compression::best());
        let chunk = vec![b' '; 1024 * 1024];
        for _ in 0..=(MAX_DECOMPRESSED_SIZE / chunk.len() as u64) {
            gz.write_all(&chunk).unwrap();
        }
        let err = parse(&gz.finish().unwrap()).err().unwrap();
        assert!(err.to_string().contains("exceeds"), "{err}");
    }

    #[test]
    fn rejects_bad_render_arguments() {
        let doc = parse(RED_SQUARE.as_bytes()).unwrap();
        let id = tiny_skia::Transform::identity();
        let (f, a) = (PixelFormat::Rgba8888, AlphaMode::Premultiplied);
        let mut small = vec![0; 8];
        assert!(matches!(
            doc.render(id, 4, 2, 16, f, a, &mut small),
            Err(Error::BufferTooSmall { .. })
        ));
        let mut buf = vec![0; 64];
        assert!(matches!(
            doc.render(id, 4, 2, 8, f, a, &mut buf),
            Err(Error::InvalidArgument(_))
        ));
        assert!(matches!(
            doc.render(id, 0, 2, 16, f, a, &mut buf),
            Err(Error::InvalidArgument(_))
        ));
        assert!(matches!(
            doc.render(id, MAX_DIMENSION + 1, 1, 0, f, a, &mut buf),
            Err(Error::InvalidArgument(_))
        ));
    }

    #[test]
    fn external_files_are_blocked_by_default() {
        let dir = std::env::temp_dir().join(format!("resvg_net_test_{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        let png = dir.join("img.svg");
        std::fs::write(&png, RED_SQUARE).unwrap();
        let svg = format!(
            r#"<svg xmlns="http://www.w3.org/2000/svg" width="4" height="2"><image href="{}" width="4" height="2"/></svg>"#,
            png.display()
        );

        let render_first_pixel = |allow: bool| {
            let doc =
                parse_document(svg.as_bytes(), &usvg::Options::default(), allow, None).unwrap();
            let mut buf = vec![0; 4 * 4 * 2];
            doc.render(
                tiny_skia::Transform::identity(),
                4,
                2,
                16,
                PixelFormat::Rgba8888,
                AlphaMode::Premultiplied,
                &mut buf,
            )
            .unwrap();
            [buf[0], buf[1], buf[2], buf[3]]
        };

        assert_eq!(render_first_pixel(false), [0, 0, 0, 0]);
        assert_eq!(render_first_pixel(true), [255, 0, 0, 255]);
        let _ = std::fs::remove_dir_all(dir);
    }

    #[test]
    fn fonts_cannot_be_added_after_use() {
        let db = FontDatabase::new(false);
        let _ = parse_document(
            RED_SQUARE.as_bytes(),
            &usvg::Options::default(),
            false,
            Some(&db),
        )
        .unwrap();
        assert!(matches!(
            db.load_font_data(vec![1, 2, 3]),
            Err(Error::InvalidState(_))
        ));
    }

    #[test]
    fn ffi_reports_errors_and_messages() {
        let mut doc = std::ptr::null_mut();
        let data = b"<nope";
        let status = unsafe {
            rvn_document_parse(
                data.as_ptr(),
                data.len(),
                std::ptr::null(),
                std::ptr::null(),
                &mut doc,
            )
        };
        assert_eq!(status, RvnStatus::ParseError);
        assert!(doc.is_null());
        let msg = unsafe { CStr::from_ptr(rvn_last_error_message()) };
        assert!(!msg.to_bytes().is_empty());
    }
}
