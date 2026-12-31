//! Pictures of one's own on a part: a head unit's screen, a badge, a dashboard's print.
//!
//! What the game's own cars do (429 models of its 143 cars, read 2027-01-01): a lit head unit is a few triangles on the bone `interior`, drawn
//! by the instruments' shader 5a693bbe with one picture as its colour (C8E8C282) and as its glow (8E0D63EE), emissiveMultiplier 1; a label is
//! drawn by the stickers' 412da645. Each picture has a material and a mesh of its own, in the last of a level's three lists, the cabin's (all
//! 320 lit ones of the near models).
//!
//! So a part with the look `picture` or `screen` gets a new mesh at the end of its list, its records copied from a mesh of the car, and a new
//! material copied from one of the game's cars with its own texture in it. The game has two tables that count a model's meshes beside
//! the list itself, both under the drawable's +0xB0 (`Streaming`); without a line there it would read past their end. What
//! those lines are was learnt from Vehicle Forge Studio (`streaming_rows`) and agrees with all of the game's cars.

use super::*;

/// The look of a part drawn with its own picture, by its UVs; and of one that shines with it as well.
pub(super) const PICTURE: &str = "picture";
pub(super) const SCREEN: &str = "screen";

/// The name of the material that a part's own picture is on, in the file of the part (`lay`).
pub(super) const MATERIAL: &str = "VICS picture";

pub(super) fn is(look: Option<&str>) -> bool {
    matches!(look, Some(PICTURE | SCREEN))
}

const INSTRUMENTS: u32 = 0x5a69_3bbe;
const COLOUR: &str = "c8e8c282";
const GLOW: &str = "8e0d63ee";
const BUMP: &str = "1e77bf4c";
/// The two sheets laid over the picture; the lit screens of all the cars have the one that shows nothing.
const OVER: [&str; 2] = ["7485dafb", "cc155f4b"];
const NOTHING_OVER: u64 = 0xc949_0fac_736f_fb5a;
const FLAT: u64 = 0xad54_f974_b44d_d962;
const EMISSIVE_MULTIPLIER: &str = "5eebed48";
/// Models of the game to copy a material from: one with a plain picture that hides what is behind it, one with the three other kinds.
const SOLID: &str = "gauntlet5_hi";
const OTHERS: &str = "animus_hi";

/// How a picture is drawn: whether it shines, and whether it is clear in places.
#[derive(Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord, Debug)]
pub(super) struct Kind {
    pub lit: bool,
    pub clear: bool,
}

/// A picture in the mod: its key in the texture stores, and how it is drawn.
#[derive(Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord, Debug)]
pub(super) struct Print {
    pub key: u64,
    pub kind: Kind,
}

/// The pictures of a plan's parts, by the bytes of their files and whether they shine.
#[derive(Default)]
pub(super) struct Prints(HashMap<(cc::Picture, bool), Print>);

impl Prints {
    pub(super) fn of(&self, picture: &cc::Picture, lit: bool) -> Option<Print> {
        self.0.get(&(picture.clone(), lit)).copied()
    }
}

/// The largest side of a picture in the game: the size its own large sheets have.
const MOST: u32 = 2048;

/// The picture as the game gets it: square, a power of two across, no smaller than it was.
fn sized(img: image::RgbaImage) -> image::RgbaImage {
    let side = img.width().max(img.height()).next_power_of_two().clamp(256, MOST);
    if (img.width(), img.height()) == (side, side) { img } else { image::imageops::resize(&img, side, side, image::imageops::FilterType::Lanczos3) }
}

/// A key for a texture that no store has, from what is in it: the same picture is the same texture, however often it is built.
/// "VCS" is what the app's own begin with (`StoreTexture.cs`).
fn key_of(img: &image::RgbaImage) -> u64 {
    use sha2::Digest;
    let mut h = sha2::Sha256::new();
    h.update(img.width().to_le_bytes());
    h.update(img.as_raw());
    let h = h.finalize();
    0x5643_5300_0000_0000 | (u64::from_be_bytes(h[..8].try_into().unwrap()) >> 24)
}

/// Writes the pictures of the plan's parts into the mod, each into the store its key belongs to.
pub(super) fn prepare(plan: &Plan, sources: &Sources, out: &Path) -> Result<Prints> {
    let mut all = Prints::default();
    for a in plan.models.iter().flat_map(|m| &m.edits).flat_map(|e| &e.add).filter(|a| is(a.look.as_deref())) {
        for p in &sources[&(a.from.clone(), a.from_bones.clone())] {
            let Some(bytes) = &p.picture else { continue };
            let lit = a.look.as_deref() == Some(SCREEN);
            let at = (bytes.clone(), lit);
            if all.0.contains_key(&at) {
                continue;
            }
            let img = sized(image::load_from_memory(bytes).with_context(|| format!("reading the picture of {}", plain(&p.name)))?.to_rgba8());
            let key = key_of(&img);
            let file = out.join(format!("data/ttdb/vehicles/ttdb_vehicles_loose_{}_1.ttpf/{key:016x}.new.png", key & 1));
            std::fs::create_dir_all(file.parent().unwrap())?;
            let clear = img.pixels().any(|p| p[3] < 250);
            img.save(&file).with_context(|| format!("writing {}", file.display()))?;
            all.0.insert(at, Print { key, kind: Kind { lit, clear } });
        }
    }
    Ok(all)
}

/// What a level is to show with one picture, in one of its lists.
#[derive(Clone)]
pub(super) struct Shown {
    pub print: Print,
    /// which of the model's lists of meshes (`Layout::models`)
    list: usize,
    pos: Vec<[f32; 3]>,
    nrm: Vec<[f32; 3]>,
    uv: Vec<[f32; 2]>,
    bone: Vec<Option<u16>>,
    idx: Vec<u32>,
}

