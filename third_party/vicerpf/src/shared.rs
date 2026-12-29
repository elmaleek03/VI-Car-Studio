//! Mods in one DLL (the export of VICS and Vice City Studio for the Windows launchers): the mod loader (modloader/), and behind it this program and the
//! mod's files. `mod shared` is what the loader starts before the game: it builds the archives of all such mods in a mods
//! folder together, as two cars change the same archives, with the mods Vice City Studio installed there.
//!
//! The file ends with 48 bytes: `VCSDLL01`, the version of the studio that made it, where this program begins and its length,
//! where the mod begins and its length (u64, little endian). The mod is gzip: `vcs1`, then files, each the length of its path
//! (u32), its path, its time (u64, ns since 1970), its length (u64) and its bytes; a path of no length ends them. It is what
//! a PengVIn export holds (pengvin/loader/src/carried.rs); the mod's own files are in `mod/`.

use crate::{mods, Ctx};
use anyhow::{bail, ensure, Context, Result};
use flate2::read::GzDecoder;
use std::fmt::Write as _;
use std::fs::{self, File};
use std::io::{self, BufReader, Read, Seek, SeekFrom, Take};
use std::path::{Component, Path, PathBuf};
use std::time::{Duration, UNIX_EPOCH};

const MARK: &[u8; 8] = b"VCSDLL01";
const END: u64 = 48;
/// In the mods folder: what is built. A folder, which no port takes for a mod.
const BUILT: &str = "vcs-shared";

/// A DLL that carries a mod.
struct Carrier { id: String, file: PathBuf, version: u64, at: u64, len: u64 }

fn word<const N: usize>(from: &mut impl Read) -> io::Result<[u8; N]> {
    let mut b = [0; N];
    from.read_exact(&mut b)?;
    Ok(b)
}

/// What `file` carries; none when it is some other DLL.
fn carrier(file: &Path) -> io::Result<Option<Carrier>> {
    let mut f = File::open(file)?;
    let size = f.metadata()?.len();
    if size < END { return Ok(None); }
    f.seek(SeekFrom::Start(size - END))?;
    if &word::<8>(&mut f)? != MARK { return Ok(None); }
    let mut n = || word(&mut f).map(u64::from_le_bytes);
    let (version, _, _, at, len) = (n()?, n()?, n()?, n()?, n()?);
    if at.checked_add(len).and_then(|e| e.checked_add(END)) != Some(size) { return Ok(None); }
    let id = file.file_stem().unwrap_or_default().to_string_lossy().into_owned();
    Ok(Some(Carrier { id, file: file.to_owned(), version, at, len }))
}

/// Whether Coroq has the DLL `name` switched on: `list` is its `COROQ_MODS`, names between semicolons or `all`. Other ports
/// set none, and rename or move what is switched off. modloader/shared.cpp asks the same.
fn switched_on(list: Option<&str>, name: &str) -> bool {
    match list {
        None | Some("") => true,
        Some(l) => l.eq_ignore_ascii_case("all") || l.split(';').any(|n| n.trim().to_lowercase() == name.to_lowercase()),
    }
}

/// The mods in the folder, by name whatever its case: later ones win. One switched off is called `.dll.disabled`, or not in
/// Coroq's list.
fn carriers(dir: &Path) -> Result<Vec<Carrier>> {
    let mut out = Vec::new();
    let list = std::env::var("COROQ_MODS").ok();
    for e in fs::read_dir(dir).with_context(|| format!("reading {}", dir.display()))? {
        let p = e?.path();
        if p.extension().is_some_and(|e| e.eq_ignore_ascii_case("dll")) && p.is_file()
            && switched_on(list.as_deref(), &p.file_name().unwrap_or_default().to_string_lossy()) {
            // one that can't be read is not loaded either
            out.extend(carrier(&p).ok().flatten());
        }
    }
    out.sort_by_key(|c| c.id.to_lowercase());
    Ok(out)
}

