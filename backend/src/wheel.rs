//! Wheels from outside the game, for the app's wheel import: the rim or the tyre of a glTF put in the place of one of
//! the game's wheel models, in vehicles_wheels.rpf.
//!
//! A wheel model of the game (`rim_street_035`, `tyre_car_001`, each with `_mid` and `_hi` twins) is a unit wheel, its
//! axle along x: rim_street_035_hi spans x -0.268 to 0.25 and a radius of 0.5, its hub (the face) between x -0.25 and
//! 0, so the face is at -x; tyre_car_001 spans x -0.27 to 0.27 and a radius of 0.787 (read here from vicerpf's glTF of
//! them). A rim is one skinned geometry a detail level, on 17 bones (`rim_inside_edge_lf` holds the barrel's inner edge,
//! at +x); what each part of it is painted with is the last byte of a vertex's first colour (vicerpf model.rs: the
//! face 0xF1, the lip 0xEF). On a vehicle the game scales the model along the axle to the wheel's width and across it by
//! the wheel's radius over the model's, half the height of its box (vicerpf vehicle.rs, `wheels`). So the new wheel
//! is fitted into the old one's box: its axle turned to x with its face at -x, its width over the old model's width
//! and its radius to the old model's. Its vertices take every stream (skin, colours) from the nearest old vertex
//! (`geometry_edit::write_mesh`), so it bends as the old one did; each of its materials takes one paint number, the one
//! most of its vertices are nearest to, so that a material is painted as one.
//!
//! Brakes, discs and calipers are models of their own in the game: parts named so are left out.

use std::collections::HashMap;
use std::path::{Path, PathBuf};

use anyhow::{Context, Result, bail, ensure};
use serde_json::{Value, json};

use crate::geometry_edit::{self as ge, GeomMesh, Prim};
use crate::{mesh_store as ms, toc};

const LEVELS: &str = "levels.rpf";
/// The archive of the wheel models, in levels.rpf.
pub const ARCHIVE: &str = "levels/americas/vehicles/vehicles_wheels.rpf";
/// The models of a wheel, the most detailed first.
const DETAILS: [&str; 3] = ["_hi", "_mid", ""];
/// The most triangles the most detailed model takes; more is made lighter.
const MOST: usize = 60_000;
/// The least triangles the other models take when the wheel has them: the one the driving camera sees (`_mid`), its far level, and the farthest
/// (the game's own have up to 9,762, a quarter of that and some 250). At twice the replaced rim's, thin spokes became slabs.
const LEAST: [usize; 3] = [24_000, 8_000, 4_000];
/// Where on the wheels' sheet (UV set 28) paint is plain. Every rim of a car picks its shade, wear and small bumps from one sheet of bolt heads,
/// chevrons and grooves (40e4aeb879b8c300, 1e55853c852acacd); two fifths of the game's rim paint lies on this spot of it. With a model's own
/// UVs the spokes had those grooves all over.
const PLAIN: [f32; 2] = [0.0105, 0.963];
/// UV sets 30 and 31 lie on the dirt and mud masks: here is none.
const CLEAN: [f32; 2] = [0.0005, 0.9995];
/// How much of UV set 29 a wheel's width takes, on every wheel of the game measured.
const GRAIN: f32 = 0.36;

#[derive(Clone, Copy, PartialEq, Debug)]
enum Kind {
    Rim,
    Tyre,
    /// brakes and the like
    Other,
}

fn words(p: &Prim) -> String {
    format!("{} {}", p.material.as_deref().unwrap_or(""), p.mesh.as_deref().unwrap_or("")).to_lowercase()
}

/// Whether a material is one of vicerpf's glTF of a game model, whose UVs are for the game's own sheet.
fn of_the_game(p: &Prim) -> bool {
    p.material.as_deref().and_then(|m| m.strip_prefix("drawable")).is_some_and(|m| m.contains("_shader"))
}

/// What a primitive's names say it is.
fn named(p: &Prim) -> Option<Kind> {
    let w = words(p);
    let any = |list: &[&str]| list.iter().any(|k| w.contains(k));
    if any(&["brake", "caliper", "calliper", "rotor", "disc", "disk", "drum"]) {
        Some(Kind::Other)
    } else if any(&["tyre", "tire", "rubber", "tread", "sidewall"]) {
        Some(Kind::Tyre)
    } else if any(&["rim", "wheel", "spoke", "lug", "nut", "bolt", "hub", "chrome", "metal", "alloy"]) {
        Some(Kind::Rim)
    } else {
        None
    }
}

fn sub(a: [f32; 3], b: [f32; 3]) -> [f32; 3] {
    [a[0] - b[0], a[1] - b[1], a[2] - b[2]]
}

/// A wheel of the glTF in the axes of the game's wheel models: x along the axle with the face at -x, not yet sized.
struct Turned {
    prims: Vec<(Kind, Vec<[f32; 3]>, Option<Vec<[f32; 3]>>)>,
}

