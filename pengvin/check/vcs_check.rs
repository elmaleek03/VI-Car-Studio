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
    let f = std::fs::File::open(path).unwrap();
    let size = f.metadata().unwrap().len();
    let mut hash = blake3::Hasher::new();
    let (mut at, end, mut buf) = (0, size.min(64 << 20), vec![0u8; 1 << 20]);
    while at < end {
        let n = (end - at).min(1 << 20) as usize;
        raw(&f, &mut buf[..n], at);
        hash.update(&buf[..n]);
        at += n as u64;
    }
    (size, hash.finalize())
}

/// What is on the disk: the loader completes the reads of this executable too, so the kernel is asked itself.
fn raw(file: &std::fs::File, out: &mut [u8], at: u64) {
    use std::os::fd::AsRawFd;
    let mut done = 0;
    while done < out.len() {
        let n = unsafe { libc::syscall(libc::SYS_pread64, file.as_raw_fd(), out[done..].as_mut_ptr(), out.len() - done, at + done as u64) };
        assert!(n > 0, "reading the disk at {at:#x}");
        done += n as usize;
    }
}

/// A small file's map, by its mark (vicerpf's core/src/thin.rs): the game's file, and { at, from, length } of each hole.
fn map_of(path: &Path) -> Option<(PathBuf, Vec<[u64; 3]>)> {
    use std::os::unix::ffi::OsStrExt;
    let name = std::ffi::CString::new(path.as_os_str().as_bytes()).unwrap();
    let mut mark = [0u8; 64];
    let n = unsafe { libc::getxattr(name.as_ptr(), c"user.vcsmap".as_ptr(), mark.as_mut_ptr().cast(), 64) };
    if n < 0 { return None; }
    let (at, len) = std::str::from_utf8(&mark[..n as usize]).unwrap().split_once(' ').unwrap();
    let mut b = vec![0; len.parse().unwrap()];
    raw(&std::fs::File::open(path).unwrap(), &mut b, at.parse().unwrap());
    let word = |k: usize| u64::from_le_bytes(b[8 + 8 * k..16 + 8 * k].try_into().unwrap());
    let n = word(3) as usize;
    let ranges = (0..n).map(|i| [word(5 + 3 * i), word(6 + 3 * i), word(7 + 3 * i)]).collect();
    Some((std::str::from_utf8(&b[48 + 24 * n..b.len() - 8]).unwrap().into(), ranges))
}

