//! A model as a glTF that loses nothing on its way through Blender and back.
//!
//! vicerpf's glTF of an entry has the shape, one set of UVs, the bones and a picture a material. The rest of a vertex (tangents, the other
//! UVs, colours, the paint's number, what it follows when a door opens) and all of a shader stay in the entry. So that an edited glTF finds them
//! again, each vertex carries a number: a set of UVs of its own, as those are what Blender keeps of a vertex whatever is done to it, and writes
//! out without being asked (it drops tangents, attributes it doesn't know and `extras`). Beside the number is a mark made of the
//! number and the model's own mesh. Between two numbers, as where an edge was cut, it is wrong, and on another model too, so nothing is ever taken from the wrong vertex.
//!
//! What comes back as it went out isn't written at all: with nothing changed the entry is the same to the byte.
//!
//! The rest that is known is in the file too, to look at: UV sets 29 to 31 as the sets after the number, the colours as `_GAME_COLOR_24` to `_26`, and
//! each material's shader, constants and textures in its `extras` (Blender: custom properties).

use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};

use anyhow::{Context, Result, ensure};
use serde_json::{Value, json};

use crate::geometry_edit::{self as ge, GeomMesh, Prim};
use crate::mesh_store::{self as ms, Mesh};

/// The set of UVs the numbers are in; the game's sets 29 and up follow it.
const NUMBERS: usize = 1;
/// Whole numbers a float holds exactly.
const MOST: usize = 1 << 24;
/// What a vertex may have moved, in metres, and still be where it was: Blender's own rounding is far less.
const STILL: f32 = 5e-5;

