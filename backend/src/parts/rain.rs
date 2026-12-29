//! Rain on a converted car: what of the new body is its cabin, so that it stays dry, and the game car's wipers with the mask of their
//! sweep on the new windscreen (KNOWLEDGE.md, "Rain").

use super::*;

/// The wiper sweep's shader: a mesh nobody sees, over the windscreen, that the game draws into its picture of the rain.
pub(super) const MASK: u32 = 0xBD71_BDBF;

const LEAF: usize = 4;

/// Triangles in a tree of boxes, to ask what a line meets.
pub(super) struct Rays {
    tris: Vec<[[f32; 3]; 3]>,
    /// a box, and either its triangles (from, count) or its two halves (this + 1, the other; count 0)
    nodes: Vec<([f32; 3], [f32; 3], u32, u32)>,
}

impl Rays {
    pub(super) fn of(mut tris: Vec<[[f32; 3]; 3]>) -> Self {
        fn grow(tris: &mut [[[f32; 3]; 3]], from: usize, nodes: &mut Vec<([f32; 3], [f32; 3], u32, u32)>) {
            let (mut lo, mut hi) = ([f32::MAX; 3], [f32::MIN; 3]);
            for p in tris.iter().flatten() {
                (0..3).for_each(|k| (lo[k], hi[k]) = (lo[k].min(p[k]), hi[k].max(p[k])));
            }
            let at = nodes.len();
            nodes.push((lo, hi, from as u32, tris.len() as u32));
            if tris.len() <= LEAF {
                return;
            }
            let k = (0..3).max_by(|&a, &b| (hi[a] - lo[a]).total_cmp(&(hi[b] - lo[b]))).unwrap();
            let half = tris.len() / 2;
            tris.select_nth_unstable_by(half, |a, b| (a[0][k] + a[1][k] + a[2][k]).total_cmp(&(b[0][k] + b[1][k] + b[2][k])));
            let (a, b) = tris.split_at_mut(half);
            grow(a, from, nodes);
            (nodes[at].2, nodes[at].3) = (nodes.len() as u32, 0);
            grow(b, from + half, nodes);
        }
        tris.retain(|t| t.iter().flatten().all(|c| c.is_finite()));
        let mut nodes = Vec::new();
        if !tris.is_empty() {
            grow(&mut tris, 0, &mut nodes);
        }
        Rays { tris, nodes }
    }

    /// How far along `d` from `p` the first triangle is, of those from `near` to `far`, from either side; `any`: one of them will do.
    fn cast(&self, p: [f32; 3], d: [f32; 3], near: f32, far: f32, any: bool) -> Option<f32> {
        let mut best = far;
        let mut hit = false;
        let mut open = if self.nodes.is_empty() { Vec::new() } else { vec![0usize] };
        while let Some(i) = open.pop() {
            let (lo, hi, from, count) = self.nodes[i];
            let (mut a, mut b) = (near, best);
            for k in 0..3 {
                if d[k].abs() < 1e-12 {
                    if p[k] < lo[k] || p[k] > hi[k] {
                        b = f32::MIN;
                    }
                    continue;
                }
                let (x, y) = ((lo[k] - p[k]) / d[k], (hi[k] - p[k]) / d[k]);
                (a, b) = (a.max(x.min(y)), b.min(x.max(y)));
            }
            if a > b + 1e-5 {
                continue;
            }
            if count == 0 {
                open.extend([from as usize, i + 1]);
                continue;
            }
            for t in &self.tris[from as usize..(from + count) as usize] {
                let (e1, e2, s) = (sub(t[1], t[0]), sub(t[2], t[0]), sub(p, t[0]));
                let c = ms::cross(d, e2);
                let det = ms::dot(e1, c);
                if det.abs() < 1e-12 {
                    continue;
                }
                let q = ms::cross(s, e1);
                let (u, v, at) = (ms::dot(s, c) / det, ms::dot(d, q) / det, ms::dot(e2, q) / det);
                if u >= -1e-5 && v >= -1e-5 && u + v <= 1.00001 && at > near && at < best {
                    (best, hit) = (at, true);
                    if any {
                        return Some(at);
                    }
                }
            }
        }
        hit.then_some(best)
    }

    /// Whether nothing is between two points.
    fn clear(&self, a: [f32; 3], b: [f32; 3]) -> bool {
        self.cast(a, sub(b, a), 0.0, 1.0, true).is_none()
    }
}

/// `n` directions, evenly all around.
fn around(n: usize) -> impl Iterator<Item = [f32; 3]> {
    (0..n).map(move |i| {
        let z = 1.0 - 2.0 * (i as f32 + 0.5) / n as f32;
        let (r, a) = ((1.0 - z * z).sqrt(), i as f32 * 2.399_963);
        [r * a.cos(), r * a.sin(), z]
    })
}

/// The surfaces of a whole new body, and which of them its cabin has: what is seen from the seats and shut in. The game car's cabin
/// says the wrong thing where the new one has another shape (a '95 Cheetah on akane: 80 % of the ceiling was outside).
pub(super) struct Cabin(Indoors);

impl Cabin {
    /// Whether what is at `p` and faces `n` is in the cabin for certain.
    pub(super) fn at(&self, p: [f32; 3], n: [f32; 3]) -> bool {
        self.0.at(p, n)
    }