/// Which part each primitive is, the axle, and the wheel turned so that the axle is x and the face at -x.
/// `face`: where the face is when the file says so (Some(true): the high end of its axle), not found by the hub.
fn turn(prims: &[Prim], flip: bool, face: Option<bool>, notes: &mut Vec<String>) -> Result<Turned> {
    let mut kinds: Vec<Option<Kind>> = prims.iter().map(named).collect();
    let kept: Vec<usize> = (0..prims.len()).filter(|&i| kinds[i] != Some(Kind::Other) && !prims[i].indices.is_empty()).collect();
    ensure!(!kept.is_empty(), "the model has nothing but brakes in it");
    let left_out = prims.len() - kept.len();
    if left_out > 0 {
        notes.push(format!("{left_out} parts named as brakes or empty were left out"));
    }
    // the box; the axle is its shortest side, and seen along it a wheel is round
    let (mut lo, mut hi) = ([f32::MAX; 3], [f32::MIN; 3]);
    for &i in &kept {
        for p in &prims[i].positions {
            for a in 0..3 {
                lo[a] = lo[a].min(p[a]);
                hi[a] = hi[a].max(p[a]);
            }
        }
    }
    let size = sub(hi, lo);
    let axle = (0..3).min_by(|&a, &b| size[a].total_cmp(&size[b])).unwrap();
    let (b, c) = ((axle + 1) % 3, (axle + 2) % 3);
    let (small, big) = (size[b].min(size[c]), size[b].max(size[c]));
    ensure!(small > 0.0 && big / small < 1.25, "this isn't one wheel: seen from the side it is {:.2} by {:.2}, not round (put one wheel alone in the file)", size[b], size[c]);
    ensure!(size[axle] < 0.95 * small, "this isn't one wheel: it is as wide as it is tall");
    let centre: [f32; 3] = std::array::from_fn(|a| (lo[a] + hi[a]) / 2.0);
    let radius = |p: &[f32; 3]| ((p[b] - centre[b]).powi(2) + (p[c] - centre[c]).powi(2)).sqrt();
    // without a name that says, the tyre is the ring outside the rest, which reaches at least a tenth of the radius beyond it
    if !kept.iter().any(|&i| kinds[i] == Some(Kind::Tyre)) {
        let outer = kept.iter().flat_map(|&i| &prims[i].positions).map(radius).fold(0f32, f32::max);
        // a tyre reaches the outside and is deep (its sidewall); a rim's lip reaches it too, but is a thin band
        let ring: Vec<usize> = kept
            .iter()
            .copied()
            .filter(|&i| {
                let (lo, hi) = prims[i].positions.iter().map(radius).fold((f32::MAX, 0f32), |(l, h), r| (l.min(r), h.max(r)));
                kinds[i].is_none() && hi >= 0.97 * outer && (0.55 * outer..=0.88 * outer).contains(&lo)
            })
            .collect();
        let rest = kept.iter().filter(|i| !ring.contains(i)).flat_map(|&i| &prims[i].positions).map(radius).fold(0f32, f32::max);
        if !ring.is_empty() && rest > 0.0 && rest <= 0.9 * outer {
            for &i in &ring {
                kinds[i] = Some(Kind::Tyre);
            }
            notes.push(format!("{} parts were taken as the tyre: they are the ring outside the rest", ring.len()));
        }
    }
    let kinds: Vec<Kind> = kinds.into_iter().map(|k| k.unwrap_or(Kind::Rim)).collect();
    // the face: the rim's hub, nearer one end of its width
    let rim: Vec<&[f32; 3]> = kept.iter().filter(|&&i| kinds[i] == Kind::Rim).flat_map(|&i| &prims[i].positions).collect();
    let mut sign = 1.0f32;
    if let Some(high) = face {
        sign = if high { -1.0 } else { 1.0 };
    } else if !rim.is_empty() {
        let r = rim.iter().map(|p| radius(p)).fold(0f32, f32::max);
        let (a0, a1) = rim.iter().fold((f32::MAX, f32::MIN), |(l, h), p| (l.min(p[axle]), h.max(p[axle])));
        let hub: Vec<f32> = rim.iter().filter(|p| radius(p) < 0.3 * r).map(|p| p[axle]).collect();
        if hub.is_empty() {
            notes.push("the rim has nothing near its middle to tell its face by: it is taken to face the file's lower side of its axle".into());
        } else {
            let mean = hub.iter().sum::<f32>() / hub.len() as f32;
            if mean > (a0 + a1) / 2.0 {
                sign = -1.0;
            }
        }
    }
    if flip {
        sign = -sign;
    }
    // a turn, not a mirror: x along the axle (the face at -x), y and z across it
    let mut ex = [0.0f32; 3];
    ex[axle] = sign;
    let mut ey = [0.0f32; 3];
    ey[b] = 1.0;
    let ez = ms::cross(ex, ey);
    let to = |v: [f32; 3]| [ms::dot(v, ex), ms::dot(v, ey), ms::dot(v, ez)];
    let prims = kept
        .iter()
        .map(|&i| {
            let p = &prims[i];
            (kinds[i], p.positions.iter().map(|&v| to(sub(v, centre))).collect(), p.normals.as_ref().map(|n| n.iter().map(|&v| to(v)).collect()))
        })
        .collect();
    Ok(Turned { prims })
}

/// The box (min, max) of the old model's most detailed geometries.
fn model_box(d: &[u8], virt: usize, l: &ge::Layout) -> Result<([f32; 3], [f32; 3])> {
    let ps: Vec<[f32; 3]> = l.models.iter().filter(|(lv, _)| *lv == 0).flat_map(|(_, m)| &m.geoms).flat_map(|&g| l.buffers[g].positions(d, if l.buffers[g].used > 0 { l.buffers[g].used } else { l.buffers[g].n })).collect();
    let _ = virt;
    ge::extent(&ps).context("the old model has no geometry")
}

