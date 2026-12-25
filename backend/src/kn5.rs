//! Assetto Corsa cars: a car's `.kn5` made into a glTF the Car Converter takes.
//!
//! `sc6969`, i32 version (above 5 an i32 more), then:
//!
//! - textures: i32 count, each i32 kind, name, i32 length and the picture file itself (DDS mostly);
//! - materials: i32 count, each name, shader, u8 blending, u8 alpha test, (above 4) i32 depth mode; its values (name and
//!   40 bytes), its pictures (what for, i32 slot, the texture's name);
//! - the nodes, a tree: i32 kind, name, i32 children, u8 active, then what the kind has. 1: a matrix, rows first. 2: a
//!   mesh: three flags, vertices of 44 bytes (place, normal, uv, tangent), u16 indices, material, layer, from and to
//!   which distance it is shown, a sphere, whether it is drawn. 3: a mesh on bones: the bones before vertices of 76
//!   bytes, and no sphere.
//!
//! Text is an i32 length and its bytes. Metres, y up, the front at +z. The nodes have the names the game looks for:
//! `WHEEL_LF`, `DOOR_L`, `COCKPIT_HR` and so on. A car's skins are folders of pictures that take the place of the
//! `.kn5`'s own of the same names.

use std::collections::{BTreeMap, HashMap, HashSet};
use std::path::{Path, PathBuf};

use anyhow::{Context, Result, bail, ensure};
use serde_json::{Value, json};

use crate::car_convert::{Group, IDENTITY, Mat4, apply, bbox, mul, normal_matrix, normalize, to_game, write_glb};
use crate::fivem::{Look, colour, look_of, material};

type V3 = [f32; 3];

const MOST_TRIANGLES: usize = 10_000_000;
const CORNERS: [&str; 4] = ["LF", "RF", "LR", "RR"];
const LOCKED: &str = "its maker locked it (or it is cut short), so it can't be read";

// ---- the file ----

struct Reader<'a> {
    b: &'a [u8],
    at: usize,
}

impl<'a> Reader<'a> {
    fn take(&mut self, n: usize) -> Result<&'a [u8]> {
        let end = self.at.checked_add(n).filter(|e| *e <= self.b.len()).context(LOCKED)?;
        let s = &self.b[self.at..end];
        self.at = end;
        Ok(s)
    }
    fn u8(&mut self) -> Result<u8> {
        Ok(self.take(1)?[0])
    }
    fn u32(&mut self) -> Result<u32> {
        Ok(u32::from_le_bytes(self.take(4)?.try_into().unwrap()))
    }
    fn f32(&mut self) -> Result<f32> {
        Ok(f32::from_bits(self.u32()?))
    }
    /// How many things of at least `size` bytes come next.
    fn count(&mut self, size: usize) -> Result<usize> {
        let n = self.u32()? as usize;
        ensure!(n <= (self.b.len() - self.at) / size, LOCKED);
        Ok(n)
    }
    fn text(&mut self) -> Result<String> {
        let n = self.count(1)?;
        ensure!(n < 4096, LOCKED);
        Ok(String::from_utf8_lossy(self.take(n)?).into_owned())
    }
}

struct Material {
    name: String,
    shader: String,
    blended: bool,
    /// the texture with its colours, in small letters
    diffuse: String,
}

struct Mesh {
    /// the names of the nodes it hangs on, the outermost first, and its own; in small letters
    path: Vec<String>,
    material: usize,
    pos: Vec<V3>,
    nrm: Vec<V3>,
    uv: Vec<[f32; 2]>,
    idx: Vec<u32>,
}

struct Kn5<'a> {
    textures: HashMap<String, &'a [u8]>,
    materials: Vec<Material>,
    meshes: Vec<Mesh>,
    /// where the wheels turn
    wheels: [Option<V3>; 4],
}

fn floats<const N: usize>(b: &[u8]) -> [f32; N] {
    std::array::from_fn(|i| f32::from_le_bytes(b[i * 4..i * 4 + 4].try_into().unwrap()))
}

