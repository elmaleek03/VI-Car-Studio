//! What the materials of a vehicle's glTF for Blender are called: by what they are, and the numbers the studio finds the game's own by.
//!
//! The body's shader draws paint, plastic, leather and metal alike, by a number in each point (the last byte of vertex stream 24, KNOWLEDGE.md
//! "Surfaces of a vehicle's model"). So one material of the game's is several here, `Body paint [0.3]` and `Black plastic [0.3]`: the drawable
//! and the shader. The numbers are CarSurfaceTable.cs's, the names PartFinishes.cs's.

use crate::mesh_store::Mesh;

/// A finish: its name, its colour as RRGGBB, how rough and how metal it is, the number new points of it get, all numbers that are it.
pub(crate) struct Look {
    pub name: &'static str,
    pub colour: u32,
    pub rough: f64,
    pub metal: f64,
    pub id: u8,
    ids: &'static [u8],
}

const fn look(name: &'static str, colour: u32, rough: f64, metal: f64, id: u8, ids: &'static [u8]) -> Look {
    Look { name, colour, rough, metal, id, ids }
}

/// The paint first; a number that is in none is plastic.
pub(crate) static LOOKS: [Look; 13] = [
    look("Body paint", 0xBF1F1A, 0.3, 0.0, 0x00, &[0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x08, 0x24, 0x26, 0x3b, 0x3c, 0x3d, 0x3e, 0x3f, 0x40, 0x41, 0x42, 0x4a, 0x4b, 0x4c, 0x4d, 0x71, 0x72, 0x84, 0x89, 0xde]),
    look("Black plastic", 0x171717, 0.45, 0.0, 0x07, &[]),
    look("Soft plastic", 0x242426, 0.5, 0.0, 0x2d, &[0x28, 0x29, 0x2b, 0x2c, 0x2d, 0x4f, 0x50, 0xb0, 0xb4, 0xb5, 0xb8, 0xb9, 0xba, 0xbd, 0xbf, 0xc1, 0xc2, 0xcd, 0xce, 0xcf]),
    look("Metal", 0x8F9196, 0.35, 1.0, 0x5b, &[0x0f, 0x17, 0x21, 0x27, 0x57, 0x5b, 0x63, 0x6d, 0x70, 0x7a, 0x81, 0x82, 0x83, 0x8b, 0x91, 0x92, 0x99, 0xa6, 0xd0, 0xd1, 0xf3, 0xf9, 0xfa]),
    look("Chrome", 0xCDD1D6, 0.12, 1.0, 0x0b, &[0x0b, 0x0c, 0x11, 0x22, 0x39, 0x95, 0xa0, 0xab, 0xcb]),
    look("Copper", 0x8A5638, 0.3, 1.0, 0x1d, &[0x1d]),
    look("Dark metal", 0x3A3B3E, 0.45, 1.0, 0x1f, &[0x0d, 0x0e, 0x10, 0x18, 0x1f, 0x20, 0x59, 0x5a, 0x65, 0x66, 0x88, 0x9b, 0xa1, 0xa2, 0xca, 0xdd, 0xfd, 0xfe]),
    look("Engine metal", 0x7C7E82, 0.45, 1.0, 0x98, &[0x16, 0x98, 0x9a]),
    look("Engine paint", 0x1E1F22, 0.15, 0.0, 0xa7, &[0x13, 0xa7, 0xa8]),
    look("Rubber", 0x0D0D0D, 0.6, 0.0, 0x1e, &[0x1e, 0x23, 0x35, 0x93, 0x9c, 0x9d, 0xac]),
    look("Leather", 0x1E1D1C, 0.5, 0.0, 0xb6, &[0x2a, 0x2e, 0x2f, 0x30, 0x37, 0x7f, 0xb1, 0xb2, 0xb6, 0xbb, 0xbc, 0xbe, 0xc0, 0xc3]),
    look("Fabric", 0x1C1C1E, 0.85, 0.0, 0x25, &[0x25, 0x34, 0x36, 0x87, 0x94, 0x9e, 0x9f, 0xc7, 0xc8, 0xd5, 0xd6, 0xd7]),
    look("Carpet", 0x161617, 0.9, 0.0, 0x31, &[0x31, 0x32, 0x33, 0x85, 0xc6]),
];
const PLASTIC: usize = 1;

/// The look of a surface's number, as its place in [`LOOKS`].
pub(crate) fn of(id: u8) -> usize {
    LOOKS.iter().position(|l| l.ids.contains(&id)).unwrap_or(PLASTIC)
}

