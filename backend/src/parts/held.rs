//! What a vehicle's farthest model says once more about where its bones are, beside its skeleton.
//!
//! - **The held list**, 48 bytes for every bone but the first, in their order: `parent << 16 | kind`, the part of the vehicle it is on, the
//!   cell of the damage cage it is in and the place in that cell, its place in the vehicle, `TAG`, its turn. The game goes by it once the
//!   cage is in use, for which a kerb is enough: a bone that is elsewhere by then jumps to where this has it.
//! - **The parts' matrices**, one for each part of the physics: its bone's place in the vehicle.
//! - **The damage cage**: corners, and cells of eight of them.
//!
//! Read from 80 stock vehicles on 2026-12-25: there both agree with the skeleton to 2 mm, the cell gives the place to 0.03 mm, and the
//! bones of one part are in cells that hang together.
//!
//! The kind's bits: 1 it has a cell and a part, 2 it is on a part that opens or comes off, 0x200 it rides on its parent as one piece, 0x400 it is
//! a part's own bone. Of a chain that rides the first has a cell (0x201, 0x203) and all below it have none, and no part (0x200, 0x202). The game climbs
//! to the first and takes its cell without a look: where that had none it stopped (image+0xC17787, 2026-12-25).
//!
//! - **The collision's parts that bend** (`shapes`): for each a record of 48 bytes with `BENDS` where the game puts every point of it in the
//!   dented cage's cells after a hit, as it does with the panels. Without it (the boxes at the door hinges) the shape stays and goes with its bone.
//!
//! `chassis` alone has neither bit 1 nor 0x200, but a part: all that moves bones by the cage passes it over (`still`).

use super::*;

const TAG: u32 = 0xD418_625E;
const RECORD: usize = 48;
/// No cell, and no part.
const NONE: u16 = 0xFFFF;
const CELL: u16 = 1;
const OPENS: u16 = 2;
const RIDES: u16 = 0x200;
const OWN: u16 = 0x400;
/// Of a part of the collision: its points go with the cage (the game looks at it at image+0x492048 and image+0x52A7D5B, 2026-12-27).
const BENDS: u16 = 0x400;
/// How far out of the cage a bone may be and still be held by it, on its wall.
const OUTSIDE: f32 = 0.003;

/// The corners of a vehicle's damage cage and its cells: corner `i + 2j + 4l` is where a place in the cell is `(i, j, l)`.
pub(super) struct Cage {
    corners: Vec<[f32; 3]>,
    cells: Vec<[usize; 8]>,
    /// for each cell, the first corner of the cells that hang together with it
    piece: Vec<usize>,
}

/// The three weights of a cell's corners at `t`.
fn weights(t: [f32; 3]) -> [f32; 8] {
    std::array::from_fn(|k| (0..3).map(|a| if k >> a & 1 == 1 { t[a] } else { 1.0 - t[a] }).product())
}

impl Cage {
    /// Its header is three lists, each an address, its length and its room (16 bits): the corners, one a cell, and the cells
    /// (32 bytes, their corners first). The largest such in the model.
    pub(super) fn find(d: &[u8], virt: usize) -> Option<Cage> {
        let r = Res(d, virt);
        let list = |o: usize| {
            let (at, n) = (r.ptr(o)?, r.u32(o + 8)?);
            (n & 0xFFFF == n >> 16 && n != 0).then_some((at, n as usize & 0xFFFF))
        };
        let read = |o: usize| -> Option<Cage> {
            let (corners, one, cells) = (list(o)?, list(o + 16)?, list(o + 32)?);
            if corners.1 < 8 || one.1 != cells.1 || corners.0 + 12 * corners.1 > virt || cells.0 + 32 * cells.1 > virt {
                return None;
            }
            // as the file has them, the first axis is the slowest
            let cells: Vec<[usize; 8]> = (0..cells.1)
                .map(|c| {
                    let k: [usize; 8] = std::array::from_fn(|k| r.u16(cells.0 + 32 * c + 2 * (k >> 2 | k & 2 | (k & 1) << 2)).unwrap_or(usize::MAX));
                    k.iter().enumerate().all(|(i, v)| *v < corners.1 && !k[..i].contains(v)).then_some(k)
                })
                .collect::<Option<_>>()?;
            let corners: Vec<[f32; 3]> = (0..corners.1).map(|c| std::array::from_fn(|a| r.u32(corners.0 + 12 * c + 4 * a).map_or(f32::NAN, f32::from_bits))).collect();
            if !corners.iter().flatten().all(|v| v.abs() < 100.0) {
                return None;
            }
            let mut up: Vec<usize> = (0..corners.len()).collect();
            fn top(up: &mut [usize], mut i: usize) -> usize {
                while up[i] != i {
                    up[i] = up[up[i]];
                    i = up[i];
                }
                i
            }
            for c in &cells {
                for &k in &c[1..] {
                    let (a, b) = (top(&mut up, c[0]), top(&mut up, k));
                    up[b.max(a)] = a.min(b);
                }
            }
            let piece = cells.iter().map(|c| top(&mut up, c[0])).collect();
            Some(Cage { corners, cells, piece })
        };
        (0..virt.saturating_sub(48)).step_by(8).filter_map(read).max_by_key(|c| c.cells.len())
    }

    fn place(&self, cell: usize, t: [f32; 3]) -> [f32; 3] {
        let w = weights(t);
        std::array::from_fn(|a| (0..8).map(|k| w[k] * self.corners[self.cells[cell][k]][a]).sum())
    }

    /// The cell nearest `p` of those that hang together with `cell`, and where in it.
    pub(super) fn around(&self, cell: usize, p: [f32; 3]) -> Option<(usize, [f32; 3])> {
        let own = *self.piece.get(cell)?;
        let all = (0..self.cells.len()).filter(|&c| self.piece[c] == own).map(|c| (c, self.nearest(c, p)));
        all.min_by(|a, b| a.1.1.total_cmp(&b.1.1)).map(|(c, t)| (c, t.0))
    }

    /// Where in `cell` the place nearest `p` is, and how far off.
    fn nearest(&self, cell: usize, p: [f32; 3]) -> ([f32; 3], f32) {
        let mut t = [0.5f32; 3];
        let off = |t: [f32; 3]| -> [f32; 3] { std::array::from_fn(|a| p[a] - self.place(cell, t)[a]) };
        for _ in 0..30 {
            let e = off(t);
            // the cell's three axes at t; one of them at a time, so what is past a wall stays on it
            let mut most = 0.0f32;
            let mut left = e;
            for a in 0..3 {
                let (mut lo, mut hi) = (t, t);
                (lo[a], hi[a]) = (0.0, 1.0);
                let (lo, hi) = (self.place(cell, lo), self.place(cell, hi));
                let axis: [f32; 3] = std::array::from_fn(|k| hi[k] - lo[k]);
                let long = ms::dot(axis, axis).max(1e-12);
                let to = (t[a] + ms::dot(axis, left) / long).clamp(0.0, 1.0);
                let by = to - t[a];
                left = std::array::from_fn(|k| left[k] - axis[k] * by);
                (t[a], most) = (to, most.max(by.abs()));
            }
            if most < 1e-6 {
                break;
            }
        }
        let e = off(t);
        (t, ms::dot(e, e).sqrt())
    }
}