fn parse(b: &[u8]) -> Result<Kn5<'_>> {
    ensure!(b.starts_with(b"sc6969"), "it isn't a model of Assetto Corsa");
    let mut r = Reader { b, at: 6 };
    let version = r.u32()?;
    ensure!((3..=6).contains(&version), "it is of version {version}, which isn't read");
    if version > 5 {
        r.u32()?;
    }
    let mut textures = HashMap::new();
    for _ in 0..r.count(12)? {
        r.u32()?;
        let name = r.text()?.to_lowercase();
        let n = r.count(1)?;
        textures.insert(name, r.take(n)?);
    }
    let mut materials = Vec::new();
    for _ in 0..r.count(18)? {
        let (name, shader) = (r.text()?.to_lowercase(), r.text()?.to_lowercase());
        let blended = r.u8()? != 0;
        r.u8()?;
        if version > 4 {
            r.u32()?;
        }
        for _ in 0..r.count(44)? {
            r.text()?;
            r.take(40)?;
        }
        let mut diffuse = String::new();
        for _ in 0..r.count(12)? {
            let what = r.text()?;
            r.u32()?;
            let texture = r.text()?.to_lowercase();
            if what.eq_ignore_ascii_case("txDiffuse") {
                diffuse = texture;
            }
        }
        materials.push(Material { name, shader, blended, diffuse });
    }
    let mut out = Kn5 { textures, materials, meshes: Vec::new(), wheels: [None; 4] };
    node(&mut r, &IDENTITY, &mut Vec::new(), true, &mut out, &mut 0)?;
    Ok(out)
}

fn node(r: &mut Reader, above: &Mat4, path: &mut Vec<String>, shown: bool, out: &mut Kn5, triangles: &mut usize) -> Result<()> {
    ensure!(path.len() < 200, LOCKED);
    let kind = r.u32()?;
    let name = r.text()?.to_lowercase();
    let children = r.count(13)?;
    let shown = shown & (r.u8()? != 0);
    let mut world = *above;
    path.push(name);
    match kind {
        1 => {
            let m: [f32; 16] = floats(r.take(64)?);
            ensure!(m.iter().all(|v| v.is_finite()), LOCKED);
            // rows of a matrix that vectors are put before: the columns of one they are put after
            world = mul(above, &std::array::from_fn(|c| std::array::from_fn(|k| m[c * 4 + k])));
            if let Some(k) = CORNERS.iter().position(|c| path.last().unwrap() == &format!("wheel_{}", c.to_lowercase())) {
                out.wheels[k] = Some([world[3][0], world[3][1], world[3][2]]);
            }
        }
        2 | 3 => {
            r.u8()?;
            let visible = r.u8()? != 0;
            r.u8()?;
            let size = if kind == 2 { 44 } else { 76 };
            if kind == 3 {
                for _ in 0..r.count(68)? {
                    r.text()?;
                    r.take(64)?;
                }
            }
            let n = r.count(size)?;
            let v = r.take(n * size)?;
            let n = r.count(2)?;
            let idx: Vec<u32> = r.take(n * 2)?.chunks_exact(2).map(|i| u16::from_le_bytes([i[0], i[1]]) as u32).collect();
            let material = r.u32()? as usize;
            r.u32()?;
            let from = r.f32()?;
            r.f32()?;
            let drawn = kind == 3 || {
                r.take(16)?;
                r.u8()? != 0
            };
            *triangles += idx.len() / 3;
            ensure!(*triangles <= MOST_TRIANGLES, "it has more than {MOST_TRIANGLES} triangles");
            // what shows only from afar would lie on top of the rest
            if shown && visible && drawn && from <= 1.0 && idx.len() >= 3 {
                let (turn, _) = normal_matrix(&world);
                let mut m = Mesh { path: path.clone(), material, pos: vec![], nrm: vec![], uv: vec![], idx };
                for v in v.chunks_exact(size) {
                    let [x, y, z, a, b, c, s, t] = floats::<8>(v);
                    m.pos.push(apply(&world, [x, y, z]));
                    m.nrm.push(normalize(std::array::from_fn(|k| turn[k][0] * a + turn[k][1] * b + turn[k][2] * c)));
                    m.uv.push([s, t].map(|v| if v.is_finite() { v } else { 0.0 }));
                }
                ensure!(m.pos.iter().chain(&m.nrm).flatten().all(|v| v.is_finite()), "{}: a corner that is nowhere", path.join("/"));
                ensure!(m.idx.iter().all(|i| (*i as usize) < m.pos.len()), LOCKED);
                m.idx.truncate(m.idx.len() / 3 * 3);
                out.meshes.push(m);
            }
        }
        _ => bail!(LOCKED),
    }
    for _ in 0..children {
        node(r, &world, path, shown, out, triangles)?;
    }
    path.pop();
    Ok(())
}