/// The wheel part `kind` of the glTF as one mesh in the old model's box `(lo, hi)`, with the material each vertex has.
fn fitted(glb: &[Prim], t: &Turned, kind: Kind, (lo, hi): ([f32; 3], [f32; 3])) -> Result<(GeomMesh, Vec<usize>)> {
    let parts: Vec<usize> = (0..t.prims.len()).filter(|&i| t.prims[i].0 == kind).collect();
    ensure!(!parts.is_empty(), "the model has no {}", if kind == Kind::Tyre { "tyre (name its material tyre, or put one around the rim)" } else { "rim" });
    let all = || parts.iter().flat_map(|&i| &t.prims[i].1);
    let r = all().map(|p| (p[1] * p[1] + p[2] * p[2]).sqrt()).fold(0f32, f32::max);
    let (x0, x1) = all().fold((f32::MAX, f32::MIN), |(l, h), p| (l.min(p[0]), h.max(p[0])));
    ensure!(r > 0.0 && x1 > x0, "the {kind:?} is flat");
    // the old model's radius is half the height of its box; a hair inside it, so that the box stays as it was
    let target = 0.998 * (hi[2] - lo[2]) / 2.0;
    let (cy, cz) = ((lo[1] + hi[1]) / 2.0, (lo[2] + hi[2]) / 2.0);
    let (sx, k) = ((hi[0] - lo[0]) / (x1 - x0), target / r);
    // kept by the old model's material numbers when the file has them, else by its own
    let kept: Vec<&Prim> = glb.iter().filter(|p| named(p) != Some(Kind::Other) && !p.indices.is_empty()).collect();
    let mut materials: HashMap<String, usize> = HashMap::new();
    let mut m = GeomMesh::default();
    let mut of = Vec::new();
    for &i in &parts {
        let (_, pos, nrm) = &t.prims[i];
        let p = kept[i];
        let name = p.material.clone().unwrap_or_else(|| format!("#{i}"));
        let n = materials.len();
        let mat = *materials.entry(name).or_insert(n);
        let base = m.pos.len() as u32;
        for (v, q) in pos.iter().enumerate() {
            m.pos.push([lo[0] + (q[0] - x0) * sx, cy + q[1] * k, cz + q[2] * k]);
            m.nrm.push(nrm.as_ref().and_then(|n| n.get(v)).map(|n| ms::unit([n[0] / sx, n[1] / k, n[2] / k])));
            m.uv.push(if kind == Kind::Rim && !of_the_game(p) { Some(PLAIN) } else { p.uvs.as_ref().and_then(|u| u.get(v)).copied() });
            of.push(mat);
        }
        m.idx.extend(p.indices.iter().map(|&x| x + base));
    }
    Ok((m, of))
}

/// For each material, the paint number most of its vertices are nearest to in the old geometry `g`.
fn paints_of(d: &[u8], virt: usize, g: usize, m: &GeomMesh, of: &[usize]) -> Result<HashMap<usize, u8>> {
    let old = ms::read(d, virt, g)?;
    let Some(colours) = old.stream(24).filter(|s| s.size == 4) else { return Ok(HashMap::new()) };
    let grid = ge::Grid::new(&old.pos);
    let mut votes: HashMap<usize, HashMap<u8, usize>> = HashMap::new();
    let mut seen: HashMap<usize, usize> = HashMap::new();
    for (v, q) in m.pos.iter().enumerate() {
        // a few thousand a material are enough to tell
        let n = seen.entry(of[v]).or_default();
        *n += 1;
        if *n > 4000 && *n % 7 != 0 {
            continue;
        }
        if let Some(near) = grid.nearest(&old.pos, q, 12) {
            *votes.entry(of[v]).or_default().entry(colours.data[4 * near + 3]).or_default() += 1;
        }
    }
    Ok(votes.into_iter().filter_map(|(mat, v)| v.into_iter().max_by_key(|e| (e.1, e.0)).map(|e| (mat, e.0))).collect())
}

/// With the paint numbers a vehicle has for its rims' three colours: the material with the most area takes the first, the
/// next one the second, the others the third.
fn by_area(m: &GeomMesh, of: &[usize], colours: [u8; 3]) -> HashMap<usize, u8> {
    let mut area: HashMap<usize, f64> = of.iter().map(|&o| (o, 0.0)).collect();
    for t in m.idx.chunks_exact(3) {
        let p = [t[0], t[1], t[2]].map(|v| m.pos[v as usize]);
        let c = ms::cross(sub(p[1], p[0]), sub(p[2], p[0]));
        *area.entry(of[t[0] as usize]).or_default() += c.iter().map(|x| (*x as f64).powi(2)).sum::<f64>().sqrt();
    }
    let mut order: Vec<(usize, f64)> = area.into_iter().collect();
    order.sort_by(|a, b| b.1.total_cmp(&a.1).then(a.0.cmp(&b.0)));
    order.into_iter().enumerate().map(|(i, (mat, _))| (mat, colours[i.min(2)])).collect()
}

/// What the model's own materials look like, by the paint number each took: the colour of the largest, as on the screen. A colour that
/// stands for no colour known (car_convert's and forza's grey) is none.
fn worn(prims: &[Prim], turned: &Turned, paints: &HashMap<usize, u8>, m: &GeomMesh, of: &[usize]) -> HashMap<u8, String> {
    // numbered as `fitted` does
    let kept = prims.iter().filter(|p| named(p) != Some(Kind::Other) && !p.indices.is_empty()).enumerate().filter(|(i, _)| turned.prims[*i].0 == Kind::Rim);
    let mut colours: HashMap<usize, Option<[f32; 4]>> = HashMap::new();
    let mut names: HashMap<String, usize> = HashMap::new();
    for (i, p) in kept {
        let n = names.len();
        let n = *names.entry(p.material.clone().unwrap_or_else(|| format!("#{i}"))).or_insert(n);
        colours.entry(n).or_insert(p.colour);
    }
    let mut area: HashMap<usize, usize> = HashMap::new();
    for t in m.idx.chunks_exact(3) {
        *area.entry(of[t[0] as usize]).or_default() += 1;
    }
    let grey = |c: &[f32; 4]| [[0.6; 3], crate::forza::colour("Rim")[..3].try_into().unwrap()].iter().any(|g: &[f32; 3]| (0..3).all(|k| (g[k] - c[k]).abs() < 1e-4));
    let mut out: HashMap<u8, (usize, String)> = HashMap::new();
    for (mat, paint) in paints {
        let (Some(Some(c)), Some(&n)) = (colours.get(mat), area.get(mat)) else { continue };
        if !grey(c) && out.get(paint).is_none_or(|o| o.0 < n) {
            out.insert(*paint, (n, crate::car_convert::screen_hex(*c)));
        }
    }
    out.into_iter().map(|(p, c)| (p, c.1)).collect()
}