impl Level<'_> {
    /// The list of this level that what is on `bone` goes into: the outside's or the cabin's, where more of that bone is.
    fn list_of(&self, bone: Option<u16>) -> Result<usize> {
        let x = self.x;
        let lists: Vec<usize> = (0..x.l.models.len()).filter(|&i| x.l.models[i].0 == self.level && x.l.models[i].1.drawable == 0).collect();
        let [_, outside, inside] = lists[..] else { return lists.last().copied().context("a level without meshes") };
        let on = |list: usize, bone: u16| -> usize {
            x.l.models[list].1.geoms.iter().filter_map(|&g| x.mesh(g).ok()).map(|m| m.idx.chunks_exact(3).filter(|t| m.triangle_bone(t) == Some(bone)).count()).sum()
        };
        // a bone with nothing on it is told by the one it is on
        let mut at = bone;
        for _ in 0..x.bones.len() {
            let Some(b) = at else { break };
            let (o, i) = (on(outside, b), on(inside, b));
            if o + i > 0 {
                return Ok(if o > i { outside } else { inside });
            }
            at = x.bones[b as usize].parent.map(|p| p as u16);
        }
        Ok(inside)
    }

    /// Takes a part that is drawn with its own picture: `put` makes the meshes when the level is done.
    pub(super) fn picture(&mut self, e: &Edit, a: &Add, parts: &[Piece], budget: usize, total: usize, r: &mut EntryDone) -> Result<()> {
        let lit = a.look.as_deref() == Some(SCREEN);
        let bone = self.bone_for(a.bone.as_ref().or(e.bones.first()));
        let t = to_model(&matrix(&a.matrix)?);
        let (nm, det) = cc::normal_matrix(&t);
        ensure!(det.abs() > 1e-18, "a part can't be scaled to nothing");
        let list = self.list_of(bone)?;
        for p in parts {
            let (Some(picture), Some(uv)) = (&p.picture, &p.uv) else { bail!("{} has no picture, or no UVs to lay it by", plain(&p.name)) };
            let print = self.prints.of(picture, lit).context("a picture that wasn't read")?;
            let want = (budget * (p.idx.len() / 3) / total.max(1)).max(12);
            let k = self.shown.iter().position(|s| s.print == print && s.list == list).unwrap_or_else(|| {
                self.shown.push(Shown { print, list, pos: Vec::new(), nrm: Vec::new(), uv: Vec::new(), bone: Vec::new(), idx: Vec::new() });
                self.shown.len() - 1
            });
            let s = &mut self.shown[k];
            let (keep, idx) = lighten(p, want, ms::MAX_VERTICES - s.pos.len(), ms::MAX_TRIANGLES - s.idx.len() / 3);
            if idx.is_empty() {
                r.notes.push(format!("level {}: no room left for {}", self.level, plain(&p.name)));
                continue;
            }
            let nrm = kept_normals(p, &keep, &idx);
            // a UV set holds places up to 4: whole pictures further off are the same picture
            let step: [f32; 2] = std::array::from_fn(|k| {
                let (lo, hi) = keep.iter().map(|&v| uv[v][k]).fold((f32::MAX, f32::MIN), |s, c| (s.0.min(c), s.1.max(c)));
                if lo >= 0.0 && hi <= 1.0 { 0.0 } else { ((lo + hi) / 2.0).floor() }
            });
            let from = s.pos.len() as u32;
            for &v in &keep {
                s.pos.push(cc::apply(&t, p.pos[v]));
                s.nrm.push(ms::unit(std::array::from_fn(|r| ms::dot(nm[r], nrm[v]))));
                s.uv.push(std::array::from_fn(|k| uv[v][k] - step[k]));
                s.bone.push(bone);
            }
            for t in idx.chunks_exact(3) {
                let t = if det < 0.0 { [t[0], t[2], t[1]] } else { [t[0], t[1], t[2]] };
                s.idx.extend(t.map(|i| i + from));
            }
            r.added += idx.len() / 3;
            r.pictures += idx.len() / 3;
        }
        Ok(())
    }
}

// ---- into the model ----

fn u16_at(d: &[u8], o: usize) -> usize {
    d.get(o..o + 2).map_or(0, |b| u16::from_le_bytes([b[0], b[1]]) as usize)
}
fn ptr(d: &[u8], virt: usize, o: usize) -> Option<usize> {
    let p = u64::from_le_bytes(d.get(o..o + 8)?.try_into().ok()?);
    (0x5000_0000..0x5000_0000 + virt as u64).contains(&p).then(|| (p - 0x5000_0000) as usize)
}
fn virtual_at(o: usize) -> [u8; 8] {
    (0x5000_0000 + o as u64).to_le_bytes()
}

/// A drawable's table for streaming its textures (+0xB0, form 3 at +0xB8), five lists of (pointer, u16 count, u16 room): the first has four
/// numbers a mesh (square metres a square of each UV set covers); then ranges (u16 from, u16 to), of a level its lists, of a list its meshes,
/// of a mesh its boxes; and the boxes, 80 bytes each (least and most corner, and three axes).
struct Streaming {
    at: usize,
    density: Vec<[u8; 16]>,
    levels: Vec<[usize; 2]>,
    lists: Vec<[usize; 2]>,
    meshes: Vec<[usize; 2]>,
    boxes: Vec<[u8; 80]>,
}

impl Streaming {
    /// None: the drawable has no such table.
    fn read(d: &[u8], virt: usize, drawable: usize) -> Result<Option<Self>> {
        let Some(at) = ptr(d, virt, drawable + 0xB0) else { return Ok(None) };
        ensure!(d[drawable + 0xB8] == 3, "a streaming table of form {}", d[drawable + 0xB8]);
        let row = |k: usize, size: usize| -> Result<Vec<&[u8]>> {
            let n = u16_at(d, at + 16 * k + 8);
            let list = ptr(d, virt, at + 16 * k).context("a streaming table without a list")?;
            ensure!(list + n * size <= virt, "a streaming table past the virtual block");
            Ok(d[list..list + n * size].chunks_exact(size).collect())
        };
        let ranges = |k: usize| -> Result<Vec<[usize; 2]>> { Ok(row(k, 4)?.iter().map(|b| [u16_at(b, 0), u16_at(b, 2)]).collect()) };
        let numbers = row(0, 4)?;
        let t = Streaming {
            at,
            density: numbers.chunks_exact(4).map(|c| c.concat().try_into().unwrap()).collect(),
            levels: ranges(1)?,
            lists: ranges(2)?,
            meshes: ranges(3)?,
            boxes: row(4, 80)?.iter().map(|b| (*b).try_into().unwrap()).collect(),
        };
        // each list starts where the one before it ended, as in all of the game's cars
        let runs = |r: &[[usize; 2]], n: usize| r.iter().try_fold(0, |at, r| (r[0] == at && r[1] >= at).then_some(r[1])) == Some(n);
        ensure!(numbers.len() == 4 * t.meshes.len() && runs(&t.levels, t.lists.len()) && runs(&t.lists, t.meshes.len()) && runs(&t.meshes, t.boxes.len()), "a streaming table that doesn't add up");
        Ok(Some(t))
    }

    /// Puts one more mesh at the end of list `list` (counted over all levels).
    fn insert(&mut self, list: usize, density: [f32; 4], lo: [f32; 3], hi: [f32; 3]) {
        fn longer(r: &mut [[usize; 2]], k: usize) {
            r[k][1] += 1;
            r[k + 1..].iter_mut().for_each(|r| *r = r.map(|v| v + 1));
        }
        let mesh = self.lists[list][1];
        let bx = mesh.checked_sub(1).map_or(0, |m| self.meshes[m][1]);
        longer(&mut self.lists, list);
        self.meshes[mesh..].iter_mut().for_each(|r| *r = r.map(|v| v + 1));
        self.meshes.insert(mesh, [bx, bx + 1]);
        let bytes = |v: &[f32]| v.iter().flat_map(|v| v.to_le_bytes()).collect::<Vec<u8>>();
        self.density.insert(mesh, bytes(&density).try_into().unwrap());
        let b = [lo[0], lo[1], lo[2], 0.0, hi[0], hi[1], hi[2], 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0];
        self.boxes.insert(bx, bytes(&b).try_into().unwrap());
    }

    /// Its five lists as bytes, each with the count it has.
    fn rows(&self) -> [(Vec<u8>, usize); 5] {
        let ranges = |r: &[[usize; 2]]| (r.iter().flatten().flat_map(|&v| (v as u16).to_le_bytes()).collect::<Vec<u8>>(), r.len());
        [(self.density.concat(), 4 * self.density.len()), ranges(&self.levels), ranges(&self.lists), ranges(&self.meshes), (self.boxes.concat(), self.boxes.len())]
    }
}

