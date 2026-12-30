//! Windows files as they lie in memory: the game's executable, to compare and to find things in, and vcs_gamelink.dll, to run.
//! The DLL has no imports and no entry point, so that its sections and relocations are all there is to do.

use std::ffi::c_void;

unsafe extern "C" {
    fn mmap(at: *mut c_void, len: usize, prot: i32, flags: i32, fd: i32, offset: i64) -> *mut c_void;
    fn mprotect(at: *mut c_void, len: usize, prot: i32) -> i32;
}
const READ: i32 = 1;
const WRITE: i32 = 2;
const EXEC: i32 = 4;
const PRIVATE_ANONYMOUS: i32 = 0x22;

const RELOCATIONS: usize = 5;
const IMPORTS: usize = 1;
const EXPORTS: usize = 0;

pub fn u16_at(b: &[u8], at: usize) -> Option<usize> {
    Some(u16::from_le_bytes(b.get(at..at.checked_add(2)?)?.try_into().ok()?).into())
}
pub fn u32_at(b: &[u8], at: usize) -> Option<usize> {
    Some(u32::from_le_bytes(b.get(at..at.checked_add(4)?)?.try_into().ok()?) as usize)
}
fn u64_at(b: &[u8], at: usize) -> Option<u64> {
    Some(u64::from_le_bytes(b.get(at..at.checked_add(8)?)?.try_into().ok()?))
}
fn name_at(b: &[u8], at: usize) -> Option<&[u8]> {
    b.get(at..)?.split(|&c| c == 0).next()
}

/// What the headers say; of a file or of an image.
pub struct Headers {
    at: usize,
    pub timestamp: u32,
    pub size: usize,
    head: usize,
    sections: Vec<Section>,
}
struct Section {
    rva: usize,
    size: usize,
    file: usize,
    in_file: usize,
    code: bool,
    written: bool,
}

impl Headers {
    pub fn of(b: &[u8]) -> Option<Self> {
        let at = u32_at(b, 0x3C)?;
        if b.get(..2)? != b"MZ" || b.get(at..at + 4)? != b"PE\0\0" || u16_at(b, at + 24)? != 0x20B {
            return None;
        }
        let first = at + 24 + u16_at(b, at + 20)?;
        let sections = (0..u16_at(b, at + 6)?).map(|i| {
            let s = first + 40 * i;
            let flags = u32_at(b, s + 36)?;
            Some(Section { size: u32_at(b, s + 8)?, rva: u32_at(b, s + 12)?, in_file: u32_at(b, s + 16)?, file: u32_at(b, s + 20)?, code: flags >> 29 & 1 == 1, written: flags >> 31 & 1 == 1 })
        });
        Some(Self { at, timestamp: u32_at(b, at + 8)? as u32, size: u32_at(b, at + 24 + 56)?, head: u32_at(b, at + 24 + 60)?, sections: sections.collect::<Option<_>>()? })
    }

    fn directory(&self, b: &[u8], which: usize) -> Option<(usize, usize)> {
        let at = self.at + 24 + 112 + 8 * which;
        Some((u32_at(b, at)?, u32_at(b, at + 4)?))
    }

    /// Lays the file's parts out where they are in memory.
    fn lay(&self, file: &[u8], image: &mut [u8]) -> Option<()> {
        image.get_mut(..self.head)?.copy_from_slice(file.get(..self.head)?);
        for s in &self.sections {
            let len = s.in_file.min(s.size);
            image.get_mut(s.rva..s.rva + len)?.copy_from_slice(file.get(s.file..s.file + len)?);
        }
        Some(())
    }
}

/// The executable as it is in memory before anything was changed in it.
pub fn image(file: &[u8]) -> Option<Vec<u8>> {
    let h = Headers::of(file)?;
    if h.size > 1 << 30 {
        return None;
    }
    let mut image = vec![0; h.size];
    h.lay(file, &mut image)?;
    Some(image)
}

/// Goes through the functions the image imports by name, and where it keeps their addresses, until `take` is content.
pub fn imports(image: &[u8], mut take: impl FnMut(&[u8], usize) -> bool) -> Option<usize> {
    let mut at = Headers::of(image)?.directory(image, IMPORTS)?.0;
    loop {
        let (names, slots) = (u32_at(image, at)?, u32_at(image, at + 16)?);
        if slots == 0 {
            return None;
        }
        let names = if names == 0 { slots } else { names };
        for i in 0.. {
            let entry = u64_at(image, names + 8 * i)?;
            if entry == 0 {
                break;
            }
            // by number otherwise
            if entry >> 63 == 0 && take(name_at(image, entry as usize + 2)?, slots + 8 * i) {
                return Some(slots + 8 * i);
            }
        }
        at += 20;
    }
}

