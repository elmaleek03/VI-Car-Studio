//! The collision of a car with a whole new body: the game car's own pieces, reshaped to follow what is drawn now.
//!
//! What was read from all 327 stock vehicles (2026-12-31): a fragment's composite (`ptr(ptr(0x10) + 0x20)`, type 6) has a list of pieces at
//! +0x70, their matrices at +0x78, how many at +0x98 and a tree of their boxes at +0xA0. A piece of points and triangles (type 4) has its
//! points as 16-bit numbers (+0xB0; +0x78 once more, drawn in by its margin), each triangle with its neighbours and how far each edge
//! stands out, and for each octant the points that can be the outermost one in its directions (+0xC0, +0xC8). A dented piece has two meshes
//! more at +0xF8, over points of their own. All of these are written anew here; which points make which triangle never changes, nor do
//! the pieces' masses, materials, flags and margins, nor the wheels.
//!
//! The reshaping: the box of the old body goes onto that of the new one, then each side is moved by what the two bodies still differ there,
//! evened out over `REACH`. Tried on game cars given one another's bodies, that leaves a middle gap of about 4 cm; their own have 3 to 7.
//! More of it than that made it worse: a hitbox is much plainer than a body.

use super::held::Cage;
use super::*;

/// How far what is known of a side reaches, metres.
const REACH: f32 = 0.12;
/// Two sides further apart than this aren't the same surface.
const APART: f32 = 0.12;
/// How far a point may stand out that one of a piece's lists has no room for, metres.
const LEFT_OUT: f32 = 0.01;
/// How much must be known around a point for it to move all the way.
const KEEP: f32 = 2.0;
/// The places a side is looked at, across, along and up.
const PLACES: [usize; 3] = [24, 40, 14];
/// The sides a body is looked at from: the axis, and whether from its low end. Not from below, where the road is.
const SIDES: [(usize, bool); 5] = [(0, true), (0, false), (1, true), (1, false), (2, false)];

type Triangle = [[f32; 3]; 3];
type Box3 = ([f32; 3], [f32; 3]);

/// How well a hitbox fits, for the report: the middle gap to the body as seen from outside, in metres.
#[derive(Serialize, Deserialize, Clone, Copy, Debug, PartialEq)]
#[serde(rename_all = "camelCase")]
pub(super) struct Fit {
    /// how many pieces were reshaped
    pub pieces: usize,
    /// the game car's own hitbox and body
    pub stock: f32,
    /// its hitbox on the new body, had it stayed
    pub was: f32,
    pub now: f32,
}

/// What is drawn at a level, in the vehicle's place.
pub(super) fn surface(x: &Model, geoms: &[(usize, u32)], meshes: &HashMap<usize, Mesh>) -> Vec<Triangle> {
    let mut out = Vec::new();
    for m in geoms.iter().filter_map(|g| meshes.get(&g.0)) {
        let at = m.follows.and_then(|f| x.bones.get(f as usize)).map(|b| b.world);
        let place = |v: u32| at.map_or(m.pos[v as usize], |w| cc::apply(&w, m.pos[v as usize]));
        out.extend(m.idx.chunks_exact(3).map(|t| [place(t[0]), place(t[1]), place(t[2])]).filter(|t| t.iter().flatten().all(|v| v.is_finite())));
    }
    out
}

fn sub(a: [f32; 3], b: [f32; 3]) -> [f32; 3] {
    std::array::from_fn(|k| a[k] - b[k])
}

fn across(axis: usize) -> [usize; 2] {
    [(axis + 1) % 3, (axis + 2) % 3]
}

/// Where the first surface is that is seen from a side, at `n` places of `b` across: as shares of the box, none where nothing is.
fn seen(tris: &[Triangle], b: &Box3, (axis, low): (usize, bool), n: [usize; 3]) -> Vec<f32> {
    let [u, w] = across(axis);
    let share = |p: [f32; 3], a: usize| (p[a] - b.0[a]) / (b.1[a] - b.0[a]).max(1e-6);
    let mut out = vec![f32::NAN; n[u] * n[w]];
    for t in tris {
        let p = t.map(|p| [share(p, u) * n[u] as f32 - 0.5, share(p, w) * n[w] as f32 - 0.5, share(p, axis)]);
        let area = (p[1][0] - p[0][0]) * (p[2][1] - p[0][1]) - (p[2][0] - p[0][0]) * (p[1][1] - p[0][1]);
        if area.abs() < 1e-9 {
            continue;
        }
        let range = |k: usize, most: usize| {
            let (lo, hi) = p.iter().fold((f32::MAX, f32::MIN), |a, p| (a.0.min(p[k]), a.1.max(p[k])));
            (lo.ceil().max(0.0) as usize, (hi.floor() + 1.0).clamp(0.0, most as f32) as usize)
        };
        let (us, ws) = (range(0, n[u]), range(1, n[w]));
        for j in ws.0..ws.1 {
            for i in us.0..us.1 {
                let (x, y) = (i as f32, j as f32);
                let s = ((x - p[0][0]) * (p[2][1] - p[0][1]) - (p[2][0] - p[0][0]) * (y - p[0][1])) / area;
                let r = ((p[1][0] - p[0][0]) * (y - p[0][1]) - (x - p[0][0]) * (p[1][1] - p[0][1])) / area;
                if s < -1e-5 || r < -1e-5 || s + r > 1.00002 {
                    continue;
                }
                let d = p[0][2] + s * (p[1][2] - p[0][2]) + r * (p[2][2] - p[0][2]);
                let o = &mut out[j * n[u] + i];
                *o = if o.is_nan() { d } else if low { o.min(d) } else { o.max(d) };
            }
        }
    }
    out
}