/// `m` with at most `want` triangles (and what fits in a geometry).
fn lighter(m: &GeomMesh, want: usize) -> GeomMesh {
    let used = m.pos.len();
    if m.idx.len() / 3 <= want && used <= ms::MAX_VERTICES {
        return m.clone();
    }
    let normals: Option<Vec<[f32; 3]>> = m.nrm.iter().copied().collect();
    // by its shape and its shading: by the shape alone, spokes and lip were crumpled
    let (keep, idx) = match &normals {
        Some(n) => crate::parts::lighten_shaded(&m.pos, n, &m.idx, want, ms::MAX_VERTICES, ms::MAX_TRIANGLES),
        None => crate::parts::lighten_mesh(&m.pos, &m.idx, want, ms::MAX_VERTICES, ms::MAX_TRIANGLES),
    };
    if keep.is_empty() {
        return m.clone();
    }
    GeomMesh {
        pos: keep.iter().map(|&v| m.pos[v]).collect(),
        nrm: match &normals {
            Some(n) => crate::parts::thinned_normals(&m.pos, n, &keep, &idx).into_iter().map(Some).collect(),
            None => vec![None; keep.len()],
        },
        uv: keep.iter().map(|&v| m.uv[v]).collect(),
        paint: keep.iter().map(|&v| m.paint.get(v).copied().flatten()).collect(),
        idx,
        ..Default::default()
    }
}

/// `m` with its corners that are alike as one. A model's file has one for each side of a seam in its own UVs, which a rim here doesn't have, and
/// a mesh can't be made lighter across them.
fn joined(m: &GeomMesh) -> GeomMesh {
    let mut out = GeomMesh::default();
    let mut at: HashMap<([u32; 3], [i16; 3], [u32; 2], Option<u8>), u32> = HashMap::new();
    for &v in &m.idx {
        let v = v as usize;
        let (n, uv, paint) = (m.nrm[v], m.uv[v], m.paint.get(v).copied().flatten());
        let key = (m.pos[v].map(|x| (x + 0.0).to_bits()), n.map_or([i16::MAX; 3], |n| n.map(|x| (x * 1000.0).round() as i16)), uv.map_or([u32::MAX; 2], |u| u.map(f32::to_bits)), paint);
        let i = *at.entry(key).or_insert_with(|| {
            out.pos.push(m.pos[v]);
            out.nrm.push(n);
            out.uv.push(uv);
            out.paint.push(paint);
            out.pos.len() as u32 - 1
        });
        out.idx.push(i);
    }
    out
}

/// Takes the marks of the game's rim off the points of the geometry `g` that are plain on the sheet: each new point is a copy of the nearest old
/// one, which has the wear of an edge or a bolt of another rim.
fn unmarked(d: &mut Vec<u8>, virt: usize, g: usize) -> Result<()> {
    let mut m = ms::read(d, virt, g)?;
    let plain: Vec<usize> = (0..m.pos.len()).filter(|&v| m.uv_at(v, 28).is_some_and(|u| (0..2).all(|k| (u[k] - PLAIN[k]).abs() < 2e-4))).collect();
    for s in m.streams.iter_mut().filter(|s| s.size == 4) {
        for &v in &plain {
            let c = &mut s.data[4 * v..4 * v + 4];
            match s.slot {
                24 => c[..3].fill(0),
                25 => c.copy_from_slice(&[191, 128, 128, 63]),
                26 => c.copy_from_slice(&[255, 0, 61, 61]),
                _ => {}
            }
        }
    }
    for &v in &plain {
        m.set_uv(v, CLEAN, 30..=31);
    }
    for s in m.streams.iter().filter(|s| matches!(s.slot, 24 | 25 | 26 | 30 | 31)) {
        ms::put_stream(d, virt, g, s)?;
    }
    Ok(())
}

/// `m` with its place on UV set 29 laid out as the game's wheels have it: flat from each side, at one scale. A corner between two sides
/// is there once for each. Taken from the nearest old vertex instead, nine in ten triangles of a finer rim had no size there, which
/// none of the game's have.
fn grained(m: &GeomMesh) -> GeomMesh {
    let mut out = GeomMesh::default();
    let mut at: HashMap<(u32, (usize, bool)), u32> = HashMap::new();
    for t in m.idx.chunks_exact(3) {
        let p = [t[0], t[1], t[2]].map(|v| m.pos[v as usize]);
        let way = crate::parts::facing(ms::cross(sub(p[1], p[0]), sub(p[2], p[0])));
        for &v in t {
            let i = *at.entry((v, way)).or_insert_with(|| {
                let v = v as usize;
                out.pos.push(m.pos[v]);
                out.nrm.push(m.nrm.get(v).copied().flatten());
                out.uv.push(m.uv.get(v).copied().flatten());
                out.paint.push(m.paint.get(v).copied().flatten());
                out.grain.push(crate::parts::grain(m.pos[v], way, false, GRAIN));
                out.pos.len() as u32 - 1
            });
            out.idx.push(i);
        }
    }
    out
}

