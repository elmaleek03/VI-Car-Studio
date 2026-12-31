//! Several materials' pictures on one car: a game car's livery is one texture, so each material's picture gets a
//! place on a 2048² sheet and its UVs are moved onto it. All of it is drawn by the stickers' shader, as a livery is.
use super::{Part, Picture};
use image::{RgbaImage, imageops};

const SIDE: u32 = 2048;
/// Clear pixels between two places, and how much further each picture is printed than it is used.
const GAP: u32 = 8;
const EDGE: u32 = 3;
/// The corner left clear for the donor's own stickers (parts.rs `clear_spot`).
const CORNER: u32 = SIDE / 16;

/// Rows, the highest first; None: no room.
fn rows(sizes: &[[u32; 2]]) -> Option<Vec<[u32; 2]>> {
    let mut order: Vec<usize> = (0..sizes.len()).collect();
    order.sort_by_key(|&i| std::cmp::Reverse((sizes[i][1], sizes[i][0])));
    let (mut x, mut y, mut high) = (GAP, GAP, 0);
    let mut out = vec![[0; 2]; sizes.len()];
    for i in order {
        let [w, h] = sizes[i];
        let right = |y: u32| if y + h + GAP > SIDE - CORNER { SIDE - CORNER } else { SIDE };
        if x + w + GAP > right(y) {
            (x, y, high) = (GAP, y + high + GAP, 0);
        }
        if x + w + GAP > right(y) || y + h + GAP > SIDE {
            return None;
        }
        out[i] = [x, y];
        x += w + GAP;
        high = high.max(h);
    }
    Some(out)
}

struct Source {
    bytes: Picture,
    image: Option<RgbaImage>,
    low: [f32; 2],
    high: [f32; 2],
}