/// Writes the mod's files into the folder `to`. Read to its end, where its sum is checked.
fn unpack(c: &Carrier, to: &Path) -> Result<()> {
    let mut f = File::open(&c.file)?;
    f.seek(SeekFrom::Start(c.at))?;
    let mut rest: GzDecoder<BufReader<Take<File>>> = GzDecoder::new(BufReader::with_capacity(1 << 16, f.take(c.len)));
    ensure!(&word::<4>(&mut rest)? == b"vcs1", "it was made by a newer Vice City Studio");
    loop {
        let len = u32::from_le_bytes(word(&mut rest)?) as usize;
        if len == 0 { break; }
        ensure!(len <= 4096, "it is damaged");
        let mut path = vec![0; len];
        rest.read_exact(&mut path)?;
        let path = String::from_utf8(path).ok().context("it is damaged")?;
        // it stays in the folder it is unpacked to
        ensure!(!path.contains(['\\', ':']) && Path::new(&path).components().all(|c| matches!(c, Component::Normal(_))), "a file in it has a path that leads elsewhere");
        let (time, len) = (u64::from_le_bytes(word(&mut rest)?), u64::from_le_bytes(word(&mut rest)?));
        let mut bytes = (&mut rest).take(len);
        // the mod only: never a program
        let got = if path.starts_with("mod/") {
            let path = to.join(&path);
            path.parent().map_or(Ok(()), fs::create_dir_all)?;
            let mut out = File::create(&path)?;
            let got = io::copy(&mut bytes, &mut out)?;
            // the times tell which archives are as they were
            out.set_modified(UNIX_EPOCH + Duration::from_nanos(time))?;
            got
        } else {
            io::copy(&mut bytes, &mut io::sink())?
        };
        ensure!(got == len, "it is damaged");
    }
    ensure!(rest.read(&mut [0])? == 0, "it is damaged");
    Ok(())
}

/// A line for a file, that changes with it.
fn line(out: &mut String, path: &Path) {
    let of = fs::metadata(path).ok().map(|m| (m.len(), m.modified().ok().and_then(|t| t.duration_since(UNIX_EPOCH).ok())));
    let _ = writeln!(out, "{}\t{of:?}", path.display());
}

/// Every file under `dir`, by its path from there.
fn under(dir: &Path, rel: &Path, out: &mut Vec<PathBuf>) -> io::Result<()> {
    let at = dir.join(rel);
    if !at.exists() { return Ok(()); }
    for e in fs::read_dir(at)? {
        let e = e?;
        let rel = rel.join(e.file_name());
        if e.file_type()?.is_dir() { under(dir, &rel, out)? } else { out.push(rel) }
    }
    Ok(())
}

/// What the archives were built from: they are good as long as this stays the same.
fn stamp(game: &Path, dir: &Path, mods: &[Carrier]) -> io::Result<String> {
    let mut out = format!("{}\n", mods.iter().map(|m| m.version).max().unwrap_or(0));
    line(&mut out, &game.join("appxmanifest.xml"));
    line(&mut out, &dir.join("vicerpf/mods.json"));
    for m in mods { line(&mut out, &m.file); }
    let (rpf, mut files) = (dir.join(BUILT).join("rpf"), Vec::new());
    under(&rpf, Path::new(""), &mut files)?;
    files.sort();
    for f in files {
        line(&mut out, &rpf.join(&f));
        line(&mut out, &game.join(&f));
    }
    Ok(out)
}

fn ready(mods: &[Carrier]) {
    println!("ready\t{}", mods.iter().map(|m| m.id.as_str()).collect::<Vec<_>>().join(", "));
}

/// Whether nothing changed since the archives were built. Then that is said, and nothing else is needed: neither the game's
/// program nor a list of names is read for it.
pub fn unchanged(game: &Path, dir: &Path) -> Result<bool> {
    let mods = carriers(dir)?;
    let same = !mods.is_empty() && fs::read_to_string(dir.join(BUILT).join("stamp")).is_ok_and(|was| stamp(game, dir, &mods).is_ok_and(|now| now == was));
    if same { ready(&mods); }
    Ok(same)
}

/// A folder that goes when this does.
struct Gone(PathBuf);
impl Drop for Gone {
    fn drop(&mut self) { let _ = fs::remove_dir_all(&self.0); }
}

