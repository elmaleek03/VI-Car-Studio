//! Mods that load on their own (*Export for PengVIn* in Vice City Studio): one file, this library with the mod's files and
//! `vicerpf-<version>` behind it (`carried`), which builds the game's archives with them. Version 0.7.0-linux.8 made a folder
//! of the same: the library, `mod/` and `vicerpf-<version>`.
//!
//! PengVIn shows a file of the game for one mod only, and two cars change the same archives. So the first of these mods to
//! start does the work for all that are switched on, with those Vice City Studio installed on this computer; the others find
//! its lock and leave it at that. What was built is kept, in the data folder of the mod that did it, until a mod, the
//! switches or the game's files change.

use std::fs::{self, File};
use std::io::{self, Read, Write};
use std::os::unix::fs::{MetadataExt, PermissionsExt};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};

use pengvin_mod::{Host, LogLevel};

use crate::carried;

/// The folder of the mods Vice City Studio installs.
const STUDIO: &str = "vice-city-studio";
const MANIFEST: &str = "vicerpf-mod.json";
/// Beside the lock: the process and the mods its first one saw to.
const LOADED: &str = ".vcs-loaded";
/// In a mod's data folder: what is built for all of them.
const BUILT: &str = "vcs";

/// The value of `key` under `[section]` (or before any) in a TOML file as PengVIn and Vice City Studio write them.
fn setting(text: &str, section: &str, key: &str) -> Option<bool> {
    let mut at = String::new();
    for line in text.lines().map(str::trim) {
        if let Some(name) = line.strip_prefix('[') {
            at = name.trim_end_matches(']').trim().to_owned();
            continue;
        }
        let Some((name, value)) = line.rsplit_once('=').filter(|_| at == section && !line.starts_with('#')) else { continue };
        let name = name.trim();
        let same = match name.as_bytes() {
            [b'"', .., b'"'] => name[1..name.len() - 1].replace("\\\"", "\"").replace("\\\\", "\\") == key,
            [b'\'', .., b'\''] => &name[1..name.len() - 1] == key,
            _ => name == key,
        };
        if same {
            return match value.split('#').next().unwrap_or_default().trim() {
                "true" => Some(true),
                "false" => Some(false),
                _ => None,
            };
        }
    }
    None
}

/// Whether PengVIn's Mods page has the mod `id` switched on: as it was set there, else as its mod.toml says.
fn on(root: &Path, id: &str) -> bool {
    let read = |p: PathBuf| fs::read_to_string(p).unwrap_or_default();
    setting(&read(root.join(".pengvin/state.toml")), "enabled", id)
        .or_else(|| setting(&read(root.join(id).join("mod.toml")), "", "enabled"))
        .unwrap_or(false)
}

/// An exported mod.
#[derive(Debug, PartialEq, Eq, PartialOrd, Ord)]
struct Exported {
    id: String,
    /// The library that carries it, or its folder.
    at: PathBuf,
    /// The name of the builder in a library.
    carries: Option<String>,
}

/// The library in a mod's folder that carries it, and its builder.
fn carrier(dir: &Path) -> Option<(PathBuf, String)> {
    let files = fs::read_dir(dir).ok()?.flatten().map(|e| e.path());
    files.filter(|p| p.extension().is_some_and(|e| e == "so")).find_map(|p| Some((p.clone(), carried::builder(&p).ok()??)))
}

/// The exported mods that are switched on, by name as PengVIn orders them: later ones win.
fn exported(root: &Path) -> io::Result<Vec<Exported>> {
    let mut out = Vec::new();
    for entry in fs::read_dir(root)? {
        let entry = entry?;
        let Some(name) = entry.file_name().to_str().map(str::to_owned).filter(|n| !n.starts_with('.')) else { continue };
        let (at, kind) = (entry.path(), entry.file_type()?);
        if kind.is_dir() && on(root, &name) {
            if at.join("mod").join(MANIFEST).is_file() {
                out.push(Exported { id: name, at, carries: None });
            } else if let Some((at, tool)) = carrier(&at) {
                out.push(Exported { id: name, at, carries: Some(tool) });
            }
        } else if let Some(id) = name.strip_suffix(".so").filter(|id| kind.is_file() && on(root, id))
            && let Ok(Some(tool)) = carried::builder(&at)
        {
            out.push(Exported { id: id.to_owned(), at, carries: Some(tool) });
        }
    }
    out.sort();
    Ok(out)
}