/// Turns the triangles round where most of them face away from their normals.
fn face_out(m: &mut Mesh) {
    let facing: f32 = m
        .idx
        .chunks_exact(3)
        .map(|t| {
            let [a, b, c] = [0, 1, 2].map(|k| m.pos[t[k] as usize]);
            let (u, v): (V3, V3) = (std::array::from_fn(|k| b[k] - a[k]), std::array::from_fn(|k| c[k] - a[k]));
            let f = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
            let n = m.nrm[t[0] as usize];
            f[0] * n[0] + f[1] * n[1] + f[2] * n[2]
        })
        .sum();
    if facing < 0.0 {
        m.idx.chunks_exact_mut(3).for_each(|t| t.swap(1, 2));
    }
}

// ---- what is what ----

/// The part of the car a mesh is, by the nodes it hangs on; None for what the game shows only at times.
fn part(path: &[String], fine: &HashSet<&str>) -> Option<String> {
    let mut part = "Body".to_owned();
    for n in path {
        let starts = |words: &[&str]| words.iter().any(|w| n.starts_with(w));
        let has = |words: &[&str]| words.iter().any(|w| n.contains(w));
        // wheels blurred by speed, cracks, belts of who isn't there; suspension and discs are the game car's
        if has(&["rim_blur", "_blur", "damage_glass", "cinture_on", "belt_on", "shadow", "collider"]) || starts(&["susp_", "disc_", "hub_", "driver"]) {
            return None;
        }
        // the coarse one, seen from outside
        if n == "cockpit_lr" && fine.contains("cockpit_hr") || n == "steer_lr" && fine.contains("steer_hr") {
            return None;
        }
        if let Some(k) = CORNERS.iter().position(|c| n.starts_with(&format!("wheel_{}", c.to_lowercase()))) {
            part = format!("Wheel{}", CORNERS[k]);
        } else if starts(&["cockpit_"]) {
            part = "Cabin".into();
        } else if starts(&["steer_hr", "steer_lr"]) {
            part = "SteeringWheel".into();
        } else if starts(&["door_lr", "door_rl", "door_l_r", "door_rear_l"]) {
            part = "DoorLR".into();
        } else if starts(&["door_rr", "door_r_r", "door_rear_r"]) {
            part = "DoorRR".into();
        } else if starts(&["door_l", "door_fl"]) {
            part = "DoorLF".into();
        } else if starts(&["door_r", "door_fr"]) {
            part = "DoorRF".into();
        } else if starts(&["rear_hood", "rear_bonnet", "trunk", "boot", "tailgate"]) {
            part = "Trunk".into();
        } else if starts(&["motorhood", "front_hood", "hood", "bonnet"]) {
            part = "Hood".into();
        }
    }
    Some(part)
}

/// What a material looks like, from its names and its shader. A lamp is "Lamp": where it is says which.
fn look(m: &Material, part: &str, own: &str) -> Option<&'static str> {
    let texture = m.diffuse.rsplit_once('.').map_or(m.diffuse.as_str(), |t| t.0);
    let any = |words: &[&str]| words.iter().any(|w| m.name.contains(w) || texture.contains(w));
    // a lamp is told by the material and the mesh: pictures are often of all the glass at once
    let named = |words: &[&str]| words.iter().any(|w| m.name.contains(w) || own.contains(w));
    let inside = matches!(part, "Cabin" | "SteeringWheel") || any(&["interior", "cockpit", "int_", "dash"]);
    if part.starts_with("Wheel") {
        return Some(if m.shader.contains("tyre") || any(&["tyre", "tire", "gomma", "gomme", "pneu"]) { "Tyre" } else { "Rim" });
    }
    if any(&["licenseplate", "license_plate", "plate_", "targa", "shadow", "blur"]) {
        return None;
    }
    let glass = m.shader.contains("windscreen") || any(&["glass", "window", "windscreen", "windshield", "vetr"]);
    if !inside && named(&["light", "lamp", "luci", "fanal", "faro", "fari", "led_", "_led", "indicator", "optic"]) && !named(&["highlight", "lightweight"]) {
        return Some("Lamp");
    }
    if glass {
        return Some("Glass");
    }
    if any(&["carpaint", "car_paint", "paint"]) {
        return Some("Paint");
    }
    let known = if any(&["chrome", "cromo", "mirror"]) {
        "Chrome"
    } else if any(&["carbon", "cfrp"]) {
        "Carbon"
    } else if any(&["carpet", "moquette"]) {
        "Carpet"
    } else if any(&["leather", "pelle"]) {
        "Leather"
    } else if any(&["alcantara", "fabric", "cloth", "suede", "tessuto", "belt", "seat"]) {
        "Fabric"
    } else if any(&["rubber", "gomma", "seal"]) {
        "Rubber"
    } else if any(&["alu", "metal", "steel", "exhaust", "inox", "engine"]) {
        "Metal"
    } else if any(&["plastic", "black", "grill", "mesh", "underbody", "chassis", "logo", "badge", "decal", "sticker", "carter"]) {
        "Plastic"
    } else if inside {
        "Interior"
    } else if m.shader.contains("damage") || any(&["body", "skin", "livery", "carrozzeria", "ext_main"]) {
        // only a car's outside gets dents and dirt
        "Paint"
    } else {
        "Plastic"
    };
    Some(known)
}