    /// `seats`: where people sit, the driver first.
    fn of(body: Surface, rays: &Rays, seats: &[[f32; 3]]) -> Option<Self> {
        let up = |p: [f32; 3], d: [f32; 3]| std::array::from_fn(|k| p[k] + d[k]);
        // shut in: most ways out are blocked, by a window too
        let shut = |p: [f32; 3]| around(64).filter(|&d| rays.cast(p, d, 0.0, 6.0, true).is_some()).count() >= 52;
        let mut eyes: Vec<[f32; 3]> = Vec::new();
        for s in seats {
            for d in [[0.0, 0.0, 0.5], [0.0, 0.0, 0.35], [0.0, 0.35, 0.3], [0.0, 0.55, 0.05], [-s[0], 0.2, 0.4]] {
                let eye = up(*s, d);
                // a seat of the game car can be in the new one's engine bay
                if shut(eye) && (eyes.is_empty() || eyes.iter().any(|&e| rays.clear(e, eye))) {
                    eyes.push(eye);
                }
            }
        }
        if eyes.is_empty() {
            return None;
        }
        let seen: Vec<bool> = body
            .tris
            .par_iter()
            .enumerate()
            .map(|(i, t)| {
                let at = t.map(|v| body.pos[v as usize]);
                let (middle, _, n) = body.about[i];
                let looks = std::iter::once(middle).chain(at.map(|p| std::array::from_fn(|k| 0.35 * middle[k] + 0.65 * p[k])));
                looks.map(|p| up(p, n.map(|c| 0.002 * c))).any(|p| {
                    eyes.iter().any(|&e| ms::dot(sub(e, p), n) > 0.0 && rays.clear(p, e)) && {
                        let ways: Vec<_> = around(48).filter(|&d| ms::dot(d, n) > 0.1).collect();
                        4 * ways.iter().filter(|&&d| rays.cast(p, d, 0.0, 6.0, true).is_some()).count() >= 3 * ways.len()
                    }
                })
            })
            .collect();
        Some(Cabin(Indoors(body, seen)))
    }
}

/// The game car's wipers on the new windscreen.
pub(super) struct Wipers {
    /// each wiper: the bones that go with it, and where to, in the model's space
    pub(super) moves: Vec<(Vec<String>, Mat4)>,
    /// the way of all of it together, that the sweep on the glass is told by, and back
    to: Mat4,
    back: Mat4,
    old: Rays,
    new: Rays,
    /// the new windscreen's box
    edge: ([f32; 3], [f32; 3]),
    /// the way out of the new glass, and of the old
    out: [f32; 3],
    was: [f32; 3],
}

/// How high `p` is over the glass, along the way out of it.
fn over(glass: &Rays, p: [f32; 3], out: [f32; 3]) -> Option<f32> {
    const FAR: f32 = 0.4;
    let from = std::array::from_fn(|k| p[k] + FAR * out[k]);
    glass.cast(from, out.map(|c| -c), 0.0, 2.0 * FAR, false).map(|d| d - FAR)
}

/// Turns by `angle` about `axis` through `p`.
fn turned(axis: [f32; 3], angle: f32, p: [f32; 3]) -> Mat4 {
    let (s, c) = angle.sin_cos();
    let a = ms::unit(axis);
    let mut m = cc::IDENTITY;
    for k in 0..3 {
        let e: [f32; 3] = std::array::from_fn(|j| (j == k) as u8 as f32);
        let x = ms::cross(a, e);
        (0..3).for_each(|j| m[k][j] = e[j] * c + x[j] * s + a[j] * a[k] * (1.0 - c));
    }
    let q = cc::apply(&m, p);
    (0..3).for_each(|j| m[3][j] = p[j] - q[j]);
    m
}

fn moved_by(d: [f32; 3]) -> Mat4 {
    let mut m = cc::IDENTITY;
    m[3][..3].copy_from_slice(&d);
    m
}

/// The panes that face ahead and up of these triangles, the largest that hangs together and is as wide as a windscreen; its mean
/// normal, and its lower edge in the middle of the car.
fn windscreen(tris: &[[[f32; 3]; 3]]) -> Option<(Vec<[[f32; 3]; 3]>, [f32; 3], [f32; 3])> {
    let normal = |t: &[[f32; 3]; 3]| ms::cross(sub(t[1], t[0]), sub(t[2], t[0]));
    let ahead: Vec<[[f32; 3]; 3]> = tris.iter().filter(|t| { let n = ms::unit(normal(t)); n[1] > 0.2 && n[2] > 0.1 }).copied().collect();
    let pos: Vec<[f32; 3]> = ahead.iter().flatten().copied().collect();
    let idx: Vec<u32> = (0..pos.len() as u32).collect();
    let (of, area) = pieces(&pos, &idx);
    let mut wide: BTreeMap<usize, (f32, f32)> = BTreeMap::new();
    for (p, o) in pos.iter().zip(&of) {
        let w = wide.entry(*o).or_insert((f32::MAX, f32::MIN));
        *w = (w.0.min(p[0]), w.1.max(p[0]));
    }
    // both halves of one that is in two
    let best = wide.iter().filter(|(_, w)| w.1 - w.0 > 0.4).max_by(|a, b| area[a.0].total_cmp(&area[b.0]))?.0;
    let twin = wide.iter().find(|(o, w)| *o != best && (area[o] / area[best] - 1.0).abs() < 0.1 && (w.0 + wide[best].1).abs() < 0.1 && (w.1 + wide[best].0).abs() < 0.1).map(|w| w.0);
    let mine: Vec<_> = ahead.iter().enumerate().filter(|(i, _)| of[3 * i] == *best || Some(&of[3 * i]) == twin).map(|x| *x.1).collect();
    let (lo, hi) = mine.iter().flatten().fold((f32::MAX, f32::MIN), |a, p| (a.0.min(p[0]), a.1.max(p[0])));
    if hi - lo < 0.8 || (hi + lo).abs() > 0.3 {
        return None;
    }
    let near: Vec<_> = mine.iter().filter(|t| t.iter().any(|p| p[0] < 0.45) && t.iter().any(|p| p[0] > -0.45)).collect();
    let sum = near.iter().fold([0.0f32; 3], |a, t| { let n = normal(t); std::array::from_fn(|k| a[k] + n[k]) });
    let out = ms::unit([0.0, sum[1], sum[2]]);
    let up = [0.0, -out[2], out[1]];
    // the glass is met where it is at the middle, from its lower edge
    // along the edges: the triangles can be as wide as the glass
    let along = |t: &[[f32; 3]; 3]| -> Vec<[f32; 3]> { (0..60).map(|i| { let (a, b, f) = (t[i / 20], t[(i / 20 + 1) % 3], (i % 20) as f32 / 20.0); std::array::from_fn(|k| a[k] + f * (b[k] - a[k])) }).collect() };
    let low = near.iter().flat_map(|t| along(t)).filter(|p| p[0].abs() < 0.45).min_by(|a, b| ms::dot(*a, up).total_cmp(&ms::dot(*b, up)))?;
    let low = [0.0, low[1], low[2]];
    Some((mine, out, low))
}