/// The numbers in a name, to tell which version is newer.
fn numbers(name: &str) -> Vec<u64> {
    name.split(|c: char| !c.is_ascii_digit()).filter_map(|n| n.parse().ok()).collect()
}

/// The newest `vicerpf-<version>` that came with the mods: which of them has it, and its name.
fn builder(mods: &[Exported]) -> Option<(usize, String)> {
    let beside = |dir: &Path| {
        let names = fs::read_dir(dir).into_iter().flatten().flatten().filter_map(|e| e.file_name().into_string().ok());
        names.filter(|n| n.starts_with("vicerpf-")).max_by_key(|n| numbers(n))
    };
    let all = mods.iter().enumerate().filter_map(|(i, m)| Some((i, m.carries.clone().or_else(|| beside(&m.at))?)));
    all.max_by_key(|(_, name)| numbers(name))
}

/// A folder that goes when this does.
struct Gone(PathBuf);

impl Drop for Gone {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

/// A line for a file, that changes with it.
fn line(out: &mut String, path: &Path) {
    use std::fmt::Write;
    let of = fs::metadata(path).map(|m| (m.len(), m.mtime(), m.mtime_nsec()));
    let _ = writeln!(out, "{}\t{of:?}", path.display());
}

/// Every file under `dir`, each a line, sorted.
fn lines(out: &mut String, dir: &Path) -> io::Result<()> {
    let mut all = fs::read_dir(dir)?.map(|e| e.map(|e| e.path())).collect::<io::Result<Vec<_>>>()?;
    all.sort();
    for path in all {
        if path.is_dir() { lines(out, &path)? } else { line(out, &path) }
    }
    Ok(())
}

/// What the archives in `rpf` were built from: they are good as long as this stays the same.
fn stamp(game: &Path, builder: &str, studio: Option<&Path>, mods: &[Exported], rpf: &Path) -> io::Result<String> {
    let mut out = format!("{builder}\n");
    line(&mut out, &game.join("appxmanifest.xml"));
    if let Some(s) = studio {
        line(&mut out, &s.join("vicerpf/mods.json"));
    }
    for m in mods {
        if m.carries.is_some() { line(&mut out, &m.at) } else { lines(&mut out, &m.at.join("mod"))? }
    }
    for file in super::rebuilt(rpf)? {
        line(&mut out, &rpf.join(&file));
        line(&mut out, &game.join(&file));
    }
    Ok(out)
}

/// Taken by the first of the mods to start, until the process ends. The others in the process get `None`.
fn first(lock: &Path) -> Result<Option<File>, String> {
    let wrong = |e: io::Error| format!("{}: {e}", lock.display());
    let mut file = File::options().create(true).truncate(false).read(true).write(true).open(lock).map_err(wrong)?;
    match file.try_lock() {
        Ok(()) => {
            file.set_len(0).and_then(|()| write!(file, "{}", std::process::id())).map_err(wrong)?;
            Ok(Some(file))
        }
        Err(fs::TryLockError::WouldBlock) => {
            let mut by = String::new();
            file.read_to_string(&mut by).map_err(wrong)?;
            if by.trim() == std::process::id().to_string() { Ok(None) } else { Err("the game is running already with these mods".into()) }
        }
        Err(fs::TryLockError::Error(e)) => Err(wrong(e)),
    }
}

/// Whether the first of the mods in this process saw to the mod `id`. The loader of linux.8 knows of no mods in one file, and says nothing.
fn told(list: &Path, id: &str) -> bool {
    let list = fs::read_to_string(list).unwrap_or_default();
    let mut lines = list.lines();
    lines.next() == Some(&std::process::id().to_string()) && lines.any(|l| l == id)
}

/// What a program says on its output and on its errors.
fn heard(mut output: impl Read, mut errors: impl Read + Send + 'static) -> (String, String) {
    let other = std::thread::spawn(move || {
        let mut said = Vec::new();
        let _ = errors.read_to_end(&mut said);
        String::from_utf8_lossy(&said).into_owned()
    });
    let mut said = Vec::new();
    let _ = output.read_to_end(&mut said);
    (String::from_utf8_lossy(&said).into_owned(), other.join().unwrap_or_default())
}

/// Runs the builder: by PengVIn's helper, whose programs hold nothing of the game's, or if it has none, from here.
fn run(host: &Host, argv: &[&str]) -> io::Result<(String, String)> {
    match host.programs().start(argv, None, 0, false) {
        Ok(p) => Ok(heard(p.output, p.errors)),
        Err(_) => {
            let mut p = Command::new(argv[0]).args(&argv[1..]).stdin(Stdio::null()).stdout(Stdio::piped()).stderr(Stdio::piped()).spawn()?;
            let (Some(o), Some(e)) = (p.stdout.take(), p.stderr.take()) else { return Err(io::ErrorKind::BrokenPipe.into()) };
            let said = heard(o, e);
            let _ = p.wait();
            Ok(said)
        }
    }
}

/// What the last mod that did this built is moved here, so that switching that one off doesn't build everything again.
fn take_over(data: &Path, own: &Path) {
    if own.exists() {
        return;
    }
    let old = fs::read_dir(data).into_iter().flatten().flatten().map(|e| e.path().join(BUILT)).find(|p| p.join("stamp").is_file());
    if let Some(old) = old {
        let _ = own.parent().map(fs::create_dir_all);
        let _ = fs::rename(old, own);
    }
}

/// Where the rebuilt archives are that this mod shows; none when another one does it for this one.
pub fn rpf(host: &Host) -> Result<Option<PathBuf>, String> {
    let own = PathBuf::from(host.mod_dir());
    // of a library by itself the folder is the mods folder
    let root = Path::new(host.data_dir()).ancestors().nth(3).ok_or("the mods folder was not found")?;
    let mods = exported(root).map_err(|e| format!("reading {}: {e}", root.display()))?;
    if host.mod_id() != STUDIO && !mods.iter().any(|m| m.id == host.mod_id()) {
        return Err(format!("{} has no mod in it, or is damaged. Add the .so that Export for PengVIn made (from version linux.8, copy the whole folder)", host.mod_id()));
    }
    if mods.is_empty() {
        return Ok(Some(own.join("rpf")));
    }
    let data = root.join(".pengvin/data");
    fs::create_dir_all(&data).map_err(|e| format!("{}: {e}", data.display()))?;
    let Some(lock) = first(&data.join(".vcs-lock"))? else {
        if !told(&data.join(LOADED), host.mod_id()) {
            return Err(format!("{} can't load beside a mod exported with version linux.8, which starts before it. Export that one again with this version", host.mod_id()));
        }
        host.log(LogLevel::Info, "loaded together with the other mods from Vice City Studio: the log of the first of them says how");
        return Ok(None);
    };
    std::mem::forget(lock);
    let list: String = mods.iter().map(|m| format!("\n{}", m.id)).collect();
    fs::write(data.join(LOADED), format!("{}{list}", std::process::id())).map_err(|e| format!("{}: {e}", data.display()))?;

    let built = PathBuf::from(host.data_dir()).join(BUILT);
    take_over(&data, &built);
    let (rpf, stamped) = (built.join("rpf"), built.join("stamp"));
    let studio = Some(root.join(STUDIO)).filter(|s| on(root, STUDIO) && s.join("vicerpf/mods.json").is_file());
    let game = PathBuf::from(host.title_dir());
    let (with, tool_name) = builder(&mods).ok_or("vicerpf is missing from the mod's folder: unpack the mod again")?;
    let now = || stamp(&game, &tool_name, studio.as_deref(), &mods, &rpf).map_err(|e| format!("reading the mods: {e}"));
    let usable = || super::rebuilt(&rpf).map_err(|e| e.to_string()).and_then(|files| super::small_ones(&rpf, &files));
    let names = mods.iter().map(|m| m.id.as_str()).collect::<Vec<_>>().join(", ");
    if fs::read_to_string(&stamped).is_ok_and(|was| now().is_ok_and(|now| now == was)) && usable().is_ok() {
        host.log(LogLevel::Info, &format!("nothing changed since the last start: {names}"));
        return Ok(Some(rpf));
    }

    host.log(LogLevel::Info, &format!("combining with the game's files: {names}{}", if studio.is_some() { ", and the mods installed with Vice City Studio" } else { "" }));
    let begun = std::time::Instant::now();
    let _ = fs::remove_file(&stamped);
    let all_out = Gone(built.join("unpacked"));
    drop(Gone(all_out.0.clone()));
    let mut dirs = Vec::new();
    let mut left_out = 0;
    let mut leave = |name: &str, why: &str| {
        left_out += 1;
        host.log(LogLevel::Warn, &format!("{name} is left out: {why}"));
        host.toast(&format!("{name} is not loaded: {why}"), 12_000);
    };
    for (i, m) in mods.iter().enumerate() {
        if m.carries.is_none() {
            dirs.push(m.at.clone());
            continue;
        }
        let to = all_out.0.join(&m.id);
        if let Err(e) = carried::unpack(&m.at, &to, i == with) {
            if e.kind() == io::ErrorKind::StorageFull {
                return Err("the drive of PengVIn's mods folder is full".into());
            }
            leave(&m.id, &format!("{e}. Get its file again"));
            continue;
        }
        // PengVIn's Mods page shows it from there
        let page = data.join(&m.id);
        let _ = fs::create_dir_all(&page).and_then(|()| fs::copy(to.join("README.md"), page.join("README.md")));
        dirs.push(to);
    }
    let tool = if mods[with].carries.is_some() { all_out.0.join(&mods[with].id) } else { mods[with].at.clone() }.join(&tool_name);
    // an archive may not keep that it can be run
    if fs::metadata(&tool).is_ok_and(|m| m.permissions().mode() & 0o100 == 0) {
        fs::set_permissions(&tool, fs::Permissions::from_mode(0o755)).map_err(|e| format!("{}: {e}", tool.display()))?;
    }
    let text = |p: &Path| p.to_str().map(str::to_owned).ok_or_else(|| format!("{} is not UTF-8", p.display()));
    let mut argv = vec![text(&tool)?, "--small".into(), "mod".into(), "combine".into(), text(&game)?, "--out".into(), text(&built)?];
    if let Some(s) = &studio {
        argv.extend(["--with".into(), text(s)?]);
    }
    argv.push("--".into());
    for d in &dirs {
        argv.push(text(&d.join("mod"))?);
    }
    let (said, wrong) = run(host, &argv.iter().map(String::as_str).collect::<Vec<_>>()).map_err(|e| format!("{} could not be started: {e}", tool.display()))?;
    for l in wrong.lines().filter(|l| !l.trim().is_empty()) {
        host.log(if l.starts_with("error") || l.starts_with("warning") { LogLevel::Warn } else { LogLevel::Info }, l);
    }
    if !said.lines().any(|l| l.starts_with("combined\t")) {
        let why = wrong.lines().rfind(|l| !l.trim().is_empty()).unwrap_or("vicerpf ended without a word");
        return Err(if why.contains("can't hold small files") {
            "the drive of PengVIn's mods folder can't hold them (exFAT, FAT32 and most network drives can't). Use one with ext4, Btrfs, XFS or F2FS".into()
        } else {
            why.trim_start_matches("error: ").to_owned()
        });
    }
    let skipped: Vec<_> = said.lines().filter_map(|l| l.strip_prefix("skipped\t")?.split_once('\t')).collect();
    for (dir, why) in &skipped {
        let dir = Path::new(dir);
        let name = dir.parent().filter(|_| dir.ends_with("mod")).unwrap_or(dir).file_name().unwrap_or_default().to_string_lossy();
        leave(&name, why);
    }
    usable()?;
    // one left out is tried, and said, again next time
    if left_out == 0 {
        fs::write(&stamped, now()?).map_err(|e| format!("{}: {e}", stamped.display()))?;
    }
    host.log(LogLevel::Info, &format!("combined in {:.1} s", begun.elapsed().as_secs_f32()));
    Ok(Some(rpf))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn takes_the_mods_that_are_switched_on() {
        let dir = tempfile::tempdir().unwrap();
        let root = dir.path();
        for (id, toml, ours) in [("b", "library = \"x.so\"", true), ("a car", "enabled = true", true), ("off", "enabled = true # yes", true), ("new", "", true), ("foreign", "enabled = true", false)] {
            fs::create_dir_all(root.join(id).join("mod")).unwrap();
            fs::write(root.join(id).join("mod.toml"), toml).unwrap();
            if ours { fs::write(root.join(id).join("mod").join(MANIFEST), "{}").unwrap(); }
        }
        fs::create_dir_all(root.join(".pengvin")).unwrap();
        fs::write(root.join(".pengvin/state.toml"), "[enabled]\nb = true\nforeign = true\n\"off\" = false\n").unwrap();
        let ids = || exported(root).unwrap().into_iter().map(|m| m.id).collect::<Vec<_>>();
        assert_eq!(ids(), ["a car", "b"]);
        fs::write(root.join(".pengvin/state.toml"), "[enabled]\n\"a car\" = false\n[other]\nb = true\n").unwrap();
        assert_eq!(ids(), ["off"]);
        // libraries that carry a mod, by themselves and in a folder; one that carries none; one switched off as PengVIn does
        for f in ["car.so", "gone.so.disabled", "off/unused.so"] { carried::tests::carrying(&root.join(f), &[("vicerpf-2", b"")]); }
        fs::create_dir_all(root.join("dropped")).unwrap();
        carried::tests::carrying(&root.join("dropped/x.so"), &[("vicerpf-3", b"")]);
        fs::write(root.join("plain.so"), "a library of someone else's, long enough").unwrap();
        fs::write(root.join(".pengvin/state.toml"), "[enabled]\n\"a car\" = false\ncar = true\ndropped = true\nplain = true\ngone = true\n").unwrap();
        let of = |id: &str, at: &str, tool: Option<&str>| Exported { id: id.into(), at: root.join(at), carries: tool.map(Into::into) };
        assert_eq!(exported(root).unwrap(), [of("car", "car.so", Some("vicerpf-2")), of("dropped", "dropped/x.so", Some("vicerpf-3")), of("off", "off", None)]);
    }

    #[test]
    fn the_newest_builder_is_used() {
        let dir = tempfile::tempdir().unwrap();
        let of = |id: &str, tool: Option<&str>| Exported { id: id.into(), at: dir.path().join(id), carries: tool.map(Into::into) };
        let mut mods = vec![of("a", None), of("b", None)];
        for (m, f) in [(0, "vicerpf-0.7.0-linux.10"), (1, "vicerpf-0.7.0-linux.9"), (1, "README.md")] {
            fs::create_dir_all(&mods[m].at).unwrap();
            fs::write(mods[m].at.join(f), "").unwrap();
        }
        assert_eq!(builder(&mods), Some((0, "vicerpf-0.7.0-linux.10".into())));
        mods.push(of("c", Some("vicerpf-0.7.0-linux.11")));
        assert_eq!(builder(&mods), Some((2, "vicerpf-0.7.0-linux.11".into())));
        assert_eq!(builder(&[]), None);
    }

    #[test]
    fn one_of_a_process_is_the_first() {
        let dir = tempfile::tempdir().unwrap();
        let lock = dir.path().join("lock");
        let held = first(&lock).unwrap();
        assert!(held.is_some());
        assert!(first(&lock).unwrap().is_none());
        // held by another process
        fs::write(&lock, "1").unwrap();
        assert!(first(&lock).is_err());
        drop(held);
        assert!(first(&lock).unwrap().is_some());
    }

    #[test]
    fn knows_which_mods_were_seen_to() {
        let dir = tempfile::tempdir().unwrap();
        let list = dir.path().join("list");
        assert!(!told(&list, "car"));
        fs::write(&list, format!("{}\ncar\na b", std::process::id())).unwrap();
        assert!(told(&list, "car") && told(&list, "a b") && !told(&list, "ca"));
        fs::write(&list, "1\ncar").unwrap();
        assert!(!told(&list, "car"), "of an earlier start");
    }

    #[test]
    fn a_change_of_a_mod_or_the_game_is_seen() {
        let dir = tempfile::tempdir().unwrap();
        let d = dir.path();
        let (game, rpf, m, so) = (d.join("game"), d.join("rpf"), d.join("m"), d.join("car.so"));
        for p in [&game, &rpf, &m.join("mod/x.rpf")] { fs::create_dir_all(p).unwrap(); }
        for p in [game.join("x.rpf"), rpf.join("x.rpf"), m.join("mod/x.rpf/a"), so.clone()] { fs::write(p, "one").unwrap(); }
        let mods = [Exported { id: "m".into(), at: m.clone(), carries: None }, Exported { id: "car".into(), at: so.clone(), carries: Some("vicerpf-1".into()) }];
        let now = || stamp(&game, "vicerpf-1", None, &mods, &rpf).unwrap();
        let was = now();
        assert_eq!(was, now());
        for p in [game.join("x.rpf"), rpf.join("x.rpf"), m.join("mod/x.rpf/a"), m.join("mod/x.rpf/b"), so.clone()] {
            let was = now();
            fs::write(&p, "other").unwrap();
            assert_ne!(was, now(), "{}", p.display());
        }
    }

    #[test]
    fn moves_what_another_mod_built() {
        let dir = tempfile::tempdir().unwrap();
        fs::create_dir_all(dir.path().join("a/vcs")).unwrap();
        fs::write(dir.path().join("a/vcs/stamp"), "x").unwrap();
        take_over(dir.path(), &dir.path().join("b/vcs"));
        assert!(dir.path().join("b/vcs/stamp").is_file() && !dir.path().join("a/vcs").exists());
    }
}