/// The box of a body as its sides are seen: some of the game's cars have a few triangles metres away from them.
fn ends(tris: &[Triangle]) -> Option<Box3> {
    let all = |t: &[Triangle]| cc::bbox(t.iter().flatten()).filter(|b| (0..3).all(|a| b.1[a] - b.0[a] > 0.05));
    let look = |t: &[Triangle], b: &Box3, out: f32| -> Option<Box3> {
        let mut to = *b;
        for (axis, low) in SIDES.into_iter().chain([(2, true)]) {
            let mut d: Vec<f32> = seen(t, b, (axis, low), [48; 3]).into_iter().filter(|v| !v.is_nan()).collect();
            d.sort_by(f32::total_cmp);
            let at = d.get(((d.len() as f32 * if low { out } else { 1.0 - out }) as usize).min(d.len().checked_sub(1)?))?;
            *(if low { &mut to.0[axis] } else { &mut to.1[axis] }) = b.0[axis] + at * (b.1[axis] - b.0[axis]);
        }
        (0..3).all(|a| to.1[a] - to.0[a] > 0.05).then_some(to)
    };
    let near = look(tris, &all(tris)?, 0.03)?;
    const ROOM: f32 = 0.25;
    let own: Vec<Triangle> = tris.iter().filter(|t| t.iter().all(|p| (0..3).all(|a| p[a] > near.0[a] - ROOM && p[a] < near.1[a] + ROOM))).copied().collect();
    look(&own, &all(&own)?, 0.02)
}

/// What takes a place on the old body to the same place on the new one.
struct Shift {
    old: Box3,
    new: Box3,
    /// by axis: places seen on the old body and how much farther the new one is there than its box says
    by: [Vec<([f32; 3], f32)>; 3],
    floor: f32,
}

impl Shift {
    fn of(old: &[Triangle], new: &[Triangle], floor: f32) -> Option<Shift> {
        let (a, mut b) = (ends(old)?, ends(new)?);
        // no lower than the game car: it would scrape over the road
        b.0[2] = b.0[2].max(a.0[2]).min(b.1[2] - 0.2);
        let mut by: [Vec<([f32; 3], f32)>; 3] = Default::default();
        for side in SIDES {
            let (axis, [u, w]) = (side.0, across(side.0));
            let (was, is) = (seen(old, &a, side, PLACES), seen(new, &b, side, PLACES));
            for (k, (was, is)) in was.into_iter().zip(is).enumerate() {
                let by_box = is - was;
                let apart = by_box * (b.1[axis] - b.0[axis]);
                if by_box.is_nan() || by_box.abs() >= 0.2 || apart.abs() >= APART {
                    continue;
                }
                let mut p = [0.0; 3];
                for (c, i) in [(axis, was), (u, ((k % PLACES[u]) as f32 + 0.5) / PLACES[u] as f32), (w, ((k / PLACES[u]) as f32 + 0.5) / PLACES[w] as f32)] {
                    p[c] = a.0[c] + i * (a.1[c] - a.0[c]);
                }
                by[axis].push((p, apart));
            }
        }
        Some(Shift { old: a, new: b, by, floor })
    }

    fn by_box(&self, p: [f32; 3]) -> [f32; 3] {
        let at = |a: usize| self.new.0[a] + (p[a] - self.old.0[a]) / (self.old.1[a] - self.old.0[a]) * (self.new.1[a] - self.new.0[a]);
        [at(0), at(1), at(2).max(self.floor)]
    }

    fn at(&self, p: [f32; 3]) -> [f32; 3] {
        let mut out = self.by_box(p);
        for (a, by) in self.by.iter().enumerate() {
            let (mut sum, mut all) = (0.0, KEEP);
            for (q, d) in by {
                let e: [f32; 3] = std::array::from_fn(|k| p[k] - q[k]);
                let w = (-ms::dot(e, e) / (2.0 * REACH * REACH)).exp();
                sum += w * d;
                all += w;
            }
            out[a] += sum / all;
        }
        out[2] = out[2].max(self.floor);
        out
    }
}

/// Where a model's collision is, its pieces and where their matrices are.
fn composite(d: &[u8], virt: usize) -> Option<(usize, Vec<usize>, usize)> {
    let r = Res(d, virt);
    let c = r.ptr(r.ptr(0x10)? + 0x20)?;
    let (n, list, matrices) = (r.u16(c + 0x98)?, r.ptr(c + 0x70)?, r.ptr(c + 0x78)?);
    (d[c + 0x10] == 6 && n > 0 && matrices + 0x40 * n <= virt).then_some(())?;
    Some((c, (0..n).map(|i| r.ptr(list + 8 * i).filter(|s| s + 0x120 <= virt)).collect::<Option<_>>()?, matrices))
}

fn f32_at(d: &[u8], o: usize) -> f32 {
    f32::from_le_bytes(d[o..o + 4].try_into().unwrap())
}
fn three(d: &[u8], o: usize) -> [f32; 3] {
    std::array::from_fn(|k| f32_at(d, o + 4 * k))
}
fn put(d: &mut [u8], o: usize, v: &[f32]) {
    for (k, v) in v.iter().enumerate() {
        d[o + 4 * k..o + 4 * k + 4].copy_from_slice(&v.to_le_bytes());
    }
}
fn matrix_at(d: &[u8], o: usize) -> Mat4 {
    std::array::from_fn(|c| {
        let v = three(d, o + 16 * c);
        [v[0], v[1], v[2], if c == 3 { 1.0 } else { 0.0 }]
    })
}

/// The points and triangles of a piece, where they are in the file and what they are.
struct Shape {
    at: usize,
    step: [f32; 3],
    mid: [f32; 3],
    /// lists of the same points: the outer ones and the ones drawn in by the margin; the piece's own first, then the two meshes' at +0xF8
    points: Vec<(usize, usize, usize)>,
    /// lists of triangles: where, how many, which of `points`
    triangles: Vec<(usize, usize, usize)>,
    /// the boxes of the two meshes at +0xF8, by the list of corners they have
    halves: Vec<(usize, usize, usize)>,
}