/// Solves three equations; none where they say nothing.
fn solve(m: [[f32; 3]; 3], v: [f32; 3]) -> Option<[f32; 3]> {
    let det = ms::dot(m[0], ms::cross(m[1], m[2]));
    if det.abs() < 1e-9 {
        return None;
    }
    Some(std::array::from_fn(|k| {
        let mut n = m;
        (0..3).for_each(|r| n[r][k] = v[r]);
        ms::dot(n[0], ms::cross(n[1], n[2])) / det
    }))
}

impl Wipers {
    /// `glass`: the new body's windows. `body`: the rest of it.
    fn of(x: &Model, meshes: &[(u32, Mesh)], glass: &[[[f32; 3]; 3]], body: &Rays, seat: [f32; 3]) -> Option<Self> {
        let mut stock = Vec::new();
        let mut on: HashMap<u16, Vec<[f32; 3]>> = HashMap::new();
        for (shader, m) in meshes {
            for t in m.idx.chunks_exact(3) {
                let Some(b) = m.triangle_bone(t) else { continue };
                if *shader == GLASS && x.bone_name(Some(b)).eq_ignore_ascii_case("windscreen") {
                    stock.push([0, 1, 2].map(|k| m.pos[t[k] as usize]));
                }
                on.entry(b).or_default().extend(t.iter().map(|&v| m.pos[v as usize]));
            }
        }
        let (was_glass, was, low) = windscreen(&stock)?;
        let (glass, out, to_low) = windscreen(glass)?;
        let edge = glass.iter().flatten().fold(([f32::MAX; 3], [f32::MIN; 3]), |(lo, hi), p| (std::array::from_fn(|k| lo[k].min(p[k])), std::array::from_fn(|k| hi[k].max(p[k]))));
        let (old, new) = (Rays::of(was_glass), Rays::of(glass));
        // where a wiper turns, what goes with it, and the points of its blade
        let wipers: Vec<(usize, Vec<usize>, Vec<[f32; 3]>)> = (0..x.bones.len())
            .filter(|&i| {
                let n = x.bones[i].name.to_ascii_lowercase();
                n.starts_with("wiper_arm_") && n.ends_with("_parent") && x.bones[i].world[3][1] > seat[1]
            })
            .map(|i| {
                let under = |b: usize| std::iter::successors(Some(b), |&b| x.bones[b].parent).take(x.bones.len()).any(|b| b == i);
                let of: Vec<usize> = (0..x.bones.len()).filter(|&b| under(b)).collect();
                let blade = of.iter().filter(|&&b| x.bones[b].name.to_ascii_lowercase().starts_with("wiper_blade")).flat_map(|&b| on.get(&(b as u16)).into_iter().flatten().copied()).collect();
                (i, of, blade)
            })
            .filter(|w: &(_, _, Vec<_>)| w.2.len() > 8)
            .collect();
        if wipers.is_empty() {
            return None;
        }
        let up = [0.0, -out[2], out[1]];
        let tilt = f32::atan2(was[1], was[2]) - f32::atan2(out[1], out[2]);
        let lie = cc::mul(&moved_by(sub(to_low, low)), &turned([1.0, 0.0, 0.0], tilt, low));
        // up the glass until the bonnet or the scuttle doesn't lie over the blades
        let hidden = |by: f32| {
            let points = wipers.iter().flat_map(|w| w.2.iter().step_by(w.2.len() / 24 + 1)).map(|&p| cc::apply(&lie, p)).map(|p| -> [f32; 3] { std::array::from_fn(|k| p[k] + by * up[k]) });
            let all: Vec<bool> = points.map(|p| over(&new, p, out).is_none() || body.cast(std::array::from_fn(|k| p[k] + 0.015 * out[k]), out, 0.0, 0.3, true).is_some()).collect();
            all.iter().filter(|h| **h).count() as f32 / all.len() as f32
        };
        let tries: Vec<(f32, f32)> = (0..=20).map(|i| 0.01 * i as f32).map(|by| (hidden(by), by)).collect();
        let least = tries.iter().map(|t| t.0).fold(1.0, f32::min);
        if least > 0.3 {
            return None;
        }
        let by = tries.iter().find(|t| t.0 <= least + 0.05)?.1;
        let to = cc::mul(&moved_by(up.map(|c| c * by)), &lie);

        let mut moves = Vec::new();
        for (i, of, blade) in &wipers {
            let pivot: [f32; 3] = x.bones[*i].world[3][..3].try_into().unwrap();
            // the blade lying, half way and up, as far as that is on the old glass
            let middle: [f32; 3] = std::array::from_fn(|k| blade.iter().map(|p| p[k]).sum::<f32>() / blade.len() as f32);
            let side = if middle[0] > pivot[0] { -1.0 } else { 1.0 };
            let points: Vec<([f32; 3], f32)> = [0.0f32, 40.0, 80.0]
                .iter()
                .flat_map(|a| {
                    let t = turned(was, side * a.to_radians(), pivot);
                    blade.iter().step_by(blade.len() / 60 + 1).map(move |&p| cc::apply(&t, p))
                })
                .filter_map(|p| Some((p, over(&old, p, was)?)))
                .collect();
            let mut own = to;
            for _ in 0..5 {
                let at = cc::apply(&own, pivot);
                let (mut m, mut v) = ([[0.0f32; 3]; 3], [0.0f32; 3]);
                for (p, high) in &points {
                    let q = cc::apply(&own, *p);
                    let Some(now) = over(&new, q, out) else { continue };
                    let d = sub(q, at);
                    let row = [1.0, d[0], ms::dot(d, up)];
                    for r in 0..3 {
                        (0..3).for_each(|c| m[r][c] += row[r] * row[c]);
                        v[r] += row[r] * (high - now);
                    }
                }
                let Some([rise, across, along]) = solve(m, v) else { break };
                let turn = cc::mul(&turned(up, across.clamp(-0.3, 0.3), at), &turned([1.0, 0.0, 0.0], -along.clamp(-0.3, 0.3), at));
                own = cc::mul(&moved_by(out.map(|c| c * rise.clamp(-0.1, 0.1))), &cc::mul(&turn, &own));
            }
            // glass bent quite another way: a wiper through it, or in the air, is worse than none
            let mut off: Vec<f32> = points.iter().filter_map(|(p, high)| Some((over(&new, cc::apply(&own, *p), out)? - high).abs())).collect();
            off.sort_unstable_by(f32::total_cmp);
            if off.len() * 2 < points.len() || off.is_empty() || off[off.len() * 9 / 10] > 0.05 {
                return None;
            }
            moves.push((of.iter().map(|&b| x.bones[b].name.clone()).collect(), own));
        }
        Some(Wipers { moves, to, back: inverse(&to), old, new, edge, out, was })
    }

