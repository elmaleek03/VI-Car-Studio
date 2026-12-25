//! Small rebuilt files: only what is not in the game's own file, with holes where its bytes go
//! (third_party/vicerpf/core/src/thin.rs, `vicerpf --small`). An 81 GB car then takes some megabytes.
//!
//! PengVIn reads the title's files with `pread64` and `read` of the C library, for its Win32 file calls as for
//! DirectStorage. Those two are looked up once, when PengVIn starts, and called through a table of its
//! executable; `serve` puts functions of its own there. They ask which file a descriptor is of, and complete
//! the reads of small files with the game's bytes. Every other read goes on as it was. Nothing else in the
//! process (other libraries, the title) is changed.

use std::ffi::{CStr, c_char, c_int, c_void};
use std::fs::File;
use std::io;
use std::mem::ManuallyDrop;
use std::os::fd::{FromRawFd, RawFd};
use std::os::unix::ffi::OsStrExt;
use std::os::unix::fs::{FileExt, MetadataExt};
use std::path::{Path, PathBuf};
use std::sync::OnceLock;
use std::sync::atomic::{AtomicUsize, Ordering};

/// `len` bytes at `at` of the rebuilt file are those at `from` of the game's.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct Range {
    at: u64,
    from: u64,
    len: u64,
}

struct Map {
    len: u64,
    game_len: u64,
    game_time: u64,
    ranges: Vec<Range>,
    game: PathBuf,
}

impl Map {
    fn parse(b: &[u8]) -> Option<Map> {
        let word = |k: usize| Some(u64::from_le_bytes(b.get(8 + 8 * k..16 + 8 * k)?.try_into().ok()?));
        let body = b.len().checked_sub(8)?;
        let sum = b[..body].iter().fold(0xcbf2_9ce4_8422_2325_u64, |h, &x| (h ^ u64::from(x)).wrapping_mul(0x100_0000_01b3));
        if b.get(..8)? != b"VCSTHIN1" || b[body..] != sum.to_le_bytes() {
            return None;
        }
        let (count, path) = (usize::try_from(word(3)?).ok()?, usize::try_from(word(4)?).ok()?);
        let names = count.checked_mul(24)?.checked_add(48)?;
        if names.checked_add(path)? != body {
            return None;
        }
        let ranges = (0..count)
            .map(|i| Some(Range { at: word(5 + 3 * i)?, from: word(6 + 3 * i)?, len: word(7 + 3 * i)? }))
            .collect::<Option<Vec<_>>>()?;
        let map = Map {
            len: word(0)?,
            game_len: word(1)?,
            game_time: word(2)?,
            ranges,
            game: std::str::from_utf8(&b[names..body]).ok()?.into(),
        };
        let mut end = 0;
        for r in &map.ranges {
            if r.at < end || r.at.checked_add(r.len)? > map.len || r.from.checked_add(r.len)? > map.game_len {
                return None;
            }
            end = r.at + r.len;
        }
        Some(map)
    }
}

/// A small file, and the game's it is completed from.
pub struct Small {
    dev: u64,
    ino: u64,
    len: u64,
    ranges: Vec<Range>,
    game: File,
}

unsafe extern "C" {
    fn getxattr(path: *const c_char, name: *const c_char, value: *mut c_void, size: usize) -> isize;
    fn lseek64(fd: c_int, offset: i64, whence: c_int) -> i64;
    fn mprotect(at: *mut c_void, len: usize, protection: c_int) -> c_int;
    fn dladdr(at: *const c_void, info: *mut DlInfo) -> c_int;
    fn dlopen(name: *const c_char, flags: c_int) -> *mut c_void;
    fn dl_iterate_phdr(each: extern "C" fn(*const PhdrInfo, usize, *mut c_void) -> c_int, data: *mut c_void) -> c_int;
}