/// The look of a triangle by its corners' vertices: what most of them are; where all differ, the one's with the lowest number. The same however
/// the triangle is turned, as Blender turns them.
pub(crate) fn of_triangle(m: &Mesh, t: [u32; 3]) -> Option<usize> {
    let mut c = t.map(|v| (v, 0));
    for x in c.iter_mut() {
        x.1 = of(crate::parts::colours_of(m, x.0 as usize)?[3]);
    }
    c.sort_unstable();
    Some(if c[1].1 == c[2].1 { c[1].1 } else { c[0].1 })
}

/// What the other shaders of the vehicles draw, by the parts they are on in all 10,854 models in high detail (test `shaders_of_the_vehicles`).
pub(crate) fn shader(name: u32) -> Option<&'static str> {
    Some(match name {
        0x389206d1 | 0xe3ba3129 => "Lamp glass",
        0x03b27476 => "Lamp inside",
        0x29648098 | 0x59c1d684 => "Lamp light",
        0xfa9cc069 => "Window glass",
        0x469ebe36 => "Seats and trim",
        0x4d2b05e7 => "Grille and cut-outs",
        0x35186d39 => "Dirt and rust overlay",
        0x5a693bbe => "Gauges",
        0x412da645 => "Stickers",
        0xbd71bdbf => "Wiper sweep",
        0xe0166a30 => "Canopy cloth",
        0x4dc0ac6a => "Rotor blur",
        0x921b19e5 | 0x17f62112 => "Sign",
        0x4aa38282 | 0x476ac73a => "Body",
        _ => return None,
    })
}

/// A material's name in the file.
pub(crate) fn name(what: &str, drawable: usize, shader: usize) -> String {
    format!("{what} [{drawable}.{shader}]")
}

/// The name as it was given, without what Blender puts after a second of the same (`.001`).
fn first(name: &str) -> &str {
    match name.rsplit_once('.') {
        Some((n, copy)) if n.ends_with(']') && !copy.is_empty() && copy.bytes().all(|c| c.is_ascii_digit()) => n,
        _ => name,
    }
}

/// The (drawable, shader) a [`name`] says.
pub(crate) fn piece(name: &str) -> Option<(usize, usize)> {
    let (d, s) = first(name).strip_suffix(']')?.rsplit_once(" [")?.1.split_once('.')?;
    Some((d.parse().ok()?, s.parse().ok()?))
}

/// The look a [`name`] says.
pub(crate) fn named(name: &str) -> Option<usize> {
    piece(name)?;
    let what = first(name).rsplit_once(" [")?.0;
    LOOKS.iter().position(|l| l.name == what)
}

/// A colour as glTF's factors are: linear.
pub(crate) fn linear(rgb: u32) -> [f64; 4] {
    let one = |shift: u32| {
        let c = (rgb >> shift & 255) as f64 / 255.0;
        if c <= 0.04045 { c / 12.92 } else { ((c + 0.055) / 1.055).powf(2.4) }
    };
    [one(16), one(8), one(0), 1.0]
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_name_is_read_back() {
        for (i, l) in LOOKS.iter().enumerate() {
            let n = name(l.name, 0, 12);
            assert_eq!((piece(&n), named(&n), piece(&format!("{n}.001")), named(&format!("{n}.001"))), (Some((0, 12)), Some(i), Some((0, 12)), Some(i)));
            // new points of a look are that look when the file is written again
            assert_eq!(of(l.id), i, "{}", l.name);
        }
        assert_eq!((piece("Lamp glass [0.3]"), named("Lamp glass [0.3]")), (Some((0, 3)), None));
        assert_eq!((piece("Material.001"), piece("Body paint"), named("Chrome")), (None, None, None));
        // a number is one look only
        assert!((0..=255u8).all(|id| LOOKS.iter().filter(|l| l.ids.contains(&id)).count() <= 1));
    }

    #[test]
    fn a_triangle_has_one_look_however_it_is_turned() {
        let colours = [0x00, 0x07, 0x0b, 0x01].iter().flat_map(|&id| [0, 0, 0, id]).collect();
        let m = Mesh { pos: vec![[0.0; 3]; 4], streams: vec![crate::mesh_store::Stream { slot: 24, size: 4, format: 0, data: colours }], idx: Vec::new(), follows: None };
        for t in [[0, 1, 2], [1, 2, 0], [2, 0, 1]] {
            assert_eq!(of_triangle(&m, t), Some(0));
        }
        for t in [[2, 0, 3], [0, 3, 2], [3, 2, 0]] {
            assert_eq!(of_triangle(&m, t), Some(0));
        }
        assert_eq!(of_triangle(&m, [1, 2, 1]), Some(1));
    }
}