/// Puts the rim (or with `tyre` the tyre) of `glb_path` in the place of the wheel model `slot` (as `rim_street_035`,
/// its three files), written into the mod folder `out` under levels.rpf. `flip` turns it the other way along its axle,
/// for a rim whose face was not told right. With `mesh`, only the meshes of that name are read (a converted Forza car's
/// `WheelLF`). `colours`: see `by_area`; without, each material takes the paint of the old rim's part nearest to it.
#[allow(clippy::too_many_arguments)]
pub fn build(game: &Path, names: Option<PathBuf>, glb_path: &Path, slot: &str, tyre: bool, flip: bool, face: Option<bool>, mesh: Option<&str>, colours: Option<[u8; 3]>, out: &Path) -> Result<Value> {
    ensure!(!slot.is_empty() && slot.bytes().all(|c| c.is_ascii_lowercase() || c.is_ascii_digit() || c == b'_'), "--as names a wheel model, as rim_street_035");
    ensure!(slot.starts_with(if tyre { "tyre_" } else { "rim_" }), "a {} goes in the place of a {} model", if tyre { "tyre" } else { "rim" }, if tyre { "tyre_" } else { "rim_" });
    let glb = std::fs::read(glb_path).with_context(|| format!("reading {}", glb_path.display()))?;
    let mut prims = ge::read_glb(&glb).context("reading the model")?;
    if let Some(name) = mesh {
        prims.retain(|p| p.mesh.as_deref().is_some_and(|m| m.eq_ignore_ascii_case(name)));
        ensure!(!prims.is_empty(), "the model has no mesh named {name}");
    }
    ensure!(!prims.is_empty(), "the model has no meshes");
    let mut notes = Vec::new();
    let turned = turn(&prims, flip, face, &mut notes)?;
    let kind = if tyre { Kind::Tyre } else { Kind::Rim };
    let reader = toc::Reader::new(game, names)?;
    let mut entries = Vec::new();
    let mut levels = Vec::new();
    let mut paints: Option<HashMap<usize, u8>> = None;
    let mut mesh: Option<(GeomMesh, Vec<usize>)> = None;
    let mut light: Option<GeomMesh> = None;
    for detail in DETAILS {
        let inner = format!("{ARCHIVE}/{slot}{detail}.zdr");
        let (mut d, virt) = toc::read_resource(&reader, &game.join(LEVELS), &inner).with_context(|| format!("no wheel model {slot}{detail} in the game"))?;
        let before = d.len();
        let mut l = ge::layout(&d, virt)?;
        if mesh.is_none() {
            // sized by the most detailed model's box, the same for all three
            mesh = Some(fitted(&prims, &turned, kind, model_box(&d, virt, &l)?)?);
        }
        let (full, of) = mesh.as_mut().unwrap();
        let mut lods: Vec<usize> = l.models.iter().map(|m| m.0).collect();
        lods.sort_unstable();
        lods.dedup();
        for lod in lods {
            let geoms: Vec<usize> = l.models.iter().filter(|m| m.0 == lod).flat_map(|m| m.1.geoms.clone()).collect();
            let tris = |l: &ge::Layout, g: usize| ms::triangles(&d, virt, l.buffers[g].g).unwrap_or(0);
            let Some(&main) = geoms.iter().max_by_key(|&&g| tris(&l, g)) else { continue };
            let stock = tris(&l, main);
            if paints.is_none() && !tyre {
                let p = match colours {
                    Some(c) => by_area(full, of, c),
                    None => paints_of(&d, virt, l.buffers[main].g, full, of)?,
                };
                full.paint = of.iter().map(|m| p.get(m).copied()).collect();
                light = Some(joined(full));
                paints = Some(p);
            }
            let least = match (detail, lod) {
                ("_hi", 0) => MOST,
                ("_mid", 0) => LEAST[0],
                ("", _) => LEAST[2],
                _ => LEAST[1],
            };
            let want = if tyre && least != MOST { (2 * stock).max(300) } else { least.max(2 * stock) };
            let full = light.as_ref().unwrap_or(full);
            let mut m = grained(&lighter(full, want));
            // the corners there are twice can be more than a geometry holds
            for part in [0.8, 0.6, 0.4, 0.2] {
                if m.pos.len() <= ms::MAX_VERTICES {
                    break;
                }
                m = grained(&lighter(full, (want as f64 * part) as usize));
            }
            let meshlets = ge::write_mesh(&mut d, virt, &mut l, main, &m).map_err(|e| anyhow::anyhow!("{slot}{detail}, detail level {lod}: {e}"))?;
            if !tyre {
                unmarked(&mut d, virt, l.buffers[main].g)?;
            }
            let mut cleared = 0;
            for &g in geoms.iter().filter(|&&g| g != main) {
                if ge::clear_geometry(&mut d, virt, &mut l, g).is_ok() {
                    cleared += 1;
                }
            }
            levels.push(json!({ "model": format!("{slot}{detail}"), "level": lod, "stockTriangles": stock, "triangles": m.idx.len() / 3, "vertices": m.pos.len(), "meshlets": meshlets, "cleared": cleared }));
        }
        ge::grow_bounds(&mut d, &l);
        let d = ms::finish(d, virt, before);
        let entry = format!("{LEVELS}/{inner}");
        let at = out.join(entry.split('/').collect::<PathBuf>());
        std::fs::create_dir_all(at.parent().unwrap())?;
        std::fs::write(&at, &d).with_context(|| format!("writing {}", at.display()))?;
        entries.push(entry);
    }
    if entries.is_empty() {
        bail!("no model of {slot} was written");
    }
    let paints = paints.unwrap_or_default();
    let worn = mesh.as_ref().filter(|_| !tyre).map(|(m, of)| worn(&prims, &turned, &paints, m, of)).unwrap_or_default();
    let paints: Vec<Value> = paints.into_iter().map(|(m, p)| json!({ "material": m, "paint": p })).collect();
    Ok(json!({ "entries": entries, "levels": levels, "paints": paints, "colours": worn, "notes": notes }))
}