impl Small {
    /// The small file at `path`; none when it is an ordinary one.
    pub fn open(path: &Path) -> Result<Option<Small>, String> {
        let name = std::ffi::CString::new(path.as_os_str().as_bytes()).map_err(|e| e.to_string())?;
        let mut mark = [0u8; 64];
        // SAFETY: texts that end in 0, and room of the length given.
        let n = unsafe { getxattr(name.as_ptr(), c"user.vcsmap".as_ptr(), mark.as_mut_ptr().cast(), mark.len()) };
        let file = File::open(path).map_err(|e| e.to_string())?;
        let meta = file.metadata().map_err(|e| e.to_string())?;
        if n < 0 {
            // Copied by something that leaves the mark behind, it would be read as zeros.
            let mut head = [0; 16];
            if meta.len() >= 16 && file.read_exact_at(&mut head, 0).is_ok() && meta.blocks() * 512 < meta.len() / 2 && !plain_filesystem(&file, meta.len()) {
                return Err("it was copied without what completes it: install the mods again".into());
            }
            return Ok(None);
        }
        let damaged = || "its map is damaged: install the mods again".to_owned();
        let (at, len) = std::str::from_utf8(&mark[..n as usize]).ok().and_then(|s| s.split_once(' ')).ok_or_else(damaged)?;
        let (at, len): (u64, u64) = (at.parse().map_err(|_| damaged())?, len.parse().map_err(|_| damaged())?);
        if at.checked_add(len).is_none_or(|end| end > meta.len()) {
            return Err(damaged());
        }
        let mut map = vec![0; len as usize];
        file.read_exact_at(&mut map, at).map_err(|e| e.to_string())?;
        let map = Map::parse(&map).filter(|m| m.len == meta.len()).ok_or_else(damaged)?;
        let game = File::open(&map.game).map_err(|e| format!("the game's {}: {e}", map.game.display()))?;
        let own = game.metadata().map_err(|e| e.to_string())?;
        let time = own.modified().ok().and_then(|t| t.duration_since(std::time::UNIX_EPOCH).ok()).map_or(0, |d| d.as_nanos() as u64);
        if (own.len(), time) != (map.game_len, map.game_time) {
            return Err(format!("the game's {} has changed since the mods were installed: install them again", map.game.display()));
        }
        Ok(Some(Small { dev: meta.dev(), ino: meta.ino(), len: map.len, ranges: map.ranges, game }))
    }

    /// Reads as from a whole file; `own` reads the small file itself. Fills all of `out` unless the file ends or a read fails.
    fn read(&self, own: impl Fn(&mut [u8], u64) -> io::Result<usize>, out: &mut [u8], offset: u64) -> io::Result<usize> {
        let want = (out.len() as u64).min(self.len.saturating_sub(offset)) as usize;
        let mut done = 0;
        let mut i = self.ranges.partition_point(|r| r.at + r.len <= offset);
        while done < want {
            let at = offset + done as u64;
            let left = (want - done) as u64;
            let range = self.ranges.get(i);
            let got = match range {
                Some(r) if r.at <= at => {
                    let n = left.min(r.at + r.len - at) as usize;
                    self.game.read_at(&mut out[done..done + n], r.from + (at - r.at))
                }
                _ => {
                    // Past the last hole the whole of what was asked for goes on: a file opened with O_DIRECT refuses a
                    // length cut to the file's end, which is not one of whole sectors.
                    let n = range.map_or(out.len() - done, |r| left.min(r.at - at) as usize);
                    own(&mut out[done..done + n], at)
                }
            };
            match got {
                Ok(0) => break,
                Ok(n) => {
                    done += n;
                    if range.is_some_and(|r| offset + done as u64 >= r.at + r.len) {
                        i += 1;
                    }
                }
                Err(e) if e.kind() == io::ErrorKind::Interrupted => {}
                Err(e) if done == 0 => return Err(e),
                Err(_) => break,
            }
        }
        Ok(done)
    }
}

