//! A model of the game saved into a folder of the user's: the .glb with its pictures beside it.

use std::path::{Path, PathBuf};

use anyhow::{Context, Result};
use serde_json::json;
use sixng_core::export::Workspace;

/// A member of a drawable dictionary of `archive` as a .glb with its textures beside it, exported by SixNG into the
/// work folder: `key` is a model's key (the dictionary's offset, and above 40 bits the member's place from 1).
/// Returns the .glb and the member's name.
pub fn member_glb(game: &Path, work: &Path, archive: &str, key: u64) -> Result<(PathBuf, String)> {
    let space = Workspace::new(game, work);
    let a = space.resolve(archive)?;
    let index = space.load_index(&a)?;
    let off = key & ((1 << 40) - 1);
    let e = index.entries.iter().find(|e| e.off == off).with_context(|| format!("{archive} has no entry at {off:#x}: open the map again"))?;
    let place = (key >> 40) as usize;
    let member = e.members.get(place.wrapping_sub(1)).with_context(|| format!("{} has no member {place}", e.id))?.clone();
    let selected = sixng_core::export::member_entry(e, &member)?;
    let dir = work.join("exports").join("members");
    let options = sixng_core::export::ExportOptions {
        out: dir.clone(), png: true, dds: false, raw: false, force: true, skip_embedded_textures: false, body_shape: Vec::new(), head_skin: 0, paint: None,
        tex_remap: Default::default(), ped_tints: Default::default(), part_skins: Default::default(), part_remap: Default::default(), part_colours: Default::default(),
        link_store: false, lean: true,
    };
    let item = sixng_core::export::export_entry(&a, &selected, &options)?;
    anyhow::ensure!(item.error.is_none(), "{member}: {}", item.error.unwrap_or_default());
    let glb = item.files.iter().find(|f| f.to_ascii_lowercase().ends_with(".glb")).with_context(|| format!("{member}: no model was written"))?;
    let glb = if Path::new(glb).is_absolute() { PathBuf::from(glb) } else { dir.join(glb) };
    anyhow::ensure!(glb.is_file(), "{member}: {} is missing", glb.display());
    Ok((glb, member))
}

/// `glb` written into `out` as `<name>.glb`, the pictures it links to copied into `out/textures` and its links
/// pointed there, so the folder holds all of it. Returns the .glb written and how many pictures went with it.
pub fn place_glb(glb: &Path, out: &Path, name: &str) -> Result<(PathBuf, usize)> {
    let bytes = std::fs::read(glb)?;
    anyhow::ensure!(bytes.len() >= 20 && &bytes[..4] == b"glTF", "{} is not a .glb", glb.display());
    let n = u32::from_le_bytes(bytes[12..16].try_into()?) as usize;
    let mut j: serde_json::Value = serde_json::from_slice(&bytes[20..20 + n])?;
    let rest = &bytes[20 + n..];
    let from = glb.parent().context("a .glb without a folder")?;
    let mut copied = std::collections::HashSet::new();
    std::fs::create_dir_all(out)?;
    for image in j["images"].as_array_mut().into_iter().flatten() {
        let Some(uri) = image["uri"].as_str().map(str::to_string) else { continue };
        let source = from.join(uri.replace('/', std::path::MAIN_SEPARATOR_STR));
        let file = Path::new(&uri).file_name().context("a picture without a name")?.to_string_lossy().into_owned();
        if source.is_file() && copied.insert(file.clone()) {
            std::fs::create_dir_all(out.join("textures"))?;
            std::fs::copy(&source, out.join("textures").join(&file))?;
        }
        image["uri"] = json!(format!("textures/{file}"));
    }
    let mut chunk = serde_json::to_vec(&j)?;
    while chunk.len() % 4 != 0 {
        chunk.push(b' ');
    }
    let mut b = Vec::with_capacity(20 + chunk.len() + rest.len());
    b.extend_from_slice(b"glTF");
    b.extend_from_slice(&2u32.to_le_bytes());
    b.extend_from_slice(&((20 + chunk.len() + rest.len()) as u32).to_le_bytes());
    b.extend_from_slice(&(chunk.len() as u32).to_le_bytes());
    b.extend_from_slice(b"JSON");
    b.extend_from_slice(&chunk);
    b.extend_from_slice(rest);
    let safe: String = name.chars().map(|c| if c.is_ascii_alphanumeric() || c == '_' || c == '-' { c } else { '_' }).collect();
    let target = out.join(format!("{safe}.glb"));
    std::fs::write(&target, b)?;
    Ok((target, copied.len()))
}