// ---- the car ----

fn is_kn5(p: &Path) -> bool {
    p.extension().is_some_and(|e| e.eq_ignore_ascii_case("kn5"))
}

/// A car's skins: folders beside its `.kn5` with pictures in them.
fn skins(kn5: &Path) -> Vec<PathBuf> {
    let pictures = |d: &Path| std::fs::read_dir(d).is_ok_and(|d| d.flatten().any(|f| f.path().extension().is_some_and(|e| ["dds", "png", "jpg"].iter().any(|x| e.eq_ignore_ascii_case(x))) && !f.file_name().eq_ignore_ascii_case("preview.jpg") && !f.file_name().eq_ignore_ascii_case("livery.png")));
    let mut v: Vec<PathBuf> = kn5.parent().and_then(|d| std::fs::read_dir(d.join("skins")).ok()).into_iter().flatten().flatten().map(|e| e.path()).filter(|p| p.is_dir() && pictures(p)).collect();
    v.sort();
    v
}

/// The cars of an unpacked pack: in each folder the largest `.kn5`, the others are the same from afar; or the one that `path` is.
pub fn cars(path: &Path) -> Result<Value> {
    fn walk(d: &Path, deep: usize, out: &mut BTreeMap<PathBuf, (u64, PathBuf)>) {
        for e in std::fs::read_dir(d).into_iter().flatten().flatten() {
            let (p, Ok(kind)) = (e.path(), e.file_type()) else { continue };
            if kind.is_dir() && deep < 12 {
                walk(&p, deep + 1, out);
            } else if kind.is_file() && is_kn5(&p) && !e.file_name().to_string_lossy().to_lowercase().starts_with("collider") {
                let n = e.metadata().map_or(0, |m| m.len());
                let best = out.entry(d.to_owned()).or_insert((0, p.clone()));
                if n > best.0 {
                    *best = (n, p);
                }
            }
        }
    }
    let mut files = BTreeMap::new();
    if path.is_file() {
        files.insert(path.to_owned(), (0, path.to_owned()));
    } else {
        walk(path, 0, &mut files);
    }
    let mut problem = None;
    let mut list = Vec::new();
    for (_, file) in files.into_values() {
        let name = file.file_stem().unwrap_or_default().to_string_lossy().into_owned();
        let read = std::fs::read(&file).map_err(Into::into).and_then(|b| parse(&b).map(|k| k.wheels.iter().any(|w| w.is_some())));
        match read {
            Ok(true) => list.push(json!({ "name": name, "file": file, "liveries": skins(&file).len(), "problem": null })),
            Ok(false) => {} // a track, a wheel, a driver
            Err(e) => {
                let e = format!("{name}: {e:#}");
                list.push(json!({ "name": name, "file": file, "liveries": 0, "problem": e }));
                problem = Some(e);
            }
        }
    }
    Ok(json!({ "cars": list, "problem": problem }))
}