/// The lists of meshes of drawable 0 in the order the streaming table has them.
fn lists_in_order(d: &[u8], virt: usize, drawable: usize) -> Vec<usize> {
    [0x50, 0x58, 0x60, 0x68].iter().filter_map(|l| ptr(d, virt, drawable + l)).flat_map(|l| (0..u16_at(d, l + 8)).filter_map(move |k| ptr(d, virt, ptr(d, virt, l)? + 8 * k))).collect()
}

/// A mesh of the model to copy the records of: it names a bone for each point (where the model has bones), has what the shaders read, and
/// is the smallest such; best one of the instruments' own.
fn pattern(x: &Model, most: u16) -> Option<usize> {
    let four = |m: &Mesh, slot: usize| m.stream(slot).is_some_and(|s| s.size == 4);
    let of = |g: usize| x.l.models.iter().filter(|(_, m)| m.drawable == 0).find_map(|(_, m)| m.geoms.iter().position(|&o| o == g).and_then(|k| x.shaders.first()?.get(m.shaders[k]).copied()));
    (0..x.l.buffers.len())
        .filter_map(|g| {
            let shader = of(g)?;
            let m = x.mesh(g).ok()?;
            let named = m.follows.is_none() && m.stream(20).is_some_and(|s| matches!(s.size, 1 | 2)) && holds(&m, Some(most));
            let rides = x.bones.is_empty() || named && m.stream(33).is_some_and(|s| s.size == 8);
            let fits = rides && [24, 25, 28, 29].iter().all(|&s| four(&m, s)) && m.normal(0).is_some();
            fits.then_some(((!(shader == INSTRUMENTS), m.pos.len()), g))
        })
        .min()
        .map(|f| f.1)
}

/// Puts a new mesh at the end of the list `list` (its place), drawn with `material`: the records of `like`, with `mesh`'s bounds. What is in it is still that one's.
/// Tells the place of its record.
fn insert(x: &mut Model, list: usize, like: usize, material: usize, lo: [f32; 3], hi: [f32; 3], density: f32) -> Result<usize> {
    let (d, virt) = (&x.d, x.virt);
    let drawable = *x.l.drawables.first().context("no drawable")?;
    let at = |o: usize| ptr(d, virt, o).context("a mesh of another form");
    let (count, geoms, materials, boxes, sets) = (u16_at(d, list + 0x36), at(list + 8)?, at(list + 0x20)?, at(list + 0x18)?, at(list + 0x28)?);
    ensure!(u16_at(d, list + 0x10) == count && count > 0 && count < 1000, "a list of meshes of another form");
    let mut table = Streaming::read(d, virt, drawable)?;
    if let Some(t) = &mut table {
        let order = lists_in_order(d, virt, drawable);
        ensure!(order.len() == t.lists.len(), "a streaming table of other lists");
        let k = order.iter().position(|&l| l == list).context("a list that is in no level")?;
        ensure!(t.lists[k][1] - t.lists[k][0] == count, "a streaming table of other meshes");
        t.insert(k, [density, density, 0.0, 0.0], lo, hi);
    }

    // its records, and its buffers' contents after all others
    let g = x.l.buffers[like].g;
    let (vb, object) = (at(g + 8)?, at(g + 0x40)?);
    let ml = at(object)?;
    let (decl, view, over) = (at(vb + 0x40)?, at(vb + 0x28)?, at(ml + 0x28)?);
    let size = |b: usize| u32::from_le_bytes(d[b + 8..b + 12].try_into().unwrap()) as usize * (u16_at(d, b + 0xC) & 0xFFF);
    let contents = |b: usize| -> Result<Vec<u8>> {
        let p = u64::from_le_bytes(d[b + 0x18..b + 0x20].try_into()?).checked_sub(0x6000_0000).context("a mesh without contents")? as usize + virt;
        Ok(d.get(p..p + size(b)).context("a mesh past the end")?.to_vec())
    };
    let (vertices, meshlets) = (contents(vb)?, contents(ml)?);
    ensure!(virt % 16 == 0, "a virtual block of another size");
    let mut new: Vec<u8> = Vec::new();
    let mut put = |bytes: &[u8]| -> usize {
        let o = virt + new.len();
        new.extend_from_slice(bytes);
        new.resize(new.len().next_multiple_of(16), 0);
        o
    };
    let copy = |o: usize, n: usize| d.get(o..o + n).filter(|_| o + n <= virt).map(<[u8]>::to_vec).context("a mesh of another form");
    let (g2, vb2, view2) = (put(&copy(g, 0x50)?), put(&copy(vb, 0x50)?), put(&copy(view, 0x20)?));
    let (decl2, object2, ml2, over2) = (put(&copy(decl, 0x140)?), put(&copy(object, 0x10)?), put(&copy(ml, 0x50)?), put(&copy(over, 0x20)?));
    // the list's own tables, one longer each
    let geoms2 = put(&[copy(geoms, 8 * count)?, virtual_at(g2).to_vec()].concat());
    let materials2 = put(&[copy(materials, 2 * count)?, (material as u16).to_le_bytes().to_vec()].concat());
    // the whole list's box comes first, but one of a single mesh has only the one
    let had = copy(boxes, 32 * if count == 1 { 1 } else { count + 1 })?;
    let own: Vec<u8> = [lo[0], lo[1], lo[2], 0.0, hi[0], hi[1], hi[2], 0.0].iter().flat_map(|v| v.to_le_bytes()).collect();
    let boxes2 = put(&if count == 1 { [had.clone(), had, own].concat() } else { [had, own].concat() });
    let k = x.l.models.iter().find(|(_, m)| m.geoms.contains(&like)).and_then(|(_, m)| Some((ptr(d, virt, m.at + 0x28)?, m.geoms.iter().position(|&o| o == like)?))).context("a mesh of no list")?;
    let sets2 = put(&[copy(sets, 144 * count)?, copy(k.0 + 144 * k.1, 144)?].concat());
    let rows: Option<Vec<(usize, usize)>> = table.as_ref().map(|t| t.rows().iter().map(|(b, n)| (put(b), *n)).collect());
    let virt2 = virt + new.len();

    let mut d = std::mem::take(&mut x.d);
    d.splice(virt..virt, new);
    let mut link = |o: usize, to: usize| d[o..o + 8].copy_from_slice(&virtual_at(to));
    for (o, to) in [(g2 + 8, vb2), (g2 + 0x40, object2), (vb2 + 0x28, view2), (vb2 + 0x40, decl2), (object2, ml2), (ml2 + 0x28, over2), (list + 8, geoms2), (list + 0x20, materials2), (list + 0x18, boxes2), (list + 0x28, sets2)] {
        link(o, to);
    }
    for o in [0x10, 0x12, 0x36] {
        d[list + o..list + o + 2].copy_from_slice(&(count as u16 + 1).to_le_bytes());
    }
    if let (Some(t), Some(rows)) = (&table, rows) {
        for (k, (o, n)) in rows.into_iter().enumerate() {
            d[t.at + 16 * k..t.at + 16 * k + 8].copy_from_slice(&virtual_at(o));
            for r in [8, 10] {
                d[t.at + 16 * k + r..t.at + 16 * k + r + 2].copy_from_slice(&(n as u16).to_le_bytes());
            }
        }
    }
    for (b, bytes) in [(vb2, vertices), (ml2, meshlets)] {
        let start = (d.len() - virt2).next_multiple_of(16);
        d.resize(virt2 + start, 0);
        d.extend_from_slice(&bytes);
        d[b + 0x18..b + 0x20].copy_from_slice(&(0x6000_0000 + start as u64).to_le_bytes());
    }
    d.resize(virt2 + (d.len() - virt2).next_multiple_of(16), 0);
    // no two meshes of the game have the same number here
    let mark = u64::from_le_bytes(d[g2 + 0x30..g2 + 0x38].try_into()?) ^ (0x9E37_79B9_7F4A_7C15u64.wrapping_mul(g2 as u64 | 1));
    d[g2 + 0x30..g2 + 0x38].copy_from_slice(&mark.to_le_bytes());
    let drawables = x.l.drawables.clone();
    *x = Model::new(d, virt2)?;
    ensure!(x.l.drawables == drawables, "the new mesh reads as something else");
    Ok(g2)
}

