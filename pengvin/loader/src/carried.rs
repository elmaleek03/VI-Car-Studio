//! A mod in one file: this library, and behind it what the mod needs (*Export for PengVIn*, `ModExport.cs`). The library is
//! loaded as if that weren't there.
//!
//! The file ends with `VCSCAR01`, where the rest begins and how long it is (u64, little endian). That rest is gzip: `vcs1`,
//! then files, each the length of its path (u32), its path, its time (u64, ns since 1970), its length (u64) and its bytes;
//! a path of no length ends them. The first is `vicerpf-<version>`; the mod's own are in `mod/`.

use std::fs::{self, File};
use std::io::{self, BufReader, Read, Seek, SeekFrom, Take};
use std::path::{Component, Path, PathBuf};
use std::time::{Duration, UNIX_EPOCH};

use flate2::read::GzDecoder;

const MARK: &[u8; 8] = b"VCSCAR01";
const END: u64 = 24;

type Rest = GzDecoder<BufReader<Take<File>>>;

/// What stands before a file's bytes.
struct Head {
    path: String,
    time: u64,
    len: u64,
}

fn bad(why: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, why.to_owned())
}

fn word<const N: usize>(from: &mut impl Read) -> io::Result<[u8; N]> {
    let mut b = [0; N];
    from.read_exact(&mut b)?;
    Ok(b)
}

fn head(from: &mut impl Read) -> io::Result<Option<Head>> {
    let len = u32::from_le_bytes(word(from)?) as usize;
    if len == 0 {
        return Ok(None);
    }
    if len > 4096 {
        return Err(bad("damaged"));
    }
    let mut path = vec![0; len];
    from.read_exact(&mut path)?;
    let path = String::from_utf8(path).map_err(|_| bad("damaged"))?;
    // it stays in the folder it is unpacked to
    if path.contains('\\') || !Path::new(&path).components().all(|c| matches!(c, Component::Normal(_))) {
        return Err(bad("a file in it has a path that leads elsewhere"));
    }
    Ok(Some(Head { path, time: u64::from_le_bytes(word(from)?), len: u64::from_le_bytes(word(from)?) }))
}

/// The rest of `file`, past `vcs1`; none when it carries nothing.
fn open(file: &Path) -> io::Result<Option<Rest>> {
    let mut f = File::open(file)?;
    let size = f.metadata()?.len();
    if size < END {
        return Ok(None);
    }
    f.seek(SeekFrom::Start(size - END))?;
    if &word::<8>(&mut f)? != MARK {
        return Ok(None);
    }
    let (at, len) = (u64::from_le_bytes(word(&mut f)?), u64::from_le_bytes(word(&mut f)?));
    if at.checked_add(len).and_then(|end| end.checked_add(END)) != Some(size) {
        return Err(bad("damaged"));
    }
    f.seek(SeekFrom::Start(at))?;
    let mut rest = GzDecoder::new(BufReader::with_capacity(1 << 16, f.take(len)));
    if &word::<4>(&mut rest)? != b"vcs1" {
        return Err(bad("made by a newer Vice City Studio"));
    }
    Ok(Some(rest))
}

/// The name of the builder `file` carries; none when it carries no mod.
pub fn builder(file: &Path) -> io::Result<Option<String>> {
    let Some(mut rest) = open(file)? else { return Ok(None) };
    let first = head(&mut rest)?.filter(|h| h.path.starts_with("vicerpf-") && !h.path.contains('/'));
    first.map(|h| Some(h.path)).ok_or_else(|| bad("damaged"))
}

/// Writes what `file` carries into the folder `to`, the builder only if it is wanted. Read to its end, where its sum is checked.
pub fn unpack(file: &Path, to: &Path, builder: bool) -> io::Result<()> {
    let mut rest = open(file)?.ok_or_else(|| bad("it carries no mod"))?;
    let mut first = true;
    while let Some(h) = head(&mut rest)? {
        let mut bytes = (&mut rest).take(h.len);
        let got = if first && !builder {
            io::copy(&mut bytes, &mut io::sink())?
        } else {
            let path: PathBuf = to.join(&h.path);
            path.parent().map_or(Ok(()), fs::create_dir_all)?;
            let mut out = File::create(&path)?;
            let got = io::copy(&mut bytes, &mut out)?;
            // the times tell the builder which archives are as they were
            out.set_modified(UNIX_EPOCH + Duration::from_nanos(h.time))?;
            got
        };
        if got != h.len {
            return Err(bad("damaged"));
        }
        first = false;
    }
    if rest.read(&mut [0])? != 0 {
        return Err(bad("damaged"));
    }
    Ok(())
}

#[cfg(test)]
pub mod tests {
    use super::*;
    use std::io::Write;

    /// A library that carries `files`.
    pub fn carrying(at: &Path, files: &[(&str, &[u8])]) {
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
        let mut out = b"the library".to_vec();
        let begins = out.len() as u64;
        out.extend(&z);
        out.extend(MARK);
        out.extend(begins.to_le_bytes());
        out.extend((z.len() as u64).to_le_bytes());
        fs::write(at, out).unwrap();
    }

    #[test]
    fn unpacks_what_it_carries() {
        let dir = tempfile::tempdir().unwrap();
        let (file, to) = (dir.path().join("car.so"), dir.path().join("to"));
        carrying(&file, &[("vicerpf-1", b"tool"), ("mod/a.rpf/x", b"one"), ("mod/empty", b"")]);
        assert_eq!(builder(&file).unwrap().as_deref(), Some("vicerpf-1"));
        unpack(&file, &to, false).unwrap();
        assert!(!to.join("vicerpf-1").exists());
        assert_eq!((fs::read(to.join("mod/a.rpf/x")).unwrap(), fs::read(to.join("mod/empty")).unwrap()), (b"one".to_vec(), vec![]));
        let time = fs::metadata(to.join("mod/a.rpf/x")).unwrap().modified().unwrap();
        assert_eq!(time.duration_since(UNIX_EPOCH).unwrap().as_nanos(), 1_700_000_000_123_456_700);
        unpack(&file, &to, true).unwrap();
        assert_eq!(fs::read(to.join("vicerpf-1")).unwrap(), b"tool");
    }

    #[test]
    fn refuses_a_damaged_one() {
        let dir = tempfile::tempdir().unwrap();
        let (file, to) = (dir.path().join("car.so"), dir.path().join("to"));
        carrying(&file, &[("vicerpf-1", b"tool"), ("mod/x", &[7; 5000])]);
        let good = fs::read(&file).unwrap();
        // a part of a download carries nothing that is known
        fs::write(&file, &good[..good.len() - 9]).unwrap();
        assert!(builder(&file).unwrap().is_none());
        // its sum is wrong
        let mut other = good.clone();
        let at = other.len() - 24 - 8;
        other[at] ^= 1;
        fs::write(&file, &other).unwrap();
        assert!(unpack(&file, &to, true).is_err());
        // a byte is missing in it
        let mut other = good.clone();
        other.remove(40);
        fs::write(&file, &other).unwrap();
        assert!(builder(&file).is_err());
        for path in ["../x", "/x", "mod/../../x", "mod\\x"] {
            carrying(&file, &[("vicerpf-1", b""), (path, b"x")]);
            assert!(unpack(&file, &to, true).is_err(), "{path}");
        }
        assert!(!dir.path().join("x").exists());
    }
}
