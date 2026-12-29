//! The pictures a car's model comes with: DDS, PNG, JPEG, TGA and BMP files, as plain pixels.

use anyhow::{Context, Result, ensure};
use sixng_core::texture::{Fmt, mip_bytes, to_rgba};

/// The picture in a DDS, PNG, JPEG, TGA or BMP file.
pub(crate) fn open_picture(bytes: &[u8]) -> Result<image::RgbaImage> {
    if bytes.starts_with(b"DDS ") { dds(bytes) } else { Ok(image::load_from_memory(bytes)?.to_rgba8()) }
}

/// The largest picture of a DDS file: block compressed (BC1 to BC7) or 8 bits a channel.
fn dds(bytes: &[u8]) -> Result<image::RgbaImage> {
    ensure!(bytes.len() >= 128, "a DDS cut short");
    let u = |at: usize| u32::from_le_bytes(bytes[at..at + 4].try_into().unwrap());
    let (h, w, flags, four) = (u(12), u(16), u(80), &bytes[84..88]);
    ensure!(w > 0 && h > 0 && w <= 16384 && h <= 16384, "a DDS of {w} by {h}");
    let (fmt, start, opaque) = if four == b"DX10" {
        ensure!(bytes.len() >= 148, "a DDS cut short");
        (Fmt::from_dxgi(u(128)), 148, false)
    } else if flags & 4 != 0 {
        let fmt = match four {
            b"DXT1" => Fmt::Bc1,
            b"DXT2" | b"DXT3" => Fmt::Bc2,
            b"DXT4" | b"DXT5" => Fmt::Bc3,
            b"ATI1" | b"BC4U" => Fmt::Bc4,
            b"ATI2" | b"BC5U" => Fmt::Bc5,
            _ => Fmt::Unknown,
        };
        (fmt, 128, false)
    } else if flags & 0x40 != 0 && u(88) == 32 {
        // red in the lowest byte, or blue (the usual); no alpha without its flag
        (if u(92) == 0xff { Fmt::Rgba8 } else { Fmt::Bgra8 }, 128, flags & 1 == 0)
    } else {
        (Fmt::Unknown, 128, false)
    };
    ensure!(fmt != Fmt::Unknown, "a kind of DDS not read here");
    let need = mip_bytes(fmt, w, h, 0) as usize;
    let data = bytes.get(start..start + need).context("a DDS cut short")?;
    let mut rgba = to_rgba(fmt, data, w, h)?;
    if opaque {
        rgba.chunks_exact_mut(4).for_each(|p| p[3] = 255);
    }
    image::RgbaImage::from_raw(w, h, rgba).context("a DDS's picture")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_dds_is_read() {
        // a 4 by 4 picture of red, 8 bits a channel (DX10, R8G8B8A8_UNORM)
        let mut dds = vec![0u8; 148];
        dds[..4].copy_from_slice(b"DDS ");
        dds[12..16].copy_from_slice(&4u32.to_le_bytes());
        dds[16..20].copy_from_slice(&4u32.to_le_bytes());
        dds[80..84].copy_from_slice(&4u32.to_le_bytes());
        dds[84..88].copy_from_slice(b"DX10");
        dds[128..132].copy_from_slice(&28u32.to_le_bytes());
        dds.extend((0..16).flat_map(|_| [200u8, 10, 10, 255]));
        let read = open_picture(&dds).unwrap();
        assert_eq!((read.dimensions(), read.get_pixel(3, 3).0), ((4, 4), [200, 10, 10, 255]));
        assert!(open_picture(&dds[..160]).is_err(), "a picture cut short");
    }
}