/// Whether a file with this little room on the disk may be a whole one: a filesystem that compresses stores less than
/// the length too. Then the file has no holes.
fn plain_filesystem(file: &File, len: u64) -> bool {
    use std::os::fd::AsRawFd;
    const SEEK_HOLE: c_int = 4;
    // SAFETY: plain values, on a file of this function's caller.
    let hole = unsafe { lseek64(file.as_raw_fd(), 0, SEEK_HOLE) };
    hole < 0 || hole as u64 >= len
}

// ---- in place of the C library's ----

type Pread = unsafe extern "C" fn(c_int, *mut c_void, usize, i64) -> isize;
type Read = unsafe extern "C" fn(c_int, *mut c_void, usize) -> isize;

static FILES: OnceLock<Vec<Small>> = OnceLock::new();
static PREAD: AtomicUsize = AtomicUsize::new(0);
static READ: AtomicUsize = AtomicUsize::new(0);

fn real_pread() -> Pread {
    // SAFETY: set to the C library's function before the hook is in place.
    unsafe { std::mem::transmute::<usize, Pread>(PREAD.load(Ordering::Acquire)) }
}

fn real_read() -> Read {
    // SAFETY: as above.
    unsafe { std::mem::transmute::<usize, Read>(READ.load(Ordering::Acquire)) }
}

fn small_of(fd: RawFd) -> Option<&'static Small> {
    // Asked every time: a descriptor's number is used again for other files.
    // SAFETY: borrowed for the call, never closed.
    let meta = ManuallyDrop::new(unsafe { File::from_raw_fd(fd) }).metadata().ok()?;
    let (dev, ino) = (meta.dev(), meta.ino());
    FILES.get()?.iter().find(|f| f.ino == ino && f.dev == dev)
}

fn complete(small: &Small, fd: c_int, buf: *mut c_void, n: usize, offset: u64) -> isize {
    // SAFETY: the caller lends `n` bytes, as to the C library's function.
    let out = unsafe { std::slice::from_raw_parts_mut(buf.cast::<u8>(), n.min(isize::MAX as usize)) };
    let own = |out: &mut [u8], at: u64| {
        // SAFETY: `out` is writable, and `fd` is the caller's.
        let got = unsafe { real_pread()(fd, out.as_mut_ptr().cast(), out.len(), at as i64) };
        if got < 0 { Err(io::Error::last_os_error()) } else { Ok(got as usize) }
    };
    // A failed read leaves its error in `errno`, where the caller looks.
    small.read(own, out, offset).map_or(-1, |n| n as isize)
}

unsafe extern "C" fn pread_here(fd: c_int, buf: *mut c_void, n: usize, offset: i64) -> isize {
    if n != 0 && fd >= 0 && offset >= 0 && !buf.is_null() && let Some(small) = small_of(fd) {
        return complete(small, fd, buf, n, offset as u64);
    }
    // SAFETY: the caller's own call.
    unsafe { real_pread()(fd, buf, n, offset) }
}

unsafe extern "C" fn read_here(fd: c_int, buf: *mut c_void, n: usize) -> isize {
    if n != 0 && fd >= 0 && !buf.is_null() && let Some(small) = small_of(fd) {
        // SAFETY: plain values; 1 is SEEK_CUR.
        let at = unsafe { lseek64(fd, 0, 1) };
        if at >= 0 {
            let got = complete(small, fd, buf, n, at as u64);
            if got > 0 {
                // SAFETY: plain values; 0 is SEEK_SET.
                unsafe { lseek64(fd, at + got as i64, 0) };
            }
            return got;
        }
    }
    // SAFETY: the caller's own call.
    unsafe { real_read()(fd, buf, n) }
}

// ---- the executable's table of imported functions ----

#[repr(C)]
struct DlInfo {
    file: *const c_char,
    base: *mut c_void,
    symbol: *const c_char,
    at: *mut c_void,
}

#[repr(C)]
struct PhdrInfo {
    base: usize,
    name: *const c_char,
    headers: *const Phdr,
    count: u16,
}