    /// Where a point of the mask goes: over the new glass as it was over the old.
    pub(super) fn drape(&self, p: [f32; 3]) -> [f32; 3] {
        let q = cc::apply(&self.to, p);
        let (Some(was), Some(now)) = (over(&self.old, p, self.was), over(&self.new, q, self.out)) else { return q };
        std::array::from_fn(|k| q[k] + (was - now) * self.out[k])
    }

    /// Where on the old windscreen a point of the new one is, so that the sweep on the glass is where the wipers now go; none for other glass.
    pub(super) fn before(&self, p: [f32; 3], n: [f32; 3]) -> Option<([f32; 3], [f32; 3])> {
        if (0..3).any(|k| p[k] < self.edge.0[k] - 0.03 || p[k] > self.edge.1[k] + 0.03) || over(&self.new, p, self.out).is_none_or(|h| h.abs() > 0.03) {
            return None;
        }
        let q = cc::apply(&self.back, p);
        let on = over(&self.old, q, self.was).map_or(q, |h| std::array::from_fn(|k| q[k] - h * self.was[k]));
        Some((on, std::array::from_fn(|r| (0..3).map(|c| self.back[c][r] * n[c]).sum())))
    }
}

/// What a whole new body needs for the rain.
#[derive(Default)]
pub(super) struct Rain {
    pub(super) cabin: Option<Cabin>,
    pub(super) wipers: Option<Wipers>,
    /// the game car has wipers that don't go on the new windscreen
    pub(super) still: bool,
    /// the new body's parts that change, without its own wipers
    pub(super) parts: Sources,
}

/// Whether a part is the model's own wipers (`car_convert::WIPERS`): they can't move, and go when the game car's come along.
/// By the name inside the file: in a saved mod the files have numbers.
fn own_wipers(a: &Add, sources: &Sources) -> bool {
    let of = &sources[&(a.from.clone(), a.from_bones.clone())];
    a.whole && !of.is_empty() && of.iter().all(|p| p.name.split('|').any(|n| n.trim() == cc::WIPERS))
}

/// The loose bits of the new body, each its points on the car, that are its own wipers by their shape: narrow, on the outside of the
/// windscreen, or beside one that is and no larger. For cars whose files don't name them, and those converted before they were a part.
fn wipers_by_shape(bits: &[Vec<[f32; 3]>], w: &Wipers) -> Vec<bool> {
    let up = [0.0, -w.out[2], w.out[1]];
    let edge = |of: &[[f32; 3]]| of.iter().fold(([f32::MAX; 3], [f32::MIN; 3]), |(lo, hi), p| (std::array::from_fn(|k| lo[k].min(p[k])), std::array::from_fn(|k| hi[k].max(p[k]))));
    let boxes: Vec<([f32; 3], [f32; 3])> = bits.iter().map(|b| edge(b)).collect();
    let long = |b: &([f32; 3], [f32; 3])| { let d = sub(b.1, b.0); ms::dot(d, d).sqrt() };
    let near = |a: &([f32; 3], [f32; 3]), b: &([f32; 3], [f32; 3]), by: f32| (0..3).all(|k| a.0[k] < b.1[k] + by && b.0[k] < a.1[k] + by);
    // how high each point over the glass is, of those that are over it
    let highs: Vec<Vec<f32>> = bits.par_iter().zip(&boxes).map(|(b, e)| if long(e) < 0.8 && near(e, &w.edge, 0.15) { b.iter().filter_map(|p| over(&w.new, *p, w.out)).collect() } else { Vec::new() }).collect();
    let on_it = |i: usize| highs[i].iter().all(|h| (-0.012..0.09).contains(h));
    let low = |i: usize| {
        let at = |p: [f32; 3]| ms::dot(p, up);
        let glass = edge(&w.new.tris.iter().flatten().map(|p| [at(*p), 0.0, 0.0]).collect::<Vec<_>>());
        bits[i].iter().map(|p| at(*p)).fold(f32::MAX, f32::min) < (glass.0[0] + glass.1[0]) / 2.0
    };
    let mut mine: Vec<bool> = (0..bits.len())
        .map(|i| {
            let h = &highs[i];
            10 * h.len() > 7 * bits[i].len() && long(&boxes[i]) > 0.2 && on_it(i) && low(i) && h.iter().sum::<f32>() / h.len() as f32 > 0.004
        })
        .collect();
    for _ in 0..4 {
        let more: Vec<usize> = (0..bits.len())
            .filter(|&i| !mine[i] && !highs[i].is_empty() && on_it(i) && low(i) && (0..bits.len()).any(|o| mine[o] && near(&boxes[i], &boxes[o], 0.004)))
            .collect();
        if more.is_empty() {
            break;
        }
        more.into_iter().for_each(|i| mine[i] = true);
    }
    mine
}