impl Shape {
    fn read(d: &[u8], virt: usize, s: usize) -> Option<Shape> {
        let r = Res(d, virt);
        let count = |o: usize| r.u32(o).map(|n| n as usize).filter(|n| *n > 0 && *n < 0x1_0000);
        let array = |o: usize, bytes: usize| r.ptr(o).filter(|p| p + bytes <= virt);
        (d[s + 0x10] == 4).then_some(())?;
        let (n, t) = (count(s + 0xD0)?, count(s + 0xD4)?);
        (count(s + 0x84)? == n).then_some(())?;
        let mut out = Shape { at: s, step: three(d, s + 0x90), mid: three(d, s + 0xA0), points: vec![(array(s + 0xB0, 6 * n)?, array(s + 0x78, 6 * n)?, n)], triangles: vec![(array(s + 0x88, 16 * t)?, t, 0)], halves: Vec::new() };
        if let Some(f) = r.ptr(s + 0xF8) {
            let m = count(f)?;
            (count(f + 0x10)? == m && r.ptr(f + 0x28)? == s).then_some(())?;
            out.points.push((array(f + 8, 6 * m)?, array(f + 0x18, 6 * m)?, m));
            let halves = r.ptr(f + 0x20)?;
            for h in [halves, halves + 0x60] {
                let (corners, t) = (count(h + 0x38)?, count(h + 0x48)?);
                out.triangles.push((array(h + 0x40, 16 * t)?, t, 1));
                out.halves.push((h, array(h + 0x30, 4 * corners)?, corners));
            }
        }
        let fits = |&(at, t, of): &(usize, usize, usize)| (0..3 * t).all(|k| r.u16(at + 16 * (k / 3) + 4 + 2 * (k % 3)).is_some_and(|v| v < out.points[of].2));
        let corners = |h: &(usize, usize, usize)| (0..h.2).all(|k| r.u32(h.1 + 4 * k).is_some_and(|v| (v as usize) < out.points[1].2));
        (out.triangles.iter().all(fits) && out.halves.iter().all(corners)).then_some(out)
    }

    fn raw(d: &[u8], at: usize, n: usize) -> Vec<[i16; 3]> {
        (0..n).map(|i| std::array::from_fn(|k| i16::from_le_bytes([d[at + 6 * i + 2 * k], d[at + 6 * i + 2 * k + 1]]))).collect()
    }
    fn list(&self, d: &[u8], at: usize, n: usize) -> Vec<[f32; 3]> {
        Self::raw(d, at, n).into_iter().map(|p| std::array::from_fn(|k| p[k] as f32 * self.step[k] + self.mid[k])).collect()
    }
    fn corners(d: &[u8], at: usize, n: usize) -> Vec<[usize; 3]> {
        (0..n).map(|t| std::array::from_fn(|k| u16::from_le_bytes([d[at + 16 * t + 4 + 2 * k], d[at + 16 * t + 5 + 2 * k]]) as usize)).collect()
    }
}

fn volume(points: &[[f32; 3]], triangles: &[[usize; 3]]) -> f32 {
    triangles.iter().map(|t| ms::dot(points[t[0]], ms::cross(points[t[1]], points[t[2]]))).sum::<f32>() / 6.0
}

/// The points that no other is farther out than in an octant (bit `k`: axis `k` counts down), and how far each stands out, in steps.
fn outermost(points: &[[i16; 3]], octant: usize) -> Vec<(u32, i32)> {
    let signed: Vec<[i32; 3]> = points.iter().map(|p| std::array::from_fn(|k| if octant >> k & 1 == 1 { -(p[k] as i32) } else { p[k] as i32 })).collect();
    (0..signed.len())
        .filter_map(|i| {
            let p = signed[i];
            let mut least = i32::MAX;
            for q in signed.iter().filter(|q| **q != p) {
                let out = (0..3).map(|k| p[k] - q[k]).max().unwrap();
                if out <= 0 {
                    return None;
                }
                least = least.min(out);
            }
            Some((i as u32, least))
        })
        .collect()
}

/// Writes the eight lists into the room they had. Where a list grew past it, the points that stand out least are left out: how far, in steps.
fn write_octants(d: &mut [u8], virt: usize, s: usize, inset: &[[i16; 3]]) -> Result<i32> {
    let r = Res(d, virt);
    let (Some(counts), Some(places)) = (r.ptr(s + 0xC0), r.ptr(s + 0xC8)) else { return Ok(0) };
    let had: Vec<(usize, usize)> = (0..8).map(|k| Some((r.ptr(places + 8 * k)?, r.u32(counts + 4 * k)? as usize))).collect::<Option<_>>().context("a hitbox piece's lists of points")?;
    let (first, room) = (had.iter().map(|h| h.0).min().unwrap(), had.iter().map(|h| h.1).sum::<usize>());
    ensure!(had.iter().map(|h| h.0 + 4 * h.1).max() == Some(first + 4 * room) && first + 4 * room <= virt, "a hitbox piece's lists of points aren't in one place");
    let base = r.u64(places).unwrap() - had[0].0 as u64;
    let mut lists: Vec<Vec<(u32, i32)>> = (0..8).map(|k| outermost(inset, k)).collect();
    let mut left = 0;
    let over = lists.iter().map(Vec::len).sum::<usize>().saturating_sub(room);
    if over > 0 {
        let mut all: Vec<(i32, usize, u32)> = lists.iter().enumerate().flat_map(|(k, l)| l.iter().map(move |p| (p.1, k, p.0))).collect();
        all.sort_unstable();
        for (by, k, p) in all.into_iter().take(over) {
            lists[k].retain(|q| q.0 != p);
            left = left.max(by);
        }
        ensure!(lists.iter().all(|l| !l.is_empty()), "a hitbox piece has no room for its points");
    }
    let mut at = first;
    for (k, l) in lists.iter().enumerate() {
        d[counts + 4 * k..counts + 4 * k + 4].copy_from_slice(&(l.len() as u32).to_le_bytes());
        d[places + 8 * k..places + 8 * k + 8].copy_from_slice(&(base + at as u64).to_le_bytes());
        for (p, _) in l {
            d[at..at + 4].copy_from_slice(&p.to_le_bytes());
            at += 4;
        }
    }
    Ok(left)
}