#[repr(C)]
struct Phdr {
    kind: u32,
    flags: u32,
    offset: u64,
    at: u64,
    physical: u64,
    file_size: u64,
    size: u64,
    align: u64,
}

const PT_DYNAMIC: u32 = 2;
const PT_GNU_RELRO: u32 = 0x6474_E552;

/// Where the executable keeps the address of `pread64` and of `read`.
#[derive(Default)]
struct Slots {
    pread: Vec<usize>,
    read: Vec<usize>,
    /// what of the executable cannot be written once it has started
    sealed: std::ops::Range<usize>,
}

extern "C" fn first(info: *const PhdrInfo, _: usize, out: *mut c_void) -> c_int {
    // SAFETY: the loader's own tables of the executable, which is the first it lists and stays loaded.
    unsafe {
        let (info, slots) = (&*info, &mut *out.cast::<Slots>());
        let headers = std::slice::from_raw_parts(info.headers, info.count.into());
        if let Some(r) = headers.iter().find(|h| h.kind == PT_GNU_RELRO) {
            slots.sealed = info.base + r.at as usize..info.base + (r.at + r.size) as usize;
        }
        let Some(dynamic) = headers.iter().find(|h| h.kind == PT_DYNAMIC) else { return 1 };
        let mut entry = (info.base + dynamic.at as usize) as *const [usize; 2];
        let (mut strings, mut symbols, mut tables) = (0, 0, [(0, 0); 2]);
        while (*entry)[0] != 0 {
            let [tag, value] = *entry;
            match tag {
                5 => strings = value,
                6 => symbols = value,
                7 => tables[0].0 = value,    // DT_RELA
                8 => tables[0].1 = value,    // its size
                23 => tables[1].0 = value,   // DT_JMPREL
                2 => tables[1].1 = value,    // its size
                _ => {}
            }
            entry = entry.add(1);
        }
        // glibc has made addresses of these
        if strings < info.base || symbols < info.base {
            return 1;
        }
        for (table, size) in tables.into_iter().filter(|t| t.0 >= info.base && t.1 > 0) {
            for r in std::slice::from_raw_parts(table as *const [u64; 3], size / 24) {
                // R_X86_64_GLOB_DAT and R_X86_64_JUMP_SLOT
                if !matches!(r[1] as u32, 6 | 7) {
                    continue;
                }
                let symbol = (symbols + 24 * (r[1] >> 32) as usize) as *const u32;
                let slot = info.base + r[0] as usize;
                match CStr::from_ptr((strings + *symbol as usize) as *const c_char).to_bytes() {
                    b"pread64" | b"pread" => slots.pread.push(slot),
                    b"read" => slots.read.push(slot),
                    _ => {}
                }
            }
        }
        1
    }
}

/// Writes `value` into the slot at `at`, which is `sealed` or not.
fn put(at: usize, value: usize, sealed: &std::ops::Range<usize>) -> io::Result<()> {
    const PAGE: usize = 0x1000;
    let page = (at & !(PAGE - 1)) as *mut c_void;
    let protect = |protection| {
        // SAFETY: a page of the executable's data that holds the slot.
        if unsafe { mprotect(page, PAGE, protection) } == 0 { Ok(()) } else { Err(io::Error::last_os_error()) }
    };
    if sealed.contains(&at) {
        protect(3)?;
    }
    // SAFETY: an aligned pointer of the table; other threads read the old address or the new one.
    unsafe { &*(at as *const AtomicUsize) }.store(value, Ordering::Release);
    if sealed.contains(&at) { protect(1) } else { Ok(()) }
}