#[cfg(test)]
mod tests {
    use super::*;

    /// How heavy the game's own wheel models get up close (VCS_GAME, VCS_NAMES, VCS_LIST: a file with their entries).
    #[test]
    #[ignore = "reads the game: VCS_GAME, VCS_NAMES, VCS_LIST"]
    fn the_heaviest_stock_wheels() {
        use rayon::prelude::*;
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = toc::Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let list = std::fs::read_to_string(std::env::var("VCS_LIST").unwrap()).unwrap();
        let mut all: Vec<(usize, usize, usize, String)> = list
            .lines()
            .collect::<Vec<_>>()
            .par_iter()
            .filter_map(|e| {
                let inner = e.trim().strip_prefix(LEVELS)?.strip_prefix('/')?;
                let (d, virt) = toc::read_resource(&reader, &game.join(LEVELS), inner).ok()?;
                let l = ge::layout(&d, virt).ok()?;
                let of: Vec<(usize, usize)> = l.models.iter().filter(|m| m.0 == 0).flat_map(|m| m.1.geoms.clone()).map(|g| (ms::triangles(&d, virt, l.buffers[g].g).unwrap_or(0), l.buffers[g].n)).collect();
                Some((of.iter().map(|g| g.0).sum(), of.iter().map(|g| g.1).sum(), d.len(), inner.rsplit('/').next()?.to_owned()))
            })
            .collect();
        all.sort();
        assert!(!all.is_empty());
        for kind in ["rim_", "tyre_"] {
            for end in ["_hi.zdr", "_mid.zdr"] {
                let of: Vec<_> = all.iter().filter(|a| a.3.starts_with(kind) && a.3.ends_with(end)).collect();
                if let Some(m) = of.get(of.len() / 2) {
                    println!("{kind}*{end}: {} models, middle one {} triangles, heaviest {:?}", of.len(), m.0, of.iter().rev().take(3).collect::<Vec<_>>());
                }
            }
        }
    }

    fn prim(material: &str, positions: Vec<[f32; 3]>) -> Prim {
        let n = positions.len() as u32;
        let mut p = Prim::plain(positions, (0..n - n % 3).collect());
        p.material = Some(material.into());
        p
    }

    /// A ring of `n` points about the axle `axle` at radius `r`, at `at` along the axle.
    fn ring(axle: usize, r: f32, at: f32, n: usize) -> Vec<[f32; 3]> {
        (0..n)
            .map(|i| {
                let a = i as f32 / n as f32 * std::f32::consts::TAU;
                let mut p = [0.0; 3];
                p[axle] = at;
                p[(axle + 1) % 3] = r * a.cos();
                p[(axle + 2) % 3] = r * a.sin();
                p
            })
            .collect()
    }

    /// A rim along y (a glTF's up, in the game's axes), its hub at +y: turned so that the axle is x and the hub at -x.
    #[test]
    fn the_axle_becomes_x_and_the_face_minus_x() {
        let mut rim = ring(1, 0.23, -0.1, 30);
        rim.extend(ring(1, 0.23, 0.1, 30));
        rim.extend(ring(1, 0.04, 0.08, 30)); // the hub, at +y
        let tyre = [ring(1, 0.33, -0.11, 30), ring(1, 0.33, 0.11, 30), ring(1, 0.24, 0.0, 30)].concat();
        let prims = vec![prim("Rim_Chrome", rim), prim("Tyre", tyre), prim("brake_caliper", ring(1, 0.1, 0.0, 6))];
        let mut notes = Vec::new();
        let t = turn(&prims, false, None, &mut notes).unwrap();
        assert_eq!(t.prims.len(), 2, "the caliper is left out");
        assert_eq!(t.prims[0].0, Kind::Rim);
        assert_eq!(t.prims[1].0, Kind::Tyre);
        let hub: Vec<_> = t.prims[0].1.iter().filter(|p| (p[1] * p[1] + p[2] * p[2]).sqrt() < 0.1).collect();
        assert!(hub.iter().all(|p| p[0] < 0.0), "the hub is at -x: {hub:?}");
        // fitted into rim_street_035_hi's box: its width and radius
        let (m, of) = fitted(&prims, &t, Kind::Rim, ([-0.268, -0.5, -0.5], [0.25, 0.5, 0.5])).unwrap();
        let (lo, hi) = ge::extent(&m.pos).unwrap();
        assert!((lo[0] + 0.268).abs() < 1e-4 && (hi[0] - 0.25).abs() < 1e-4, "{lo:?} {hi:?}");
        let r = m.pos.iter().map(|p| (p[1] * p[1] + p[2] * p[2]).sqrt()).fold(0f32, f32::max);
        assert!((r - 0.499).abs() < 1e-3, "{r}");
        assert_eq!(of.len(), m.pos.len());
        // with flip the other way
        let t = turn(&prims, true, None, &mut notes).unwrap();
        assert!(t.prims[0].1.iter().filter(|p| (p[1] * p[1] + p[2] * p[2]).sqrt() < 0.1).all(|p| p[0] > 0.0));
    }

    /// A face the file names wins over the hub (a deep dish's hub sits at the back): Forza's wheels face their +x.
    #[test]
    fn a_named_face_wins_over_the_hub() {
        let mut rim = ring(1, 0.23, -0.1, 30);
        rim.extend(ring(1, 0.23, 0.1, 30));
        rim.extend(ring(1, 0.04, 0.08, 30)); // the hub, at +y
        let prims = vec![prim("Rim", rim)];
        let hub_x = |t: &Turned| t.prims[0].1.iter().filter(|p| (p[1] * p[1] + p[2] * p[2]).sqrt() < 0.1).map(|p| p[0]).sum::<f32>();
        // the face named at the low end of y, away from the hub: it goes to -x, so the hub is at +x
        assert!(hub_x(&turn(&prims, false, Some(false), &mut Vec::new()).unwrap()) > 0.0);
        assert!(hub_x(&turn(&prims, false, Some(true), &mut Vec::new()).unwrap()) < 0.0);
        assert!(hub_x(&turn(&prims, true, Some(true), &mut Vec::new()).unwrap()) > 0.0, "flip still turns it");
    }