/// The new body's parts without its own wipers (`wipers_by_shape`): those that change.
fn without_wipers(m: &ModelPlan, sources: &Sources, w: &Wipers) -> Result<Sources> {
    let (mut bits, mut whose) = (Vec::new(), Vec::new());
    for a in m.edits.iter().flat_map(|e| &e.add).filter(|a| a.whole && a.bone.as_deref().is_none_or(|b| !b.starts_with("steer"))) {
        // paint, glass and lamps are no wipers
        if a.look.as_deref().is_some_and(|l| matches!(l, LIVERY | "#00") || l.starts_with("wind") || l.starts_with("lamp")) {
            continue;
        }
        let (key, t) = ((a.from.clone(), a.from_bones.clone()), to_model(&matrix(&a.matrix)?));
        for (n, p) in sources[&key].iter().enumerate() {
            for of in cc::islands(&p.pos, &p.idx) {
                bits.push(of.iter().flat_map(|&i| &p.idx[3 * i..3 * i + 3]).map(|&v| cc::apply(&t, p.pos[v as usize])).collect());
                whose.push((key.clone(), n, of));
            }
        }
    }
    let mut gone: HashMap<(String, Vec<String>), HashSet<(usize, usize)>> = HashMap::new();
    for ((key, n, of), _) in whose.into_iter().zip(wipers_by_shape(&bits, w)).filter(|x| x.1) {
        gone.entry(key).or_default().extend(of.into_iter().map(|i| (n, i)));
    }
    Ok(gone
        .into_iter()
        .map(|(key, gone)| {
            let mut list = sources[&key].clone();
            for (n, p) in list.iter_mut().enumerate() {
                p.idx = p.idx.chunks_exact(3).enumerate().filter(|(i, _)| !gone.contains(&(n, *i))).flat_map(|t| t.1).copied().collect();
            }
            (key, list)
        })
        .collect())
}