/// The materials of the game that pictures are drawn with, read once for a build.
pub(super) struct Patterns(HashMap<Kind, (Model, usize)>);

impl Patterns {
    pub(super) fn read(reader: &Reader, game: &Path, prints: &Prints) -> Result<Self> {
        let mut all = HashMap::new();
        for kind in prints.0.values().map(|p| p.kind).collect::<BTreeSet<_>>() {
            let name = if kind.lit || kind.clear { OTHERS } else { SOLID };
            let car = name.trim_end_matches("_hi");
            let entry = vehicle::list(reader, game)?.into_iter().find(|v| v.name.eq_ignore_ascii_case(car)).and_then(|v| v.high).with_context(|| format!("the game has no {car} to take a picture's material from"))?;
            let x = Model::open(reader, game, &entry)?;
            let (shader, slots) = if kind.lit { (INSTRUMENTS, &[COLOUR, GLOW][..]) } else { (crate::livery::DECAL, &[COLOUR][..]) };
            let of = shaders(&x).iter().position(|s| s.name_hash == format!("{shader:08x}") && s.flags.get(1) == Some(&if kind.clear { 3 } else { 0 }) && slots.iter().all(|k| s.textures.iter().any(|t| t.param_hash == *k)));
            all.insert(kind, (x, of.with_context(|| format!("{car} has no material for a picture"))?));
        }
        Ok(Patterns(all))
    }
}

fn shaders(x: &Model) -> Vec<sixng_core::drawable::Shader> {
    sixng_core::drawable::find_shaders(&sixng_core::resource::Resource { sys: x.d[..x.virt].to_vec(), gfx: Vec::new(), gfx_base: 0 })
}

/// Copies the material for a picture into the model, with the picture in it. Tells its number, and the textures it uses.
fn material(x: &mut Model, patterns: &Patterns, print: Print) -> Result<(usize, Vec<u64>)> {
    let (from, i) = patterns.0.get(&print.kind).context("no material for the picture")?;
    let n = glow::graft(x, from, *i)?;
    let own = shaders(x).into_iter().nth(n).context("the picture's material didn't arrive")?;
    let record = own.record_off as usize;
    let slots = ptr(&x.d, x.virt, record + 0x10).context("a material without pictures")?;
    let mut uses = Vec::new();
    for t in &own.textures {
        let is = match t.param_hash.as_str() {
            COLOUR | GLOW => print.key,
            BUMP => FLAT,
            k if OVER.contains(&k) => NOTHING_OVER,
            _ => u64::from_str_radix(&t.hash64, 16)?,
        };
        let name = ptr(&x.d, x.virt, slots + 8 * t.param).and_then(|t| ptr(&x.d, x.virt, t + 0x30)).context("a picture without a name")?;
        x.d[name + 8..name + 16].copy_from_slice(&is.to_le_bytes());
        uses.push(is);
    }
    if print.kind.lit {
        // as bright as the game's own screens; the clear one is the needles', 30 times that
        let c = own.constants.iter().find(|c| c.hash == EMISSIVE_MULTIPLIER).context("a lit material that can't be set")?;
        let mut buffers: Vec<u8> = own.constants.iter().map(|c| c.buffer).collect();
        buffers.sort_unstable();
        buffers.dedup();
        let k = buffers.iter().position(|&b| b == c.buffer).unwrap();
        let o = ptr(&x.d, x.virt, record + 8).and_then(|b| ptr(&x.d, x.virt, b + 8 * k)).context("a material without values")? + c.offset;
        x.d[o..o + 4].copy_from_slice(&1f32.to_le_bytes());
    }
    Ok((n, uses))
}

/// Makes the meshes for what the levels show with pictures, into `meshes`, whose numbers change with it: `renumbered` tells the
/// new number of an old one. Tells the textures they use that the model didn't.
pub(super) fn put(x: &mut Model, patterns: &Patterns, shown: Vec<Shown>, meshes: &mut HashMap<usize, Mesh>, changed: &mut HashSet<usize>, notes: &mut Vec<String>) -> Result<(Vec<u64>, HashMap<usize, usize>)> {
    let had: BTreeSet<u64> = shaders(x).iter().flat_map(|s| &s.textures).filter_map(|t| u64::from_str_radix(&t.hash64, 16).ok()).collect();
    let before: Vec<usize> = x.l.buffers.iter().map(|b| b.g).collect();
    // the lists' places stay, their numbers needn't
    let lists: Vec<usize> = x.l.models.iter().map(|m| m.1.at).collect();
    let mut uses = BTreeSet::new();
    let mut new: Vec<(usize, Mesh)> = Vec::new();
    // one material does for each list; the game draws only the first mesh of a list that has it twice, and here a list has a picture once
    let mut materials: HashMap<Print, usize> = HashMap::new();
    for s in shown.into_iter().filter(|s| !s.idx.is_empty()) {
        let most = s.bone.iter().flatten().max().copied().unwrap_or(0);
        // one far model of the game's 429 (bison's) has none
        let Some(like) = pattern(x, most) else {
            notes.push("a picture was left out of one of the models: it has no mesh to make the picture's from".into());
            continue;
        };
        let (lo, hi) = cc::bbox(s.pos.iter()).unwrap();
        let of = match materials.get(&s.print) {
            Some(&m) => m,
            None => {
                let (m, of) = material(x, patterns, s.print)?;
                uses.extend(of);
                materials.insert(s.print, m);
                m
            }
        };
        let mut m = x.mesh(like)?;
        let whole = Piece { pos: s.pos.clone(), nrm: Vec::new(), uv: Some(s.uv.clone()), idx: s.idx.clone(), shader: None, colours: None, name: String::new(), picture: None, more: None };
        let g = insert(x, lists[s.list], like, of, lo, hi, picture_density(&[&whole]).unwrap_or(0.02))?;
        let first = m.pos.len();
        for (v, &p) in s.pos.iter().enumerate() {
            let at = m.push_copy(0, p) as usize;
            m.set_normal(at, s.nrm[v]);
            m.set_uv(at, s.uv[v], 28..=31);
            for st in m.streams.iter_mut().filter(|s| matches!(s.slot, 24 | 25) && s.size == 4) {
                st.data[4 * at..4 * at + 4].fill(255);
            }
            if let Some(b) = s.bone[v] {
                ensure!(m.tie(at, b), "bone {b} is past what the picture's mesh can name");
                m.bind(at, b);
            }
        }
        m.idx = s.idx.iter().map(|i| i + first as u32).collect();
        m.compact();
        let n = m.pos.len();
        m.remake_tangents(0..n);
        new.push((g, m));
    }
    let now: HashMap<usize, usize> = x.l.buffers.iter().enumerate().map(|(i, b)| (b.g, i)).collect();
    let to: HashMap<usize, usize> = before.iter().enumerate().filter_map(|(i, g)| Some((i, *now.get(g)?))).collect();
    ensure!(to.len() == before.len(), "a mesh went missing");
    *meshes = std::mem::take(meshes).into_iter().map(|(i, m)| (to[&i], m)).collect();
    *changed = std::mem::take(changed).into_iter().map(|i| to[&i]).collect();
    for (g, m) in new {
        let i = *now.get(&g).context("the picture's mesh didn't arrive")?;
        meshes.insert(i, m);
        changed.insert(i);
    }
    Ok((uses.difference(&had).copied().collect(), to))
}