/// Where the image keeps the address of the function it imports under this name.
pub fn import_slot(image: &[u8], name: &[u8]) -> Option<usize> {
    imports(image, |n, _| n == name)
}

/// The one place in the image's code with these bytes.
pub fn find_code(image: &[u8], bytes: &[u8]) -> Option<usize> {
    let mut found = None;
    for s in Headers::of(image)?.sections.iter().filter(|s| s.code) {
        let part = image.get(s.rva..s.rva + s.size)?;
        let mut from = 0;
        while let Some(i) = part[from..].windows(4).position(|w| w == &bytes[..4]) {
            if part[from + i..].starts_with(bytes) && found.replace(s.rva + from + i).is_some() {
                return None;
            }
            from += i + 1;
        }
    }
    found
}

/// A DLL that is in memory for good.
pub struct Library {
    image: &'static [u8],
    pub base: usize,
}

impl Library {
    pub fn load(file: &[u8]) -> Result<Self, String> {
        let h = Headers::of(file).ok_or("it isn't a Windows DLL")?;
        if h.directory(file, IMPORTS).is_none_or(|d| d.1 != 0) {
            return Err("it has imports".into());
        }
        let size = h.size.next_multiple_of(4096);
        // SAFETY: new memory of our own.
        let at = unsafe { mmap(std::ptr::null_mut(), size, READ | WRITE, PRIVATE_ANONYMOUS, -1, 0) };
        if at as isize == -1 {
            return Err(format!("no memory: {}", std::io::Error::last_os_error()));
        }
        // SAFETY: just made, `size` bytes, and nobody else's.
        let image = unsafe { std::slice::from_raw_parts_mut(at.cast::<u8>(), size) };
        h.lay(file, image).ok_or("it is cut off")?;
        relocate(&h, image, at as usize).ok_or("its relocations are damaged")?;
        for s in h.sections.iter().filter(|s| !s.written) {
            // SAFETY: pages of the image; sections start on pages.
            if unsafe { mprotect(at.byte_add(s.rva), s.size.next_multiple_of(4096), if s.code { READ | EXEC } else { READ }) } != 0 {
                return Err(format!("its code can't run: {}", std::io::Error::last_os_error()));
            }
        }
        Ok(Self { image, base: at as usize })
    }

    /// The address of an export.
    pub fn get(&self, name: &str) -> Result<usize, String> {
        self.find(name.as_bytes()).map(|rva| self.base + rva).ok_or_else(|| format!("it has no {name}"))
    }

    fn find(&self, name: &[u8]) -> Option<usize> {
        let b = self.image;
        let at = Headers::of(b)?.directory(b, EXPORTS)?.0;
        let (functions, names, numbers) = (u32_at(b, at + 28)?, u32_at(b, at + 32)?, u32_at(b, at + 36)?);
        let i = (0..u32_at(b, at + 24)?).find(|i| u32_at(b, names + 4 * i).and_then(|n| name_at(b, n)) == Some(name))?;
        u32_at(b, functions + 4 * u16_at(b, numbers + 2 * i)?)
    }
}

fn relocate(h: &Headers, image: &mut [u8], base: usize) -> Option<()> {
    let by = (base as u64).wrapping_sub(u64_at(image, h.at + 24 + 24)?);
    let (mut at, size) = h.directory(image, RELOCATIONS)?;
    let end = at + size;
    while at < end {
        let (page, len) = (u32_at(image, at)?, u32_at(image, at + 4)?);
        if len < 8 {
            return None;
        }
        for i in (at + 8..at + len).step_by(2) {
            let entry = u16_at(image, i)?;
            match entry >> 12 {
                0 => {}
                10 => {
                    let to = page + (entry & 0xFFF);
                    let moved = u64_at(image, to)?.wrapping_add(by);
                    image.get_mut(to..to + 8)?.copy_from_slice(&moved.to_le_bytes());
                }
                _ => return None,
            }
        }
        at += len;
    }
    Some(())
}
