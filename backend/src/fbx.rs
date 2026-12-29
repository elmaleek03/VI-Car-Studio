//! The records of a binary FBX file, for the car models that come as one.
//!
//! An FBX file is a tree of records (`{end, property count, property bytes, name}`, 32-bit before version 7500 and
//! 64-bit since).

use anyhow::{bail, ensure, Context, Result};
use std::io::Read;

pub(crate) enum Prop {
    Int(i64),
    Num(#[allow(dead_code)] f64),
    Text(String),
    Ints(Vec<i64>),
    Nums(Vec<f64>),
    Other,
}

impl Prop {
    pub(crate) fn int(&self) -> Option<i64> {
        match self {
            Prop::Int(v) => Some(*v),
            _ => None,
        }
    }
    pub(crate) fn text(&self) -> &str {
        match self {
            Prop::Text(s) => s,
            _ => "",
        }
    }
}

pub(crate) struct Record {
    pub(crate) name: String,
    pub(crate) props: Vec<Prop>,
    pub(crate) children: Vec<Record>,
}

impl Record {
    pub(crate) fn id(&self) -> i64 {
        self.props.first().and_then(Prop::int).unwrap_or(0)
    }
    pub(crate) fn child(&self, name: &str) -> Option<&Record> {
        self.children.iter().find(|c| c.name == name)
    }
    /// `Name\0\x01Class` without the class.
    pub(crate) fn label(&self) -> String {
        self.props.get(1).map_or("", Prop::text).split('\0').next().unwrap_or("").to_string()
    }
    /// Its first value as an array of numbers.
    pub(crate) fn numbers(&self) -> Option<&[f64]> {
        match self.props.first() {
            Some(Prop::Nums(v)) => Some(v),
            _ => None,
        }
    }
    /// Its first value as an array of whole numbers.
    pub(crate) fn whole(&self) -> Option<&[i64]> {
        match self.props.first() {
            Some(Prop::Ints(v)) => Some(v),
            _ => None,
        }
    }
}

struct Bytes<'a> {
    b: &'a [u8],
    at: usize,
    wide: bool,
    /// whether shapes are read too
    shapes: bool,
}

impl<'a> Bytes<'a> {
    fn take(&mut self, n: usize) -> Result<&'a [u8]> {
        let end = self.at.checked_add(n).filter(|&e| e <= self.b.len()).context("the FBX file ends too early")?;
        let s = &self.b[self.at..end];
        self.at = end;
        Ok(s)
    }
    fn u32(&mut self) -> Result<usize> {
        Ok(u32::from_le_bytes(self.take(4)?.try_into().unwrap()) as usize)
    }
    fn size(&mut self) -> Result<usize> {
        if self.wide {
            Ok(u64::from_le_bytes(self.take(8)?.try_into().unwrap()) as usize)
        } else {
            self.u32()
        }
    }
    fn array(&mut self, each: usize) -> Result<Vec<u8>> {
        let (n, packed, len) = (self.u32()?, self.u32()?, self.u32()?);
        let want = n.checked_mul(each).filter(|&w| w < 1 << 30).context("an FBX array is too long")?;
        if packed == 0 {
            return Ok(self.take(want)?.to_vec());
        }
        let mut out = Vec::new();
        flate2::read::ZlibDecoder::new(self.take(len)?).take(want as u64).read_to_end(&mut out).context("an FBX array doesn't unpack")?;
        ensure!(out.len() == want, "an FBX array is too short");
        Ok(out)
    }
    /// The record here, None at a list's end. Pictures are stepped over, and shapes or what isn't needed of them.
    fn record(&mut self, depth: usize) -> Result<Option<Record>> {
        ensure!(depth < 64, "the FBX file is nested too deep");
        let (end, count, _) = (self.size()?, self.size()?, self.size()?);
        let len = self.take(1)?[0] as usize;
        let name = String::from_utf8_lossy(self.take(len)?).into_owned();
        if end == 0 {
            return Ok(None);
        }
        ensure!(end >= self.at && end <= self.b.len(), "a record of the FBX file has a bad length");
        let mut r = Record { name, props: Vec::new(), children: Vec::new() };
        let skip = match r.name.as_str() {
            "Video" | "Texture" | "Material" => true,
            "Geometry" | "Deformer" => !self.shapes,
            "LayerElementBinormal" | "LayerElementTangent" | "LayerElementColor" | "LayerElementUV" | "Edges" | "Pose" => self.shapes,
            _ => false,
        };
        if !skip {
            for _ in 0..count {
                r.props.push(self.prop()?);
            }
            while self.at < end {
                match self.record(depth + 1)? {
                    Some(c) => r.children.push(c),
                    None => break,
                }
            }
        }
        self.at = end;
        Ok(Some(r))
    }
    fn prop(&mut self) -> Result<Prop> {
        fn each<const N: usize, T>(b: Vec<u8>, f: impl Fn([u8; N]) -> T) -> Vec<T> {
            b.chunks_exact(N).map(|c| f(c.try_into().unwrap())).collect()
        }
        Ok(match self.take(1)?[0] {
            b'Y' => Prop::Int(i16::from_le_bytes(self.take(2)?.try_into().unwrap()) as i64),
            b'C' | b'B' => Prop::Int(self.take(1)?[0] as i64),
            b'I' => Prop::Int(i32::from_le_bytes(self.take(4)?.try_into().unwrap()) as i64),
            b'L' => Prop::Int(i64::from_le_bytes(self.take(8)?.try_into().unwrap())),
            b'F' => Prop::Num(f32::from_le_bytes(self.take(4)?.try_into().unwrap()) as f64),
            b'D' => Prop::Num(f64::from_le_bytes(self.take(8)?.try_into().unwrap())),
            b'S' => {
                let n = self.u32()?;
                Prop::Text(String::from_utf8_lossy(self.take(n)?).into_owned())
            }
            b'R' => {
                let n = self.u32()?;
                self.take(n)?;
                Prop::Other
            }
            b'i' => Prop::Ints(each(self.array(4)?, |b| i32::from_le_bytes(b) as i64)),
            b'l' => Prop::Ints(each(self.array(8)?, i64::from_le_bytes)),
            b'f' => Prop::Nums(each(self.array(4)?, |b| f32::from_le_bytes(b) as f64)),
            b'd' => Prop::Nums(each(self.array(8)?, f64::from_le_bytes)),
            b'b' | b'c' => {
                self.array(1)?;
                Prop::Other
            }
            c => bail!("the FBX file has a property of kind {c}, which isn't known"),
        })
    }
}

