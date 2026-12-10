use crate::error::Error;

/// Channel order of the output buffer.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PixelFormat {
    Rgba8888,
    Bgra8888,
}

/// Whether colour channels are multiplied by alpha.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AlphaMode {
    Premultiplied,
    Straight,
}

impl TryFrom<u32> for PixelFormat {
    type Error = Error;
    fn try_from(v: u32) -> Result<Self, Error> {
        match v {
            0 => Ok(Self::Rgba8888),
            1 => Ok(Self::Bgra8888),
            _ => Err(Error::InvalidArgument(format!("unknown pixel format {v}"))),
        }
    }
}

impl TryFrom<u32> for AlphaMode {
    type Error = Error;
    fn try_from(v: u32) -> Result<Self, Error> {
        match v {
            0 => Ok(Self::Premultiplied),
            1 => Ok(Self::Straight),
            _ => Err(Error::InvalidArgument(format!("unknown alpha mode {v}"))),
        }
    }
}

/// Converts one row of premultiplied RGBA (tiny-skia's layout) into `format`/`alpha`.
/// `src` and `dst` must have the same length, a multiple of 4.
pub fn convert_row(src: &[u8], dst: &mut [u8], format: PixelFormat, alpha: AlphaMode) {
    debug_assert_eq!(src.len(), dst.len());
    if format == PixelFormat::Rgba8888 && alpha == AlphaMode::Premultiplied {
        dst.copy_from_slice(src);
        return;
    }
    let (src, _) = src.as_chunks::<4>();
    let (dst, _) = dst.as_chunks_mut::<4>();
    for (&[r, g, b, a], d) in src.iter().zip(dst) {
        let [mut r, g, mut b] = match alpha {
            AlphaMode::Premultiplied => [r, g, b],
            AlphaMode::Straight => [
                unpremultiply(r, a),
                unpremultiply(g, a),
                unpremultiply(b, a),
            ],
        };
        if format == PixelFormat::Bgra8888 {
            std::mem::swap(&mut r, &mut b);
        }
        *d = [r, g, b, a];
    }
}

/// Recovers a straight channel value from a premultiplied one, rounding to nearest.
#[inline]
fn unpremultiply(c: u8, a: u8) -> u8 {
    match a {
        0 => 0,
        255 => c,
        _ => ((u32::from(c) * 255 + u32::from(a) / 2) / u32::from(a)).min(255) as u8,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const PIXEL: [u8; 4] = [64, 32, 16, 128]; // premultiplied RGBA

    fn convert(format: PixelFormat, alpha: AlphaMode) -> [u8; 4] {
        let mut out = [0; 4];
        convert_row(&PIXEL, &mut out, format, alpha);
        out
    }

    #[test]
    fn rgba_premultiplied_is_copy() {
        assert_eq!(
            convert(PixelFormat::Rgba8888, AlphaMode::Premultiplied),
            PIXEL
        );
    }

    #[test]
    fn bgra_swaps_red_and_blue() {
        assert_eq!(
            convert(PixelFormat::Bgra8888, AlphaMode::Premultiplied),
            [16, 32, 64, 128]
        );
    }

    #[test]
    fn straight_alpha_unpremultiplies() {
        assert_eq!(
            convert(PixelFormat::Rgba8888, AlphaMode::Straight),
            [128, 64, 32, 128]
        );
        assert_eq!(
            convert(PixelFormat::Bgra8888, AlphaMode::Straight),
            [32, 64, 128, 128]
        );
    }

    #[test]
    fn fully_transparent_stays_zero() {
        let mut out = [9; 4];
        convert_row(
            &[0, 0, 0, 0],
            &mut out,
            PixelFormat::Bgra8888,
            AlphaMode::Straight,
        );
        assert_eq!(out, [0, 0, 0, 0]);
    }

    #[test]
    fn opaque_is_unchanged_by_unpremultiply() {
        for c in 0..=255u8 {
            assert_eq!(unpremultiply(c, 255), c);
        }
    }

    #[test]
    fn unpremultiply_never_overflows() {
        for a in 1..=255u8 {
            for c in 0..=a {
                let _ = unpremultiply(c, a);
            }
        }
    }
}