/// How far each edge stands out, as a byte: 0 where it is flat or goes in, 255 at half a turn. One without a neighbour keeps what it has.
fn write_edges(d: &mut [u8], at: usize, points: &[[f32; 3]], triangles: &[[usize; 3]]) {
    let normals: Vec<[f32; 3]> = triangles.iter().map(|t| ms::unit(ms::cross(sub(points[t[1]], points[t[0]]), sub(points[t[2]], points[t[0]])))).collect();
    for (i, t) in triangles.iter().enumerate() {
        for e in 0..3 {
            let o = at + 16 * i + 10 + 2 * e;
            let Some(other) = normals.get(u16::from_le_bytes([d[o], d[o + 1]]) as usize) else { continue };
            let along = ms::unit(sub(points[t[(e + 1) % 3]], points[t[e]]));
            let turn = ms::dot(ms::cross(normals[i], *other), along).atan2(ms::dot(normals[i], *other));
            d[at + 16 * i + e] = (turn.max(0.0) / std::f32::consts::PI * 255.0) as u8;
        }
    }
}

/// Moves a piece's points by `to` (from and to its own place) and writes all that follows from them. Returns how far a point stands out that
/// its lists have no room for.
fn reshape(d: &mut [u8], virt: usize, shape: &Shape, to: &dyn Fn([f32; 3]) -> [f32; 3]) -> Result<f32> {
    let s = shape.at;
    let mut moved: Vec<(Vec<[f32; 3]>, Vec<[f32; 3]>)> = Vec::new();
    for &(full, inset, n) in &shape.points {
        let (full, inset) = (shape.list(d, full, n), shape.list(d, inset, n));
        let new: Vec<[f32; 3]> = full.iter().map(|p| to(*p)).collect();
        let drawn = new.iter().zip(full.iter().zip(&inset)).map(|(n, (f, i))| std::array::from_fn(|k| n[k] + i[k] - f[k])).collect();
        moved.push((new, drawn));
    }
    ensure!(moved.iter().flat_map(|m| m.0.iter().chain(&m.1)).flatten().all(|v| v.is_finite()), "a hitbox piece went nowhere");
    let bounds = |p: &[[f32; 3]]| cc::bbox(p.iter()).context("an empty hitbox piece");
    let old = shape.list(d, shape.points[0].0, shape.points[0].2);
    // the stock boxes aren't always those of the points: what they have more they keep
    let grow = |d: &mut [u8], (lo, hi): (usize, usize), was: &Box3, is: &Box3| -> Box3 {
        let (a, b) = (three(d, lo), three(d, hi));
        let new: Box3 = (std::array::from_fn(|k| is.0[k] + a[k] - was.0[k]), std::array::from_fn(|k| is.1[k] + b[k] - was.1[k]));
        put(d, lo, &new.0);
        put(d, hi, &new.1);
        new
    };
    for &(h, list, n) in &shape.halves {
        let r = Res(d, virt);
        let corners: Vec<usize> = (0..n).map(|k| r.u32(list + 4 * k).unwrap() as usize).collect();
        let all = shape.list(d, shape.points[1].0, shape.points[1].2);
        let (was, is): (Vec<_>, Vec<_>) = corners.iter().map(|&c| (all[c], moved[1].0[c])).unzip();
        let b = grow(d, (h + 0x10, h + 0x20), &bounds(&was)?, &bounds(&is)?);
        // the first number of each box once more behind it
        if d[h + 0x20..h + 0x24] != d[h + 0x2C..h + 0x30] {
            put(d, h + 0x2C, &b.1[..1]);
        }
    }
    let had: Box3 = (three(d, s + 0x30), three(d, s + 0x20));
    let b = grow(d, (s + 0x30, s + 0x20), &bounds(&old)?, &bounds(&moved[0].0)?);
    let middle = |b: &Box3| -> [f32; 3] { std::array::from_fn(|k| (b.0[k] + b.1[k]) / 2.0) };
    let size = |b: &Box3| -> [f32; 3] { std::array::from_fn(|k| (b.1[k] - b.0[k]).max(1e-4)) };
    let (m0, m1, s0, s1) = (middle(&had), middle(&b), size(&had), size(&b));
    let by: [f32; 3] = std::array::from_fn(|k| s1[k] / s0[k]);
    let radius = f32_at(d, s + 0x14) + (ms::dot(s1, s1).sqrt() - ms::dot(s0, s0).sqrt()) / 2.0;
    put(d, s + 0x14, &[radius]);
    let (centre, weight, turn, v) = (three(d, s + 0x40), three(d, s + 0x50), three(d, s + 0x60), f32_at(d, s + 0x6C));
    put(d, s + 0x40, &std::array::from_fn::<f32, 3, _>(|k| centre[k] + m1[k] - m0[k]));
    put(d, s + 0x50, &std::array::from_fn::<f32, 3, _>(|k| m1[k] + (weight[k] - m0[k]) * by[k]));
    put(d, s + 0x60, &std::array::from_fn::<f32, 3, _>(|k| turn[k] * (by[(k + 1) % 3].powi(2) + by[(k + 2) % 3].powi(2)) / 2.0));
    let own = Shape::corners(d, shape.triangles[0].0, shape.triangles[0].1);
    let (v0, v1) = (volume(&old, &own), volume(&moved[0].0, &own));
    if v0.abs() > 1e-7 {
        put(d, s + 0x6C, &[v * v1 / v0]);
    }
    // the numbers' steps, all of the points within them
    let far: [f32; 3] = std::array::from_fn(|k| moved.iter().flat_map(|m| m.0.iter().chain(&m.1)).map(|p| (p[k] - m1[k]).abs()).fold(1e-5, f32::max));
    let step = far.map(|f| f / 32760.0);
    put(d, s + 0x90, &step);
    put(d, s + 0xA0, &m1);
    for (&(full, inset, _), (new, drawn)) in shape.points.iter().zip(&moved) {
        for (at, list) in [(full, new), (inset, drawn)] {
            for (i, p) in list.iter().enumerate() {
                for k in 0..3 {
                    d[at + 6 * i + 2 * k..at + 6 * i + 2 * k + 2].copy_from_slice(&(((p[k] - m1[k]) / step[k]).round() as i16).to_le_bytes());
                }
            }
        }
    }
    let now = Shape { step, mid: m1, points: Vec::new(), triangles: Vec::new(), halves: Vec::new(), at: s };
    for &(at, n, of) in &shape.triangles {
        let (points, corners) = (now.list(d, shape.points[of].0, shape.points[of].2), Shape::corners(d, at, n));
        write_edges(d, at, &points, &corners);
    }
    let inset = Shape::raw(d, shape.points[0].1, shape.points[0].2);
    let left = write_octants(d, virt, s, &inset)?;
    Ok(left as f32 * step.iter().fold(0.0f32, |a, b| a.max(*b)))
}