    fn rim_far() -> Vec<[f32; 3]> {
        [ring(0, 0.23, -0.1, 30), ring(0, 0.23, 0.1, 30)].concat().iter().map(|p| [p[0], p[1] + 2.0, p[2]]).collect()
    }

    /// Without names, the ring outside the rest is the tyre; a set of four wheels is refused.
    #[test]
    fn an_unnamed_tyre_is_the_outer_ring_and_four_wheels_are_refused() {
        let rim = [ring(0, 0.23, -0.1, 30), ring(0, 0.23, 0.1, 30)].concat();
        let tyre = [ring(0, 0.33, -0.11, 30), ring(0, 0.33, 0.11, 30), ring(0, 0.24, 0.0, 30)].concat();
        let prims = vec![prim("a", rim.clone()), prim("b", tyre)];
        let t = turn(&prims, false, None, &mut Vec::new()).unwrap();
        assert_eq!((t.prims[0].0, t.prims[1].0), (Kind::Rim, Kind::Tyre));
        let far: Vec<[f32; 3]> = rim.iter().map(|p| [p[0], p[1] + 2.0, p[2]]).collect();
        let err = turn(&[prim("a", rim.clone()), prim("b", far)], false, None, &mut Vec::new()).err().unwrap();
        assert!(format!("{err}").contains("isn't one wheel"), "{err}");
        // a rim alone whose lip is a primitive of its own: the lip is a thin band, no tyre
        let lip = [ring(0, 0.25, -0.1, 30), ring(0, 0.235, 0.1, 30)].concat();
        let hub = [ring(0, 0.05, -0.08, 30), ring(0, 0.2, -0.08, 30)].concat();
        let t = turn(&[prim("a", lip), prim("b", hub)], false, None, &mut Vec::new()).unwrap();
        assert!(t.prims.iter().all(|p| p.0 == Kind::Rim));
        let err = turn(&[prim("a", rim), prim("b", rim_far())], false, None, &mut Vec::new()).err().unwrap();
        assert!(format!("{err}").contains("isn't one wheel"), "{err}");
    }

    #[test]
    fn the_largest_material_takes_the_first_colour() {
        // four triangles of the materials 0 to 3, each larger than the one before
        let mut m = GeomMesh::default();
        let mut of = Vec::new();
        for i in 0..4u32 {
            let s = (i + 1) as f32;
            m.pos.extend([[0.0; 3], [0.0, s, 0.0], [0.0, 0.0, s]]);
            m.idx.extend([3 * i, 3 * i + 1, 3 * i + 2]);
            of.extend([i as usize; 3]);
        }
        assert_eq!(by_area(&m, &of, [246, 244, 237]), HashMap::from([(3, 246), (2, 244), (1, 237), (0, 237)]));
    }

