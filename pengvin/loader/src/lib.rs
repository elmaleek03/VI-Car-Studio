//! Vice City Studio's mod loader for PengVIn, in place of `modloader/` (Windows).
//!
//! `vicerpf mod install --mods <this package's folder>` writes rebuilt archives and texture stores to
//! `rpf/`, at their paths in the game's folder. This mod shows each of them to the game in place of its
//! own (`files.overlay`) and turns off the check of archive signatures in memory, which a rebuilt archive
//! cannot pass. Both happen before the game starts; nothing in the game's folder is changed.
//!
//! The same library is in the mods made with *Export for PengVIn*, which need no Vice City Studio: see `shared`.

mod carried;
mod shared;
mod small;

use std::io;
use std::path::Path;

use pengvin_mod::{Host, LogLevel, NativeMod, declare_mod};

/// `mov al,[rdx+8]; test al,1; sete dl; jmp <open>`: mounting an archive checks its signature unless bit 0
/// of the device's flags is set (see modloader/README.md).
const CHECK: [u8; 9] = [0x8A, 0x42, 0x08, 0xA8, 0x01, 0x0F, 0x94, 0xC2, 0xE9];
/// The same with `xor dl,dl; nop` for `sete dl`: never checked.
const NO_CHECK: [u8; 9] = [0x8A, 0x42, 0x08, 0xA8, 0x01, 0x30, 0xD2, 0x90, 0xE9];
/// Where the check is in Xbox 1.0.2.1, looked at first; other versions are searched.
const KNOWN_RVA: usize = 0x8E_C200;

/// The rebuilt files under `dir`, as paths from it with `/`, sorted. Leaves out what vicerpf is still
/// writing (`.partial`) or keeps until it is done (`.old`), and links, which PengVIn refuses.
fn rebuilt(dir: &Path) -> io::Result<Vec<String>> {
    fn walk(dir: &Path, rel: &str, out: &mut Vec<String>) -> io::Result<()> {
        for entry in std::fs::read_dir(dir)? {
            let entry = entry?;
            let name = entry.file_name();
            let Some(name) = name.to_str() else {
                return Err(io::Error::other(format!("{} is not UTF-8", entry.path().display())));
            };
            let path = if rel.is_empty() { name.to_owned() } else { format!("{rel}/{name}") };
            let kind = entry.file_type()?;
            if kind.is_dir() {
                walk(&entry.path(), &path, out)?;
            } else if kind.is_file() && !name.ends_with(".partial") && !name.ends_with(".old") {
                out.push(path);
            }
        }
        Ok(())
    }
    let mut out = Vec::new();
    match walk(dir, "", &mut out) {
        Err(why) if why.kind() == io::ErrorKind::NotFound && !dir.exists() => {}
        other => other?,
    }
    out.sort();
    Ok(out)
}

#[derive(Debug, PartialEq, Eq)]
enum Check {
    /// To be patched, at this address.
    On(usize),
    /// Another mod or a changed executable has turned it off.
    Off,
}

/// Finds the signature check. `read` copies title memory, `find` is a pattern search from an address to
/// the end of the image.
fn find_check(
    base: usize,
    read: impl Fn(usize, &mut [u8]) -> bool,
    find: impl Fn(usize, &[u8]) -> Option<usize>,
) -> Result<Check, String> {
    let mut at = [0; CHECK.len()];
    if read(base + KNOWN_RVA, &mut at) {
        if at == CHECK {
            return Ok(Check::On(base + KNOWN_RVA));
        }
        if at == NO_CHECK {
            return Ok(Check::Off);
        }
    }
    let only = |bytes: &[u8]| match find(base, bytes) {
        None => Ok(None),
        Some(first) if find(first + 1, bytes).is_some() => {
            Err("the archive signature check was found more than once".to_owned())
        }
        found => Ok(found),
    };
    if let Some(at) = only(&CHECK)? {
        return Ok(Check::On(at));
    }
    match only(&NO_CHECK)? {
        Some(_) => Ok(Check::Off),
        None => Err("the archive signature check was not found: this version of the game is not supported".into()),
    }
}

/// The small ones among the rebuilt `files` of `rpf`, or which of them can't be used.
fn small_ones(rpf: &Path, files: &[String]) -> Result<Vec<small::Small>, String> {
    let mut few = Vec::new();
    for file in files {
        match small::Small::open(&rpf.join(file)) {
            Ok(Some(s)) => few.push(s),
            Ok(None) => {}
            Err(why) => return Err(format!("{file}: {why}")),
        }
    }
    Ok(few)
}

struct Loader;