/// Takes a piece's lists away: the game then looks at all of its points, as it does for 1,360 of its own (image+0x50A8040).
fn listless(d: &mut [u8], s: usize) {
    d[s + 0x11] = 0x41;
    d[s + 0xC0..s + 0xD0].fill(0);
}

/// The collision as triangles in the vehicle's place, by piece: those of points and triangles.
pub(super) fn drawn(d: &[u8], virt: usize) -> Vec<(usize, Vec<Triangle>)> {
    let Some((_, pieces, matrices)) = composite(d, virt) else { return Vec::new() };
    pieces
        .iter()
        .enumerate()
        .filter_map(|(i, &s)| {
            let (shape, m) = (Shape::read(d, virt, s)?, matrix_at(d, matrices + 0x40 * i));
            let points: Vec<[f32; 3]> = shape.list(d, shape.points[0].0, shape.points[0].2).into_iter().map(|p| cc::apply(&m, p)).collect();
            Some((i, Shape::corners(d, shape.triangles[0].0, shape.triangles[0].1).into_iter().map(|t| t.map(|v| points[v])).collect()))
        })
        .collect()
}

/// The edges of the collision that show its shape, as pairs of places: not those across a flat face.
pub(super) fn edges(d: &[u8], virt: usize) -> Vec<[[f32; 3]; 2]> {
    let Some((_, pieces, matrices)) = composite(d, virt) else { return Vec::new() };
    let mut out = Vec::new();
    for (i, &s) in pieces.iter().enumerate() {
        let Some(shape) = Shape::read(d, virt, s) else { continue };
        let m = matrix_at(d, matrices + 0x40 * i);
        let points = shape.list(d, shape.points[0].0, shape.points[0].2);
        let triangles = Shape::corners(d, shape.triangles[0].0, shape.triangles[0].1);
        let normal = |t: &[usize; 3]| ms::unit(ms::cross(sub(points[t[1]], points[t[0]]), sub(points[t[2]], points[t[0]])));
        let mut beside: BTreeMap<(usize, usize), Vec<[f32; 3]>> = BTreeMap::new();
        for t in &triangles {
            for e in 0..3 {
                let (a, b) = (t[e], t[(e + 1) % 3]);
                beside.entry((a.min(b), a.max(b))).or_default().push(normal(t));
            }
        }
        out.extend(beside.into_iter().filter(|(_, n)| n.len() != 2 || ms::dot(n[0], n[1]) < 0.99).map(|((a, b), _)| [cc::apply(&m, points[a]), cc::apply(&m, points[b])]));
    }
    out
}

/// The middle gap between a body and a hitbox as both are seen from outside, metres.
pub(super) fn gap(body: &[Triangle], hitbox: &[Triangle]) -> Option<f32> {
    let b = ends(body)?;
    let mut all: Vec<f32> = Vec::new();
    for side in SIDES {
        let long = b.1[side.0] - b.0[side.0];
        let n = [24, 40, 16];
        all.extend(seen(body, &b, side, n).iter().zip(seen(hitbox, &b, side, n)).map(|(p, q)| (p - q).abs() * long).filter(|g| *g < 0.6));
    }
    all.sort_by(f32::total_cmp);
    all.get(all.len() / 2).copied()
}

/// How the game car's own collision fits what is drawn of it.
pub(super) fn own(x: &Model) -> Result<Option<Fit>> {
    let geoms = x.level(0);
    let meshes = geoms.iter().map(|g| Ok((g.0, x.mesh(g.0)?))).collect::<Result<HashMap<_, _>>>()?;
    let all: Vec<Triangle> = drawn(&x.d, x.virt).into_iter().flat_map(|p| p.1).collect();
    Ok(gap(&surface(x, &geoms, &meshes), &all).map(|g| Fit { pieces: 0, stock: g, was: g, now: g }))
}