/// Builds the archives. A mod that can't be used is left out and said, `skipped<tab>which<tab>why`; ends with `ready<tab>the mods`.
pub fn shared(ctx: &Ctx, game: &Path, dir: &Path) -> Result<()> {
    let mods = carriers(dir)?;
    ensure!(!mods.is_empty(), "no mod in one DLL is in {}", dir.display());
    let built = dir.join(BUILT);
    let stamped = built.join("stamp");
    match fs::remove_file(&stamped) {
        Err(e) if e.kind() != io::ErrorKind::NotFound => bail!("{}: {e}", stamped.display()),
        _ => {}
    }
    let all = Gone(built.join("unpacked"));
    drop(Gone(all.0.clone()));
    let (mut dirs, mut left_out) = (Vec::new(), 0);
    for m in &mods {
        let to = all.0.join(&m.id);
        match unpack(m, &to) {
            Ok(()) => dirs.push(to.join("mod")),
            Err(e) if e.chain().any(|c| c.downcast_ref::<io::Error>().is_some_and(|e| e.kind() == io::ErrorKind::StorageFull)) => return Err(e),
            Err(e) => {
                left_out += 1;
                println!("skipped\t{}\t{e:#}. Get its file again", m.id);
            }
        }
    }
    let studio = Some(dir).filter(|d| d.join("vicerpf/mods.json").is_file());
    left_out += mods::combine(ctx, game, &built, studio, &dirs)?;
    // one left out is tried, and said, again next time
    if left_out == 0 {
        fs::write(&stamped, stamp(game, dir, &mods)?)?;
    }
    ready(&mods);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::Write;

    fn carrying(at: &Path, files: &[(&str, &[u8])]) {
        let mut z = flate2::write::GzEncoder::new(Vec::new(), flate2::Compression::fast());
        z.write_all(b"vcs1").unwrap();
        for (p, b) in files {
            z.write_all(&(p.len() as u32).to_le_bytes()).unwrap();
            z.write_all(p.as_bytes()).unwrap();
            z.write_all(&1_700_000_000_123_456_700u64.to_le_bytes()).unwrap();
            z.write_all(&(b.len() as u64).to_le_bytes()).unwrap();
            z.write_all(b).unwrap();
        }
        z.write_all(&[0; 4]).unwrap();
        let z = z.finish().unwrap();
        let mut out = b"the loader".to_vec();
        out.extend(&z);
        out.extend(MARK);
        for n in [7, 10, 0, 10, z.len() as u64] { out.extend(n.to_le_bytes()); }
        fs::write(at, out).unwrap();
    }

    fn temp(name: &str) -> PathBuf {
        let d = std::env::temp_dir().join(format!("vicerpf-shared-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&d);
        fs::create_dir_all(&d).unwrap();
        d
    }

    #[test]
    fn unpacks_a_mod_and_refuses_a_bad_one() {
        let d = temp("unpack");
        let (f, to) = (d.join("car.dll"), d.join("to"));
        carrying(&f, &[("vicerpf-1", b"tool"), ("mod/a.rpf/x", b"one"), ("mod/empty", b"")]);
        unpack(&carrier(&f).unwrap().unwrap(), &to).unwrap();
        assert!(!to.join("vicerpf-1").exists() && to.join("mod/empty").is_file());
        assert_eq!(fs::read(to.join("mod/a.rpf/x")).unwrap(), b"one");
        assert_eq!(fs::metadata(to.join("mod/a.rpf/x")).unwrap().modified().unwrap().duration_since(UNIX_EPOCH).unwrap().as_nanos(), 1_700_000_000_123_456_700);
        let good = fs::read(&f).unwrap();
        fs::write(&f, &good[..good.len() - 9]).unwrap();
        assert!(carrier(&f).unwrap().is_none(), "a part of a download");
        let mut other = good.clone();
        let at = other.len() - 48 - 8;
        other[at] ^= 1;
        fs::write(&f, &other).unwrap();
        assert!(unpack(&carrier(&f).unwrap().unwrap(), &to).is_err(), "its sum is wrong");
        for path in ["mod/../../x", "mod\\x", "/x", "mod/c:x", "C:/x"] {
            carrying(&f, &[(path, b"x")]);
            assert!(unpack(&carrier(&f).unwrap().unwrap(), &to).is_err(), "{path}");
        }
        let _ = fs::remove_dir_all(d);
    }

    #[test]
    fn takes_only_what_coroq_has_on() {
        for all in [None, Some(""), Some("all"), Some("ALL")] { assert!(switched_on(all, "car.dll")); }
        assert!(switched_on(Some("menu.dll; Car.DLL"), "car.dll"));
        assert!(!switched_on(Some("menu.dll;car.dll.bak"), "car.dll"));
    }

    /// Two mods and one installed by the studio, a damaged one, one switched off; built again only when something changed.
    #[test]
    fn builds_the_mods_of_a_folder_together() {
        let ctx = crate::modpack::tests::ctx();
        let d = temp("all");
        let g = mods::tests::game(&ctx, &d);
        let dir = d.join("mods");
        fs::create_dir_all(&dir).unwrap();
        fs::write(dir.join("menu.dll"), "a DLL of someone else's, which is longer than the end").unwrap();
        assert!(!unchanged(&g, &dir).unwrap() && shared(&ctx, &g, &dir).is_err());
        let pack = |name: &str, files: &[(&str, &[u8])]| {
            let m = mods::tests::a_mod(&d, name, files);
            let mut all = vec![("mod/vicerpf-mod.json".to_owned(), fs::read(m.join("vicerpf-mod.json")).unwrap())];
            all.extend(files.iter().map(|(p, b)| (format!("mod/{p}"), b.to_vec())));
            carrying(&dir.join(format!("{name}.dll")), &all.iter().map(|(p, b)| (p.as_str(), b.as_slice())).collect::<Vec<_>>());
        };
        let own = mods::tests::a_mod(&d, "own", &[("a.rpf/w.xml", b"<own/>")]);
        mods::install(&ctx, &g, &dir, &own, false).unwrap();
        pack("A car", &[("a.rpf/hello.txt", b"from A")]);
        pack("b car", &[("a.rpf/hello.txt", b"from b"), ("a.rpf/new.txt", b"new")]);
        let out = dir.join("vcs-shared/rpf/a.rpf");
        let has = |f: &str| {
            let x = crate::modpack::open_unmapped(&ctx, &out).unwrap();
            let e = x.entries.iter().find(|e| e.name == vicerpf_core::hash::name64(f)).cloned();
            e.map(|e| x.read(&ctx.exe, &e).unwrap())
        };
        let all = || (has("hello.txt"), has("new.txt"), has("w.xml"));
        let v = |b: &[u8]| Some(b.to_vec());
        shared(&ctx, &g, &dir).unwrap();
        assert_eq!(all(), (v(b"from b"), v(b"new"), v(b"<own/>")));
        assert!(!dir.join("vcs-shared/unpacked").exists());
        assert!(unchanged(&g, &dir).unwrap());
        // switched off as VODKA does
        fs::rename(dir.join("b car.dll"), dir.join("b car.dll.disabled")).unwrap();
        assert!(!unchanged(&g, &dir).unwrap());
        shared(&ctx, &g, &dir).unwrap();
        assert_eq!(all(), (v(b"from A"), None, v(b"<own/>")));
        assert!(unchanged(&g, &dir).unwrap());
        // a damaged one is left out, and tried again each time
        let mut bad = fs::read(dir.join("b car.dll.disabled")).unwrap();
        let at = bad.len() - 48 - 8;
        bad[at] ^= 1;
        fs::write(dir.join("c.dll"), bad).unwrap();
        shared(&ctx, &g, &dir).unwrap();
        assert_eq!(has("hello.txt"), v(b"from A"));
        assert!(!unchanged(&g, &dir).unwrap());
        fs::remove_file(dir.join("c.dll")).unwrap();
        shared(&ctx, &g, &dir).unwrap();
        // the game's file changed, and so did what was built
        File::options().write(true).open(g.join("a.rpf")).unwrap().set_modified(UNIX_EPOCH + Duration::from_secs(1_600_000_000)).unwrap();
        assert!(!unchanged(&g, &dir).unwrap());
        shared(&ctx, &g, &dir).unwrap();
        assert!(unchanged(&g, &dir).unwrap());
        fs::remove_file(&out).unwrap();
        assert!(!unchanged(&g, &dir).unwrap());
        let _ = fs::remove_dir_all(d);
    }
}