/// The plan of a vehicle with a whole new body, with its rain: its wipers stay on and go to the new windscreen. `down` and `ahead`: how
/// far the seats go. None: it has no whole new body.
pub(super) fn plan(m: &ModelPlan, sources: &Sources, x: &Model, down: f32, ahead: f32) -> Result<Option<(ModelPlan, Rain)>> {
    let adds = || m.edits.iter().flat_map(|e| &e.add).filter(|a| a.whole);
    if adds().next().is_none() {
        return Ok(None);
    }
    let mut seats: Vec<(bool, [f32; 3])> = (0..x.bones.len()).filter(|&i| is_seat(&x.bones[i].name)).map(|i| {
        let (b, front) = (&x.bones[i], x.bones[i].name.to_ascii_lowercase().ends_with("_f"));
        (!front, [b.world[3][0], b.world[3][1] + if front { ahead } else { 0.0 }, b.world[3][2] - down])
    }).collect();
    seats.sort_by_key(|s| s.0);
    let seats: Vec<[f32; 3]> = seats.into_iter().map(|s| s.1).collect();
    let Some(&seat) = seats.first() else { return Ok(None) };

    let (mut body, mut windows, mut rest) = (Surface::default(), Vec::new(), Vec::new());
    for a in adds() {
        let t = to_model(&matrix(&a.matrix)?);
        let (nm, det) = cc::normal_matrix(&t);
        if det.abs() < 1e-18 {
            continue;
        }
        let glass = a.look.as_deref().is_some_and(|l| l.starts_with("wind"));
        for p in &sources[&(a.from.clone(), a.from_bones.clone())] {
            let from = body.pos.len() as u32;
            body.pos.extend(p.pos.iter().map(|&v| cc::apply(&t, v)));
            body.nrm.extend((0..p.pos.len()).map(|v| p.nrm.get(v).map_or([0.0; 3], |&n| ms::unit(std::array::from_fn(|r| ms::dot(nm[r], n))))));
            for t in p.idx.chunks_exact(3) {
                let t = if det < 0.0 { [t[0], t[2], t[1]] } else { [t[0], t[1], t[2]] }.map(|i| i + from);
                let at = t.map(|v| body.pos[v as usize]);
                if glass {
                    windows.push(at);
                } else {
                    body.tris.push(t);
                    if !own_wipers(a, sources) {
                        rest.push(at);
                    }
                }
            }
        }
    }
    body.index();
    let all = Rays::of(body.tris.iter().map(|t| t.map(|v| body.pos[v as usize])).chain(windows.iter().copied()).collect());
    let cabin = Cabin::of(body, &all, &seats);

    let gone = |n: &str| m.edits.iter().any(|e| e.remove && e.bones.iter().any(|b| b.eq_ignore_ascii_case(n)));
    let wipers = if gone("windscreen") {
        let meshes = x.level(0).into_iter().filter(|g| BODY.contains(&g.1) || g.1 == GLASS).map(|(g, s)| Ok((s, x.mesh(g)?))).collect::<Result<Vec<_>>>()?;
        Wipers::of(x, &meshes, &windows, &Rays::of(rest), seat).filter(|w| w.moves.iter().flat_map(|w| &w.0).any(|b| gone(b)))
    } else {
        None
    };
    let still = wipers.is_none() && x.bones.iter().any(|b| b.name.to_ascii_lowercase().starts_with("wiper_blade") && gone(&b.name));
    let mut own = m.clone();
    if let Some(w) = &wipers {
        let mine = |b: &String| w.moves.iter().flat_map(|w| &w.0).any(|o| o.eq_ignore_ascii_case(b));
        for e in &mut own.edits {
            e.add.retain(|a| !own_wipers(a, sources));
            if e.remove && !e.bones.is_empty() {
                e.bones.retain(|b| !mine(b));
                // no bones left would be all of them
                e.remove = !e.bones.is_empty();
            }
        }
        own.edits.retain(|e| e.remove || e.matrix.is_some() || !e.add.is_empty());
        for (bones, to) in &w.moves {
            let matrix = Some(flat(&to_app(to)));
            own.lights.push(LightMove { bone: bones[0].clone(), matrix: matrix.clone(), off: false, size: None });
            own.edits.push(Edit { bones: bones.clone(), matrix, ..Default::default() });
        }
    }
    let parts = wipers.as_ref().map_or_else(|| Ok(Sources::new()), |w| without_wipers(&own, sources, w))?;
    Ok(Some((own, Rain { cabin, wipers, still, parts })))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn quad(a: [f32; 3], b: [f32; 3], c: [f32; 3], d: [f32; 3]) -> Vec<[[f32; 3]; 3]> {
        vec![[a, b, c], [a, c, d]]
    }

    /// A closed box from `lo` to `hi` that faces in, or out.
    fn shell(lo: [f32; 3], hi: [f32; 3], inwards: bool, s: &mut Surface) {
        for k in 0..3 {
            for high in [false, true] {
                let (u, v) = ((k + 1) % 3, (k + 2) % 3);
                let at = |a: bool, b: bool| {
                    let mut p = [0.0; 3];
                    (p[k], p[u], p[v]) = (if high { hi[k] } else { lo[k] }, if a { hi[u] } else { lo[u] }, if b { hi[v] } else { lo[v] });
                    p
                };
                let from = s.pos.len() as u32;
                s.pos.extend([at(false, false), at(true, false), at(true, true), at(false, true)]);
                let mut n = [0.0; 3];
                n[k] = if high != inwards { 1.0 } else { -1.0 };
                s.nrm.extend([n; 4]);
                s.tris.extend([[from, from + 1, from + 2], [from, from + 2, from + 3]]);
            }
        }
    }

    #[test]
    fn rays_meet_the_nearest() {
        let tris: Vec<_> = (0..40).flat_map(|i| { let y = 1.0 + i as f32; quad([-1.0, y, -1.0], [1.0, y, -1.0], [1.0, y, 1.0], [-1.0, y, 1.0]) }).collect();
        let r = Rays::of(tris);
        assert!((r.cast([0.2, 0.0, 0.1], [0.0, 1.0, 0.0], 0.0, 100.0, false).unwrap() - 1.0).abs() < 1e-5);
        assert!((r.cast([0.2, 5.5, 0.1], [0.0, 1.0, 0.0], 0.0, 100.0, false).unwrap() - 0.5).abs() < 1e-5);
        assert!(r.cast([3.0, 0.0, 0.0], [0.0, 1.0, 0.0], 0.0, 100.0, false).is_none());
        assert!(r.clear([0.0, 1.2, 0.0], [0.0, 1.8, 0.0]) && !r.clear([0.0, 1.2, 0.0], [0.0, 2.2, 0.0]));
        assert!(Rays::of(Vec::new()).clear([0.0; 3], [1.0; 3]));
    }

    #[test]
    fn the_cabin_is_what_the_seats_see() {
        let mut s = Surface::default();
        shell([-0.7, -1.0, 0.0], [0.7, 1.0, 1.2], true, &mut s);
        shell([-0.8, -1.1, -0.1], [0.8, 1.1, 1.3], false, &mut s);
        s.index();
        let rays = Rays::of(s.tris.iter().map(|t| t.map(|v| s.pos[v as usize])).collect());
        let c = Cabin::of(s, &rays, &[[-0.35, 0.0, 0.3], [0.35, 0.0, 0.3]]).unwrap();
        assert!(c.at([0.1, 0.2, 1.2], [0.0, 0.0, -1.0]), "the ceiling");
        assert!(!c.at([0.1, 0.2, 1.3], [0.0, 0.0, 1.0]), "the roof");
        assert!(c.at([-0.7, 0.2, 0.6], [1.0, 0.0, 0.0]) && !c.at([-0.8, 0.2, 0.6], [-1.0, 0.0, 0.0]), "a door");
        // without a roof nothing is shut in
        let mut s = Surface::default();
        shell([-0.7, -1.0, 0.0], [0.7, 1.0, 1.2], true, &mut s);
        s.tris.retain(|t| !t.iter().all(|&v| s.pos[v as usize][2] > 1.0));
        s.index();
        let rays = Rays::of(s.tris.iter().map(|t| t.map(|v| s.pos[v as usize])).collect());
        assert!(Cabin::of(s, &rays, &[[-0.35, 0.0, 0.8]]).is_none());
    }

    #[test]
    fn a_windscreen_is_found_among_the_windows() {
        let front = quad([-0.6, 0.4, 0.7], [0.6, 0.4, 0.7], [0.7, 1.0, 0.2], [-0.7, 1.0, 0.2]);
        let inner = front.iter().map(|t| [t[0], t[2], t[1]]);
        let side = quad([0.8, 0.5, 0.2], [0.8, -0.5, 0.2], [0.7, -0.5, 0.7], [0.7, 0.5, 0.7]);
        let rear = quad([0.7, -1.5, 0.2], [-0.7, -1.5, 0.2], [-0.6, -1.0, 0.7], [0.6, -1.0, 0.7]);
        let all: Vec<_> = inner.chain(side).chain(rear).chain(front.iter().copied()).collect();
        let (mine, out, low) = windscreen(&all).unwrap();
        assert_eq!(mine.len(), 2);
        assert!((ms::dot(out, ms::unit([0.0, 0.5, 0.6])) - 1.0).abs() < 1e-4, "{out:?}");
        assert!((low[1] - 1.0).abs() < 1e-5 && (low[2] - 0.2).abs() < 1e-5);
        assert!(windscreen(&all[..6]).is_none());
    }

    #[test]
    fn a_models_own_wipers_are_told_by_their_name() {
        let piece = |name: &str| Piece { pos: Vec::new(), nrm: Vec::new(), uv: None, idx: Vec::new(), shader: None, colours: None, name: name.into(), picture: None, more: None };
        let sources: Sources = [("0004.glb", "plastic |  | plastic | plastic"), ("0005.glb", "wipers |  | wipers | wipers")].map(|(f, n)| ((f.to_owned(), Vec::new()), vec![piece(n)])).into();
        let add = |from: &str| Add { from: from.into(), whole: true, ..Default::default() };
        assert!(!own_wipers(&add("0004.glb"), &sources) && own_wipers(&add("0005.glb"), &sources));
    }

    #[test]
    fn a_models_own_wipers_are_told_by_their_shape() {
        let glass = quad([-0.6, 0.4, 0.7], [0.6, 0.4, 0.7], [0.7, 1.0, 0.2], [-0.7, 1.0, 0.2]);
        let (mine, out, _) = windscreen(&glass).unwrap();
        let edge = ([-0.7, 0.4, 0.2], [0.7, 1.0, 0.7]);
        let w = Wipers { moves: Vec::new(), to: cc::IDENTITY, back: cc::IDENTITY, old: Rays::of(mine.clone()), new: Rays::of(mine), edge, out, was: out };
        // a strip across the glass at `y`, `high` over it, from x to x
        let strip = |y: f32, high: f32, x: (f32, f32)| -> Vec<[f32; 3]> {
            (0..=20).map(|i| x.0 + (x.1 - x.0) * i as f32 / 20.0).map(|x| { let z = 0.7 - (y - 0.4) * 5.0 / 6.0; [x, y + high * out[1], z + high * out[2]] }).collect()
        };
        let bits = [
            strip(0.95, 0.015, (-0.5, 0.0)),  // a blade
            strip(0.952, 0.015, (-0.002, 0.1)), // its arm's end
            strip(0.95, -0.05, (-0.5, 0.0)),  // the dashboard
            strip(0.99, 0.01, (-0.69, 0.69)), // the trim along the edge
            strip(0.45, 0.01, (-0.3, 0.3)),   // a strip at the top
        ];
        assert_eq!(wipers_by_shape(&bits, &w), [true, true, false, false, false]);
    }

    #[test]
    fn turns_about_a_point() {
        let t = turned([0.0, 0.0, 2.0], std::f32::consts::FRAC_PI_2, [1.0, 0.0, 0.0]);
        let p = cc::apply(&t, [2.0, 0.0, 5.0]);
        assert!((p[0] - 1.0).abs() < 1e-6 && (p[1] - 1.0).abs() < 1e-6 && (p[2] - 5.0).abs() < 1e-6, "{p:?}");
    }

    /// The game's own cars: whether what the seats see is what the game has as cabin, and each car's wipers on the windscreen of another
    /// (VCS_GAME). Only looks.
    #[test]
    #[ignore = "needs the game"]
    fn on_the_games_cars() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, None).unwrap();
        let list = crate::vehicle::list(&reader, &game).unwrap();
        let cars: Vec<(String, Model, Vec<(u32, Mesh)>)> = list.into_par_iter().filter_map(|v| v.high).filter_map(|entry| {
            let x = Model::open(&reader, &game, &entry).ok()?;
            let meshes: Vec<(u32, Mesh)> = x.level(0).into_iter().filter(|g| BODY.contains(&g.1) || g.1 == GLASS).filter_map(|(g, s)| Some((s, x.mesh(g).ok()?))).filter(|m| m.1.follows.is_none()).collect();
            let wipes = x.bones.iter().any(|b| b.name == "wiper_arm_lf_parent") && x.bones.iter().any(|b| b.name.starts_with("seat_dside_f"));
            wipes.then(|| (entry.rsplit('/').next().unwrap().to_owned(), x, meshes))
        }).collect();
        let glass = |c: &(String, Model, Vec<(u32, Mesh)>)| c.2.iter().filter(|m| m.0 == GLASS).flat_map(|(_, m)| m.idx.chunks_exact(3).map(|t| [0, 1, 2].map(|k| m.pos[t[k] as usize]))).collect::<Vec<_>>();
        let seat = |x: &Model, side: &str| x.bones.iter().find(|b| b.name.starts_with(side)).map(|b| [b.world[3][0], b.world[3][1], b.world[3][2]]);
        println!("{} cars", cars.len());
        let told: Vec<String> = cars.par_iter().enumerate().map(|(i, c)| {
            let (mut s, mut game_says) = (Surface::default(), Vec::new());
            for (_, m) in c.2.iter().filter(|m| m.0 != GLASS) {
                let from = s.pos.len() as u32;
                s.pos.extend(&m.pos);
                s.nrm.extend((0..m.pos.len()).map(|v| m.normal(v).unwrap_or([0.0; 3])));
                for t in m.idx.chunks_exact(3) {
                    s.tris.push([t[0] + from, t[1] + from, t[2] + from]);
                    game_says.push(m.uv_at(t[0] as usize, 29).is_some_and(|u| u[0] < 0.0));
                }
            }
            s.index();
            let area: Vec<f32> = s.tris.iter().map(|t| { let n = across(&s.pos, t); ms::dot(n, n).sqrt() / 2.0 }).collect();
            let rays = Rays::of(s.tris.iter().map(|t| t.map(|v| s.pos[v as usize])).chain(glass(c)).collect());
            let seats: Vec<_> = ["seat_dside_f", "seat_pside_f", "seat_dside_r", "seat_pside_r"].iter().filter_map(|n| seat(&c.1, n)).collect();
            let cabin = Cabin::of(s, &rays, &seats).map(|k| {
                let sum = |want: bool| k.0.1.iter().zip(&game_says).zip(&area).filter(|((seen, says), _)| **seen && **says == want).map(|x| x.1).sum::<f32>();
                (sum(true), sum(false))
            });
            let fit = |other: usize| {
                let g = glass(&cars[other]);
                Wipers::of(&c.1, &c.2, &g, &Rays::of(Vec::new()), seat(&c.1, "seat_dside_f").unwrap()).map(|w| {
                    let was: [f32; 3] = [w.to[3][0], w.to[3][1], w.to[3][2]];
                    (w.moves.len(), ms::dot(was, was).sqrt())
                })
            };
            let others: Vec<String> = [11, 37, 71, 90, 113].iter().map(|n| (i + n) % cars.len()).map(|o| fit(o).map_or(format!("NONE({})", cars[o].0), |w| w.0.to_string())).collect();
            format!("{:28} cabin {:?} own {:.3?} others {others:?}", c.0, cabin.map(|c| format!("{:.2} m2 right, {:.2} wrong", c.0, c.1)), fit(i))
        }).collect();
        told.iter().for_each(|t| println!("{t}"));
    }

    /// How the game's own cars lay out and list what the seats see: by finish, UV set 29's range, the lists of meshes and the other
    /// streams that tell surfaces apart (VCS_GAME, VCS_CARS: names with commas). Only looks.
    #[test]
    #[ignore = "needs the game"]
    fn what_tells_a_cabin() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, None).unwrap();
        let want = std::env::var("VCS_CARS").unwrap();
        for entry in crate::vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| want.split(',').any(|w| w == v.name)).filter_map(|v| v.high) {
            let from = std::env::var("VCS_FROM").ok().map(PathBuf::from);
            let x = Model::open_from(&reader, &game, &entry, from.as_deref()).unwrap().0;
            let sides = super::super::sides(&x, 0);
            let lists: Vec<usize> = x.l.models.iter().filter(|(l, m)| *l == 0 && m.drawable == 0).map(|(_, m)| m.geoms.len()).collect();
            let meshes: Vec<(usize, u32, Mesh)> = x.level(0).into_iter().filter(|g| BODY.contains(&g.1) || g.1 == GLASS).filter_map(|(g, s)| Some((g, s, x.mesh(g).ok()?))).filter(|m| m.2.follows.is_none()).collect();
            let mut s = Surface::default();
            let (mut whose, mut glass) = (Vec::new(), Vec::new());
            for (k, (_, shader, m)) in meshes.iter().enumerate() {
                let from = s.pos.len() as u32;
                s.pos.extend(&m.pos);
                s.nrm.extend((0..m.pos.len()).map(|v| m.normal(v).unwrap_or([0.0; 3])));
                for t in m.idx.chunks_exact(3) {
                    if *shader == GLASS {
                        glass.push([0, 1, 2].map(|k| m.pos[t[k] as usize]));
                    } else {
                        s.tris.push([t[0] + from, t[1] + from, t[2] + from]);
                        whose.push((k, t[0] as usize));
                    }
                }
            }
            s.index();
            let area: Vec<f32> = s.tris.iter().map(|t| { let n = across(&s.pos, t); ms::dot(n, n).sqrt() / 2.0 }).collect();
            let rays = Rays::of(s.tris.iter().map(|t| t.map(|v| s.pos[v as usize])).chain(glass).collect());
            let seats: Vec<_> = ["seat_dside_f", "seat_pside_f"].iter().filter_map(|n| x.bones.iter().find(|b| b.name.starts_with(n)).map(|b| [b.world[3][0], b.world[3][1], b.world[3][2]])).collect();
            let Some(c) = Cabin::of(s, &rays, &seats) else { println!("{entry}: no cabin"); continue };
            println!("{entry} lists {lists:?}");
            // the first byte of stream 25 over: what the seats see, what looks up under the open sky, the outside's sides, its underside
            let mut told: [[f32; 5]; 4] = Default::default();
            for i in 0..whose.len() {
                let (k, v) = whose[i];
                let (g, _, m) = &meshes[k];
                let (Some(st), n) = (m.stream(25), c.0.0.about[i].2) else { continue };
                let row = match (c.0.1[i], sides.get(g)) {
                    (true, _) => 0,
                    (_, Some(false)) => {
                        let at = c.0.0.about[i].0;
                        let open = rays.cast(std::array::from_fn(|k| at[k] + 0.003 * n[k]), [0.0, 0.0, 1.0], 0.0, 6.0, true).is_none();
                        if n[2] > 0.5 && open { 1 } else if n[2].abs() < 0.4 { 2 } else if n[2] < -0.6 { 3 } else { continue }
                    }
                    _ => continue,
                };
                let b = st.data[4 * v];
                told[row][match b { 0 => 0, 1..32 => 1, 32..96 => 2, 96..192 => 3, _ => 4 }] += area[i];
            }
            for (n, t) in ["seats", "sky", "sides", "under"].iter().zip(&told) {
                println!("   BYTE {n:6} 0, to 31, to 95, to 191, more: {:.0?} %", t.map(|a| 100.0 * a / t.iter().sum::<f32>().max(1e-6)));
            }
            for (what, is) in [("seen", true), ("sky ", false)] {
                let of: Vec<usize> = (0..whose.len()).filter(|&i| c.0.1[i] == is && (is || c.0.0.about[i].2[2] > 0.6 && sides.get(&meshes[whose[i].0].0) == Some(&false))).collect();
                for slot in [24, 25, 33] {
                    let mut count: BTreeMap<Vec<u8>, f32> = BTreeMap::new();
                    let (mut mean, mut all) = (vec![0.0f32; 16], 0.0);
                    for &i in &of {
                        let (k, v) = whose[i];
                        let Some(st) = meshes[k].2.stream(slot) else { continue };
                        let b = &st.data[st.size * v..st.size * (v + 1)];
                        b.iter().enumerate().for_each(|(j, &b)| mean[j] += b as f32 * area[i]);
                        all += area[i];
                        *count.entry(b.to_vec()).or_default() += area[i];
                    }
                    let mut top: Vec<_> = count.into_iter().collect();
                    top.sort_by(|a, b| b.1.total_cmp(&a.1));
                    println!("   {what} stream {slot} mean {:.0?} most {:?}", mean.iter().take(top.first().map_or(0, |t| t.0.len())).map(|m| m / all).collect::<Vec<_>>(), top.iter().take(4).map(|t| (&t.0, (100.0 * t.1 / all) as i32)).collect::<Vec<_>>());
                }
            }
            for seen in [true, false] {
                let mut sum: BTreeMap<String, f32> = BTreeMap::new();
                for (i, &(k, v)) in whose.iter().enumerate().filter(|(i, _)| c.0.1[*i] == seen) {
                    let (g, shader, m) = &meshes[k];
                    let u = m.uv_at(v, 29).map(|u| u[0].floor() as i32);
                    *sum.entry(format!("list {:?} shader {shader:08x} u29 {u:?} streams {:?}", sides.get(g).map(|s| if *s { "in" } else { "out" }), m.streams.iter().map(|s| s.slot).collect::<Vec<_>>())).or_default() += area[i];
                }
                let mut sum: Vec<_> = sum.into_iter().collect();
                sum.sort_by(|a, b| b.1.total_cmp(&a.1));
                sum.iter().take(7).for_each(|s| println!("   {} {:6.2} m2 {}", if seen { "SEEN" } else { "rest" }, s.1, s.0));
            }
        }
    }
}