    #[test]
    fn every_triangle_has_a_size_in_the_grain() {
        // a cube: its corners are there once for each side
        let c = |i: u32| std::array::from_fn(|k| if i >> k & 1 == 1 { 0.5 } else { -0.5 });
        let quads = [[0, 2, 6, 4], [1, 5, 7, 3], [0, 4, 5, 1], [2, 3, 7, 6], [0, 1, 3, 2], [4, 6, 7, 5]];
        let idx = quads.iter().flat_map(|q: &[u32; 4]| [q[0], q[1], q[2], q[0], q[2], q[3]]).collect();
        let m = grained(&GeomMesh { pos: (0..8).map(c).collect(), idx, ..Default::default() });
        assert_eq!((m.pos.len(), m.grain.len(), m.idx.len()), (24, 24, 36));
        for t in m.idx.chunks_exact(3) {
            let [a, b, c] = [t[0], t[1], t[2]].map(|v| m.grain[v as usize]);
            let area = (b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1]);
            assert!((area.abs() - GRAIN * GRAIN).abs() < 1e-5 && area < 0.0, "u x v looks into the wheel on every side: {area}");
        }
    }

    /// A disc of thin spokes with its normals, and with a seam in its own UVs along every quad.
    fn spokes() -> GeomMesh {
        let mut m = GeomMesh::default();
        for s in 0..10 {
            let turn = s as f32 / 10.0 * std::f32::consts::TAU;
            for i in 0..60 {
                for j in 0..12 {
                    let at = |i: usize, j: usize| {
                        let (r, a) = (0.1 + 0.4 * i as f32 / 60.0, j as f32 / 12.0 * std::f32::consts::TAU);
                        let (x, w) = (0.015 * a.cos(), 0.015 * a.sin());
                        let (c, s) = (turn.cos(), turn.sin());
                        ([x, r * c - w * s, r * s + w * c], [a.cos(), -a.sin() * s, a.sin() * c])
                    };
                    let base = m.pos.len() as u32;
                    for (p, n) in [at(i, j), at(i + 1, j), at(i, (j + 1) % 12), at(i + 1, (j + 1) % 12)] {
                        m.pos.push(p);
                        m.nrm.push(Some(n));
                        m.uv.push(Some(PLAIN));
                    }
                    m.idx.extend([0, 1, 2, 2, 1, 3].map(|k| base + k));
                }
            }
        }
        m
    }

    #[test]
    fn thin_spokes_stay_spokes_when_made_lighter() {
        let whole = spokes();
        let one = joined(&whole);
        assert_eq!(one.idx.len(), whole.idx.len());
        assert!(one.pos.len() * 3 < whole.pos.len(), "{} of {}", one.pos.len(), whole.pos.len());
        let m = lighter(&one, one.idx.len() / 3 / 6);
        assert!(m.idx.len() < one.idx.len() / 3, "{} of {}", m.idx.len(), one.idx.len());
        // none is further from a spoke's middle line than it was, and the shading is that of the place
        for (p, n) in m.pos.iter().zip(&m.nrm) {
            let off = (0..10).map(|s| s as f32 / 10.0 * std::f32::consts::TAU).map(|a| ((p[1] * a.sin() - p[2] * a.cos()).powi(2) + p[0].powi(2)).sqrt()).fold(f32::MAX, f32::min);
            assert!((off - 0.015).abs() < 0.002, "{off}");
            assert!(n.is_some());
        }
        for t in m.idx.chunks_exact(3) {
            let mid: [f32; 3] = std::array::from_fn(|k| t.iter().map(|&v| m.pos[v as usize][k]).sum::<f32>() / 3.0);
            let off = (0..10).map(|s| s as f32 / 10.0 * std::f32::consts::TAU).map(|a| ((mid[1] * a.sin() - mid[2] * a.cos()).powi(2) + mid[0].powi(2)).sqrt()).fold(f32::MAX, f32::min);
            assert!(off < 0.016, "a triangle between two spokes: {off}");
        }
    }

    #[test]
    fn a_rim_from_outside_is_plain_on_the_wheels_sheet() {
        let uvs = |name: &str| {
            let mut p = prim(name, [ring(0, 0.5, -0.2, 12), ring(0, 0.1, 0.2, 12)].concat());
            p.uvs = Some(vec![[0.4, 0.6]; p.positions.len()]);
            let prims = [p];
            let t = turn(&prims, false, None, &mut Vec::new()).unwrap();
            fitted(&prims, &t, Kind::Rim, ([-0.25, -0.5, -0.5], [0.25, 0.5, 0.5])).unwrap().0.uv
        };
        assert!(uvs("wheel_paint").iter().all(|u| *u == Some(PLAIN)));
        // one of the game's own that was edited is laid out for that sheet
        assert!(uvs("drawable0_shader0").iter().all(|u| *u == Some([0.4, 0.6])));
    }

    /// Each stream of the nearest level's largest geometry of the wheel models in VCS_LIST (entries of the game, or files), written to VCS_OUT for
    /// studying: a line of what it has, then the bytes.
    #[test]
    #[ignore = "reads the game: VCS_GAME, VCS_LIST, VCS_OUT"]
    fn streams_of_the_wheels() {
        use std::io::Write;
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = toc::Reader::new(&game, None).unwrap();
        let out = PathBuf::from(std::env::var("VCS_OUT").unwrap());
        std::fs::create_dir_all(&out).unwrap();
        for e in std::fs::read_to_string(std::env::var("VCS_LIST").unwrap()).unwrap().lines() {
            let (d, virt) = match e.strip_prefix("levels.rpf/") {
                Some(inner) => toc::read_resource(&reader, &game.join(LEVELS), inner).unwrap(),
                None => {
                    let (d, v) = ms::open(std::fs::read(e).unwrap());
                    (d, v.unwrap())
                }
            };
            let l = ge::layout(&d, virt).unwrap();
            let g = l.models.iter().filter(|m| m.0 == 0).flat_map(|m| m.1.geoms.clone()).max_by_key(|&g| l.buffers[g].n).unwrap();
            let m = ms::read(&d, virt, l.buffers[g].g).unwrap();
            let name = Path::new(e).file_stem().unwrap().to_str().unwrap();
            let mut f = std::fs::File::create(out.join(format!("{name}.bin"))).unwrap();
            let res = sixng_core::resource::Resource { sys: d[..virt].to_vec(), gfx: Vec::new(), gfx_base: 0 };
            for s in sixng_core::drawable::find_shaders(&res) {
                println!("SHADER {name} {} {:?}", s.name_hash, s.textures.iter().map(|t| format!("{:?}", t)).collect::<Vec<_>>());
            }
            let heads: Vec<Value> = m.streams.iter().map(|s| json!([s.slot, s.size, s.format])).collect();
            writeln!(f, "{}", json!({ "n": m.pos.len(), "tris": m.idx.len() / 3, "geoms": l.buffers.len(), "streams": heads })).unwrap();
            f.write_all(&m.pos.iter().flatten().flat_map(|x| x.to_le_bytes()).collect::<Vec<u8>>()).unwrap();
            f.write_all(&m.idx.iter().flat_map(|x| x.to_le_bytes()).collect::<Vec<u8>>()).unwrap();
            m.streams.iter().for_each(|s| f.write_all(&s.data).unwrap());
        }
    }

    /// UNVERIFIED in the game here: the game's own rim_street_035 put in its own place (VCS_WHEEL_TEST = the game folder;
    /// the glTF vicerpf wrote of rim_street_035_hi in VCS_WHEEL_GLB).
    #[test]
    #[ignore]
    fn a_game_rim_goes_back_in_its_own_place() {
        let (Ok(game), Ok(glb)) = (std::env::var("VCS_WHEEL_TEST"), std::env::var("VCS_WHEEL_GLB")) else { return };
        let out = std::env::temp_dir().join("vcs-wheel-test");
        let _ = std::fs::remove_dir_all(&out);
        let r = build(Path::new(&game), None, Path::new(&glb), "rim_street_035", false, false, None, None, None, &out).unwrap();
        println!("{}", serde_json::to_string_pretty(&r).unwrap());
        assert_eq!(r["entries"].as_array().unwrap().len(), 3);
    }
}