/// Fits the collision of `x` to a new body: `old` and `new` are what was drawn and what is (`surface`). None for a model without any.
pub(super) fn fit(x: &mut Model, old: &[Triangle], new: &[Triangle]) -> Result<Option<Fit>> {
    let Some((c, pieces, matrices)) = composite(&x.d, x.virt) else { return Ok(None) };
    let stock: Vec<Triangle> = drawn(&x.d, x.virt).into_iter().flat_map(|p| p.1).collect();
    let floor = stock.iter().flatten().map(|p| p[2]).fold(f32::MAX, f32::min);
    let Some(shift) = Shift::of(old, new, floor) else { return Ok(None) };
    let mut done: Vec<(usize, usize)> = Vec::new();
    let mut seen_before = HashSet::new();
    for (i, &s) in pieces.iter().enumerate().filter(|(_, s)| seen_before.insert(**s)) {
        let Some(shape) = Shape::read(&x.d, x.virt, s) else { continue };
        let m = matrix_at(&x.d, matrices + 0x40 * i);
        let back = inverse(&m);
        let by = |all: bool| {
            let (shift, m, back) = (&shift, &m, &back);
            move |p: [f32; 3]| {
                let p = cc::apply(m, p);
                cc::apply(back, if all { shift.at(p) } else { shift.by_box(p) })
            }
        };
        // a thin piece can be folded by what its two faces are moved by: then it only goes with the box
        let points = shape.list(&x.d, shape.points[0].0, shape.points[0].2);
        let own = Shape::corners(&x.d, shape.triangles[0].0, shape.triangles[0].1);
        let of = |all: bool| volume(&points.iter().map(|p| by(all)(*p)).collect::<Vec<_>>(), &own);
        let (whole, plain) = (of(true), of(false));
        let fine = whole * plain > 0.0 && (0.6..1.7).contains(&(whole / plain));
        // tried on a copy: one that can't be written stays as it is
        for all in [true, false].into_iter().filter(|all| fine || !all) {
            let mut d = x.d[..x.virt].to_vec();
            let Ok(left) = reshape(&mut d, x.virt, &shape, &by(all)) else { continue };
            if left > LEFT_OUT {
                if all {
                    continue;
                }
                listless(&mut d, s);
            }
            x.d[..x.virt].copy_from_slice(&d);
            done.push((i, s));
            break;
        }
    }
    if done.is_empty() {
        return Ok(None);
    }
    refit(&mut x.d, x.virt, c, &pieces, matrices)?;
    bend(x, &done, matrices);
    let now: Vec<Triangle> = drawn(&x.d, x.virt).into_iter().flat_map(|p| p.1).collect();
    let of = |a: &[Triangle], b: &[Triangle]| gap(a, b).unwrap_or(f32::NAN);
    Ok(Some(Fit { pieces: done.len(), stock: of(old, &stock), was: of(new, &stock), now: of(new, &now) }))
}

/// The collision's box and the tree of its pieces' boxes, after them.
fn refit(d: &mut [u8], virt: usize, c: usize, pieces: &[usize], matrices: usize) -> Result<()> {
    let boxes: Vec<Box3> = pieces
        .iter()
        .enumerate()
        .map(|(i, &s)| {
            let (hi, lo, m) = (three(d, s + 0x20), three(d, s + 0x30), matrix_at(d, matrices + 0x40 * i));
            let mid = cc::apply(&m, std::array::from_fn(|k| (lo[k] + hi[k]) / 2.0));
            let half: [f32; 3] = std::array::from_fn(|r| (0..3).map(|k| m[k][r].abs() * (hi[k] - lo[k]) / 2.0).sum());
            (std::array::from_fn(|k| mid[k] - half[k]), std::array::from_fn(|k| mid[k] + half[k]))
        })
        .collect();
    let lo: [f32; 3] = std::array::from_fn(|k| boxes.iter().map(|b| b.0[k]).fold(f32::MAX, f32::min));
    let hi: [f32; 3] = std::array::from_fn(|k| boxes.iter().map(|b| b.1[k]).fold(f32::MIN, f32::max));
    let mid: [f32; 3] = std::array::from_fn(|k| (lo[k] + hi[k]) / 2.0);
    let half: [f32; 3] = std::array::from_fn(|k| (hi[k] - lo[k]) / 2.0);
    ensure!(half.iter().all(|h| *h > 0.0 && h.is_finite()), "the hitbox has no size");
    let scale = half.map(|h| 32767.0 / h);
    let r = Res(d, virt);
    if let Some(tree) = r.ptr(c + 0xA0) {
        let (at, n) = (r.ptr(tree + 0x50).context("the hitbox's tree")?, r.u32(tree + 0x58).context("the hitbox's tree")? as usize);
        ensure!(n + 1 == 2 * pieces.len() && at + 16 * n <= virt, "the hitbox's tree isn't as the game's are");
        // each branch before its two: how many nodes it is with them, or a piece's number
        let mut nodes: Vec<[i16; 6]> = vec![[0; 6]; n];
        let mut open: Vec<usize> = Vec::new();
        for i in (0..n).rev() {
            let (index, leaf) = (r.u16(at + 16 * i + 12).unwrap(), r.u16(at + 16 * i + 14).unwrap());
            if leaf == 1 {
                let b = boxes.get(index).context("the hitbox's tree")?;
                let q = |v: f32| v.clamp(-32768.0, 32767.0) as i16;
                nodes[i] = std::array::from_fn(|k| if k < 3 { q(((b.0[k] - mid[k]) * scale[k]).floor()) } else { q(((b.1[k - 3] - mid[k - 3]) * scale[k - 3]).ceil()) });
                open.push(1);
            } else {
                let (Some(a), Some(b)) = (open.pop(), open.pop()) else { bail!("the hitbox's tree isn't as the game's are") };
                ensure!(leaf == 0 && index == 1 + a + b, "the hitbox's tree isn't as the game's are");
                let (p, q) = (nodes[i + 1], nodes[i + 1 + a]);
                nodes[i] = std::array::from_fn(|k| if k < 3 { p[k].min(q[k]) } else { p[k].max(q[k]) });
                open.push(index);
            }
        }
        for (i, node) in nodes.iter().enumerate() {
            for (k, v) in node.iter().enumerate() {
                d[at + 16 * i + 2 * k..at + 16 * i + 2 * k + 2].copy_from_slice(&v.to_le_bytes());
            }
        }
        for (k, v) in [lo, hi, mid, scale, scale.map(|s| 1.0 / s)].iter().enumerate() {
            put(d, tree + 16 * k, v);
        }
    }
    put(d, c + 0x20, &hi);
    put(d, c + 0x30, &lo);
    put(d, c + 0x40, &mid);
    put(d, c + 0x14, &[ms::dot(half, half).sqrt()]);
    Ok(())
}