/// From here on, the reads PengVIn makes of `files` are complete. Once in a process.
pub fn serve(files: Vec<Small>) -> Result<(), String> {
    let mut slots = Slots::default();
    // SAFETY: `first` takes a `Slots`, and is called before this returns.
    unsafe { dl_iterate_phdr(first, (&raw mut slots).cast()) };
    let now = |of: &[usize]| {
        // SAFETY: slots of the executable's table.
        let mut all = of.iter().map(|&at| unsafe { &*(at as *const AtomicUsize) }.load(Ordering::Acquire));
        all.next().filter(|&f| f != 0 && all.all(|x| x == f))
    };
    let (Some(pread), Some(read)) = (now(&slots.pread), now(&slots.read)) else {
        return Err("this PengVIn reads files in another way, which small mod files need. Switch on whole copies in Vice City Studio's Game Setup and rebuild the mods".into());
    };
    // The functions put there are of this library: it stays loaded whatever becomes of the mod.
    // SAFETY: the address of a function here, and the name the loader gives for it.
    let kept = unsafe {
        let mut info = std::mem::zeroed::<DlInfo>();
        // RTLD_NOW | RTLD_NOLOAD | RTLD_NODELETE
        dladdr(pread_here as *const c_void, &mut info) != 0 && !dlopen(info.file, 2 | 4 | 0x1000).is_null()
    };
    if !kept {
        return Err("the loader could not be kept in memory".into());
    }
    FILES.set(files).map_err(|_| "small files are served already".to_owned())?;
    PREAD.store(pread, Ordering::Release);
    READ.store(read, Ordering::Release);
    for (of, to) in [(&slots.pread, pread_here as *const c_void as usize), (&slots.read, read_here as *const c_void as usize)] {
        for &at in of {
            put(at, to, &slots.sealed).map_err(|e| format!("PengVIn's file reads could not be completed: {e}"))?;
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Every read of a small file is that of the whole one, whatever ranges it goes across.
    #[test]
    fn reads_as_a_whole_file() {
        let dir = tempfile::tempdir().unwrap();
        let noise = |n: usize, mut x: u32| -> Vec<u8> { (0..n).map(|_| { x = x.wrapping_mul(1_664_525).wrapping_add(1_013_904_223); (x >> 24) as u8 }).collect() };
        let (game, mut own) = (noise(60_000, 1), noise(50_000, 2));
        let ranges = vec![Range { at: 4096, from: 8192, len: 12288 }, Range { at: 16384, from: 32768, len: 4096 }, Range { at: 40960, from: 0, len: 4096 }];
        let mut whole = own.clone();
        for r in &ranges {
            whole[r.at as usize..][..r.len as usize].copy_from_slice(&game[r.from as usize..][..r.len as usize]);
            own[r.at as usize..][..r.len as usize].fill(0);
        }
        std::fs::write(dir.path().join("game"), &game).unwrap();
        let small = Small { dev: 0, ino: 0, len: 50_000, ranges, game: File::open(dir.path().join("game")).unwrap() };
        // as a disk may, it gives less than is asked for
        let read = |out: &mut [u8], at: u64| {
            let n = out.len().min(3000).min(own.len() - at as usize);
            out[..n].copy_from_slice(&own[at as usize..][..n]);
            Ok(n)
        };
        for at in (0..50_100).step_by(997).chain([4095, 4096, 16383, 16384, 20479, 20480, 45056, 49999, 50_000]) {
            for n in [1, 16, 4096, 9000, 70_000] {
                let mut out = vec![0xAA; n];
                let got = small.read(read, &mut out, at as u64).unwrap();
                let end = (at + n).min(whole.len()).max(at.min(whole.len()));
                assert_eq!(&out[..got], &whole[at.min(whole.len())..end], "{at}+{n}");
            }
        }
        // whole sectors are asked of a file opened past the cache, over its end too
        let sectors = |out: &mut [u8], at: u64| {
            assert_eq!((out.len() % 4096, at % 4096), (0, 0));
            let n = out.len().min(own.len() - at as usize);
            out[..n].copy_from_slice(&own[at as usize..][..n]);
            Ok(n)
        };
        for at in (0..50_000).step_by(4096) {
            for n in [4096, 16384, 65536] {
                let mut out = vec![0; n];
                let got = small.read(sectors, &mut out, at as u64).unwrap();
                assert_eq!(&out[..got], &whole[at..(at + n).min(whole.len())]);
            }
        }
    }
}