/// Reads a car and writes it to `out` (.glb). `livery`: the skin to print on it, from 1.
pub fn car(file: &Path, livery: Option<usize>, out: &Path) -> Result<Value> {
    let bytes = std::fs::read(file).with_context(|| format!("reading {}", file.display()))?;
    let name = file.file_stem().unwrap_or_default().to_string_lossy().into_owned();
    let mut k = parse(&bytes).with_context(|| name.clone())?;
    let skins = skins(file);
    let skin = match livery {
        None => None,
        Some(n) => Some(n.checked_sub(1).and_then(|i| skins.get(i)).with_context(|| format!("it has {} skins, and number {n} was asked for", skins.len()))?),
    };

    // the left is at +x; one made the other way round is mirrored
    let mut meshes = std::mem::take(&mut k.meshes);
    let mirrored = k.wheels[0].zip(k.wheels[1]).is_some_and(|(l, r)| l[0] < r[0]);
    for m in &mut meshes {
        if mirrored {
            m.pos.iter_mut().chain(&mut m.nrm).for_each(|v| v[0] = -v[0]);
        }
        face_out(m);
    }
    let names: HashSet<String> = meshes.iter().flat_map(|m| m.path.iter().cloned()).collect();
    let fine: HashSet<&str> = names.iter().map(String::as_str).collect();

    struct Piece {
        mesh: usize,
        part: String,
        look: &'static str,
    }
    let (mut pieces, mut left_out) = (Vec::new(), 0usize);
    for (i, m) in meshes.iter().enumerate() {
        let found = part(&m.path, &fine).and_then(|p| {
            let look = look(k.materials.get(m.material)?, &p, m.path.last().map_or("", String::as_str))?;
            Some(Piece { mesh: i, part: p, look })
        });
        match found {
            Some(p) => pieces.push(p),
            None => left_out += m.idx.len() / 3,
        }
    }
    let body = bbox(pieces.iter().filter(|p| !p.part.starts_with("Wheel")).flat_map(|p| &meshes[p.mesh].pos)).context("there is nothing to see in it")?;
    // no name says paint: what covers the most of the outside is it
    if !pieces.iter().any(|p| p.look == "Paint") {
        let mut area: BTreeMap<usize, f32> = BTreeMap::new();
        for p in pieces.iter().filter(|p| p.look == "Plastic" && !p.part.starts_with("Wheel") && p.part != "Cabin") {
            let m = &meshes[p.mesh];
            for t in m.idx.chunks_exact(3) {
                let [a, b, c] = [0, 1, 2].map(|k| m.pos[t[k] as usize]);
                let (u, v): (V3, V3) = (std::array::from_fn(|k| b[k] - a[k]), std::array::from_fn(|k| c[k] - a[k]));
                let f = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
                *area.entry(m.material).or_default() += (f[0] * f[0] + f[1] * f[1] + f[2] * f[2]).sqrt() / 2.0;
            }
        }
        if let Some((most, _)) = area.into_iter().max_by(|a, b| a.1.total_cmp(&b.1)) {
            pieces.iter_mut().filter(|p| meshes[p.mesh].material == most && p.look == "Plastic").for_each(|p| p.look = "Paint");
        }
    }

    let mut skipped: Vec<String> = Vec::new();
    let open = |texture: &str, printed: bool| -> Option<Result<Look>> {
        let own = skin.map(|s| s.join(texture)).filter(|p| p.is_file()).or_else(|| {
            // a skin's files as they are written, whatever the letters
            std::fs::read_dir(skin?).ok()?.flatten().map(|f| f.path()).find(|p| p.file_name().is_some_and(|n| n.to_string_lossy().eq_ignore_ascii_case(texture)))
        });
        let bytes = match own {
            Some(p) => std::borrow::Cow::Owned(std::fs::read(p).ok()?),
            None if printed => return None,
            None => std::borrow::Cow::Borrowed(*k.textures.get(texture)?),
        };
        Some(crate::obj_glb::open_picture(&bytes).and_then(|im| {
            let (w, h) = im.dimensions();
            // the alpha is how much it shines, not a hole
            look_of((w, h, im.into_raw()), if printed { 2048 } else { 512 }, false)
        }).with_context(|| format!("the picture {texture}")))
    };
    let mut seen: HashMap<(String, bool), Option<Look>> = HashMap::new();
    let mut groups: BTreeMap<(String, String, String), Group> = BTreeMap::new();
    let middle = (body.0[2] + body.1[2]) / 2.0;
    for p in &pieces {
        let (m, mat) = (&meshes[p.mesh], &k.materials[meshes[p.mesh].material]);
        // one mesh can have the lamps of both ends
        let sorted: Vec<(&str, Vec<u32>)> = if p.look == "Lamp" {
            let front = |t: &[u32]| t.iter().map(|i| m.pos[*i as usize][2]).sum::<f32>() / 3.0 > middle;
            [("Headlight", true), ("Taillight", false)].map(|(look, on)| (look, m.idx.chunks_exact(3).filter(|t| front(t) == on).flatten().copied().collect())).into()
        } else {
            vec![(p.look, m.idx.clone())]
        };
        for (look, idx) in sorted.into_iter().filter(|s| !s.1.is_empty()) {
            let mut add = |name: String, texture: &str, drawn: Option<&Look>, out: f32| {
                let g = groups.entry((p.part.clone(), name.clone(), if drawn.is_some() { texture.to_owned() } else { String::new() })).or_insert_with(|| {
                    let mut g = Group::new(p.part.clone(), Some(name), colour(look, [0.35, 0.02, 0.02]));
                    if let Some(l) = drawn {
                        g.rgba = [l.colour[0], l.colour[1], l.colour[2], 1.0];
                        (g.uv, g.picture) = (l.picture.as_ref().map(|_| Vec::new()), l.picture.clone());
                    }
                    g
                });
                // only the corners in use
                let mut to: HashMap<u32, u32> = HashMap::new();
                for i in &idx {
                    let at = *to.entry(*i).or_insert_with(|| {
                        let i = *i as usize;
                        g.pos.push(to_game(std::array::from_fn(|k| m.pos[i][k] + m.nrm[i][k] * out)));
                        g.nrm.push(to_game(m.nrm[i]));
                        if let Some(uv) = g.uv.as_mut() {
                            uv.push(m.uv[i]);
                        }
                        g.pos.len() as u32 - 1
                    });
                    g.idx.push(at);
                }
            };
            let mut read = |seen: &mut HashMap<(String, bool), Option<Look>>, printed: bool| {
                seen.entry((mat.diffuse.clone(), printed)).or_insert_with(|| open(&mat.diffuse, printed)?.map_err(|e| skipped.push(format!("{e:#}"))).ok());
            };
            if look == "Paint" && skin.is_some() && !mat.diffuse.is_empty() {
                read(&mut seen, true);
                if let Some(l) = &seen[&(mat.diffuse.clone(), true)] {
                    add("Livery".into(), &mat.diffuse, Some(l), 0.001);
                }
            }
            let plain = matches!(look, "Paint" | "Glass" | "Headlight" | "Taillight" | "Tyre") || mat.diffuse.is_empty();
            if !plain {
                read(&mut seen, false);
            }
            let drawn = if plain { None } else { seen[&(mat.diffuse.clone(), false)].as_ref() };
            let texture = mat.diffuse.rsplit_once('.').map_or(mat.diffuse.as_str(), |t| t.0);
            // a rim's name is kept: the converter knows it by that
            let name = if look == "Rim" { "Rim".into() } else { material(&p.part, look, texture, m.material) };
            add(name, &mat.diffuse, drawn, 0.0);
        }
    }
    let groups: Vec<Group> = groups.into_values().collect();
    ensure!(!groups.is_empty(), "nothing of the car could be read");
    write_glb(out, &groups, "Vice City Studio (an Assetto Corsa car)")?;
    skipped.sort();
    skipped.dedup();
    Ok(json!({
        "file": out,
        "name": name,
        "triangles": groups.iter().map(|g| g.idx.len() / 3).sum::<usize>(),
        "leftOut": left_out,
        "liveries": skins.iter().map(|s| s.file_name().unwrap_or_default().to_string_lossy()).collect::<Vec<_>>(),
        "wheels": CORNERS.iter().filter(|c| groups.iter().any(|g| g.name == format!("Wheel{c}"))).count(),
        "mirrored": mirrored,
        "skipped": skipped,
        "materials": k.materials.iter().map(|m| json!({ "name": m.name, "shader": m.shader, "blended": m.blended, "texture": m.diffuse })).collect::<Vec<_>>(),
        "parts": groups.iter().map(|g| json!({ "part": g.name, "look": g.material, "triangles": g.idx.len() / 3 })).collect::<Vec<_>>(),
    }))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn int(v: usize) -> Vec<u8> {
        (v as u32).to_le_bytes().to_vec()
    }
    fn text(s: &str) -> Vec<u8> {
        [int(s.len()), s.as_bytes().to_vec()].concat()
    }
    fn group(name: &str, at: V3, children: &[Vec<u8>]) -> Vec<u8> {
        let m = [1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, at[0], at[1], at[2], 1.0f32];
        [int(1), text(name), int(children.len()), vec![1], m.iter().flat_map(|v| v.to_le_bytes()).collect(), children.concat()].concat()
    }
    /// A sheet that faces +y, `size` each way from its middle, wound against its normals as the game does.
    fn sheet(name: &str, material: usize, at: V3, size: V3, from: f32) -> Vec<u8> {
        let mut b = [int(2), text(name), int(0), vec![1, 1, 1, 0], int(4)].concat();
        for (x, z) in [(-1.0, -1.0), (1.0, -1.0), (1.0, 1.0), (-1.0, 1.0f32)] {
            for v in [at[0] + x * size[0], at[1], at[2] + z * size[2], 0.0, 1.0, 0.0, (x + 1.0) / 2.0, (z + 1.0) / 2.0, 1.0, 0.0, 0.0] {
                b.extend(v.to_le_bytes());
            }
        }
        b.extend(int(6));
        b.extend([0u16, 1, 2, 0, 2, 3].iter().flat_map(|v| v.to_le_bytes()));
        b.extend([int(material), int(0)].concat());
        b.extend([from, 0.0, 0.0, 0.0, 0.0, 1.0].iter().flat_map(|v: &f32| v.to_le_bytes()));
        b.push(1);
        b
    }
    /// A 4 by 4 picture of one colour, as a PNG.
    fn png(c: [u8; 4]) -> Vec<u8> {
        let mut out = Vec::new();
        image::RgbaImage::from_fn(4, 4, |x, _| image::Rgba([c[0], c[1], if x < 2 { 0 } else { c[2] }, c[3]])).write_to(&mut std::io::Cursor::new(&mut out), image::ImageFormat::Png).unwrap();
        out
    }
    fn file(left: f32) -> Vec<u8> {
        let mut b = [b"sc6969".to_vec(), int(6), int(0)].concat();
        let pictures = [("Body.dds", [200, 0, 0, 0]), ("Dash_leather.dds", [90, 60, 200, 0])];
        b.extend(int(pictures.len()));
        for (name, c) in pictures {
            let p = png(c);
            b.extend([int(1), text(name), int(p.len()), p].concat());
        }
        let materials = [("EXT_Carpaint", "ksPerPixelMultiMap_damage_dirt", "Body.dds"), ("EXT_Lights", "ksPerPixelReflection", "Body.dds"), ("INT_Trim", "ksPerPixel", "Dash_leather.dds"), ("RIM", "ksPerPixel", ""), ("Tyres", "ksTyres", ""), ("EXT_Glass", "ksWindscreen", "")];
        b.extend(int(materials.len()));
        for (name, shader, picture) in materials {
            b.extend([text(name), text(shader), vec![0, 0], int(0), int(1), text("ksAmbient"), vec![0; 40], int(1), text("txDiffuse"), int(0), text(picture)].concat());
        }
        let wheel = |c: &str, x: f32, z: f32| group(&format!("WHEEL_{c}"), [x, 0.3, z], &[sheet("rim", 3, [0.0; 3], [0.1, 0.0, 0.2], 0.0), sheet("tyre", 4, [0.0; 3], [0.1, 0.0, 0.3], 0.0), group(&format!("RIM_BLUR_{c}"), [0.0; 3], &[sheet("blur", 3, [0.0; 3], [0.1; 3], 0.0)])]);
        b.extend(group("car", [0.0; 3], &[
            sheet("body", 0, [0.0, 1.0, 0.0], [0.9, 0.0, 2.2], 0.0),
            sheet("body_far", 0, [0.0, 1.0, 0.0], [5.0, 0.0, 9.0], 30.0),
            sheet("windscreen", 5, [0.0, 1.2, 0.5], [0.6, 0.0, 0.3], 0.0),
            group("LIGHTS", [0.0; 3], &[sheet("front", 1, [0.0, 0.7, 2.0], [0.8, 0.0, 0.1], 0.0), sheet("rear", 1, [0.0, 0.7, -2.0], [0.8, 0.0, 0.1], 0.0)]),
            group("DOOR_L", [left, 0.6, 0.2], &[sheet("skin", 0, [0.0; 3], [0.05, 0.0, 0.5], 0.0)]),
            group("COCKPIT_HR", [0.0; 3], &[sheet("dash", 2, [0.0, 0.8, 0.6], [0.6, 0.0, 0.2], 0.0), group("STEER_HR", [0.3, 0.8, 0.4], &[sheet("ring", 2, [0.0; 3], [0.2, 0.0, 0.2], 0.0)])]),
            group("COCKPIT_LR", [0.0; 3], &[sheet("dash_lr", 2, [0.0, 0.8, 0.6], [0.6, 0.0, 0.2], 0.0)]),
            wheel("LF", left, 1.3), wheel("RF", -left, 1.3), wheel("LR", left, -1.3), wheel("RR", -left, -1.3),
        ]));
        b
    }
    fn folder(name: &str, left: f32) -> PathBuf {
        let d = std::env::temp_dir().join(format!("vcs-kn5-{name}-{}", std::process::id()));
        std::fs::create_dir_all(d.join("skins/00_blue")).unwrap();
        std::fs::write(d.join("car.kn5"), file(left)).unwrap();
        std::fs::write(d.join("car_lod_b.kn5"), &file(left)[..60]).unwrap();
        std::fs::write(d.join("collider.kn5"), b"sc6969").unwrap();
        std::fs::write(d.join("skins/00_blue/body.dds"), png([0, 0, 255, 0])).unwrap();
        d
    }

    #[test]
    fn a_car_is_read_and_its_parts_are_known() {
        for left in [0.8f32, -0.8] {
            let d = folder(if left > 0.0 { "left" } else { "right" }, left);
            let list = cars(&d).unwrap();
            assert_eq!((list["cars"].as_array().unwrap().len(), &list["cars"][0]["name"], &list["cars"][0]["liveries"]), (1, &json!("car"), &json!(1)));
            let out = d.join("car.glb");
            let told = car(&d.join("car.kn5"), None, &out).unwrap();
            let looks: Vec<(String, String)> = told["parts"].as_array().unwrap().iter().map(|p| (p["part"].as_str().unwrap().into(), p["look"].as_str().unwrap().into())).collect();
            for (part, look) in [("Body", "Paint"), ("Body", "Glass"), ("Body", "Headlight"), ("Body", "Taillight"), ("DoorLF", "Paint"), ("Cabin", "Leather"), ("SteeringWheel", "Leather"), ("WheelLF", "Rim"), ("WheelRR", "Tyre")] {
                assert!(looks.iter().any(|l| l.0 == part && l.1.starts_with(look)), "{part} {look} in {looks:?}");
            }
            assert_eq!((&told["wheels"], &told["mirrored"], &told["triangles"]), (&json!(4), &json!(left < 0.0), &json!(2 * 15)));
            let (doc, buffers, _) = gltf::import(&out).unwrap();
            for n in doc.nodes().filter(|n| n.mesh().is_some()) {
                for p in n.mesh().unwrap().primitives() {
                    let r = p.reader(|b| Some(&buffers[b.index()]));
                    let pos: Vec<V3> = r.read_positions().unwrap().collect();
                    let idx: Vec<u32> = r.read_indices().unwrap().into_u32().collect();
                    let b = bbox(pos.iter()).unwrap();
                    let name = n.name().unwrap_or("");
                    if name.starts_with("WheelLF") || name.starts_with("DoorLF") {
                        assert!(b.0[0] > 0.6 && b.1[2] > 0.0, "{name} {b:?}");
                    }
                    let [p, q, s] = [0, 1, 2].map(|k| pos[idx[k] as usize]);
                    let up = (q[2] - p[2]) * (s[0] - p[0]) - (q[0] - p[0]) * (s[2] - p[2]);
                    assert!(up > 0.0, "{name} faces down");
                }
            }
            std::fs::remove_dir_all(d).unwrap();
        }
    }

    #[test]
    fn a_skin_is_printed_on_the_paint() {
        let d = folder("skin", 0.8);
        let out = d.join("car.glb");
        car(&d.join("car.kn5"), Some(1), &out).unwrap();
        let (doc, _, images) = gltf::import(&out).unwrap();
        let printed = doc.materials().find(|m| m.name() == Some("Livery")).unwrap();
        let im = &images[printed.pbr_metallic_roughness().base_color_texture().unwrap().texture().source().index()];
        assert_eq!(im.pixels[im.pixels.len() / im.height as usize - (im.pixels.len() / 16)..][..3], [0, 0, 255]);
        assert!(car(&d.join("car.kn5"), Some(2), &out).is_err());
        std::fs::remove_dir_all(d).unwrap();
    }

    #[test]
    fn a_broken_file_is_said_to_be() {
        let whole = file(0.8);
        assert!(parse(&whole).is_ok());
        for n in (0..whole.len()).step_by(7) {
            assert!(parse(&whole[..n]).is_err(), "{n}");
        }
        for at in (6..whole.len()).step_by(3) {
            let mut b = whole.clone();
            b[at] = 0xff;
            let _ = parse(&b); // whatever it says, it ends
        }
    }
}