/// Where the held list of a model with `bones` bones starts; None for a model that has none (all but a vehicle's farthest).
fn list(d: &[u8], virt: usize, bones: usize) -> Option<usize> {
    let is = |o: usize| o + 4 <= virt && d[o..o + 4] == TAG.to_le_bytes();
    let n = bones.checked_sub(1).filter(|&n| n > 1)?;
    (28..(virt + RECORD).saturating_sub(RECORD * n).max(28))
        .step_by(4)
        .find(|&o| is(o) && !(o >= RECORD + 28 && is(o - RECORD)) && (1..n).all(|i| is(o + RECORD * i)) && !is(o + RECORD * n))
        .map(|o| o - 28)
}

/// Where the parts' matrices are, and each part's bone.
fn parts(d: &[u8], virt: usize, bones: &[Bone]) -> Option<(usize, Vec<usize>)> {
    let r = Res(d, virt);
    let (groups, n, at, own) = (r.u16(0x34)?, r.u16(0x36)?, r.ptr(0x20)?, r.ptr(0x28)?);
    let mut of = vec![None; n];
    for g in (0..groups).map(|g| at + 0x70 * g) {
        for part in r.u16(g + 0x1A)?..r.u16(g + 0x1E)? {
            *of.get_mut(part)? = r.u16(g + 0x10).filter(|&b| b < bones.len());
        }
    }
    let of: Vec<usize> = of.into_iter().collect::<Option<_>>().filter(|v: &Vec<usize>| !v.is_empty())?;
    let f = |o: usize| r.u32(o).map(f32::from_bits);
    let v3 = |o: usize| -> Option<[f32; 3]> { Some([f(o)?, f(o + 4)?, f(o + 8)?]) };
    let want: Vec<[f32; 3]> = of.iter().enumerate().map(|(k, &b)| Some(cc::apply(&bones[b].world, v3(own + 0x50 * k + 0x10)?))).collect::<Option<_>>()?;
    let fits = |t: usize| t + 0x40 * n <= virt && want.iter().enumerate().all(|(k, w)| v3(t + 0x40 * k + 0x30).is_some_and(|p| (0..3).all(|a| (p[a] - w[a]).abs() < 2e-3)));
    (0..virt.saturating_sub(16)).step_by(8).filter(|&o| d[o..o + 8] == d[o + 8..o + 16]).filter_map(|o| r.ptr(o)).find(|&t| fits(t)).map(|t| (t, of))
}

/// Has the held list and the parts' matrices say where the bones of `moved` are now (`Model::moved`, before the skeleton is written or
/// after: `x.bones` are the vehicle's own). Returns how many bones of the list went along; 0 for a model without one.
pub(super) fn follow(x: &mut Model, moved: &[Option<Mat4>]) -> Result<usize> {
    if moved.iter().all(Option::is_none) {
        return Ok(0);
    }
    let Some(at) = list(&x.d, x.virt, x.bones.len()) else { return Ok(0) };
    let cage = Cage::find(&x.d, x.virt);
    let matrices = parts(&x.d, x.virt, &x.bones);
    let u16_at = |d: &[u8], o: usize| u16::from_le_bytes([d[o], d[o + 1]]);
    let mut done = 0;
    for (i, to) in moved.iter().enumerate().skip(1).filter_map(|(i, m)| m.map(|m| (i, m))) {
        let o = at + RECORD * (i - 1);
        let f = |k: usize| f32::from_le_bytes(x.d[o + k..o + k + 4].try_into().unwrap());
        let was = x.bones[i].world[3];
        ensure!((0..3).all(|a| (f(16 + 4 * a) - was[a]).abs() < 5e-3), "the list of what a vehicle holds has {} elsewhere than its skeleton", x.bones[i].name);
        let p = [to[3][0], to[3][1], to[3][2]];
        let size: [f32; 3] = std::array::from_fn(|c| ms::dot([to[c][0], to[c][1], to[c][2]], [to[c][0], to[c][1], to[c][2]]).sqrt());
        let turn: Mat4 = std::array::from_fn(|c| if c < 3 { std::array::from_fn(|r| to[c][r] / size[c]) } else { [0.0, 0.0, 0.0, 1.0] });
        for (k, v) in p.iter().enumerate() {
            x.d[o + 16 + 4 * k..o + 20 + 4 * k].copy_from_slice(&v.to_le_bytes());
        }
        for (k, v) in quaternion(&turn).iter().enumerate() {
            x.d[o + 32 + 4 * k..o + 36 + 4 * k].copy_from_slice(&v.to_le_bytes());
        }
        done += 1;
        let (kind, cell) = (u16_at(&x.d, o), u16_at(&x.d, o + 8) as usize);
        if cell == NONE as usize {
            continue;
        }
        // under one that rides since it is out of the cage (parents come first): with it, as all below such a one
        if kind & OWN == 0 && x.bones[i].parent.is_some_and(|p| p > 0 && u16_at(&x.d, at + RECORD * (p - 1)) & RIDES != 0) {
            x.d[o..o + 2].copy_from_slice(&(kind & OPENS | RIDES).to_le_bytes());
            x.d[o + 4..o + 8].copy_from_slice(&[0xFF; 4]);
            x.d[o + 8..o + 16].copy_from_slice(&[0xFF, 0xFF, 0, 0, 0, 0, 0, 0]);
            continue;
        }
        let cage = cage.as_ref().filter(|c| cell < c.cells.len()).context("the vehicle's damage cage")?;
        // a cell of the same part of the vehicle: what is on the trunk goes with the trunk's
        let best = (0..cage.cells.len()).filter(|&c| cage.piece[c] == cage.piece[cell]).map(|c| (c, cage.nearest(c, p))).min_by(|a, b| a.1.1.total_cmp(&b.1.1)).unwrap();
        let t = best.1.0.map(|v| (v * 65535.0).round() as u16);
        for (k, v) in [best.0 as u16, t[0], t[1], t[2]].iter().enumerate() {
            x.d[o + 8 + 2 * k..o + 10 + 2 * k].copy_from_slice(&v.to_le_bytes());
        }
        // out of the cage: held by its wall there, and as one piece with its parent
        if best.1.1 > OUTSIDE && kind & OWN == 0 {
            x.d[o..o + 2].copy_from_slice(&(kind | RIDES).to_le_bytes());
        }
    }
    if let Some((t, of)) = matrices {
        for (k, &b) in of.iter().enumerate() {
            let Some(to) = moved[b] else { continue };
            let by = cc::mul(&to, &inverse(&x.bones[b].world));
            let m: Mat4 = std::array::from_fn(|c| {
                let v: [f32; 3] = std::array::from_fn(|r| f32::from_le_bytes(x.d[t + 0x40 * k + 16 * c + 4 * r..][..4].try_into().unwrap()));
                [v[0], v[1], v[2], if c == 3 { 1.0 } else { 0.0 }]
            });
            let m = cc::mul(&by, &m);
            for c in 0..4 {
                for r in 0..3 {
                    x.d[t + 0x40 * k + 16 * c + 4 * r..][..4].copy_from_slice(&m[c][r].to_le_bytes());
                }
            }
        }
    }
    Ok(done)
}