// ---- a part with its picture, as a file ----

/// How a picture goes on a part.
pub struct Lay {
    /// flat across the part, from the side it faces, in place of by the part's own UVs
    pub flat: bool,
    /// quarter turns to the right
    pub turn: u8,
    pub mirror: bool,
    pub lit: bool,
    /// from the part's own place to the car, as the app has it: says which way is up on it
    pub matrix: Option<Vec<f32>>,
    /// how wide a panel is, in metres, that is made where there is no part
    pub width: f32,
}

/// Where a point of the picture's square lands with the picture turned and mirrored.
fn turned(uv: [f32; 2], turn: u8, mirror: bool) -> [f32; 2] {
    let [mut u, mut v] = uv;
    if mirror {
        u = 1.0 - u;
    }
    for _ in 0..turn % 4 {
        (u, v) = (v, 1.0 - u);
    }
    [u, v]
}

/// The way most of a part faces: of all its triangles' ways the one with the most area around it. A screen in its housing has as much
/// area behind as before; the one that looks back or up at who sits in the car is meant.
fn faces(parts: &[(Vec<[f32; 3]>, &[u32])]) -> [f32; 3] {
    let mut tris: Vec<([f32; 3], f32)> = Vec::new();
    for (pos, idx) in parts {
        for t in idx.chunks_exact(3) {
            let [a, b, c] = [t[0], t[1], t[2]].map(|i| pos[i as usize]);
            let side = |p: [f32; 3]| -> [f32; 3] { std::array::from_fn(|k| p[k] - a[k]) };
            let n = ms::cross(side(b), side(c));
            let l = ms::dot(n, n).sqrt();
            if l > 0.0 {
                tris.push((n.map(|x| x / l), l));
            }
        }
    }
    tris.sort_by(|a, b| b.1.total_cmp(&a.1));
    let all: f32 = tris.iter().map(|t| t.1).sum();
    let mut best = ([0.0, -1.0, 0.0], f32::MIN);
    for &(way, _) in tris.iter().take(64) {
        let near = tris.iter().filter(|t| ms::dot(t.0, way) > 0.9);
        let sum = near.fold([0f32; 3], |s, t| std::array::from_fn(|k| s[k] + t.0[k] * t.1));
        let mean = ms::unit(sum);
        let worth = ms::dot(sum, sum).sqrt() / all.max(1e-12) + 0.05 * (mean[2] - mean[1]);
        if worth > best.1 {
            best = (mean, worth);
        }
    }
    best.0
}

/// UVs that lay a picture flat over parts from the way they face, all of them in its square, upright on the car.
fn flat(parts: &[(Vec<[f32; 3]>, &[u32])]) -> Vec<Vec<[f32; 2]>> {
    let n = faces(parts);
    // up on the car; what lies flat has its upper edge toward the front, as it is seen from the seats
    let up = if n[2].abs() > 0.95 { [0.0, 1.0, 0.0] } else { [0.0, 0.0, 1.0] };
    let right = ms::unit(ms::cross(up, n));
    let up = ms::cross(n, right);
    let at = |p: &[f32; 3]| [ms::dot(*p, right), -ms::dot(*p, up)];
    let used = parts.iter().flat_map(|(pos, idx)| idx.iter().map(move |&i| at(&pos[i as usize])));
    let (lo, hi) = used.fold(([f32::MAX; 2], [f32::MIN; 2]), |s, p| (std::array::from_fn(|k| s.0[k].min(p[k])), std::array::from_fn(|k| s.1[k].max(p[k]))));
    parts.iter().map(|(pos, _)| pos.iter().map(|p| std::array::from_fn(|k| (at(p)[k] - lo[k]) / (hi[k] - lo[k]).max(1e-6))).collect()).collect()
}