/// Has the damage know where the points are now: each is in a cell of the cage, by which a dent moves it. Read as `held::shapes` is.
fn bend(x: &mut Model, done: &[(usize, usize)], matrices: usize) {
    let r = Res(&x.d, x.virt);
    let Some(q) = r.ptr(0xA0) else { return };
    let array = |o: usize, size: usize| {
        let (at, n) = (r.ptr(q + o)?, r.u32(q + o + 8)?);
        (n & 0xFFFF == n >> 16 && n != 0 && at + size * (n as usize & 0xFFFF) <= x.virt).then_some((at, n as usize & 0xFFFF))
    };
    let (Some(records), Some(full), Some(inner)) = (array(0x90, 48), array(0xA0, 8), array(0xB0, 8)) else { return };
    let Some(cage) = Cage::find(&x.d, x.virt) else { return };
    let mut wanted: Vec<(usize, [f32; 3])> = Vec::new();
    for o in (0..records.1).map(|i| records.0 + 48 * i) {
        let (part, n, first) = (r.u16(o + 12).unwrap(), r.u16(o + 32).unwrap(), r.u16(o + 34).unwrap());
        let Some(&(i, s)) = done.iter().find(|d| d.0 == part) else { continue };
        let Some(shape) = Shape::read(&x.d, x.virt, s).filter(|s| s.points[0].2 == n && first + n <= full.1 && first + n <= inner.1) else { continue };
        let m = matrix_at(&x.d, matrices + 0x40 * i);
        for (list, points) in [(full.0, shape.points[0].0), (inner.0, shape.points[0].1)] {
            wanted.extend(shape.list(&x.d, points, n).into_iter().enumerate().map(|(k, p)| (list + 8 * (first + k), cc::apply(&m, p))));
        }
    }
    let found: Vec<(usize, [u16; 4])> = wanted
        .into_par_iter()
        .filter_map(|(o, p)| {
            let own = u16::from_le_bytes([x.d[o], x.d[o + 1]]) as usize;
            let (cell, t) = cage.around(own, p)?;
            let t = t.map(|v| (v * 65535.0).round() as u16);
            Some((o, [cell as u16, t[0], t[1], t[2]]))
        })
        .collect();
    for (o, v) in found {
        for (k, v) in v.iter().enumerate() {
            x.d[o + 2 * k..o + 2 * k + 2].copy_from_slice(&v.to_le_bytes());
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A box of twelve triangles.
    fn block(lo: [f32; 3], hi: [f32; 3]) -> Vec<Triangle> {
        let p = |k: usize| -> [f32; 3] { std::array::from_fn(|a| if k >> a & 1 == 1 { hi[a] } else { lo[a] }) };
        [[0, 2, 1], [1, 2, 3], [4, 5, 6], [5, 7, 6], [0, 1, 4], [1, 5, 4], [2, 6, 3], [3, 6, 7], [0, 4, 2], [2, 4, 6], [1, 3, 5], [3, 7, 5]].map(|t| t.map(p)).to_vec()
    }

    #[test]
    fn a_body_is_seen_from_its_sides() {
        let b: Box3 = ([0.0; 3], [2.0, 4.0, 1.0]);
        let mut car = block([0.5, 1.0, 0.0], [1.5, 3.0, 0.5]);
        for (side, at) in [((0, true), 0.25), ((0, false), 0.75), ((1, true), 0.25), ((1, false), 0.75), ((2, false), 0.5)] {
            let d = seen(&car, &b, side, [24, 40, 14]);
            assert!(d.iter().any(|v| !v.is_nan()) && d.iter().filter(|v| !v.is_nan()).all(|v| (v - at).abs() < 1e-4), "{side:?}");
        }
        // a stray triangle far off isn't an end of it
        car.push([[9.0, 9.0, 9.0], [9.01, 9.0, 9.0], [9.0, 9.0, 9.01]]);
        let e = ends(&car).unwrap();
        assert!((0..3).all(|a| (e.0[a] - [0.5, 1.0, 0.0][a]).abs() < 0.02 && (e.1[a] - [1.5, 3.0, 0.5][a]).abs() < 0.02), "{e:?}");
    }

    #[test]
    fn a_hitbox_goes_along_with_the_body_but_no_lower() {
        let (old, new) = (block([-0.9, -2.1, -0.2], [0.9, 2.2, 0.9]), block([-0.8, -2.3, -0.4], [0.8, 2.0, 0.7]));
        let s = Shift::of(&old, &new, -0.2).unwrap();
        let near = |a: [f32; 3], b: [f32; 3]| (0..3).all(|k| (a[k] - b[k]).abs() < 0.02);
        assert!(near(s.at([0.9, 2.2, 0.9]), [0.8, 2.0, 0.7]) && near(s.at([-0.9, -2.1, -0.2]), [-0.8, -2.3, -0.2]), "{:?} {:?}", s.at([0.9, 2.2, 0.9]), s.at([-0.9, -2.1, -0.2]));
        assert!(near(s.at([0.0, 0.05, 0.35]), [0.0, -0.15, 0.25]), "{:?}", s.at([0.0, 0.05, 0.35]));
        // the gap a hitbox had it keeps
        let (was, is) = (gap(&old, &block([-0.95, -2.1, -0.2], [0.95, 2.2, 0.9])).unwrap(), gap(&new, &new).unwrap());
        assert!(was < 0.06 && is < 1e-4, "{was} {is}");
    }

    #[test]
    fn the_outermost_points_of_an_octant() {
        let points = [[0, 0, 0], [10, 0, 0], [0, 10, 0], [10, 10, 10], [9, 9, 9], [10, 10, 10]];
        let of = |k: usize| outermost(&points, k).into_iter().map(|p| p.0).collect::<Vec<_>>();
        assert_eq!(of(0), [3, 5]);
        assert_eq!(of(0b111), [0]);
        assert_eq!(of(0b001), [2, 3, 4, 5]);
        assert_eq!(outermost(&points, 1)[1].1, 1);
    }

    fn game() -> (Reader, PathBuf) {
        let game = PathBuf::from(std::env::var("VCS_GAME").expect("VCS_GAME: the game's folder"));
        (Reader::new(&game, None).unwrap(), game)
    }

    fn body(x: &Model) -> Vec<Triangle> {
        let geoms = x.level(0);
        let meshes = geoms.iter().map(|g| (g.0, x.mesh(g.0).unwrap())).collect();
        surface(x, &geoms, &meshes)
    }

    /// Every rule the game's own pieces keep: what was read from all of them. Returns how many edges were looked at and aren't as they say.
    fn sound(d: &[u8], virt: usize) -> (usize, usize) {
        let r = Res(d, virt);
        let (_, pieces, _) = composite(d, virt).unwrap();
        let (mut edges, mut off) = (0, 0);
        for &s in &pieces {
            let Some(shape) = Shape::read(d, virt, s) else { continue };
            for &(at, n, of) in &shape.triangles {
                let (mut e, corners) = (d[at..at + 16 * n].to_vec(), Shape::corners(d, at, n));
                write_edges(&mut e, 0, &shape.list(d, shape.points[of].0, shape.points[of].2), &corners);
                for (a, b) in e.iter().zip(&d[at..at + 16 * n]).enumerate().filter(|x| x.0 % 16 < 3).map(|x| x.1) {
                    edges += 1;
                    off += (a.abs_diff(*b) > 2) as usize;
                }
            }
            assert_eq!(r.ptr(s + 0xC0).is_some(), d[s + 0x11] == 0x43);
            if let (Some(counts), Some(places)) = (r.ptr(s + 0xC0), r.ptr(s + 0xC8)) {
                let far = shape.step.iter().fold(0.0f32, |a, b| a.max(*b));
                let inset = Shape::raw(d, shape.points[0].1, shape.points[0].2);
                for k in 0..8 {
                    let list: Vec<u32> = (0..r.u32(counts + 4 * k).unwrap() as usize).map(|i| r.u32(r.ptr(places + 8 * k).unwrap() + 4 * i).unwrap()).collect();
                    // where one had to be left out, it is one that hardly stands out
                    let own = outermost(&inset, k);
                    assert!(list.iter().all(|p| own.iter().any(|o| o.0 == *p)), "octant {k} of the piece at {s:x}");
                    assert!(own.iter().filter(|o| !list.contains(&o.0)).all(|o| o.1 as f32 * far <= LEFT_OUT), "octant {k} of the piece at {s:x}");
                }
            }
            let (hi, lo) = (three(d, s + 0x20), three(d, s + 0x30));
            assert!((0..3).all(|k| hi[k] > lo[k]) && f32_at(d, s + 0x6C) > -1e-6 && f32_at(d, s + 0x14) > 0.0);
        }
        (edges, off)
    }

    /// Nothing changes where the body stays what it was, and the tree and box are the game's own.
    #[test]
    #[ignore = "needs the game (VCS_GAME)"]
    fn the_same_body_keeps_its_hitbox() {
        let (reader, game) = game();
        for v in vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| ["growler", "elegy", "comet7"].contains(&v.name.as_str())) {
            let mut x = Model::open(&reader, &game, v.low.as_ref().unwrap()).unwrap();
            let (stock, b, was) = (x.d.clone(), body(&x), sound(&x.d, x.virt));
            let f = fit(&mut x, &b, &b).unwrap().unwrap();
            let is = sound(&x.d, x.virt);
            let far = |a: &[u8], b: &[u8]| -> f32 {
                let (a, b) = (drawn(a, x.virt), drawn(b, x.virt));
                a.iter().zip(&b).flat_map(|(a, b)| a.1.iter().flatten().zip(b.1.iter().flatten())).flat_map(|(p, q)| (0..3).map(|k| (p[k] - q[k]).abs())).fold(0.0, f32::max)
            };
            println!("{}: {f:?}, edges {was:?} then {is:?}, points moved {:.5} m", v.name, far(&stock, &x.d));
            assert!(far(&stock, &x.d) < 2e-3 && is.1 <= is.0 / 40);
            let c = composite(&stock, x.virt).unwrap().0;
            assert!((0..11).filter(|k| k % 4 != 3).all(|k| (f32_at(&stock, c + 0x20 + 4 * k) - f32_at(&x.d, c + 0x20 + 4 * k)).abs() < 2e-3));
            assert!(stock.len() == x.d.len() && stock[x.virt..] == x.d[x.virt..]);
        }
    }

    /// Game cars with one another's bodies: the hitbox comes to about where the game has it on its own.
    #[test]
    #[ignore = "needs the game (VCS_GAME)"]
    fn a_hitbox_follows_another_cars_body() {
        let (reader, game) = game();
        let all = vehicle::list(&reader, &game).unwrap();
        let entry = |n: &str| all.iter().find(|v| v.name == n).unwrap().low.clone().unwrap();
        let pairs = [("growler", "elegy"), ("growler", "futo"), ("elegy", "dominator9"), ("growler", "penumbraff"), ("comet7", "zion2")];
        pairs.into_par_iter().for_each(|(a, b)| {
            let (mut x, y) = (Model::open(&reader, &game, &entry(a)).unwrap(), Model::open(&reader, &game, &entry(b)).unwrap());
            let (old, new) = (body(&x), body(&y));
            let f = fit(&mut x, &old, &new).unwrap().unwrap();
            let (edges, off) = sound(&x.d, x.virt);
            let none = composite(&x.d, x.virt).unwrap().1.iter().filter(|s| x.d[**s + 0x10] == 4 && x.d[**s + 0x11] == 0x41).count();
            println!("{a} with the body of {b}: {f:?}, {off} of {edges} edges, {none} without lists");
            assert!(f.now < 0.075 && f.now < f.was && off <= edges / 40, "{a} on {b}");
        });
    }
}