/// What of the body hangs on the car itself and would show if it moved without it: not the suspension, the engine or the seats.
fn on_the_body(name: &str) -> bool {
    ["bodyshell", "chassis_lowlod", "bumper", "light", "indicator", "plate", "lamp", "reflector", "wing_", "grill", "windscreen", "window", "badge", "fuel_cap"]
        .iter()
        .any(|w| name.contains(w))
}

/// The parts that open or come off with things of their own on them.
fn lid(name: &str) -> bool {
    ["bonnet", "boot", "door", "hatch", "trunk", "tailgate", "mirror", "spoiler"].iter().any(|w| name.starts_with(w))
}

/// The bones that are to stay as they are on a body that doesn't bend, of `kinds` and `parents` by bone: `solid` says of a part's own bone
/// (0: the car itself) whether what is drawn of it is on bones and not in the cage; None where nothing is drawn of it.
fn to_still(names: &[&str], kinds: &[u16], parents: &[Option<usize>], solid: impl Fn(usize) -> Option<bool>) -> Vec<bool> {
    let up = |i: usize| parents[i].filter(|&p| p < i);
    let body = solid(0) == Some(true);
    // the cabin goes with the seats, which are the game's to move: of what is in it only the body's own lamps stay
    let outer = |n: &str| ["brakelight", "taillight", "reversinglight", "indicator", "headlight", "plate"].iter().any(|w| n.starts_with(w));
    let mut cabin = vec![false; names.len()];
    let mut head = vec![0; names.len()];
    let mut still = vec![false; names.len()];
    for i in 1..names.len() {
        let own = kinds[i] & OWN != 0;
        head[i] = if own { i } else { up(i).map_or(0, |p| head[p]) };
        let h = head[i];
        cabin[i] = names[i] == "interior" || up(i).is_some_and(|p| cabin[p]);
        still[i] = (!cabin[i] || outer(names[i])) && !own && if h == 0 { body && on_the_body(names[i]) } else { lid(names[h]) && solid(h).unwrap_or(body) };
    }
    // what carries such a one stays too, up to the part's own bone
    for i in (1..names.len()).rev().filter(|&i| kinds[i] & OWN == 0) {
        if let Some(p) = up(i).filter(|&p| still[i] && p > 0 && kinds[p] & OWN == 0 && !cabin[p]) {
            still[p] = true;
        }
    }
    // all on it too, but parts' own bones
    for i in 1..names.len() {
        still[i] |= kinds[i] & OWN == 0 && up(i).is_some_and(|p| still[p]);
    }
    // the game puts what has a cell relative to where its parent was put, and passes over a parent without one: with `interior` still, the
    // seats on it went up by its height, and the driver through the roof (2026-12-27). So what carries one with a cell keeps its own
    for i in (1..names.len()).rev().filter(|&i| kinds[i] & CELL != 0 && !still[i]).collect::<Vec<_>>() {
        for p in std::iter::successors(up(i), |&p| up(p)).take_while(|&p| p > 0) {
            still[p] = false;
        }
    }
    // and what rides on such a one still has its cell from it
    for i in 1..names.len() {
        still[i] &= kinds[i] & (RIDES | CELL) != RIDES || up(i).is_some_and(|p| still[p]);
    }
    still
}

/// The parts of the collision the damage knows, as (where its record is, its bone). In the header that has the held list at +0x20: at +0x80 the
/// pieces (12 bytes; +4 the bone) and at +0x90 the records (48 bytes; +12 the part of the collision, +14 its piece in the low ten bits and
/// what it does in the others, +32 how many points it has and +34 its first in the list of their cells at +0xA0).
fn shapes(d: &[u8], virt: usize, held: usize, bones: usize) -> Option<Vec<(usize, usize)>> {
    let r = Res(d, virt);
    let array = |o: usize| {
        let (at, n) = (r.ptr(o)?, r.u32(o + 8)?);
        (n & 0xFFFF == n >> 16 && n != 0).then_some((at, n as usize & 0xFFFF))
    };
    let own = |q: usize| -> Option<Vec<(usize, usize)>> {
        let (pieces, records) = (array(q + 0x80)?, array(q + 0x90)?);
        if pieces.0 + 12 * pieces.1 > virt || records.0 + RECORD * records.1 > virt {
            return None;
        }
        (0..records.1)
            .map(|i| {
                let o = records.0 + RECORD * i;
                let piece = r.u16(o + 14)? & 0x3FF;
                let bone = (piece < pieces.1).then(|| r.u16(pieces.0 + 12 * piece + 4))??;
                (bone < bones).then_some((o, bone))
            })
            .collect()
    };
    // the list there begins with the first bone, which `list` leaves out
    (0..virt.saturating_sub(0xB0)).step_by(8).filter(|&q| array(q + 0x20) == Some((held.wrapping_sub(RECORD), bones))).find_map(own)
}

/// The bones whose collision is to keep its shape, as what is drawn of them does; arguments as `to_still`'s.
fn to_keep_shape(names: &[&str], kinds: &[u16], parents: &[Option<usize>], solid: impl Fn(usize) -> Option<bool>) -> Vec<bool> {
    let body = solid(0) == Some(true);
    let mut cabin = vec![false; names.len()];
    let mut head = vec![0; names.len()];
    let mut keep = vec![body; names.len()];
    for i in 1..names.len() {
        let up = parents[i].filter(|&p| p < i);
        let h = if kinds[i] & OWN != 0 { i } else { up.map_or(0, |p| head[p]) };
        head[i] = h;
        cabin[i] = names[i] == "interior" || up.is_some_and(|p| cabin[p]);
        // the seats stay the game's, which moves them by their cells
        keep[i] = !cabin[i] && if h != 0 && lid(names[h]) { solid(h).unwrap_or(body) } else { body && (h == 0 || solid(h) != Some(false)) };
    }
    keep
}

