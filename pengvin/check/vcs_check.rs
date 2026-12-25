//! A check of the loader without a graphics card or a running game: PengVIn's own mod host loads it against
//! the real executable, and PengVIn's own file calls then open the game's files. Built as an example of
//! pengvin-runtime (pengvin/check/run.sh).
//!
//! vcs_check <game folder> <mods folder>
//! With VCS_CHECK_BROKEN=1 the signature check is made unrecognisable first: the loader must then show nothing.
use std::ffi::c_void;
use std::path::{Path, PathBuf};

use pengvin_win32::fs;

const RVA: usize = 0x8E_C200;

fn files(dir: &Path, out: &mut Vec<PathBuf>) {
    for e in std::fs::read_dir(dir).into_iter().flatten().flatten() {
        if e.path().is_dir() { files(&e.path(), out) } else { out.push(e.path()) }
    }
}

/// Size, and a hash of up to 64 MiB from the start and the last 1 MiB, as the title reads it.
fn title_read(path: &str) -> Option<(u64, blake3::Hash)> {
    let wide: Vec<u16> = path.encode_utf16().chain([0]).collect();
    unsafe {
        let h = fs::CreateFileW(wide.as_ptr(), 0x8000_0000, 1, std::ptr::null(), 3, 0, std::ptr::null_mut());
        if h as isize == -1 { return None; }
        let mut size = 0i64;
        assert_ne!(fs::GetFileSizeEx(h, &mut size), 0);
        let mut hash = blake3::Hasher::new();
        let mut buf = vec![0u8; 1 << 20];
        let mut left = (size as u64).min(64 << 20);
        while left > 0 {
            let mut got = 0u32;
            let want = left.min(buf.len() as u64) as u32;
            assert_ne!(fs::ReadFile(h, buf.as_mut_ptr().cast::<c_void>(), want, &mut got, std::ptr::null_mut()), 0);
            assert_ne!(got, 0, "short read of {path}");
            hash.update(&buf[..got as usize]);
            left -= u64::from(got);
        }
        Some((size as u64, hash.finalize()))
    }
}

fn disk_read(path: &Path) -> (u64, blake3::Hash) {
    use std::io::Read;
    let f = std::fs::File::open(path).unwrap();
    let size = f.metadata().unwrap().len();
    let mut hash = blake3::Hasher::new();
    std::io::copy(&mut f.take(64 << 20), &mut hash).unwrap();
    (size, hash.finalize())
}

fn main() {
    tracing_subscriber::fmt().with_max_level(tracing::Level::INFO).init();
    let args: Vec<PathBuf> = std::env::args_os().skip(1).map(Into::into).collect();
    // PengVIn starts its helper for mods' programs by running its own executable again, which is this one here.
    if args.len() != 2 || !args[0].join("game_scarlett_master.exe").is_file() { std::process::exit(2); }
    let (game, mods) = (&args[0], &args[1]);
    let broken = std::env::var_os("VCS_CHECK_BROKEN").is_some();
    let exe = game.join("game_scarlett_master.exe");
    let data = std::fs::read(&exe).unwrap();
    let info = pengvin_pe::ImageInfo::parse(&data).unwrap();
    let u32_at = |at: usize| u32::from_le_bytes(data[at..at + 4].try_into().unwrap()) as usize;
    let u16_at = |at: usize| u16::from_le_bytes(data[at..at + 2].try_into().unwrap()) as usize;

    // The image as the title's is laid out, near its own base. Nothing of it is run.
    let size = info.size_of_image as usize;
    let base = unsafe {
        libc::mmap(0x1_4000_0000 as *mut c_void, size, libc::PROT_READ | libc::PROT_WRITE,
            libc::MAP_PRIVATE | libc::MAP_ANONYMOUS | libc::MAP_NORESERVE, -1, 0)
    };
    assert_ne!(base, libc::MAP_FAILED);
    let base = base as usize;
    let pe = u32_at(0x3C);
    let table = pe + 24 + u16_at(pe + 20);
    let copy = |rva: usize, at: usize, len: usize| unsafe {
        std::ptr::copy_nonoverlapping(data[at..at + len].as_ptr(), (base + rva) as *mut u8, len)
    };
    copy(0, 0, u32_at(pe + 24 + 60));
    let holds = |s: usize| broken && (u32_at(s + 12)..u32_at(s + 12) + u32_at(s + 8)).contains(&RVA);
    for s in (0..u16_at(pe + 6)).map(|i| table + 40 * i) {
        copy(u32_at(s + 12), u32_at(s + 20), u32_at(s + 16).min(u32_at(s + 8)));
        if holds(s) { unsafe { *((base + RVA) as *mut u8) ^= 0xFF } }
        if u32_at(s + 36) & 0x2000_0000 != 0 {
            let len = u32_at(s + 8).next_multiple_of(4096);
            assert_eq!(unsafe { libc::mprotect((base + u32_at(s + 12)) as *mut c_void, len, libc::PROT_READ | libc::PROT_EXEC) }, 0);
        }
    }
    let site = || unsafe { std::slice::from_raw_parts((base + RVA) as *const u8, 9) }.to_vec();
    let before = site();
    println!("check before: {before:02x?}");

    let loaded = unsafe {
        pengvin_runtime::mods::load(mods, &exe, base, &info, pengvin_runtime::mods::HostServices::noop())
    };
    println!("mods::load: {loaded:?}");
    println!("check after:  {:02x?}", site());
    let off = site()[5..8] == [0x30, 0xD2, 0x90];

    let drive = fs::mount(game).unwrap();
    let rpf = mods.join("vice-city-studio/rpf");
    let mut rebuilt = Vec::new();
    files(&rpf, &mut rebuilt);
    let signed = rebuilt.iter().any(|f| f.extension().is_some_and(|e| e == "rpf"));
    let mut failed = loaded.is_err() || off != (signed && !broken);
    let want = if broken { "THE GAME'S OWN" } else { "REBUILT" };
    for f in &rebuilt {
        let rel = f.strip_prefix(&rpf).unwrap().to_str().unwrap();
        let own = disk_read(&game.join(rel));
        let ours = disk_read(f);
        for name in [rel.replace('/', "\\"), format!(".\\{}", rel.replace('/', "\\").to_uppercase())] {
            let got = title_read(&format!("{drive}:\\{name}"));
            let what = if got == Some(ours) && ours != own { "REBUILT" } else if got == Some(own) { "THE GAME'S OWN" } else { "WRONG" };
            println!("{drive}:\\{name} -> {what}");
            failed |= what != want;
        }
    }
    for rel in ["appdata0.rpf", "script.rpf"].iter().filter(|r| !rebuilt.iter().any(|f| f.ends_with(r))) {
        let same = title_read(&format!("{drive}:\\{rel}")) == Some(disk_read(&game.join(rel)));
        println!("{drive}:\\{rel} -> {}", if same { "the game's own, as it should be" } else { "WRONG" });
        failed |= !same;
    }
    println!("{} rebuilt files; {}", rebuilt.len(), if failed { "FAILED" } else { "PASS" });
    std::process::exit(failed.into());
}