/// A part of a file or of the game with a picture on it, or a flat panel in the picture's shape: a glTF that the app shows and `build` puts on
/// the car with the look `picture` or `screen`.
pub fn with_picture(reader: &Reader, game: &Path, from: Option<(&str, &[String])>, picture: &Path, how: &Lay) -> Result<(Vec<u8>, Value)> {
    let img = crate::picture_file::open_picture(&std::fs::read(picture).with_context(|| format!("{}", picture.display()))?)?;
    ensure!(img.width() > 0 && img.height() > 0, "the picture is empty");
    let (w, h) = (img.width() as f32, img.height() as f32);
    let parts = match from {
        Some((from, bones)) => source(reader, game, from, bones)?,
        None => {
            // as high or as wide as asked, whichever is more; it faces the back of the car, as a dashboard does
            let k = how.width / 2.0 / w.max(h);
            let (x, z) = (w * k, h * k);
            let pos = vec![[-x, 0.0, -z], [x, 0.0, -z], [x, 0.0, z], [-x, 0.0, z]];
            vec![Piece { name: "panel".into(), nrm: vec![[0.0, -1.0, 0.0]; 4], pos, uv: Some(vec![[0.0, 1.0], [1.0, 1.0], [1.0, 0.0], [0.0, 0.0]]), idx: vec![0, 1, 2, 0, 2, 3], shader: None, colours: None, picture: None, more: None }]
        }
    };
    let own = parts.iter().all(|p| p.uv.is_some());
    ensure!(how.flat || own, "the part has no UVs of its own: lay the picture flat across it");
    let to_car = to_model(&matrix(&how.matrix)?);
    let laid = if how.flat {
        // a mirrored part's triangles are the other way round on the car
        let back = cc::normal_matrix(&to_car).1 < 0.0;
        let idx: Vec<Vec<u32>> = parts.iter().map(|p| if back { p.idx.chunks_exact(3).flat_map(|t| [t[0], t[2], t[1]]).collect() } else { p.idx.clone() }).collect();
        flat(&parts.iter().zip(&idx).map(|(p, idx)| (p.pos.iter().map(|&v| cc::apply(&to_car, v)).collect(), &idx[..])).collect::<Vec<_>>())
    } else {
        parts.iter().map(|p| p.uv.clone().unwrap()).collect()
    };
    let img = sized(img);
    let clear = img.pixels().any(|p| p[3] < 250);
    // the outermost half pixel stays off the edge, where the game would mix in the other side of the picture
    let rim = 0.5 / img.width() as f32;
    let edge = how.flat || from.is_none();

    let mut png = Vec::new();
    img.write_to(&mut std::io::Cursor::new(&mut png), image::ImageFormat::Png)?;
    let mut out = Glb::default();
    let view = out.view(&png, None);
    out.doc["images"] = json!([{ "bufferView": view, "mimeType": "image/png" }]);
    out.doc["samplers"] = json!([{ "magFilter": 9729, "minFilter": 9987 }]);
    out.doc["textures"] = json!([{ "source": 0, "sampler": 0 }]);
    let mut m = json!({ "name": if how.lit { format!("{MATERIAL}, lit") } else { MATERIAL.to_owned() }, "doubleSided": true, "alphaMode": if clear { "BLEND" } else { "OPAQUE" },
        "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 }, "metallicFactor": 0.0, "roughnessFactor": 0.6 } });
    if how.lit {
        m["emissiveTexture"] = json!({ "index": 0 });
        m["emissiveFactor"] = json!([1.0, 1.0, 1.0]);
    }
    out.doc["materials"] = json!([m]);
    let mut prims = Vec::new();
    for (p, uv) in parts.iter().zip(&laid) {
        let uv: Vec<[f32; 2]> = uv.iter().map(|&uv| turned(uv, how.turn, how.mirror).map(|c| if edge { c.clamp(rim, 1.0 - rim) } else { c })).collect();
        let pos: Vec<_> = p.pos.iter().map(|&v| cc::to_gltf(v)).collect();
        let nrm: Vec<_> = p.nrm.iter().map(|&v| cc::to_gltf(v)).collect();
        prims.push(out.primitive(&pos, &nrm, Some(&uv), &p.idx, Some(0)));
    }
    out.mesh("part", prims);
    Ok((out.finish("VICS (a part with a picture)")?, json!({ "width": w, "height": h, "clear": clear, "ownUvs": own, "triangles": parts.iter().map(|p| p.idx.len() / 3).sum::<usize>() })))
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A square of the picture turned and mirrored: its upper left corner goes round to the right.
    #[test]
    fn a_picture_turns_to_the_right() {
        assert_eq!(turned([0.0, 0.0], 0, false), [0.0, 0.0]);
        assert_eq!(turned([0.0, 0.0], 0, true), [1.0, 0.0]);
        // what is now at the upper left was at the lower left
        assert_eq!(turned([0.0, 0.0], 1, false), [0.0, 1.0]);
        assert_eq!(turned([0.0, 0.0], 2, false), [1.0, 1.0]);
        assert_eq!(turned([0.3, 0.1], 4, false), [0.3, 0.1]);
    }

    /// A picture laid flat on what faces the seats is upright, and not mirrored, as seen from them.
    #[test]
    fn a_picture_lies_upright() {
        // seen from behind the car (y grows to the front, x to the right): left bottom, right bottom, right top, left top
        let pos = vec![[-1.0, 5.0, 0.0], [1.0, 5.0, 0.0], [1.0, 5.0, 1.0], [-1.0, 5.0, 1.0]];
        let uv = flat(&[(pos, &[0, 1, 2, 0, 2, 3])]);
        assert_eq!(uv[0], vec![[0.0, 1.0], [1.0, 1.0], [1.0, 0.0], [0.0, 0.0]]);
        // on a flat top the upper edge is the front one
        let pos = vec![[-1.0, 0.0, 2.0], [1.0, 0.0, 2.0], [1.0, 1.0, 2.0], [-1.0, 1.0, 2.0]];
        let uv = flat(&[(pos, &[0, 1, 2, 0, 2, 3])]);
        assert_eq!(uv[0], vec![[0.0, 1.0], [1.0, 1.0], [1.0, 0.0], [0.0, 0.0]]);
    }

    /// Of a closed box it is the side that looks back at the seats.
    #[test]
    fn a_box_shows_its_back() {
        let pos: Vec<[f32; 3]> = (0..8).map(|i| [(i & 1) as f32, (i >> 1 & 1) as f32 * 0.1, (i >> 2) as f32]).collect();
        // the near side (y 0) looks to -y, the far one to +y
        let idx = [0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3];
        assert_eq!(faces(&[(pos, &idx)]).map(f32::round), [0.0, -1.0, 0.0]);
    }

    /// Two pictures into every list of every model of the game's cars (VCS_GAME, VCS_NAMES): the tables add up after it, and
    /// everything the model had is as it was. Writes nothing.
    #[test]
    #[ignore = "needs the game"]
    fn a_picture_in_every_list() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let kinds = [(false, false), (false, true), (true, false), (true, true)].map(|(lit, clear)| Kind { lit, clear });
        let prints: Vec<Print> = kinds.iter().enumerate().map(|(i, &kind)| Print { key: 0x5643_5300_0000_0010 + i as u64, kind }).collect();
        let all = Prints(prints.iter().map(|p| ((vec![p.key as u8].into(), p.kind.lit), *p)).collect());
        let patterns = Patterns::read(&reader, &game, &all).unwrap();
        let cars: Vec<_> = vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| v.class.starts_with("cars_")).collect();
        let entries: Vec<String> = cars.iter().flat_map(|v| [&v.high, &v.medium, &v.low]).flatten().cloned().collect();
        let failed: Vec<String> = entries
            .par_iter()
            .enumerate()
            .filter_map(|(n, entry)| {
                let try_it = || -> Result<()> {
                    let mut x = Model::open(&reader, &game, entry)?;
                    let had = Model::open(&reader, &game, entry)?;
                    let lists: Vec<usize> = (0..x.l.models.len()).filter(|&i| x.l.models[i].1.drawable == 0).collect();
                    let two = [prints[n % 4], prints[(n + 1) % 4]];
                    let bone = (!x.bones.is_empty()).then_some(0u16);
                    let square = |z: f32| vec![[-0.1, 0.5, z], [0.1, 0.5, z], [0.1, 0.5, z + 0.1], [-0.1, 0.5, z + 0.1]];
                    let shown: Vec<Shown> = lists
                        .iter()
                        .flat_map(|&list| two.map(|print| Shown { print, list, pos: square(0.3), nrm: vec![[0.0, -1.0, 0.0]; 4], uv: vec![[0.0, 1.0], [1.0, 1.0], [1.0, 0.0], [0.0, 0.0]], bone: vec![bone; 4], idx: vec![0, 1, 2, 0, 2, 3] }))
                        .collect();
                    let (mut meshes, mut changed, mut notes) = (HashMap::new(), HashSet::new(), Vec::new());
                    let (uses, to) = put(&mut x, &patterns, shown, &mut meshes, &mut changed, &mut notes)?;
                    if !notes.is_empty() {
                        ensure!(entry.ends_with("/bison.zft"), "{}", notes[0]);
                        return Ok(());
                    }
                    ensure!(two.iter().all(|p| uses.contains(&p.key)), "a picture isn't used");
                    ensure!(meshes.len() == 2 * lists.len() && changed.len() == meshes.len(), "{} new meshes", meshes.len());
                    for (&old, &new) in &to {
                        if let Ok(a) = had.mesh(old) {
                            let b = x.mesh(new)?;
                            ensure!(a.pos == b.pos && a.idx == b.idx && a.streams.iter().zip(&b.streams).all(|(a, b)| a.data == b.data), "mesh {old} changed");
                        }
                    }
                    let table = |x: &Model| Streaming::read(&x.d, x.virt, x.l.drawables[0]);
                    if let (Some(a), Some(b)) = (table(&had)?, table(&x)?) {
                        ensure!(b.meshes.len() == a.meshes.len() + 2 * lists.len() && b.boxes.len() == a.boxes.len() + 2 * lists.len(), "the table");
                    }
                    for &i in &lists {
                        let (old, new) = (&had.l.models[i].1, &x.l.models[i].1);
                        let (n, sh) = (old.shaders.len(), &new.shaders);
                        ensure!(sh.len() == n + 2 && sh[..n] == old.shaders[..] && sh[n] != sh[n + 1], "list {i}: {} meshes after {n}", sh.len());
                    }
                    Ok(())
                };
                try_it().err().map(|e| format!("{entry}: {e:#}"))
            })
            .collect();
        failed.iter().for_each(|f| println!("{f}"));
        println!("{} models, {} failed", entries.len(), failed.len());
        assert!(failed.is_empty());
    }

    /// What a built model (VCS_BUILT, a file of a mod) shows with pictures of one's own: where, on which bone, and the material. Only looks.
    #[test]
    #[ignore = "needs a built model"]
    fn what_a_built_model_shows() {
        let (d, tag) = crate::mesh_store::open(std::fs::read(std::env::var("VCS_BUILT").unwrap()).unwrap());
        let x = Model::new(d, tag.unwrap()).unwrap();
        let all = shaders(&x);
        let own = |s: &sixng_core::drawable::Shader| s.textures.iter().any(|t| t.hash64.to_lowercase().starts_with("564353"));
        let table = Streaming::read(&x.d, x.virt, x.l.drawables[0]).unwrap().unwrap();
        for (n, (level, list)) in x.l.models.iter().enumerate().filter(|(_, (_, m))| m.drawable == 0) {
            for (&g, &s) in list.geoms.iter().zip(&list.shaders).filter(|(_, s)| own(&all[**s])) {
                let m = x.mesh(g).unwrap();
                let (lo, hi) = cc::bbox(m.pos.iter()).unwrap();
                println!("list {n} level {level}: {} triangles {lo:.2?}..{hi:.2?} on {} | {} flags {:?} {:?}", m.idx.len() / 3, m.triangle_bone(&m.idx[..3]).map_or("nothing", |b| x.bones[b as usize].name.as_str()), all[s].name_hash, all[s].flags, all[s].textures.iter().map(|t| format!("{}={}", t.param_hash, t.hash64)).collect::<Vec<_>>());
                println!("    uv {:?} normal {:?} 24 {:02x?} 25 {:02x?}", m.uvs().unwrap(), m.normal(0), &m.stream(24).unwrap().data[..4], &m.stream(25).unwrap().data[..4]);
            }
        }
        println!("{} meshes in the table, {} boxes", table.meshes.len(), table.boxes.len());
    }

    /// The meshes of the game's cars that show a picture's colours (the stickers' shader 412da645 and the instruments' 5a693bbe): their
    /// render flags, constants, pictures, streams, bones and pieces; and how often a list of meshes has a material twice (VCS_GAME, VCS_NAMES,
    /// VCS_OUT: a JSON file). Only looks.
    #[test]
    #[ignore = "needs the game"]
    fn pictures_of_the_cars() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let all: Vec<_> = vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| v.class.starts_with("cars_")).collect();
        let jobs: Vec<(&vehicle::Vehicle, &str, &String)> = all.iter().flat_map(|v| [("hi", &v.high), ("mid", &v.medium), ("low", &v.low)].into_iter().filter_map(move |(w, e)| Some((v, w, e.as_ref()?)))).collect();
        let rows: Vec<Value> = jobs
            .par_iter()
            .filter_map(|(v, which, entry)| {
                let m = Model::open(&reader, &game, entry).ok()?;
                let res = sixng_core::resource::Resource { sys: m.d[..m.virt].to_vec(), gfx: Vec::new(), gfx_base: 0 };
                let shaders = sixng_core::drawable::find_shaders(&res);
                let twice = m.l.models.iter().filter(|(_, m)| m.shaders.iter().collect::<HashSet<_>>().len() < m.shaders.len()).count();
                let lists: Vec<_> = m.l.models.iter().map(|(l, m)| json!([l, m.drawable, m.shaders.len()])).collect();
                let mut meshes = Vec::new();
                for (level, list) in m.l.models.iter().filter(|(_, m)| m.drawable == 0) {
                    for (place, (&g, &s)) in list.geoms.iter().zip(&list.shaders).enumerate() {
                        let Some(sh) = shaders.get(s).filter(|s| matches!(s.name_hash.as_str(), "412da645" | "5a693bbe")) else { continue };
                        let Ok(x) = m.mesh(g) else { continue };
                        let uv = x.uvs().unwrap_or_default();
                        let four = |slot: usize| -> Vec<(String, usize)> {
                            let mut c: HashMap<&[u8], usize> = HashMap::new();
                            if let Some(s) = x.stream(slot) { s.data.chunks_exact(s.size.max(1)).for_each(|b| *c.entry(b).or_default() += 1) }
                            let mut c: Vec<_> = c.into_iter().map(|(b, n)| (b.iter().map(|b| format!("{b:02x}")).collect::<String>(), n)).collect();
                            c.sort_by_key(|c| std::cmp::Reverse(c.1));
                            c.truncate(4);
                            c
                        };
                        let islands: Vec<_> = cc::islands(&x.pos, &x.idx).iter().map(|tris| {
                            let vs: BTreeSet<usize> = tris.iter().flat_map(|t| x.idx[3 * t..3 * t + 3].iter().map(|&i| i as usize)).collect();
                            let span = |of: &dyn Fn(usize) -> f32| vs.iter().map(|&v| of(v)).fold((f32::MAX, f32::MIN), |s, c| (s.0.min(c), s.1.max(c)));
                            let at: Vec<_> = (0..3).map(|k| span(&|v| x.pos[v][k])).collect();
                            let on: Vec<_> = (0..2).map(|k| span(&|v| uv.get(v).map_or(0.0, |u| u[k]))).collect();
                            json!([m.bone_name(x.triangle_bone(&x.idx[3 * tris[0]..3 * tris[0] + 3])), tris.len(), at, on])
                        }).collect();
                        meshes.push(json!({ "level": level, "place": place, "of": list.geoms.len(), "g": g, "material": s, "shader": sh.name_hash, "flags": sh.flags,
                            "constants": sh.constants.iter().map(|c| json!([c.hash, c.count, c.values])).collect::<Vec<_>>(),
                            "textures": sh.textures.iter().map(|t| json!([t.param_hash, t.hash64])).collect::<Vec<_>>(),
                            "streams": x.streams.iter().map(|s| json!([s.slot, s.size, s.format])).collect::<Vec<_>>(), "follows": x.follows,
                            "vertices": x.pos.len(), "s24": four(24), "s25": four(25), "s29": four(29), "islands": islands }));
                    }
                }
                Some(json!({ "name": v.name, "which": which, "twice": twice, "lists": lists, "materials": shaders.len(), "meshes": meshes }))
            })
            .collect();
        std::fs::write(std::env::var("VCS_OUT").unwrap(), serde_json::to_string(&rows).unwrap()).unwrap();
        println!("{} models of {} cars", rows.len(), all.len());
    }

    /// What a drawable has that counts its meshes, and how the numbers at +0xB0 are ordered (VCS_GAME, VCS_NAMES). Only looks.
    #[test]
    #[ignore = "needs the game"]
    fn what_counts_the_meshes() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        for h in ["94e676147e5fe739", "39a1bf4223902dc0", "e1bde819a33b697b", "758e5f199a59e7bf", "bc93bf0347cf4c1d", "9ed2618ddbdc1571"] {
            let t = sixng_core::ttpf::global(&game).get(u64::from_str_radix(h, 16).unwrap()).map(|(s, t)| (s.label(), t.width, t.height, t.dxgi_format, t.mips()));
            println!("{h}: {t:?}");
        }
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let all: Vec<_> = vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| v.class.starts_with("cars_")).collect();
        let mut seen: BTreeMap<String, usize> = BTreeMap::new();
        let mut order = [0usize; 3];
        for (which, entry) in all.iter().flat_map(|v| [("hi", &v.high), ("mid", &v.medium), ("low", &v.low)]).filter_map(|(w, e)| Some((w, e.as_ref()?))) {
            let Ok(x) = Model::open(&reader, &game, entry) else { continue };
            let d = &x.d;
            let v64 = |o: usize| u64::from_le_bytes(d[o..o + 8].try_into().unwrap());
            let v16 = |o: usize| u16::from_le_bytes(d[o..o + 2].try_into().unwrap()) as usize;
            let v = |o: usize| { let v = v64(o); (0x5000_0000..0x5000_0000 + x.virt as u64).contains(&v).then(|| (v - 0x5000_0000) as usize) };
            let o = x.l.drawables[0];
            let lists: Vec<&ge::Model> = x.l.models.iter().filter(|m| m.1.drawable == 0).map(|m| &m.1).collect();
            let meshes: usize = lists.iter().map(|m| m.geoms.len()).sum();
            for f in (0..0x140).step_by(8) {
                let Some(t) = v(o + f) else { continue };
                let c = v16(o + f + 8);
                if c == meshes || c == 4 * meshes { *seen.entry(format!("{which} drawable+{f:x}: count is {}", if c == meshes { "meshes" } else { "4 x meshes" })).or_default() += 1; }
                for k in (0..0x40).step_by(8) {
                    if v(t + k).is_none() { continue }
                    let c = v16(t + k + 8);
                    if c == meshes || c == 4 * meshes { *seen.entry(format!("{which} *(drawable+{f:x})+{k:x}: count is {}, room {}", if c == meshes { "meshes" } else { "4 x meshes" }, v16(t + k + 10) == c)).or_default() += 1; }
                }
            }
            // the numbers in the order of the lists
            let Some((list, n)) = v(o + 0xB0).and_then(|t| Some((v(t)?, v16(t + 8)))) else { *seen.entry(format!("{which} no table")).or_default() += 1; continue };
            *seen.entry(format!("{which} table: n - 4 x meshes = {}", n as i64 - 4 * meshes as i64)).or_default() += 1;
            for (k, &g) in lists.iter().flat_map(|m| &m.geoms).enumerate().take(n / 4) {
                let Ok(m) = x.mesh(g) else { continue };
                let uv: Option<Vec<[f32; 2]>> = (0..m.pos.len()).map(|v| m.uv_at(v, 29)).collect();
                let p = Piece { name: String::new(), pos: m.pos.clone(), nrm: Vec::new(), uv, idx: m.idx.clone(), shader: None, colours: None, picture: None, more: None };
                let told = f32::from_le_bytes(d[list + 16 * k + 4..list + 16 * k + 8].try_into().unwrap());
                match picture_density(&[&p]) { Some(own) if told > 0.0 => order[usize::from((own / told).ln().abs() > 0.25)] += 1, _ => order[2] += 1 }
            }
        }
        for (s, n) in seen { println!("{n:5} {s}"); }
        println!("in the lists' order: {} agree, {} don't, {} say nothing", order[0], order[1], order[2]);
    }

    /// Which of a level's lists the meshes that show pictures are in, and what the unread number of a mesh at +0x30 is (VCS_GAME, VCS_NAMES).
    /// Only looks.
    #[test]
    #[ignore = "needs the game"]
    fn lists_of_the_pictures() {
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let all: Vec<_> = vehicle::list(&reader, &game).unwrap().into_iter().filter(|v| v.class.starts_with("cars_")).collect();
        let mut seen: BTreeMap<String, usize> = BTreeMap::new();
        let (mut marks, mut twice) = (HashSet::new(), 0);
        for (which, entry) in all.iter().flat_map(|v| [("hi", &v.high), ("mid", &v.medium), ("low", &v.low)]).filter_map(|(w, e)| Some((w, e.as_ref()?))) {
            let Ok(x) = Model::open(&reader, &game, entry) else { continue };
            for b in &x.l.buffers {
                let m = u64::from_le_bytes(x.d[b.g + 0x30..b.g + 0x38].try_into().unwrap());
                if !marks.insert(m) { twice += 1; }
            }
            for level in 0..4 {
                let lists: Vec<&ge::Model> = x.l.models.iter().filter(|m| m.0 == level && m.1.drawable == 0).map(|m| &m.1).collect();
                for (k, l) in lists.iter().enumerate() {
                    for (&g, &s) in l.geoms.iter().zip(&l.shaders) {
                        let name = x.shaders[0].get(s).copied().unwrap_or(0);
                        if [0x412d_a645, 0x5a69_3bbe].contains(&name) { *seen.entry(format!("{which} level {level}: {name:08x} in list {k} of {}", lists.len())).or_default() += 1; }
                        let Ok(m) = x.mesh(g) else { continue };
                        for t in m.idx.chunks_exact(3) {
                            let n = x.bone_name(m.triangle_bone(t)).to_ascii_lowercase();
                            if ["interior", "bonnet_mesh", "doorcard_dside_f", "bodyshell"].contains(&n.as_str()) { *seen.entry(format!("{which} level {level}: triangles of {n} in list {k} of {}", lists.len())).or_default() += 1; }
                        }
                    }
                }
            }
        }
        for (s, n) in seen { println!("{n:9} {s}"); }
        println!("{} marks at +0x30, {twice} there already", marks.len());
    }
}