/// Puts the pictures of `parts` (each with UVs and a picture) on one sheet. With fewer than two pictures nothing
/// changes. A part whose picture cannot go on it (tiled, unreadable) loses its picture and is told.
pub(super) fn pack(mut parts: Vec<&mut Part>, warnings: &mut Vec<String>) {
    let mut sources: Vec<Source> = Vec::new();
    let mut of = Vec::with_capacity(parts.len());
    for p in &parts {
        let (Some(bytes), Some(uv)) = (&p.picture, &p.uv) else {
            of.push(None);
            continue;
        };
        // a whole step of UV shows the same picture
        let mut low = [f32::MAX; 2];
        let mut high = [f32::MIN; 2];
        for &i in &p.idx {
            for k in 0..2 {
                low[k] = low[k].min(uv[i as usize][k]);
                high[k] = high[k].max(uv[i as usize][k]);
            }
        }
        let step: [f32; 2] = std::array::from_fn(|k| (low[k] + 1e-3).floor());
        let low: [f32; 2] = std::array::from_fn(|k| low[k] - step[k]);
        let high: [f32; 2] = std::array::from_fn(|k| high[k] - step[k]);
        let n = sources.iter().position(|s| s.bytes == *bytes).unwrap_or_else(|| {
            sources.push(Source { bytes: bytes.clone(), image: None, low, high });
            sources.len() - 1
        });
        for k in 0..2 {
            sources[n].low[k] = sources[n].low[k].min(low[k]);
            sources[n].high[k] = sources[n].high[k].max(high[k]);
        }
        of.push(Some((n, step)));
    }
    if sources.len() < 2 {
        return;
    }
    for s in &mut sources {
        // only what lies within the picture once: a tiled one would need its repeats drawn
        if s.low.iter().chain(&s.high).all(|v| (-0.02..=1.02).contains(v)) {
            s.image = image::load_from_memory(&s.bytes).ok().map(|i| i.to_rgba8());
        }
        s.low = s.low.map(|v| v.clamp(0.0, 1.0));
        s.high = s.high.map(|v| v.clamp(0.0, 1.0));
    }
    // the pixels each picture's used part has, and one scale for all of them that lets them fit
    let used: Vec<usize> = (0..sources.len()).filter(|&i| sources[i].image.is_some()).collect();
    let full: Vec<[f32; 2]> = used
        .iter()
        .map(|&i| {
            let s = &sources[i];
            let img = s.image.as_ref().unwrap();
            [((s.high[0] - s.low[0]) * img.width() as f32).max(4.0), ((s.high[1] - s.low[1]) * img.height() as f32).max(4.0)]
        })
        .collect();
    let mut ease = 1.0f32;
    let (sizes, at) = loop {
        let sizes: Vec<[u32; 2]> = full.iter().map(|s| s.map(|v| ((v * ease).round() as u32).clamp(4, SIDE - 2 * GAP - CORNER))).collect();
        if let Some(at) = rows(&sizes) {
            break (sizes, at);
        }
        ease *= 0.93;
        if ease < 0.02 {
            warnings.push("Too many pictures for one sheet: the materials are left plain.".into());
            parts.iter_mut().for_each(|p| p.picture = None);
            return;
        }
    };
    let mut sheet = RgbaImage::new(SIDE, SIDE);
    let mut cells = vec![None; sources.len()];
    for ((&i, size), at) in used.iter().zip(sizes).zip(at) {
        let s = &sources[i];
        let img = s.image.as_ref().unwrap();
        let (w, h) = img.dimensions();
        let x = ((s.low[0] * w as f32).floor() as u32).min(w - 1);
        let y = ((s.low[1] * h as f32).floor() as u32).min(h - 1);
        let cw = (((s.high[0] - s.low[0]) * w as f32).ceil() as u32).clamp(1, w - x);
        let ch = (((s.high[1] - s.low[1]) * h as f32).ceil() as u32).clamp(1, h - y);
        let crop = imageops::crop_imm(img, x, y, cw, ch).to_image();
        let small = imageops::resize(&crop, size[0], size[1], imageops::FilterType::Lanczos3);
        // its edge pixels go on a little, so that smaller mip levels don't mix in the neighbours
        for dy in 0..size[1] + 2 * EDGE {
            for dx in 0..size[0] + 2 * EDGE {
                let px = small.get_pixel(dx.saturating_sub(EDGE).min(size[0] - 1), dy.saturating_sub(EDGE).min(size[1] - 1));
                sheet.put_pixel(at[0] + dx - EDGE, at[1] + dy - EDGE, *px);
            }
        }
        cells[i] = Some((at, size));
    }
    let mut png = Vec::new();
    if sheet.write_to(&mut std::io::Cursor::new(&mut png), image::ImageFormat::Png).is_err() {
        return;
    }
    let png: Picture = std::sync::Arc::new(png);
    for (p, of) in parts.iter_mut().zip(of) {
        let Some((n, step)) = of else { continue };
        let (Some((at, size)), Some(uv)) = (cells[n], p.uv.as_mut()) else {
            warnings.push(format!("The picture of {} is tiled or unreadable: it was left plain.", p.material));
            p.picture = None;
            continue;
        };
        let s = &sources[n];
        for uv in uv.iter_mut() {
            *uv = std::array::from_fn(|k| {
                let across = (s.high[k] - s.low[k]).max(1e-6);
                let v = ((uv[k] - step[k] - s.low[k]) / across).clamp(0.0, 1.0);
                (at[k] as f32 + v * size[k] as f32) / SIDE as f32
            });
        }
        p.picture = Some(png.clone());
    }
    if ease < 0.999 {
        warnings.push(format!("{} pictures share one 2048 sheet, each at {:.0} % of its size.", used.len(), ease * 100.0));
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::car_convert::Kind;

    fn part(material: &str, rgb: [u8; 3], shift: f32) -> Part {
        let mut png = Vec::new();
        RgbaImage::from_pixel(1024, 512, image::Rgba([rgb[0], rgb[1], rgb[2], 255])).write_to(&mut std::io::Cursor::new(&mut png), image::ImageFormat::Png).unwrap();
        let uv = vec![[shift, 0.0], [shift + 1.0, 0.0], [shift + 0.5, 1.0]];
        Part { name: material.into(), kind: Kind::Other, material: material.into(), colour: None, pos: vec![[0.0; 3]; 3], nrm: vec![[0.0, 0.0, 1.0]; 3], uv: Some(uv), idx: vec![0, 1, 2], picture: Some(std::sync::Arc::new(png)), tag: None, opens: None }
    }

    #[test]
    fn each_material_lands_on_its_own_picture() {
        let colours = [[200, 0, 0], [0, 200, 0], [0, 0, 200]];
        let mut parts = [part("a_livery", colours[0], 0.0), part("b_livery", colours[1], 2.0), part("c_livery", colours[2], 0.0)];
        let mut warnings = Vec::new();
        pack(parts.iter_mut().collect(), &mut warnings);
        let sheet = image::load_from_memory(parts[0].picture.as_ref().unwrap()).unwrap().to_rgba8();
        for (p, c) in parts.iter().zip(colours) {
            assert_eq!(p.picture, parts[0].picture);
            for uv in p.uv.as_ref().unwrap() {
                let at = uv.map(|v| (v * SIDE as f32) as u32);
                assert_eq!(sheet.get_pixel(at[0].min(SIDE - 1), at[1].min(SIDE - 1)).0, [c[0], c[1], c[2], 255], "{} {uv:?}", p.material);
            }
        }
        assert_eq!(sheet.get_pixel(SIDE - 1, SIDE - 1).0[3], 0);
    }

    #[test]
    fn one_picture_is_left_as_it_is_and_a_tiled_one_goes_plain() {
        let mut one = [part("a_livery", [1, 2, 3], 0.0)];
        let before = one[0].uv.clone();
        pack(one.iter_mut().collect(), &mut Vec::new());
        assert_eq!(one[0].uv, before);
        let mut two = [part("a_livery", [9, 9, 9], 0.0), part("b_livery", [8, 8, 8], 0.0)];
        two[1].uv = Some(vec![[0.0, 0.0], [4.0, 0.0], [2.0, 4.0]]);
        let mut warnings = Vec::new();
        pack(two.iter_mut().collect(), &mut warnings);
        assert!(two[1].picture.is_none() && !warnings.is_empty());
    }
}