/// Has the lamps, plates and the like of a body that is on bones stay with it. The game puts every bone where its own cell of the cage goes:
/// stock panels are in the same cells, but a converted body is all on one bone in the middle of the car, and the lamps and plates left it at the
/// first knock. Written as `chassis` is, a bone keeps its place on its parent. `tied` has, by bone, how many vertices of its are on bones and in
/// cells. The collision of what is on bones keeps its shape too: the game bent it at every hit and the body not, so that one ran into things
/// ahead of the car or through its panels. Returns how many bones it was; 0 where the body bends as the game's do, and for a model without the list.
pub(super) fn still(x: &mut Model, tied: &HashMap<usize, (usize, usize)>) -> usize {
    let Some(at) = list(&x.d, x.virt, x.bones.len()) else { return 0 };
    let o = |i: usize| at + RECORD * (i - 1);
    let names: Vec<String> = x.bones.iter().map(|b| b.name.to_ascii_lowercase()).collect();
    let names: Vec<&str> = names.iter().map(String::as_str).collect();
    let kinds: Vec<u16> = (0..x.bones.len()).map(|i| if i == 0 { 0 } else { u16::from_le_bytes([x.d[o(i)], x.d[o(i) + 1]]) }).collect();
    let parents: Vec<Option<usize>> = x.bones.iter().map(|b| b.parent).collect();
    let mut drawn: HashMap<usize, (usize, usize)> = HashMap::new();
    for (&b, n) in tied.iter().filter(|(b, _)| **b < names.len()) {
        let head = std::iter::successors(Some(b), |&i| parents[i].filter(|&p| p < i)).find(|&i| i == 0 || kinds[i] & OWN != 0).unwrap_or(0);
        // of the car itself only its panels tell: lamps and suspension are on bones in the game's cars too
        if head != 0 || b == 0 || ["chassis", "bodyshell", "bumper", "wing_"].iter().any(|w| names[b].starts_with(w)) {
            let e = drawn.entry(head).or_default();
            *e = (e.0 + n.0, e.1 + n.1);
        }
    }
    let solid = |i: usize| drawn.get(&i).filter(|n| n.0 + n.1 > 0).map(|n| n.0 > n.1);
    let keep = to_keep_shape(&names, &kinds, &parents, solid);
    for (o, _) in shapes(&x.d, x.virt, at, x.bones.len()).unwrap_or_default().into_iter().filter(|s| keep[s.1]) {
        let what = u16::from_le_bytes([x.d[o + 14], x.d[o + 15]]) & !BENDS;
        x.d[o + 14..o + 16].copy_from_slice(&what.to_le_bytes());
    }
    let still = to_still(&names, &kinds, &parents, solid);
    for i in (1..still.len()).filter(|&i| still[i]) {
        let at = o(i);
        x.d[at..at + 2].copy_from_slice(&(kinds[i] & !(CELL | RIDES)).to_le_bytes());
        // one that rode had no part: its parent's, as all that don't ride have one
        if x.d[at + 4..at + 8] == [0xFF; 4]
            && let Some(p) = parents[i].filter(|&p| p > 0)
        {
            x.d.copy_within(o(p) + 4..o(p) + 8, at + 4);
        }
        x.d[at + 8..at + 16].copy_from_slice(&[0xFF, 0xFF, 0, 0, 0, 0, 0, 0]);
    }
    still.iter().filter(|&&s| s).count()
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Two cells side by side, one of them askew, and one far off that nothing joins to them.
    fn cage() -> Cage {
        let box_at = |x: f32, lean: f32| (0..8).map(move |k| [x + (k & 1) as f32, (k >> 1 & 1) as f32 + lean * (k & 1) as f32, (k >> 2 & 1) as f32]).collect::<Vec<_>>();
        let corners = [box_at(0.0, 0.0), box_at(1.0, 0.3), box_at(9.0, 0.0)].concat();
        Cage { corners, cells: (0..3).map(|c| std::array::from_fn(|k| 8 * c + k)).collect(), piece: vec![0, 0, 16] }
    }

    #[test]
    fn a_place_is_found_in_its_cell_and_on_its_wall() {
        let c = cage();
        for (cell, t) in [(0, [0.25, 0.5, 0.75]), (1, [0.9, 0.1, 0.4])] {
            let (found, off) = c.nearest(cell, c.place(cell, t));
            assert!(off < 1e-4 && (0..3).all(|a| (found[a] - t[a]).abs() < 1e-3), "{found:?} {off}");
        }
        let (t, off) = c.nearest(0, [0.5, 0.5, 1.2]);
        assert!((off - 0.2).abs() < 1e-4 && t[2] == 1.0, "{t:?} {off}");
    }

    #[test]
    fn lamps_and_plates_stay_with_a_body_on_bones() {
        let bones: [(&str, u16, Option<usize>); 19] = [
            ("chassis", 0, None),
            ("bodyshell", CELL, Some(0)),
            ("boot", CELL | OPENS | OWN | 4, Some(0)),
            ("boot_mesh", CELL | OPENS, Some(2)),
            ("plate_r", CELL | OPENS | RIDES, Some(2)),
            ("bumper_f", CELL, Some(0)),
            ("plate_f", CELL | RIDES, Some(5)),
            ("taillight_l", CELL | RIDES, Some(0)),
            ("taillight_l_glass", RIDES, Some(7)),
            ("chassis_dummy", RIDES, Some(0)),
            ("camber_lf", CELL | RIDES, Some(0)),
            ("hub_lf", RIDES, Some(10)),
            ("interior", CELL, Some(0)),
            ("seat_base_lf", CELL | OWN, Some(12)),
            ("interiorlight", CELL | RIDES, Some(12)),
            ("splitter", CELL, Some(5)),
            ("bumper_r", CELL, Some(0)),
            ("tow_bar", CELL | OWN, Some(16)),
            ("brakelight_m", CELL | RIDES, Some(12)),
        ];
        let (names, kinds, parents) = (bones.map(|b| b.0), bones.map(|b| b.1), bones.map(|b| b.2));
        let of = |body: Option<bool>, boot: Option<bool>| -> Vec<&str> {
            let s = to_still(&names, &kinds, &parents, |i| if i == 0 { body } else { boot });
            names.iter().zip(s).filter(|x| x.1).map(|x| *x.0).collect()
        };
        assert!(of(Some(false), None).is_empty() && of(None, None).is_empty());
        assert_eq!(of(Some(false), Some(true)), ["boot_mesh", "plate_r"]);
        assert_eq!(of(Some(true), Some(false)), ["bodyshell", "bumper_f", "plate_f", "taillight_l", "taillight_l_glass", "splitter", "brakelight_m"]);
        assert_eq!(of(Some(true), None), ["bodyshell", "boot_mesh", "plate_r", "bumper_f", "plate_f", "taillight_l", "taillight_l_glass", "splitter", "brakelight_m"]);
    }

    /// Every bone's record says where the skeleton has it, stock and after a move, and its cell says the same.
    #[test]
    #[ignore = "needs the game"]
    fn the_held_list_follows_the_bones() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let mut seen = 0;
        for v in vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| ["zion2", "elegy", "comet7", "dominator9", "penumbraff"].contains(&v.name.as_str())) {
            let mut x = Model::open(&reader, &game, v.low.as_ref().unwrap()).unwrap();
            let start = list(&x.d, x.virt, x.bones.len()).unwrap();
            let cage = Cage::find(&x.d, x.virt).unwrap();
            let (table, of) = parts(&x.d, x.virt, &x.bones).unwrap();
            // where on its bone each part is
            let own: Vec<[f32; 3]> = of.iter().enumerate().map(|(k, &b)| cc::apply(&inverse(&x.bones[b].world), std::array::from_fn(|a| f32::from_bits(Res(&x.d, x.virt).u32(table + 0x40 * k + 0x30 + 4 * a).unwrap())))).collect();
            let check = |x: &Model, world: &[Mat4]| {
                let r = Res(&x.d, x.virt);
                let v3 = |o: usize| -> [f32; 3] { std::array::from_fn(|a| f32::from_bits(r.u32(o + 4 * a).unwrap())) };
                let off = |a: [f32; 3], b: [f32; 4]| (0..3).map(|k| (a[k] - b[k]).abs()).fold(0.0, f32::max);
                let mut rides = 0;
                for (i, w) in world.iter().enumerate().skip(1) {
                    let o = start + RECORD * (i - 1);
                    assert!(off(v3(o + 16), w[3]) < 2e-3, "{} {}", v.name, x.bones[i].name);
                    let kind = r.u16(o).unwrap() as u16;
                    let on = x.bones[i].parent.filter(|&p| p > 0).is_some_and(|p| r.u16(start + RECORD * (p - 1)).unwrap() as u16 & RIDES != 0);
                    match r.u16(o + 8).unwrap() {
                        0xFFFF => {
                            assert_eq!((r.u32(o + 4), kind & !OPENS), (Some(u32::MAX), RIDES));
                            assert!(on || x.bones[i].name == "chassis_dummy", "{} {} rides on nothing", v.name, x.bones[i].name);
                            rides += 1;
                        }
                        c => {
                            assert!(kind & CELL != 0 && !on && r.u32(o + 4) != Some(u32::MAX), "{} {} {kind:x}", v.name, x.bones[i].name);
                            // one that rides may be outside, held by the wall
                            if kind & RIDES != 0 {
                                rides += 1;
                                continue;
                            }
                            let t: [usize; 3] = std::array::from_fn(|a| r.u16(o + 10 + 2 * a).unwrap());
                            let p = cage.place(c, t.map(|v| v as f32 / 65535.0));
                            // so may a part's own bone, a seat's: that never rides, and the wall is the nearest it gets
                            if kind & OWN != 0 && t.iter().any(|v| [0, 65535].contains(v)) {
                                assert!(off(p, w[3]) < 0.06, "{} {}: {p:?} {:?}", v.name, x.bones[i].name, w[3]);
                                continue;
                            }
                            assert!(off(p, w[3]) < OUTSIDE + 1e-3, "{} {}: {p:?} {:?}", v.name, x.bones[i].name, w[3]);
                        }
                    }
                }
                for (k, &b) in of.iter().enumerate() {
                    let p = cc::apply(&world[b], own[k]);
                    assert!(off(v3(table + 0x40 * k + 0x30), [p[0], p[1], p[2], 1.0]) < 2e-3, "{} {}", v.name, x.bones[b].name);
                }
                rides
            };
            let was: Vec<Mat4> = x.bones.iter().map(|b| b.world).collect();
            let rides = check(&x, &was);
            // the plate 20 cm up and turned a little, the seats 8 cm down, a lamp 3 m off
            let rig = x.seat_rig(x.bones.iter().position(|b| b.name == "seat_dside_f").unwrap());
            assert!(x.bones[rig].name.starts_with("seat_base_lf"), "{}", x.bones[rig].name);
            let by = |z: f32, turn: f32| Some(vec![turn.cos(), 0.0, turn.sin(), 0.0, 0.0, 1.0, 0.0, 0.0, -turn.sin(), 0.0, turn.cos(), 0.0, 0.0, z, 0.0, 1.0]);
            let rig = x.bones[rig].name.clone();
            let moves = [("plate_r", by(0.2, 0.1)), (rig.as_str(), by(-0.08, 0.0)), ("taillight_l", by(3.0, 0.0))].map(|(b, m)| LightMove { bone: b.into(), matrix: m, off: false, size: None });
            let moved = x.moved(&moves).unwrap();
            assert!(moved[x.bones.iter().position(|b| b.name == "seat_dside_f").unwrap()].is_some());
            let n = follow(&mut x, &moved).unwrap();
            assert_eq!(n, moved.iter().flatten().count());
            let now: Vec<Mat4> = moved.iter().zip(&was).map(|(m, w)| m.unwrap_or(*w)).collect();
            println!("{}: {n} moved, {rides} went with their parent, {} do now", v.name, check(&x, &now));
            seen += 1;
        }
        assert_eq!(seen, 5);
    }

    /// The records' kinds on the game's vehicles, with what is in them; and with VCS_BUILT (`<stock entry>=<file>`, `;` between) what a build changed.
    #[test]
    #[ignore = "needs the game"]
    fn kinds_of_the_records() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        // kind, a part, a cell, whether its parent rides too
        let read = |x: &Model| -> Vec<(u32, bool, bool, [f32; 3])> {
            let Some(at) = list(&x.d, x.virt, x.bones.len()) else { return Vec::new() };
            let r = Res(&x.d, x.virt);
            (0..x.bones.len()).map(|i| (at + RECORD * i) - RECORD).map(|o| (r.u32(o).unwrap() & 0xFFFF, r.u32(o + 4) != Some(u32::MAX), r.u16(o + 8) != Some(0xFFFF), std::array::from_fn(|a| f32::from_bits(r.u32(o + 16 + 4 * a).unwrap())))).collect()
        };
        if let Ok(b) = std::env::var("VCS_BUILT") {
            for b in b.split(';') {
                let (entry, file) = b.split_once('=').unwrap();
                let (was, now) = (Model::open(&reader, &game, entry).unwrap(), Model::open_from(&reader, &game, entry, Some(Path::new(file))).unwrap().0);
                let (a, b) = (read(&was), read(&now));
                for i in 0..a.len() {
                    if (a[i].0, a[i].1, a[i].2) != (b[i].0, b[i].1, b[i].2) {
                        println!("{entry}: {} {:x?} -> {:x?}, parent {:?}", was.bones[i].name, a[i], b[i], was.bones[i].parent.map(|p| (&was.bones[p].name, b[p].0)));
                    }
                }
            }
            return;
        }
        let mut kinds: std::collections::BTreeMap<(u32, bool, bool, bool), (usize, Vec<String>)> = Default::default();
        for v in vehicle::list(&reader, &game).unwrap().iter().step_by(4) {
            let Some(x) = v.low.as_ref().and_then(|l| Model::open(&reader, &game, l).ok()) else { continue };
            let k = read(&x);
            for i in 0..k.len() {
                let e = kinds.entry((k[i].0, k[i].1, k[i].2, x.bones[i].parent.is_some_and(|p| k[p].0 & 0x200 != 0))).or_default();
                e.0 += 1;
                if !e.1.contains(&x.bones[i].name) && e.1.len() < 14 {
                    e.1.push(x.bones[i].name.clone());
                }
            }
        }
        for (k, (n, names)) in kinds {
            println!("kind {:x} part {} cell {} parent rides {}: {n} {}", k.0, k.1, k.2, k.3, names.join(" "));
        }
    }

    /// Research: which vertices of stock vehicles are in cells of the damage cage, by level and bone, and whether the cell gives their place.
    #[test]
    #[ignore = "needs the game"]
    fn what_is_in_the_cage() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let want = std::env::var("VCS_CARS").unwrap_or("dominator9,elegy".into());
        for v in vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| want.split(',').any(|w| w == v.name)) {
            let low = Model::open(&reader, &game, v.low.as_ref().unwrap()).unwrap();
            let cage = Cage::find(&low.d, low.virt).unwrap();
            let pieces: std::collections::BTreeSet<usize> = cage.piece.iter().copied().collect();
            println!("{}: {} corners, {} cells, {} pieces", v.name, cage.corners.len(), cage.cells.len(), pieces.len());
            for (file, x) in [("hi", v.high.as_ref()), ("mid", v.medium.as_ref())].into_iter().filter_map(|(n, e)| Some((n, Model::open(&reader, &game, e?).unwrap()))).chain([("low", low)]) {
                for level in 0..4 {
                    // bone, shader kind: vertices in cells, on bones, worst distance, pieces
                    let mut on: std::collections::BTreeMap<String, (usize, usize, f32, f32, std::collections::BTreeSet<usize>)> = Default::default();
                    for (g, _) in x.level(level) {
                        let Ok(m) = x.mesh(g) else { continue };
                        let Some(s) = m.stream(33).filter(|s| s.size == 8) else { continue };
                        for v in 0..m.pos.len() {
                            let w: [u16; 4] = std::array::from_fn(|k| u16::from_le_bytes([s.data[8 * v + 2 * k], s.data[8 * v + 2 * k + 1]]));
                            let e = on.entry(x.bone_name(m.bone(v))).or_default();
                            if w[0] & 0x8000 != 0 {
                                e.1 += 1;
                                continue;
                            }
                            e.0 += 1;
                            let c = w[0] as usize;
                            if c < cage.cells.len() {
                                let p = cage.place(c, [w[1], w[2], w[3]].map(|t| t as f32 / 65535.0));
                                let d = (0..3).map(|k| (p[k] - m.pos[v][k]).powi(2)).sum::<f32>().sqrt();
                                e.2 = e.2.max(d);
                                e.3 += d;
                                e.4.insert(cage.piece[c]);
                            } else {
                                e.2 = f32::INFINITY;
                            }
                        }
                    }
                    for (b, (cell, bone, worst, sum, p)) in on {
                        println!("{} {file} L{level} {b}: {cell} in cells, {bone} on bones; off at most {worst:.4} m, mean {:.4}; pieces {p:?}", v.name, sum / cell.max(1) as f32);
                    }
                }
            }
        }
    }

    /// Research: the records of lamps, plates and what they hang on, and what the mesh round them is tied to. VCS_CARS names of the game's, or VCS_BUILT.
    #[test]
    #[ignore = "needs the game"]
    fn what_lamps_and_plates_hang_on() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let mut models = Vec::new();
        if let Ok(b) = std::env::var("VCS_BUILT") {
            for b in b.split(';') {
                let (entry, file) = b.split_once('=').unwrap();
                models.push((file.to_string(), Model::open_from(&reader, &game, entry, Some(Path::new(file))).unwrap().0));
            }
        }
        if let Ok(want) = std::env::var("VCS_CARS") {
            for v in vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| want.split(',').any(|w| w == v.name)) {
                models.push((v.name.clone(), Model::open(&reader, &game, v.low.as_ref().unwrap()).unwrap()));
            }
        }
        for (name, x) in &models {
            println!("== {}", name.rsplit('/').next().unwrap());
            if let Some(at) = list(&x.d, x.virt, x.bones.len()) {
                let r = Res(&x.d, x.virt);
                let mut up = std::collections::BTreeSet::new();
                for (i, b) in x.bones.iter().enumerate().skip(1) {
                    if ["light", "plate", "indicator", "lamp", "bumper", "boot", "bonnet", "bodyshell", "chassis", "reflect"].iter().any(|w| b.name.contains(w)) {
                        let mut i = Some(i);
                        while let Some(k) = i.filter(|&k| k > 0) {
                            up.insert(k);
                            i = x.bones[k].parent;
                        }
                    }
                }
                for i in up {
                    let o = at + RECORD * (i - 1);
                    println!("  {:3} {:34} kind {:3x} part {:8x} cell {:4x} on {:?}", i, x.bones[i].name, r.u16(o).unwrap(), r.u32(o + 4).unwrap(), r.u16(o + 8).unwrap(), x.bones[i].parent.map(|p| x.bones[p].name.as_str()));
                }
            }
            let mut on: std::collections::BTreeMap<(String, String), usize> = Default::default();
            for (g, _) in x.level(0) {
                let Ok(m) = x.mesh(g) else { continue };
                for v in 0..m.pos.len() {
                    let to = m.bound(v).map_or("(cell)".to_string(), |b| x.bones.get(b as usize).map_or("?".into(), |b| b.name.clone()));
                    *on.entry((x.bone_name(m.bone(v)), to)).or_default() += 1;
                }
            }
            for ((b, to), n) in on {
                println!("     mesh of {b:34} tied to {to:34} {n}");
            }
        }
    }

    #[test]
    fn the_collision_of_what_does_not_bend_keeps_its_shape() {
        let names = ["", "chassis", "bodyshell", "interior", "seat_dside_f", "bonnet", "bonnet_mesh", "door_dside_f"];
        let kinds = [0, 0, 1, 1, 0x407, 0x403, 0x203, 0x403];
        let parents = [None, Some(0), Some(1), Some(1), Some(3), Some(1), Some(5), Some(1)];
        let kept = |solid: &dyn Fn(usize) -> Option<bool>| -> Vec<&str> { to_keep_shape(&names, &kinds, &parents, solid).iter().zip(names).filter(|k| *k.0).map(|k| k.1).collect() };
        // the game's own car: all of it bends
        assert!(kept(&|_| Some(false)).is_empty());
        assert!(kept(&|_| None).is_empty());
        // a converted one: all but the seats keep it; and a stock door left on it bends
        assert_eq!(kept(&|_| Some(true)), ["", "chassis", "bodyshell", "bonnet", "bonnet_mesh", "door_dside_f"]);
        assert_eq!(kept(&|i| Some(i != 7)), ["", "chassis", "bodyshell", "bonnet", "bonnet_mesh"]);
        // a new hood on the game's car
        assert_eq!(kept(&|i| Some(i == 5)), ["bonnet", "bonnet_mesh"]);
    }

    /// None rides without one above it that has a cell, but chassis_dummy; one that has a cell rides under none that rides; what doesn't ride has a part.
    fn keeps_the_rules(x: &Model, at: usize) {
        let r = Res(&x.d, x.virt);
        let kind = |i: usize| if i == 0 { 0 } else { r.u16(at + RECORD * (i - 1)).unwrap() as u16 };
        for i in 1..x.bones.len() {
            let (k, o, n) = (kind(i), at + RECORD * (i - 1), &x.bones[i].name);
            let p = x.bones[i].parent.unwrap();
            assert_eq!(k & CELL != 0, r.u16(o + 8) != Some(NONE as usize), "{n}");
            assert!(k & (RIDES | CELL) != RIDES || kind(p) & RIDES != 0 || n == "chassis_dummy", "{n} rides on nothing");
            assert!(k & (RIDES | CELL) != RIDES | CELL || kind(p) & RIDES == 0, "{n} rides on what rides");
            assert!(k & CELL == 0 || p == 0 || kind(p) & CELL != 0, "{n} has a cell, and {} that carries it has none", x.bones[p].name);
            assert!(k & RIDES != 0 || r.u32(o + 4) != Some(u32::MAX), "{n} has no part");
        }
    }

    /// Every vehicle of the game's, as if a body on bones were on it: the list stays one the game can read.
    #[test]
    #[ignore = "needs the game"]
    fn every_vehicle_keeps_the_rules_with_a_body_on_bones() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let (mut seen, mut fewest) = (0, (usize::MAX, String::new()));
        let mut bends: std::collections::BTreeMap<String, usize> = Default::default();
        for v in vehicle::list(&reader, &game).unwrap() {
            let Some(mut x) = v.low.as_ref().and_then(|l| Model::open(&reader, &game, l).ok()) else { continue };
            let Some(at) = list(&x.d, x.virt, x.bones.len()) else { continue };
            keeps_the_rules(&x, at);
            // its collision: what bends has a cell for each point, and what bends of the body no longer does once that is on bones
            let bent = |x: &Model| -> Vec<(String, bool)> {
                let r = Res(&x.d, x.virt);
                let s = shapes(&x.d, x.virt, at, x.bones.len()).unwrap_or_else(|| panic!("{}: no collision that bends", v.name));
                s.iter().map(|&(o, b)| (x.bones[b].name.clone(), r.u16(o + 14).unwrap() as u16 & BENDS != 0)).collect()
            };
            let before = bent(&x);
            assert!(before.iter().any(|b| b.1), "{}", v.name);
            let was = x.d.clone();
            assert_eq!(still(&mut x, &HashMap::from([(0, (0, 10))])), 0, "{}", v.name);
            assert!(was == x.d);
            let n = still(&mut x, &HashMap::from([(0, (10, 0))]));
            keeps_the_rules(&x, at);
            for (b, _) in before.iter().zip(bent(&x)).filter(|(_, a)| a.1).map(|(b, _)| b) {
                *bends.entry(b.clone()).or_default() += 1;
            }
            let r = Res(&x.d, x.virt);
            for (i, b) in x.bones.iter().enumerate().skip(1).filter(|(_, b)| ["taillight_", "brakelight_", "headlight_", "plate_"].iter().any(|w| b.name.starts_with(w))) {
                let up: Vec<usize> = std::iter::successors(Some(i), |&i| x.bones[i].parent).take_while(|&i| i > 0).collect();
                let kind = |i: usize| r.u16(at + RECORD * (i - 1)).unwrap() as u16;
                if kind(i) & CELL != 0 {
                    println!("{}: {} still has a cell, on {:?}", v.name, b.name, up.iter().skip(1).map(|&i| &x.bones[i].name).collect::<Vec<_>>());
                }
            }
            (seen, fewest) = (seen + 1, fewest.min((n, v.name.clone())));
        }
        println!("== {seen} vehicles, fewest still: {fewest:?}; collision that still bends is on {bends:?}");
        assert!(seen > 100);
    }

    /// Research: how far lamps, plates and the like leave the body in a knock from behind and one from the front, 5 cm deep. VCS_BUILT.
    #[test]
    #[ignore = "needs the game"]
    fn what_leaves_the_body_in_a_knock() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        for b in std::env::var("VCS_BUILT").unwrap().split(';') {
            let (entry, file) = b.split_once('=').unwrap();
            let x = Model::open_from(&reader, &game, entry, Some(Path::new(file))).unwrap().0;
            let (at, r) = (list(&x.d, x.virt, x.bones.len()).unwrap(), Res(&x.d, x.virt));
            let cage = Cage::find(&x.d, x.virt).unwrap();
            let kind = |i: usize| if i == 0 { 0 } else { r.u16(at + RECORD * (i - 1)).unwrap() as u16 };
            keeps_the_rules(&x, at);
            let walls: Vec<String> = (1..x.bones.len()).filter(|&i| kind(i) & CELL != 0).filter_map(|i| {
                let o = at + RECORD * (i - 1);
                let p = cage.place(r.u16(o + 8).unwrap(), std::array::from_fn(|a| r.u16(o + 10 + 2 * a).unwrap() as f32 / 65535.0));
                let off = (0..3).map(|a| (p[a] - f32::from_bits(r.u32(o + 16 + 4 * a).unwrap())).powi(2)).sum::<f32>().sqrt();
                (off > 0.003).then(|| format!("{} ({:x}) {:.0} mm", x.bones[i].name, kind(i), off * 1000.0))
            }).collect();
            println!("==   past the cage: {}", walls.join(", "));
            let flags: Vec<u8> = (0..x.virt.saturating_sub(0x70)).step_by(8).filter(|&o| r.ptr(o + 0x20).is_some_and(|p| p == at || p + RECORD == at)).map(|o| x.d[o + 2]).collect();
            println!("== {} flags {flags:x?}", file.split('/').rev().nth(6).unwrap_or(file));
            for (way, sign) in [("behind", -1.0f32), ("front", 1.0)] {
                let end = cage.corners.iter().map(|c| c[1] * sign).fold(f32::MIN, f32::max);
                let bent = Cage {
                    corners: cage.corners.iter().map(|c| [c[0], c[1] - sign * 0.05 * (1.0 - (end - c[1] * sign) / 0.6).clamp(0.0, 1.0), c[2]]).collect(),
                    cells: cage.cells.clone(),
                    piece: cage.piece.clone(),
                };
                let mut by = vec![[0.0f32; 3]; x.bones.len()];
                for i in 1..x.bones.len() {
                    let o = at + RECORD * (i - 1);
                    by[i] = if kind(i) & CELL != 0 {
                        let (c, t) = (r.u16(o + 8).unwrap(), std::array::from_fn(|a| r.u16(o + 10 + 2 * a).unwrap() as f32 / 65535.0));
                        // the place in the bent cell itself, not how far that went: one past the cage's wall jumps to it (image+0x52A7490, flag 2 not set)
                        let (a, b) = (std::array::from_fn::<f32, 3, _>(|a| f32::from_bits(r.u32(o + 16 + 4 * a).unwrap())), bent.place(c, t));
                        std::array::from_fn(|k| b[k] - a[k])
                    } else {
                        by[x.bones[i].parent.unwrap()]
                    };
                }
                // the collision's points: how far each leaves the bone it is on
                let mut off: Vec<(f32, &str)> = shapes(&x.d, x.virt, at, x.bones.len()).unwrap().into_iter().map(|(o, b)| {
                    let q = (0..x.virt - 0xB0).step_by(8).find(|&q| r.ptr(q + 0x20) == Some(at - RECORD) && r.u32(q + 0x28).unwrap() as usize & 0xFFFF == x.bones.len()).unwrap();
                    let cells = r.ptr(q + 0xA0).unwrap();
                    let n = if r.u16(o + 14).unwrap() as u16 & BENDS == 0 { 0 } else { r.u16(o + 32).unwrap() };
                    let far = (0..n).map(|i| {
                        let c = cells + 8 * (r.u16(o + 34).unwrap() + i);
                        let t = std::array::from_fn(|a| r.u16(c + 2 + 2 * a).unwrap() as f32 / 65535.0);
                        let (a, z) = (cage.place(r.u16(c).unwrap(), t), bent.place(r.u16(c).unwrap(), t));
                        (0..3).map(|k| (z[k] - a[k] - by[b][k]).powi(2)).sum::<f32>().sqrt() * 1000.0
                    });
                    (far.fold(0.0, f32::max), x.bones[b].name.as_str())
                }).collect();
                off.sort_by(|a, b| b.0.total_cmp(&a.0));
                println!("  {way}: collision off what is drawn: {}", off.iter().filter(|f| f.0 > 1.0).map(|f| format!("{} {:.0} mm", f.1, f.0)).collect::<Vec<_>>().join(", "));
                let body = x.bones.iter().position(|b| b.name == "bodyshell").unwrap();
                let mut far: Vec<(f32, &str)> = (1..x.bones.len())
                    .filter(|&i| ["light", "indicator", "plate", "bumper", "boot_mesh", "bonnet_mesh"].iter().any(|w| x.bones[i].name.contains(w)))
                    .map(|i| {
                        // what is on the trunk leaves the trunk, all else the body
                        let on = std::iter::successors(x.bones[i].parent, |&p| x.bones[p].parent).find(|&p| kind(p) & OWN != 0).unwrap_or(body);
                        ((0..3).map(|k| (by[i][k] - by[on][k]).powi(2)).sum::<f32>().sqrt() * 1000.0, x.bones[i].name.as_str())
                    })
                    .collect();
                far.sort_by(|a, b| b.0.total_cmp(&a.0));
                println!("  {way}: {} of {} leave it by over 1 mm: {}", far.iter().filter(|f| f.0 > 1.0).count(), far.len(), far.iter().take(9).map(|f| format!("{} {:.0} mm", f.1, f.0)).collect::<Vec<_>>().join(", "));
            }
        }
    }

    /// Research: where the records have the bones of VCS_WHAT (seat), and where their cell puts them. VCS_BUILT; the game's own beside it.
    #[test]
    #[ignore = "needs the game"]
    fn where_the_cage_puts_bones() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let what = std::env::var("VCS_WHAT").unwrap_or("seat".into());
        for b in std::env::var("VCS_BUILT").unwrap().split(';') {
            let (entry, file) = b.split_once('=').unwrap();
            for (n, x) in [("stock", Model::open(&reader, &game, entry).unwrap()), ("built", Model::open_from(&reader, &game, entry, Some(Path::new(file))).unwrap().0)] {
                let (at, r, cage) = (list(&x.d, x.virt, x.bones.len()).unwrap(), Res(&x.d, x.virt), Cage::find(&x.d, x.virt).unwrap());
                println!("== {n} {entry}");
                for i in (1..x.bones.len()).filter(|&i| what.split(',').any(|w| std::iter::successors(Some(i), |&i| x.bones[i].parent).any(|i| x.bones[i].name.contains(w)))) {
                    let o = at + RECORD * (i - 1);
                    let v: [f32; 3] = std::array::from_fn(|a| f32::from_bits(r.u32(o + 16 + 4 * a).unwrap()));
                    let c = r.u16(o + 8).unwrap();
                    let to = (c != NONE as usize).then(|| cage.place(c, std::array::from_fn(|a| r.u16(o + 10 + 2 * a).unwrap() as f32 / 65535.0)));
                    println!("  {:32} on {:26} kind {:3x} part {:8x} cell {c:4x} at {v:.3?} bone {:.3?} goes {}", x.bones[i].name, x.bones[x.bones[i].parent.unwrap()].name, r.u16(o).unwrap(), r.u32(o + 4).unwrap(), &x.bones[i].world[3][..3],
                        to.map_or("-".into(), |t| format!("{:.0?} mm", std::array::from_fn::<f32, 3, _>(|a| (t[a] - v[a]) * 1000.0))));
                }
            }
        }
    }
}