fn mix(mut x: u64) -> u64 {
    x = (x ^ (x >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
    x = (x ^ (x >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
    x ^ (x >> 31)
}

/// The numbers of a model's vertices in high detail.
struct Numbers {
    seed: u64,
    /// (geometry's index in `Layout::buffers`, its first number, how many)
    runs: Vec<(usize, usize, usize)>,
}

impl Numbers {
    fn of(d: &[u8], virt: usize, l: &ge::Layout) -> Result<Self> {
        let (mut seed, mut next, mut runs) = (0xCBF2_9CE4_8422_2325u64, 0, Vec::new());
        for b in ge::high(l) {
            let m = ms::read(d, virt, l.buffers[b].g)?;
            let bytes = m.pos.iter().flatten().map(|x| x.to_bits() as u64).chain(m.idx.iter().map(|&i| i as u64));
            seed = bytes.fold(mix(seed ^ m.pos.len() as u64), |h, x| (h ^ x).wrapping_mul(0x100_0000_01B3));
            runs.push((b, next, m.pos.len()));
            next += m.pos.len();
        }
        ensure!(next < MOST, "{next} vertices are too many to number");
        Ok(Self { seed, runs })
    }
    fn mark(&self, n: usize) -> f32 {
        (mix(self.seed ^ mix(n as u64 + 1)) >> 44) as f32
    }
    /// The geometry and vertex a pair of UVs stands for.
    fn read(&self, uv: [f32; 2]) -> Option<(usize, u32)> {
        let n = uv[0].round();
        // (the last digit is lost where a program turns the picture's v about more than once)
        if !(0.0..MOST as f32).contains(&n) || (uv[0] - n).abs() > 0.01 || (uv[1] - self.mark(n as usize)).abs() > 0.3 {
            return None;
        }
        let n = n as usize;
        let &(b, first, count) = self.runs.get(self.runs.partition_point(|r| r.1 + r.2 <= n))?;
        (n >= first && n < first + count).then_some((b, (n - first) as u32))
    }
}

/// Finds the number each vertex of the primitives has. Returns how many have one.
pub(crate) fn number(d: &[u8], virt: usize, prims: &mut [Prim]) -> Result<usize> {
    if prims.iter().all(|p| p.sets.is_empty()) {
        return Ok(0);
    }
    let l = ge::layout(d, virt)?;
    let numbers = Numbers::of(d, virt, &l)?;
    let mut all = 0;
    for p in prims {
        let best = p.sets.iter().map(|(set, uvs)| (*set, uvs.iter().map(|uv| numbers.read(*uv)).collect::<Vec<_>>())).map(|(s, ids)| (ids.iter().flatten().count(), s, ids)).max_by_key(|x| x.0);
        let Some((count, set, ids)) = best.filter(|b| b.0 > 0) else { continue };
        all += count;
        p.ids = ids;
        // the others only where they are still the ones they were
        p.more = if set == NUMBERS { (0..3).map(|k| p.sets.iter().find(|s| s.0 == NUMBERS + 1 + k).map(|s| s.1.clone())).collect() } else { Vec::new() };
    }
    Ok(all)
}

/// What of vertex `i` of `m` is still as vertex `v` of `old` has it: its place, its UVs (set 28), its normal, the other UVs.
pub(crate) fn still(old: &Mesh, v: usize, m: &GeomMesh, i: usize) -> [bool; 4] {
    let uv = |slot: usize, t: Option<[f32; 2]>| match (old.uv_at(v, slot), t) {
        (Some(a), Some(b)) => (0..2).all(|k| (a[k] - b[k]).abs() < 1e-4),
        _ => true,
    };
    [
        (0..3).all(|a| (old.pos[v][a] - m.pos[i][a]).abs() < STILL),
        uv(28, m.uv.get(i).copied().flatten()),
        // Blender keeps a normal to about a tenth of a degree
        match (old.normal(v), m.nrm.get(i).copied().flatten()) {
            (Some(a), Some(b)) if ms::dot(b, b) > 0.0 => ms::dot(a, ms::unit(b)) > 0.99995,
            _ => true,
        },
        m.more.get(i).is_none_or(|t| (0..3).all(|k| uv(29 + k, t[k]))),
    ]
}

fn turned(t: [u32; 3]) -> [u32; 3] {
    let k = (0..3).min_by_key(|&k| t[k]).unwrap();
    [t[k], t[(k + 1) % 3], t[(k + 2) % 3]]
}
fn corners(mut t: [u32; 3]) -> [u32; 3] {
    t.sort_unstable();
    t
}

/// Blender takes out a triangle that has the same corners as another (the back of a sheet that is drawn from both sides). Those of `old` that
/// `m` lacks while it has the other, by `old`'s vertices; and whether nothing else of `old` is gone or new.
pub(crate) fn twins(old: &Mesh, m: &GeomMesh) -> (Vec<[u32; 3]>, bool) {
    let mut left: HashMap<[u32; 3], i32> = HashMap::new();
    for t in old.idx.chunks_exact(3) {
        *left.entry(turned([t[0], t[1], t[2]])).or_default() += 1;
    }
    let (mut same, mut here) = (true, std::collections::HashSet::new());
    for t in m.idx.chunks_exact(3) {
        let of = |k: usize| m.from.get(t[k] as usize).copied().flatten();
        let (Some(a), Some(b), Some(c)) = (of(0), of(1), of(2)) else {
            same = false;
            continue;
        };
        here.insert(corners([a, b, c]));
        match left.get_mut(&turned([a, b, c])).filter(|n| **n > 0) {
            Some(n) => *n -= 1,
            None => same = false,
        }
    }
    let mut lost = Vec::new();
    for (t, n) in left.into_iter().filter(|(_, n)| *n > 0) {
        if here.contains(&corners(t)) {
            lost.extend(std::iter::repeat_n(t, n as usize));
        } else if t[0] != t[1] && t[1] != t[2] && t[0] != t[2] {
            same = false;
        }
    }
    lost.sort_unstable();
    (lost, same)
}

/// Blender can't hold the normal of a few corners, those of slivers: 1 to 8 of a piece's tens of thousands come back turned (seen with 4.5 on six
/// vehicles). Where so few differ and nothing about them was moved, they are the ones they were; who shades a piece anew turns many more.
pub(crate) fn settle(old: &Mesh, m: &mut GeomMesh) {
    if m.from.len() != m.pos.len() {
        return;
    }
    let kept: Vec<Option<[bool; 4]>> = (0..m.pos.len()).map(|i| m.from[i].map(|v| still(old, v as usize, m, i))).collect();
    let mut moved = vec![false; m.pos.len()];
    for t in m.idx.chunks_exact(3).filter(|t| t.iter().any(|&i| !kept[i as usize].is_some_and(|k| k[0]))) {
        t.iter().for_each(|&i| moved[i as usize] = true);
    }
    let turned: Vec<usize> = (0..m.pos.len()).filter(|&i| !moved[i] && kept[i].is_some_and(|k| !k[2])).collect();
    if turned.len() <= (m.pos.len() / 1000).max(10) {
        turned.into_iter().for_each(|i| m.nrm[i] = None);
    }
}

/// Where a triangle has the material of another look than its points have, or is new, its points get that look. A point that triangles which
/// keep theirs share with it is there twice then.
pub(crate) fn looks(old: &Mesh, m: &mut GeomMesh) {
    use crate::looks::{LOOKS, of, of_triangle};
    if m.look.len() * 3 != m.idx.len() || m.from.len() != m.pos.len() || old.pos.is_empty() || crate::parts::colours_of(old, 0).is_none() {
        return;
    }
    let n = m.pos.len();
    m.paint = vec![None; n];
    let mut keeps = vec![false; n];
    let mut new: Vec<(usize, usize)> = Vec::new();
    for (t, look) in m.look.iter().enumerate() {
        let c: [u32; 3] = std::array::from_fn(|k| m.idx[3 * t + k]);
        let was = match c.map(|i| m.from[i as usize]) {
            [Some(a), Some(b), Some(c)] => of_triangle(old, [a, b, c]),
            // a new one's corners that are the game's points have what they had
            _ => None,
        };
        match look {
            Some(l) if was != Some(*l) => new.push((t, *l)),
            _ => c.iter().for_each(|&i| keeps[i as usize] = true),
        }
    }
    // (a point, its new look) -> where it is
    let mut at: HashMap<(u32, usize), u32> = HashMap::new();
    for (t, look) in new {
        for k in 3 * t..3 * t + 3 {
            let i = m.idx[k];
            if m.from[i as usize].and_then(|v| crate::parts::colours_of(old, v as usize)).is_some_and(|c| of(c[3]) == look) {
                keeps[i as usize] = true;
                continue;
            }
            let taken = keeps[i as usize] || m.paint[i as usize].is_some_and(|p| of(p) != look);
            m.idx[k] = *at.entry((i, look)).or_insert_with(|| {
                if !taken {
                    m.paint[i as usize] = Some(LOOKS[look].id);
                    return i;
                }
                let i = i as usize;
                m.pos.push(m.pos[i]);
                m.nrm.push(m.nrm[i]);
                m.uv.push(m.uv[i]);
                m.from.push(m.from[i]);
                m.more.push(m.more[i]);
                m.paint.push(Some(LOOKS[look].id));
                keeps.push(false);
                (m.pos.len() - 1) as u32
            });
        }
    }
}

/// Whether `m` is `old` as it was.
pub(crate) fn untouched(old: &Mesh, m: &GeomMesh) -> bool {
    m.from.len() == m.pos.len() && !m.pos.is_empty() && m.paint.iter().all(Option::is_none) && (0..m.pos.len()).all(|i| m.from[i].is_some_and(|v| still(old, v as usize, m, i) == [true; 4])) && twins(old, m).1
}

/// Reads a glb's JSON and its buffer.
fn open(glb: &[u8]) -> Result<(Value, Vec<u8>)> {
    ensure!(glb.len() >= 20 && glb.starts_with(b"glTF"), "not a glTF binary");
    let n = u32::from_le_bytes(glb[12..16].try_into()?) as usize;
    Ok((serde_json::from_slice(glb.get(20..20 + n).context("glTF: JSON chunk cut short")?)?, glb.get(28 + n..).unwrap_or_default().to_vec()))
}

/// How many bytes an element of an accessor has.
fn width(a: &Value) -> Result<usize> {
    let one = match a["componentType"].as_u64() {
        Some(5120 | 5121) => 1,
        Some(5122 | 5123) => 2,
        Some(5125 | 5126) => 4,
        t => anyhow::bail!("glTF: component type {t:?}"),
    };
    let many = match a["type"].as_str() {
        Some("SCALAR") => 1,
        Some("VEC2") => 2,
        Some("VEC3") => 3,
        Some("VEC4") => 4,
        Some("MAT4") => 16,
        t => anyhow::bail!("glTF: accessor type {t:?}"),
    };
    Ok(one * many)
}

/// A material of vicerpf's glTF under the name of what it is.
fn material(was: &Value, look: Option<usize>, model: &crate::parts::Model) -> Value {
    let mut m = was.clone();
    let Some((drawable, shader)) = was["name"].as_str().and_then(ge::piece_named) else { return m };
    let hash = model.shaders.get(drawable).and_then(|s| s.get(shader)).copied();
    let what = match (look, hash) {
        (Some(l), _) => crate::looks::LOOKS[l].name.to_owned(),
        // the wheels' own, after the model's
        _ if drawable >= model.shaders.len().max(1) => if was["pbrMetallicRoughness"]["baseColorFactor"] == json!(crate::vehicle::TYRE) { "Tyre" } else { "Rim" }.to_owned(),
        (_, Some(h)) => crate::looks::shader(h).map_or_else(|| format!("Other {h:08x}"), String::from),
        _ => "Other".to_owned(),
    };
    m["name"] = crate::looks::name(&what, drawable, shader).into();
    // the paint keeps the car's colour, and what has a picture its picture
    if let Some(l) = look.filter(|&l| l > 0 && was["pbrMetallicRoughness"]["baseColorTexture"].is_null()).map(|l| &crate::looks::LOOKS[l]) {
        m["pbrMetallicRoughness"] = json!({ "baseColorFactor": crate::looks::linear(l.colour), "metallicFactor": l.metal, "roughnessFactor": l.rough });
    }
    m
}

/// A part of the model in the file: its name, its skin, and of each primitive (mesh, number) and look the triangles it has.
type Part = ((String, Option<u64>), Vec<((usize, usize), Option<usize>, Vec<[u32; 3]>)>);

/// vicerpf's glTF has a mesh a drawable, of a primitive a material: in Blender the whole car was one thing, with nothing but
/// `drawable0_shader3` to tell its pieces by. This gives each part a node and mesh of its own, named after its bone (`door_dside_f`), as the
/// preview has them, and each material the name of what it is (looks.rs). The points keep all they have, their numbers too, so that `bring`
/// puts the parts together again. `game`: the game's mesh each primitive is.
fn by_part(doc: &mut Value, bin: &[u8], d: &[u8], virt: usize, game: &HashMap<(usize, usize), &Mesh>) -> Result<Vec<u8>> {
    let model = crate::parts::Model::new(d.to_vec(), virt)?;
    let names = crate::parts::Pieces::of(&model);
    // the bytes of an accessor, one element after the other
    let bytes = |doc: &Value, i: u64| -> Result<(usize, Vec<u8>)> {
        let a = &doc["accessors"][i as usize];
        ensure!(a["sparse"].is_null(), "glTF: a sparse accessor");
        let (w, n) = (width(a)?, a["count"].as_u64().context("accessor count")? as usize);
        let v = &doc["bufferViews"][a["bufferView"].as_u64().context("accessor without a buffer view")? as usize];
        let at = (v["byteOffset"].as_u64().unwrap_or(0) + a["byteOffset"].as_u64().unwrap_or(0)) as usize;
        let step = v["byteStride"].as_u64().map_or(w, |s| s as usize);
        let mut out = Vec::with_capacity(w * n);
        for k in 0..n {
            out.extend(bin.get(at + step * k..at + step * k + w).context("glTF: an accessor past the buffer's end")?);
        }
        Ok((w, out))
    };
    let whole = |w: usize, b: &[u8]| -> Vec<u32> {
        b.chunks_exact(w).map(|c| c.iter().rev().fold(0, |n, &x| n << 8 | x as u32)).collect()
    };
    let floats = |b: &[u8]| -> Vec<f32> { b.chunks_exact(4).map(|c| f32::from_le_bytes(c.try_into().unwrap())).collect() };

    let nodes = doc["nodes"].as_array().cloned().unwrap_or_default();
    let mut parts: Vec<Part> = Vec::new();
    for node in nodes.iter().filter(|n| n["mesh"].is_u64()) {
        let (mesh, skin) = (node["mesh"].as_u64().unwrap() as usize, node["skin"].as_u64());
        // (vicerpf's have none, and a part's place would be lost)
        ensure!(["matrix", "translation", "rotation", "scale"].iter().all(|k| node[k].is_null()), "glTF: a mesh that is placed");
        let joints: Vec<String> = skin.and_then(|s| doc["skins"][s as usize]["joints"].as_array()).into_iter().flatten()
            .map(|j| j.as_u64().and_then(|j| nodes[j as usize]["name"].as_str()).unwrap_or("").to_owned()).collect();
        let stem = doc["meshes"][mesh]["name"].as_str().unwrap_or("body").split('.').next().unwrap_or("body").to_owned();
        for (number, p) in doc["meshes"][mesh]["primitives"].as_array().into_iter().flatten().enumerate() {
            let attribute = |name: &str| p["attributes"][name].as_u64().map(|i| bytes(doc, i)).transpose();
            let pos: Vec<[f32; 3]> = floats(&attribute("POSITION")?.context("glTF: a primitive without places")?.1).chunks_exact(3).map(|c| [c[0], c[1], c[2]]).collect();
            if pos.is_empty() {
                continue;
            }
            let four = |v: Vec<u32>| v.chunks_exact(4).map(|c| std::array::from_fn(|k| c[k] as u16)).collect::<Vec<[u16; 4]>>();
            let js = attribute("JOINTS_0")?.map(|(w, b)| four(whole(w / 4, &b)));
            let ws = attribute("WEIGHTS_0")?.map(|(w, b)| if w == 16 { floats(&b) } else { whole(w / 4, &b).into_iter().map(|x| x as f32).collect() })
                .map(|v| v.chunks_exact(4).map(|c| [c[0], c[1], c[2], c[3]]).collect::<Vec<[f32; 4]>>());
            let idx = match p["indices"].as_u64() {
                Some(i) => bytes(doc, i).map(|(w, b)| whole(w, &b))?,
                None => (0..pos.len() as u32).collect(),
            };
            ensure!(idx.iter().all(|&i| (i as usize) < pos.len()), "glTF: a triangle's corner is no vertex");
            let drawable = crate::parts::Pieces::drawable(p["material"].as_u64().and_then(|m| doc["materials"][m as usize]["name"].as_str()));
            let of = |v: u32| Some(names.name(&joints, drawable, &pos, js.as_deref(), ws.as_deref(), v as usize)).filter(|n| !n.is_empty() && n != "body").unwrap_or_else(|| stem.clone());
            let one = (js.is_none() || skin.is_none()).then(|| of(0));
            let mut split: BTreeMap<(String, Option<usize>), Vec<[u32; 3]>> = BTreeMap::new();
            let shader = p["material"].as_u64().and_then(|m| ge::piece_named(doc["materials"][m as usize]["name"].as_str()?)).and_then(|(d, s)| model.shaders.get(d)?.get(s).copied());
            let body = game.get(&(mesh, number)).filter(|_| shader.is_some_and(|s| crate::parts::BODY.contains(&s)));
            for t in idx.chunks_exact(3) {
                let t = [t[0], t[1], t[2]];
                split.entry((one.clone().unwrap_or_else(|| of(t[0])), body.and_then(|m| crate::looks::of_triangle(m, t)))).or_default().push(t);
            }
            for ((name, look), triangles) in split {
                let key = (name, skin);
                match parts.iter_mut().find(|x| x.0 == key) {
                    Some(x) => x.1.push(((mesh, number), look, triangles)),
                    None => parts.push((key, vec![((mesh, number), look, triangles)])),
                }
            }
        }
    }
    parts.sort_by(|a, b| a.0.cmp(&b.0));

    // the file anew, with what the parts, the skins and the pictures have
    let old = doc.clone();
    let (mut out, mut views, mut accessors): (Vec<u8>, Vec<Value>, Vec<Value>) = Default::default();
    let mut view = |bytes: &[u8], target: Option<u32>| -> usize {
        out.resize(out.len().next_multiple_of(4), 0);
        let mut v = json!({ "buffer": 0, "byteOffset": out.len(), "byteLength": bytes.len() });
        if let Some(t) = target {
            v["target"] = t.into();
        }
        out.extend(bytes);
        views.push(v);
        views.len() - 1
    };
    for i in doc["images"].as_array_mut().into_iter().flatten() {
        let Some(v) = i["bufferView"].as_u64().map(|v| &old["bufferViews"][v as usize]) else { continue };
        let (at, n) = (v["byteOffset"].as_u64().unwrap_or(0) as usize, v["byteLength"].as_u64().unwrap_or(0) as usize);
        i["bufferView"] = view(bin.get(at..at + n).context("glTF: a picture past the buffer's end")?, None).into();
    }
    let mut put = |told: &Value, bytes: &[u8], count: usize, target: Option<u32>| -> usize {
        let mut a = told.clone();
        a["bufferView"] = view(bytes, target).into();
        a["count"] = count.into();
        for k in ["byteOffset", "min", "max"] {
            a.as_object_mut().unwrap().remove(k);
        }
        accessors.push(a);
        accessors.len() - 1
    };
    for s in doc["skins"].as_array_mut().into_iter().flatten() {
        if let Some(i) = s["inverseBindMatrices"].as_u64() {
            let a = &old["accessors"][i as usize];
            s["inverseBindMatrices"] = put(a, &bytes(&old, i)?.1, a["count"].as_u64().unwrap_or(0) as usize, None).into();
        }
    }
    let mut read: HashMap<u64, (usize, Vec<u8>)> = HashMap::new();
    let (mut materials, mut list_of): (BTreeMap<(u64, Option<usize>), usize>, Vec<Value>) = Default::default();
    let (mut meshes, mut made, mut boxes) = (Vec::new(), Vec::new(), Vec::new());
    for ((name, skin), prims) in &parts {
        let mut list = Vec::new();
        for ((mesh, number), look, triangles) in prims {
            let mut prim = old["meshes"][mesh]["primitives"][number].clone();
            if let Some(m) = prim["material"].as_u64() {
                prim["material"] = (*materials.entry((m, *look)).or_insert_with(|| {
                    list_of.push(material(&old["materials"][m as usize], *look, &model));
                    list_of.len() - 1
                })).into();
            }
            let mut used: Vec<u32> = triangles.iter().flatten().copied().collect();
            used.sort_unstable();
            used.dedup();
            let idx: Vec<u8> = triangles.iter().flatten().flat_map(|v| (used.binary_search(v).unwrap() as u32).to_le_bytes()).collect();
            prim["indices"] = put(&json!({ "componentType": 5125, "type": "SCALAR" }), &idx, 3 * triangles.len(), Some(34963)).into();
            for (what, at) in prim["attributes"].as_object_mut().context("glTF: a primitive without attributes")? {
                let i = at.as_u64().context("glTF: an attribute without an accessor")?;
                if !read.contains_key(&i) {
                    read.insert(i, bytes(&old, i)?);
                }
                let (w, all) = &read[&i];
                let mine: Vec<u8> = used.iter().flat_map(|&v| &all[w * v as usize..w * (v as usize + 1)]).copied().collect();
                let new = put(&old["accessors"][i as usize], &mine, used.len(), Some(34962));
                *at = new.into();
                if what == "POSITION" {
                    let (mut lo, mut hi) = ([f32::MAX; 3], [f32::MIN; 3]);
                    for (k, x) in floats(&mine).into_iter().enumerate() {
                        (lo[k % 3], hi[k % 3]) = (lo[k % 3].min(x), hi[k % 3].max(x));
                    }
                    boxes.push((new, lo, hi));
                }
            }
            list.push(prim);
        }
        let mut node = json!({ "name": name, "mesh": meshes.len() });
        if let Some(s) = skin {
            node["skin"] = (*s).into();
        }
        made.push(node);
        meshes.push(json!({ "name": name, "primitives": list }));
    }
    for (a, lo, hi) in boxes {
        (accessors[a]["min"], accessors[a]["max"]) = (json!(lo), json!(hi));
    }

    // the bones' nodes, by new numbers, and the parts after them
    let kept: Vec<usize> = (0..nodes.len()).filter(|&i| nodes[i]["mesh"].is_null()).collect();
    let to = |v: &Value| -> Option<Value> { kept.binary_search(&(v.as_u64()? as usize)).ok().map(Value::from) };
    let list = |v: &Value| -> Value { v.as_array().into_iter().flatten().filter_map(to).collect::<Vec<_>>().into() };
    let mut all: Vec<Value> = kept.iter().map(|&i| nodes[i].clone()).collect();
    for n in all.iter_mut().filter(|n| n["children"].is_array()) {
        n["children"] = list(&n["children"]);
        if n["children"].as_array().is_some_and(Vec::is_empty) {
            n.as_object_mut().unwrap().remove("children");
        }
    }
    for s in doc["skins"].as_array_mut().into_iter().flatten() {
        s["joints"] = list(&s["joints"]);
        if let Some(root) = to(&s["skeleton"]) {
            s["skeleton"] = root;
        }
    }
    let first = all.len();
    for (i, s) in doc["scenes"].as_array_mut().into_iter().flatten().enumerate() {
        let mut roots = list(&s["nodes"]);
        if i == 0 {
            roots.as_array_mut().unwrap().extend((first..first + made.len()).map(Value::from));
        }
        s["nodes"] = roots;
    }
    all.extend(made);
    if !list_of.is_empty() {
        doc["materials"] = list_of.into();
    }
    (doc["nodes"], doc["meshes"], doc["accessors"], doc["bufferViews"]) = (all.into(), meshes.into(), accessors.into(), views.into());
    Ok(out)
}

/// vicerpf's glTF `raw` of the model `d` with all the module's description says.
pub fn export(raw: &[u8], d: &[u8], virt: usize) -> Result<(Vec<u8>, Value, Vec<u64>)> {
    let l = ge::layout(d, virt)?;
    let numbers = Numbers::of(d, virt, &l)?;
    let prims = ge::read_glb(raw)?;
    let own = ge::own_prims(d, &l, &prims, false);
    let (mut doc, mut bin) = open(raw)?;
    // the colours the preview shows them with: what the paint's shader names as its picture is none
    doc["materials"] = open(&crate::vehicle::finish(raw, d, virt, None, None)?.0)?.0["materials"].take();
    let meshes: Vec<(usize, usize, Mesh)> = numbers.runs.iter().map(|&(b, first, _)| Ok((b, first, ms::read(d, virt, l.buffers[b].g)?))).collect::<Result<_>>()?;
    let last = meshes.iter().flat_map(|m| m.2.streams.iter().map(|s| s.slot)).filter(|s| (28..=31).contains(s)).max().unwrap_or(28);
    let mut put = |doc: &mut Value, bytes: Vec<u8>, count: usize, mut told: Value| -> Result<Value> {
        bin.resize(bin.len().next_multiple_of(4), 0);
        let views = doc["bufferViews"].as_array_mut().context("glTF without buffers")?;
        views.push(json!({ "buffer": 0, "byteOffset": bin.len(), "byteLength": bytes.len(), "target": 34962 }));
        told["bufferView"] = (views.len() - 1).into();
        told["count"] = count.into();
        bin.extend(bytes);
        let accessors = doc["accessors"].as_array_mut().context("glTF without accessors")?;
        accessors.push(told);
        Ok((accessors.len() - 1).into())
    };
    let floats = |uvs: Vec<[f32; 2]>| uvs.into_iter().flatten().flat_map(f32::to_le_bytes).collect::<Vec<u8>>();
    let (mut pieces, mut vertices, mut left_out) = (0, 0, Vec::new());
    for (b, first, m) in &meshes {
        let Some(pi) = own[*b] else {
            if l.buffers[*b].used > 0 {
                left_out.push(*b);
            }
            continue;
        };
        let (n, (mesh, number)) = (prims[pi].positions.len(), prims[pi].from);
        (pieces, vertices) = (pieces + 1, vertices + n);
        let mut sets = vec![(NUMBERS, (0..n).map(|v| [(first + v) as f32, numbers.mark(first + v)]).collect::<Vec<_>>())];
        if prims[pi].uvs.is_none() {
            sets.push((0, vec![[0.0; 2]; n]));
        }
        // each piece has all the sets the model has, so that pieces joined in Blender keep theirs apart
        sets.extend((29..=last).map(|slot| (slot - 28 + NUMBERS, m.uv_set(slot).map_or_else(|| vec![[0.0; 2]; n], |u| u[..n].to_vec()))));
        let mut attributes = Vec::new();
        for (set, uvs) in sets {
            attributes.push((format!("TEXCOORD_{set}"), put(&mut doc, floats(uvs), n, json!({ "componentType": 5126, "type": "VEC2" }))?));
        }
        for s in m.streams.iter().filter(|s| (24..=26).contains(&s.slot) && s.size == 4) {
            attributes.push((format!("_GAME_COLOR_{}", s.slot), put(&mut doc, s.data[..4 * n].to_vec(), n, json!({ "componentType": 5121, "normalized": true, "type": "VEC4" }))?));
        }
        let to = &mut doc["meshes"][mesh]["primitives"][number]["attributes"];
        attributes.into_iter().for_each(|(name, at)| to[name] = at);
    }
    ensure!(pieces > 0, "the glTF is not of this model");
    ensure!(left_out.is_empty(), "{} pieces of the model are not in its glTF", left_out.len());

    // the shaders, as far as they are known
    let res = sixng_core::resource::Resource { sys: d[..virt.min(d.len())].to_vec(), gfx: Vec::new(), gfx_base: 0 };
    let (shaders, names) = (sixng_core::drawable::find_shaders(&res), crate::vehicle::shader_names(d, virt));
    let mut textures = Vec::new();
    for m in doc["materials"].as_array_mut().into_iter().flatten() {
        let Some((drawable, shader)) = m["name"].as_str().and_then(ge::piece_named) else { continue };
        let Some(name) = names.get(drawable).and_then(|n| n.get(shader)) else { continue };
        let mut told = json!({ "shader": format!("{name:08x}") });
        // the reader knows one list of shaders: the first drawable's
        if let Some(s) = shaders.get(shader).filter(|s| u32::from_str_radix(s.name_hash.trim_start_matches("0x"), 16) == Ok(*name)) {
            told["textures"] = s.textures.iter().map(|t| (t.param_hash.clone(), json!(t.hash64))).collect::<serde_json::Map<_, _>>().into();
            told["constants"] = s.constants.iter().filter_map(|c| Some((c.hash.clone(), c.json()?))).collect::<serde_json::Map<_, _>>().into();
            textures.extend(s.textures.iter().filter_map(|t| u64::from_str_radix(&t.hash64, 16).ok()).filter(|h| *h != 0));
        }
        m["extras"]["game"] = told;
    }
    textures.sort_unstable();
    textures.dedup();

    let game: HashMap<(usize, usize), &Mesh> = meshes.iter().filter_map(|(b, _, m)| Some((prims[own[*b]?].from, m))).collect();
    let mut bin = by_part(&mut doc, &bin, d, virt, &game)?;
    bin.resize(bin.len().next_multiple_of(4), 0);
    doc["buffers"][0]["byteLength"] = json!(bin.len());
    let mut text = serde_json::to_vec(&doc)?;
    text.resize(text.len().next_multiple_of(4), b' ');
    ensure!(28 + text.len() + bin.len() <= u32::MAX as usize, "the model is over 4 GiB");
    let head = |n: usize| (n as u32).to_le_bytes();
    let out = [b"glTF\x02\0\0\0", &head(28 + text.len() + bin.len())[..], &head(text.len()), b"JSON", &text, &head(bin.len()), b"BIN\0", &bin].concat();
    Ok((out, json!({ "pieces": pieces, "parts": doc["meshes"].as_array().map_or(0, Vec::len), "vertices": vertices, "sets": last - 27, "key": format!("{:016x}", numbers.seed) }), textures))
}

/// Writes the textures as `<number>.png` into `folder`: a mod's own from its folder, the rest from the game. Returns how many, and which weren't found.
pub fn write_textures(game: &Path, own: Option<&Path>, textures: &[u64], folder: &Path) -> Result<(usize, Vec<String>)> {
    use rayon::prelude::*;
    std::fs::create_dir_all(folder)?;
    let mine = own.map(crate::vehicle::pictures_in).transpose()?.unwrap_or_default();
    let stores = sixng_core::ttpf::global(game);
    let missing: Vec<String> = textures.par_iter().filter_map(|h| {
        let (name, to) = (format!("{h:016x}"), folder.join(format!("{h:016x}.png")));
        let done = match mine.get(&name) {
            Some(png) => std::fs::copy(png, &to).is_ok(),
            None => stores.get(*h).is_some_and(|(store, t)| {
                let made = store.data(t).and_then(|data| sixng_core::ttpf::decode_rgba(t, &data, 0));
                made.is_ok_and(|(rgba, w, h)| image::RgbaImage::from_raw(w, h, rgba).is_some_and(|p| p.save(&to).is_ok()))
            }),
        };
        (!done).then_some(name)
    }).collect();
    Ok((textures.len() - missing.len(), missing))
}

/// The models an edited glTF can be of: `now` first, then the older ones kept beside it. The one its numbers are of, with how many vertices
/// say so.
pub fn origin(glb: &[u8], models: Vec<(PathBuf, Vec<u8>, usize)>) -> Result<Option<(PathBuf, Vec<u8>, usize)>> {
    let mut prims = ge::read_glb(glb)?;
    let mut best: Option<(usize, (PathBuf, Vec<u8>, usize))> = None;
    for m in models {
        prims.iter_mut().for_each(|p| p.ids.clear());
        let n = number(&m.1, m.2, &mut prims)?;
        if n > best.as_ref().map_or(0, |b| b.0) {
            best = Some((n, m));
        }
    }
    Ok(best.map(|b| b.1))
}

/// Whether most of a glTF's own vertices have a number and a mark, of whatever model.
pub fn numbered(glb: &[u8]) -> Result<bool> {
    let (mut with, mut all) = (0, 0);
    for p in ge::read_glb(glb)? {
        all += p.positions.len();
        let whole = |x: f32, most: f32| x == x.round() && (0.0..most).contains(&x);
        with += p.sets.iter().filter(|s| s.0 > 0).map(|s| s.1.iter().filter(|uv| whole(uv[0], MOST as f32) && whole(uv[1], (1 << 20) as f32) && uv[1] > 1.0).count()).max().unwrap_or(0);
    }
    Ok(with * 4 > all)
}

/// Puts an edited glTF of [`export`] back into the model it is of. None when its vertices have no numbers of this model.
pub fn bring(d: &[u8], virt: usize, glb: &[u8]) -> Result<Option<(Vec<u8>, ge::ReplaceReport)>> {
    let mut prims = ge::read_glb(glb)?;
    if number(d, virt, &mut prims)? == 0 {
        return Ok(None);
    }
    let mut new = d.to_vec();
    let mut report = ge::replace_prims(&mut new, virt, &prims, 0, true)?;
    if report.replaced + report.cleared > 0 {
        ge::keep_shape(&mut new, virt, d)?;
    }
    report.changed = new != d;
    Ok(Some((new, report)))
}

/// Keeps a model in `folder` as `<entry's file>.<what it is>.base`.
pub fn keep(folder: &Path, entry: &str, model: &[u8]) -> Result<()> {
    let key = model.iter().fold(0xCBF2_9CE4_8422_2325u64, |h, &b| (h ^ b as u64).wrapping_mul(0x100_0000_01B3));
    let to = folder.join(format!("{}.{key:016x}.base", entry.rsplit('/').next().unwrap_or(entry)));
    if !to.exists() {
        std::fs::create_dir_all(folder)?;
        std::fs::write(&to, model).with_context(|| format!("writing {}", to.display()))?;
    }
    Ok(())
}

/// How a model differs from another of the same: per geometry in high detail, what changed. For checks.
pub fn compare(a: &[u8], b: &[u8], virt: usize) -> Result<Value> {
    let (la, lb) = (ge::layout(a, virt)?, ge::layout(b, virt)?);
    let mut out = BTreeMap::new();
    for g in ge::high(&la) {
        let (x, y) = (ms::read(a, virt, la.buffers[g].g)?, ms::read(b, virt, lb.buffers[g].g)?);
        let streams: Vec<usize> = x.streams.iter().zip(&y.streams).filter(|(s, t)| s.data != t.data).map(|(s, _)| s.slot).collect();
        if x.pos != y.pos || x.idx != y.idx || !streams.is_empty() {
            // of the new vertices, those that are one of the old in every byte
            let whole = |m: &Mesh, v: usize| (m.pos[v].map(|p| (p * 10_000.0).round() as i32), m.streams.iter().flat_map(|s| s.data[s.size * v..s.size * (v + 1)].iter().copied()).collect::<Vec<u8>>());
            let old: std::collections::HashSet<_> = (0..x.pos.len()).map(|v| whole(&x, v)).collect();
            let kept = (0..y.pos.len()).filter(|&v| old.contains(&whole(&y, v))).count();
            out.insert(g.to_string(), json!({ "kept": kept, "vertices": [x.pos.len(), y.pos.len()], "triangles": [x.idx.len() / 3, y.idx.len() / 3], "streams": streams }));
        }
    }
    Ok(json!({ "geometries": ge::high(&la).len(), "changed": out, "shaders": a[..virt] == b[..virt] }))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn numbers() -> Numbers {
        Numbers { seed: 77, runs: vec![(4, 0, 1000), (9, 1000, 65_000)] }
    }

    #[test]
    fn a_number_is_only_its_own() {
        let n = numbers();
        let uv = |k: usize| [k as f32, n.mark(k)];
        assert_eq!([n.read(uv(0)), n.read(uv(999)), n.read(uv(1000)), n.read(uv(65_999))], [Some((4, 0)), Some((4, 999)), Some((9, 0)), Some((9, 64_999))]);
        assert_eq!(n.read(uv(66_000)), None);
        // Blender has a picture's v from below
        assert!((0..66_000).all(|k| { let u = uv(k); n.read([u[0], 1.0 - (1.0 - u[1])]) == n.read(u) }));
        // the middle of an edge is neither end nor another point
        assert_eq!((0..998).filter(|&k| { let (a, b) = (uv(k), uv(k + 2)); n.read([(a[0] + b[0]) / 2.0, (a[1] + b[1]) / 2.0]).is_some() }).count(), 0);
        // nor is another model's
        let other = Numbers { seed: 78, runs: n.runs.clone() };
        assert!((0..66_000).filter(|&k| other.read(uv(k)).is_some()).count() < 3);
    }

    fn sheet() -> Mesh {
        // two triangles, the first also from behind, and one without a size
        let pos = vec![[0.0, 0.0, 0.0], [1.0, 0.0, 0.0], [1.0, 1.0, 0.0], [0.0, 1.0, 0.0]];
        Mesh { pos, streams: Vec::new(), idx: vec![0, 1, 2, 0, 2, 3, 2, 1, 0, 3, 3, 1], follows: None }
    }
    fn back(idx: Vec<u32>, from: Vec<Option<u32>>) -> GeomMesh {
        let pos = from.iter().map(|v| v.map_or([0.5; 3], |v| sheet().pos[v as usize])).collect();
        GeomMesh { pos, idx, from, ..Default::default() }
    }

    #[test]
    fn another_material_is_another_look() {
        // paint, paint, plastic, paint
        let mut old = sheet();
        old.idx.truncate(6);
        old.streams.push(ms::Stream { slot: 24, size: 4, format: 0, data: [1, 0, 7, 0].iter().flat_map(|&id| [0, 0, 0, id]).collect() });
        let file = |look: [usize; 2]| {
            let mut m = back(vec![0, 1, 2, 2, 3, 0], (0..4).map(Some).collect());
            (m.nrm, m.uv, m.more, m.look) = (vec![None; 4], vec![None; 4], vec![[None; 3]; 4], look.map(Some).to_vec());
            looks(&old, &mut m);
            m
        };
        // a corner of another look is no change of the triangle's
        let same = file([0, 0]);
        assert!(same.paint.iter().all(Option::is_none) && untouched(&old, &same));
        // the second one chrome: the two points it shares with the first are there twice
        let m = file([0, 4]);
        assert!(!untouched(&old, &m));
        assert_eq!((m.pos.len(), &m.idx[..3]), (6, &[0, 1, 2][..]));
        let id = |i: u32| m.paint[i as usize];
        assert_eq!((m.idx[..3].iter().map(|&i| id(i)).collect::<Vec<_>>(), m.idx[3..].iter().map(|&i| id(i)).collect::<Vec<_>>()), (vec![None; 3], vec![Some(0x0b); 3]));
        assert_eq!(m.idx[3..].iter().map(|&i| m.from[i as usize]).collect::<Vec<_>>(), [Some(2), Some(3), Some(0)]);
        // all plastic: the point that is has nothing to change
        assert_eq!(file([1, 1]).paint, [Some(7), Some(7), None, Some(7)]);
    }

    #[test]
    fn what_blender_leaves_out_is_no_edit() {
        // turned, in another order, a corner there twice, without the back and the one of no size
        let same = back(vec![4, 1, 3, 1, 2, 0], vec![Some(0), Some(1), Some(2), Some(3), Some(0)]);
        assert!(!untouched(&sheet(), &same), "0 1 3 is no triangle of the sheet");
        let same = back(vec![2, 4, 1, 3, 0, 2], vec![Some(0), Some(1), Some(2), Some(3), Some(0)]);
        assert!(untouched(&sheet(), &same));
        assert_eq!(twins(&sheet(), &same).0, vec![[0, 2, 1]]);
        // one taken out, one new, a point moved
        assert!(!untouched(&sheet(), &back(vec![0, 1, 2], vec![Some(0), Some(1), Some(2)])));
        assert!(!untouched(&sheet(), &back(vec![0, 1, 2, 0, 2, 3, 0, 1, 4], vec![Some(0), Some(1), Some(2), Some(3), None])));
        let mut moved = same;
        moved.pos[0][2] += 0.001;
        assert!(!untouched(&sheet(), &moved));
    }

    /// Research: the shaders of the game's vehicles in high detail, by how many have them, and the parts they are on.
    #[test]
    #[ignore = "needs the game"]
    fn shaders_of_the_vehicles() {
        use rayon::prelude::*;
        let game = PathBuf::from(std::env::var("VCS_GAME").unwrap());
        let reader = crate::toc::Reader::new(&game, std::env::var("VCS_NAMES").ok().map(PathBuf::from)).unwrap();
        let all: Vec<String> = std::fs::read_to_string(std::env::var("VCS_LIST").unwrap()).unwrap().lines().map(String::from).collect();
        let each: Vec<HashMap<u32, HashMap<String, usize>>> = all.par_iter().filter_map(|e| {
            let m = crate::parts::Model::open(&reader, &game, e).ok()?;
            let mut out: HashMap<u32, HashMap<String, usize>> = HashMap::new();
            for (g, shader) in m.level(0) {
                let x = m.mesh(g).ok()?;
                for t in x.idx.chunks_exact(3) {
                    *out.entry(shader).or_default().entry(m.bone_name(x.triangle_bone(t).or(x.follows))).or_default() += 1;
                }
            }
            Some(out)
        }).collect();
        let mut sum: HashMap<u32, (usize, usize, HashMap<String, usize>)> = HashMap::new();
        for (shader, bones) in each.iter().flatten() {
            let s = sum.entry(*shader).or_default();
            (s.0, s.1) = (s.0 + 1, s.1 + bones.values().sum::<usize>());
            bones.iter().for_each(|(b, n)| *s.2.entry(b.clone()).or_default() += n);
        }
        let mut sum: Vec<_> = sum.into_iter().collect();
        sum.sort_by_key(|s| std::cmp::Reverse(s.1.1));
        println!("== {} models", each.len());
        for (shader, (cars, triangles, bones)) in sum {
            let mut b: Vec<_> = bones.into_iter().collect();
            b.sort_by_key(|b| std::cmp::Reverse(b.1));
            println!("== {shader:08x} on {cars}, {triangles} triangles: {:?}", b.iter().take(9).map(|b| &b.0).collect::<Vec<_>>());
        }
    }
}