/// Reads stretches from all over a file as the title does with an offset (OVERLAPPED), and compares them with what they are to be.
fn spans(path: &str, ours: &Path, whole: Option<&Path>) -> Result<String, String> {
    use std::os::{fd::AsRawFd, unix::fs::OpenOptionsExt};
    let direct = std::fs::File::options().read(true).custom_flags(libc::O_DIRECT).open(ours).map_err(|e| format!("O_DIRECT: {e}"))?;
    let map = map_of(ours);
    let own = std::fs::File::open(ours).unwrap();
    let game = map.as_ref().map(|m| std::fs::File::open(&m.0).unwrap());
    let whole = whole.map(|w| std::fs::File::open(w).unwrap());
    let size = own.metadata().unwrap().len();
    let holes = map.map(|m| m.1).unwrap_or_default();
    let mut x = 88_172_645_463_325_252u64;
    let mut random = || { x ^= x << 13; x ^= x >> 7; x ^= x << 17; x };
    let mut at: Vec<(u64, u64)> = (0..1500).map(|_| (random() % size, 1 + random() % 200_000)).collect();
    at.extend((0..40).map(|_| (size - 1 - random() % size.min(60_000), 60_000)));
    // and over the edges of holes, where two files meet
    for i in 0..holes.len().min(1500) {
        let h = holes[if holes.len() > 1500 { random() as usize % holes.len() } else { i }];
        at.push((h[0].saturating_sub(random() % 9000), 1 + random() % 20_000));
        at.push(((h[0] + h[2]).saturating_sub(random() % 9000), 1 + random() % 20_000));
    }
    let wide: Vec<u16> = path.encode_utf16().chain([0]).collect();
    let h = unsafe { fs::CreateFileW(wide.as_ptr(), 0x8000_0000, 1, std::ptr::null(), 3, 0, std::ptr::null_mut()) };
    if h as isize == -1 { return Err("not opened".into()); }
    let (mut read, mut both) = (0u64, 0);
    let count = at.len();
    for (at, n) in at {
        let n = n.min(size.saturating_sub(at));
        if n == 0 { continue; }
        let mut expected = vec![0; n as usize];
        raw(&own, &mut expected, at);
        let mut filled = 0;
        for [a, from, len] in &holes {
            let (lo, hi) = ((*a).max(at), (a + len).min(at + n));
            if lo < hi {
                raw(game.as_ref().unwrap(), &mut expected[(lo - at) as usize..(hi - at) as usize], from + (lo - a));
                filled += hi - lo;
            }
        }
        both += u32::from(filled > 0 && filled < n);
        if let Some(w) = &whole {
            let mut b = vec![0; n as usize];
            raw(w, &mut b, at);
            if b != expected { return Err(format!("the small file isn't the whole one at {at:#x}+{n:#x}")); }
        }
        let mut got = vec![0xAAu8; n as usize];
        let (mut over, mut done) = ([0u64, 0, at, 0], 0u32);
        let ok = unsafe { fs::ReadFile(h, got.as_mut_ptr().cast::<c_void>(), n as u32, &mut done, over.as_mut_ptr().cast()) };
        if ok == 0 || u64::from(done) != n || got != expected { return Err(format!("wrong at {at:#x}+{n:#x}: ok {ok}, {done} bytes")); }
        read += n;
        // and as its DirectStorage does: past the cache, in whole sectors
        let (from, len) = (at & !4095, ((n + 8191) & !4095) as usize);
        let layout = std::alloc::Layout::from_size_align(len, 4096).unwrap();
        let block = unsafe { std::slice::from_raw_parts_mut(std::alloc::alloc_zeroed(layout), len) };
        let got = unsafe { libc::pread64(direct.as_raw_fd(), block.as_mut_ptr().cast(), len, from as i64) };
        let skip = (at - from) as usize;
        let same = got >= 0 && got as usize >= skip + n as usize && block[skip..skip + n as usize] == expected[..];
        unsafe { std::alloc::dealloc(block.as_mut_ptr(), layout) };
        if !same { return Err(format!("wrong past the cache at {at:#x}+{n:#x}: {got}")); }
    }
    Ok(format!("{count} stretches, {} MB, {both} of both files, {} holes, {}", read >> 20, holes.len(), if whole.is_some() { "as in the whole one" } else { "as its map says" }))
}

fn main() {
    tracing_subscriber::fmt().with_max_level(tracing::Level::INFO).init();
    let args: Vec<PathBuf> = std::env::args_os().skip(1).map(Into::into).collect();
    // PengVIn starts its helper for mods' programs by running its own executable again, which is this one here.
    if args.first().is_some_and(|a| a.as_os_str() == pengvin_linux::programs::HELPER) {
        pengvin_linux::programs::serve(args.get(1).is_some_and(|a| a.as_os_str() == pengvin_linux::programs::OFFLINE));
    }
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
    // what exported mods built together, else what Vice City Studio installed
    let rpf = std::fs::read_dir(mods.join(".pengvin/data")).into_iter().flatten().flatten().map(|e| e.path().join("vcs/rpf"))
        .find(|p| p.is_dir() && std::env::var_os("VCS_CHECK_INSTALLED").is_none()).unwrap_or_else(|| mods.join("vice-city-studio/rpf"));
    println!("shown: {}", rpf.display());
    let mut rebuilt = Vec::new();
    files(&rpf, &mut rebuilt);
    let signed = rebuilt.iter().any(|f| f.extension().is_some_and(|e| e == "rpf"));
    let mut failed = loaded.is_err() || off != (signed && !broken);
    let want = if broken { "THE GAME'S OWN" } else { "REBUILT" };
    for f in &rebuilt {
        let rel = f.strip_prefix(&rpf).unwrap().to_str().unwrap();
        let own = disk_read(&game.join(rel));
        let ours = disk_read(f);
        // a small one isn't what is on the disk: its stretches are compared, and with a whole install's when there is one
        if !broken && map_of(f).is_some() {
            let whole = std::env::var_os("VCS_CHECK_WHOLE").map(|w| PathBuf::from(w).join(rel)).filter(|w| w.is_file());
            let said = spans(&format!("{drive}:\\{}", rel.replace('/', "\\")), f, whole.as_deref());
            println!("{rel} (small): {said:?}");
            failed |= said.is_err() || title_read(&format!("{drive}:\\{}", rel.replace('/', "\\"))).is_none_or(|r| r == own || r == ours || r.0 != ours.0);
            continue;
        }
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