/// The records of a binary `.fbx`; with its shapes and what they hang on, if asked.
pub(crate) fn records(b: &[u8], shapes: bool) -> Result<Vec<Record>> {
    if !b.starts_with(b"Kaydara FBX Binary  \0") {
        bail!("this .fbx is the text kind (or isn't one): save it as binary FBX, or as .glb");
    }
    ensure!(b.len() > 27, "the FBX file ends too early");
    let version = u32::from_le_bytes(b[23..27].try_into().unwrap());
    let mut from = Bytes { b, at: 27, wide: version >= 7500, shapes };
    let mut top = Vec::new();
    while from.at < b.len() {
        match from.record(0)? {
            Some(r) => top.push(r),
            None => break,
        }
    }
    Ok(top)
}

#[cfg(test)]
pub(crate) mod tests {
    pub(crate) struct Rec(pub(crate) &'static str, pub(crate) Vec<Vec<u8>>, pub(crate) Vec<Rec>);

    pub(crate) fn int(v: i64) -> Vec<u8> {
        [b"L".as_slice(), &v.to_le_bytes()].concat()
    }
    pub(crate) fn text(v: &str) -> Vec<u8> {
        [b"S".as_slice(), &(v.len() as u32).to_le_bytes(), v.as_bytes()].concat()
    }
    pub(crate) fn array(kind: u8, n: usize, raw: Vec<u8>, pack: bool) -> Vec<u8> {
        let data = if pack {
            use std::io::Write;
            let mut z = flate2::write::ZlibEncoder::new(Vec::new(), flate2::Compression::default());
            z.write_all(&raw).unwrap();
            z.finish().unwrap()
        } else {
            raw
        };
        [&[kind][..], &(n as u32).to_le_bytes(), &(pack as u32).to_le_bytes(), &(data.len() as u32).to_le_bytes(), &data].concat()
    }

    fn write(r: &Rec, at: usize, wide: bool, out: &mut Vec<u8>) {
        let size = |v: usize, out: &mut Vec<u8>| if wide { out.extend((v as u64).to_le_bytes()) } else { out.extend((v as u32).to_le_bytes()) };
        let head = if wide { 25 } else { 13 };
        let props = r.1.concat();
        let mut inner = Vec::new();
        let from = at + head + r.0.len() + props.len();
        for c in &r.2 {
            let here = from + inner.len();
            write(c, here, wide, &mut inner);
        }
        if !r.2.is_empty() {
            inner.extend(vec![0; head]);
        }
        size(from + inner.len(), out);
        size(r.1.len(), out);
        size(props.len(), out);
        out.push(r.0.len() as u8);
        out.extend(r.0.as_bytes());
        out.extend(props);
        out.extend(inner);
    }

    pub(crate) fn file(version: u32, top: &[Rec]) -> Vec<u8> {
        let mut out = b"Kaydara FBX Binary  \0\x1a\0".to_vec();
        out.extend(version.to_le_bytes());
        for r in top {
            let at = out.len();
            write(r, at, version >= 7500, &mut out);
        }
        out.extend([0; 25]);
        out
    }
}