impl NativeMod for Loader {
    /// An error leaves the game as it is without mods: PengVIn drops the patch and every overlay.
    fn init(host: Host) -> Result<Self, String> {
        let rpf = match shared::rpf(&host) {
            Ok(Some(rpf)) => rpf,
            Ok(None) => return Ok(Self),
            Err(why) => {
                host.toast(&format!("Vice City Studio mods not loaded: {why}"), 12_000);
                return Err(why);
            }
        };
        let files = rebuilt(&rpf).map_err(|why| format!("reading {}: {why}", rpf.display()))?;
        if files.is_empty() {
            host.log(LogLevel::Info, "no mods installed");
            return Ok(Self);
        }

        // Small ones hold only what the game's own files don't: PengVIn's reads of them are completed here.
        // First of all, so that nothing is shown that would be read with holes in it.
        let few = small_ones(&rpf, &files).map_err(|why| format!("{why}; no mods are loaded"))?;
        if !few.is_empty() {
            let count = few.len();
            small::serve(few)?;
            host.log(LogLevel::Info, &format!("{count} of {} rebuilt files are small ones, read together with the game's own", files.len()));
        }

        // Only archives are signed; texture stores (.ttpf) are not.
        if files.iter().any(|f| f.to_ascii_lowercase().ends_with(".rpf")) {
            let base = host.title_base();
            let end = base + host.title_image_size() as usize;
            let memory = host.memory();
            let found = find_check(
                base,
                |at, out| memory.read(at, out),
                |from, bytes| {
                    let text: Vec<_> = bytes.iter().map(|b| format!("{b:02X}")).collect();
                    memory.find_pattern(from, end.saturating_sub(from), &text.join(" "))
                },
            )?;
            match found {
                // SAFETY: whole instructions of the same length replace the checked ones, before the
                // title runs.
                Check::On(at) if unsafe { host.hooks().stage_patch(at, &CHECK, &NO_CHECK) } => {
                    host.log(LogLevel::Info, &format!("archive signature check off at RVA {:#x}", at - base));
                }
                Check::On(_) => return Err("PengVIn refused to turn off the archive signature check".into()),
                Check::Off => host.log(LogLevel::Info, "archive signature check is already off"),
            }
        }

        let shaders = files.iter().any(|f| f.eq_ignore_ascii_case("shaders.rpf"));
        if shaders {
            host.log(LogLevel::Warn, "PengVIn prepares its shaders from the game's own shaders.rpf, not the changed one");
        }
        for file in &files {
            // One by one, so that no unfinished file beside them is shown.
            if host.files().overlay(file, &rpf.join(file).to_string_lossy()).is_none() {
                return Err(format!("{file} could not be shown to the game (PengVIn's log says why); no mods are loaded"));
            }
            host.log(LogLevel::Info, &format!("the game opens the rebuilt {file}"));
        }
        Ok(Self)
    }
}

declare_mod!(Loader);

#[cfg(test)]
mod tests {
    use super::*;

    fn check(image: &[u8]) -> Result<Check, String> {
        find_check(
            0,
            |at, out| image.get(at..at + out.len()).map(|from| out.copy_from_slice(from)).is_some(),
            |from, bytes| image.get(from..)?.windows(bytes.len()).position(|w| w == bytes).map(|i| from + i),
        )
    }

    #[test]
    fn finds_the_check_where_it_is_known_and_elsewhere() {
        let mut image = vec![0; KNOWN_RVA + 64];
        image[KNOWN_RVA..][..9].copy_from_slice(&CHECK);
        assert_eq!(check(&image), Ok(Check::On(KNOWN_RVA)));
        image[KNOWN_RVA..][..9].copy_from_slice(&NO_CHECK);
        assert_eq!(check(&image), Ok(Check::Off));

        let mut moved = vec![0; 4096];
        assert!(check(&moved).is_err());
        moved[100..109].copy_from_slice(&CHECK);
        assert_eq!(check(&moved), Ok(Check::On(100)));
        moved[200..209].copy_from_slice(&CHECK);
        assert!(check(&moved).is_err(), "two matches are not guessed between");
    }

    #[test]
    fn lists_finished_files_only() {
        let dir = tempfile::tempdir().unwrap();
        assert!(rebuilt(&dir.path().join("rpf")).unwrap().is_empty());
        std::fs::create_dir_all(dir.path().join("pack/a")).unwrap();
        for f in ["common.rpf", "data.rpf.partial", "data.rpf.old", "pack/a/a.rpf"] {
            std::fs::write(dir.path().join(f), b"x").unwrap();
        }
        assert_eq!(rebuilt(dir.path()).unwrap(), ["common.rpf", "pack/a/a.rpf"]);
    }
}
