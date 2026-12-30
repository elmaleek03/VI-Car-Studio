//! What the menu shows, as gamelink/src/ui.rs writes it, and how it looks: the sheet of modloader/overlay.cpp (Windows), drawn with
//! PengVIn's shapes and text. PengVIn's font has no accents and no signs: letters lose theirs, and the signs are drawn.

use pengvin_mod::overlay::Overlay;

#[derive(Clone, Debug, Default, PartialEq)]
pub struct Line {
    pub kind: char,
    pub label: String,
    pub detail: String,
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct View {
    pub title: String,
    pub searches: bool,
    pub search: String,
    pub position: usize,
    pub count: usize,
    /// The row that is lit, from 1; 0 for none.
    pub lit: usize,
    pub description: String,
    pub notice: String,
    pub tab: usize,
    pub tabs: Vec<String>,
    pub car: String,
    /// On a page below its category.
    pub inside: bool,
    pub rows: Vec<Line>,
}

impl View {
    pub fn read(text: &str) -> Option<Self> {
        let mut lines = text.lines();
        let head: Vec<_> = lines.next()?.split('\t').collect();
        let [title, searches, search, position, count, lit, description, notice, tab, tabs, car, inside] = head[..] else { return None };
        let number = |s: &str| s.parse().unwrap_or(0);
        let rows = lines.filter_map(|l| {
            let mut parts = l.split('\t');
            Some(Line { kind: parts.next()?.chars().next()?, label: plain(parts.next()?), detail: plain(parts.next()?) })
        });
        Some(Self {
            title: plain(title),
            searches: searches == "1",
            search: plain(search),
            position: number(position),
            count: number(count),
            lit: number(lit),
            description: plain(description),
            notice: plain(notice),
            tab: number(tab),
            tabs: tabs.split('|').map(plain).collect(),
            car: plain(car),
            inside: inside == "1",
            rows: rows.collect(),
        })
    }
}

/// The text in the letters PengVIn's font has.
fn plain(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    for c in text.chars() {
        out.push_str(match c {
            ' '..='~' => {
                out.push(c);
                continue;
            }
            'À'..='Å' => "A",
            'à'..='å' => "a",
            'Ç' => "C",
            'ç' => "c",
            'È'..='Ë' => "E",
            'è'..='ë' => "e",
            'Ì'..='Ï' => "I",
            'ì'..='ï' => "i",
            'Ñ' => "N",
            'ñ' => "n",
            'Ò'..='Ö' | 'Ø' => "O",
            'ò'..='ö' | 'ø' => "o",
            'Ù'..='Ü' => "U",
            'ù'..='ü' => "u",
            'Ý' => "Y",
            'ý' | 'ÿ' => "y",
            'ß' => "ss",
            'Æ' => "AE",
            'æ' => "ae",
            '‘' | '’' => "'",
            '“' | '”' => "\"",
            '–' | '—' | '·' => "-",
            '…' => "...",
            _ => "?",
        });
    }
    out
}

pub type Colour = [f32; 4];

/// What is drawn with; the test has one of its own.
pub trait Canvas {
    fn size(&self) -> (f32, f32);
    fn fill(&self, x: f32, y: f32, w: f32, h: f32, radius: f32, c: Colour);
    fn ring(&self, x: f32, y: f32, w: f32, h: f32, radius: f32, thick: f32, c: Colour);
    fn triangle(&self, a: [f32; 2], b: [f32; 2], c: [f32; 2], with: Colour);
    fn line(&self, a: [f32; 2], b: [f32; 2], thick: f32, with: Colour);
    /// The scale for letters `px` high.
    fn font(&self, px: f32) -> f32;
    fn measure(&self, text: &str, font: f32) -> (f32, f32);
    /// From its top left corner.
    fn text(&self, x: f32, y: f32, text: &str, font: f32, c: Colour);
}

impl Canvas for Overlay {
    fn size(&self) -> (f32, f32) {
        (self.width, self.height)
    }
    fn fill(&self, x: f32, y: f32, w: f32, h: f32, radius: f32, c: Colour) {
        self.rect(x, y, w, h, c, radius);
    }
    fn ring(&self, x: f32, y: f32, w: f32, h: f32, radius: f32, thick: f32, c: Colour) {
        self.outline(x, y, w, h, c, radius, thick);
    }
    fn triangle(&self, a: [f32; 2], b: [f32; 2], c: [f32; 2], w: Colour) {
        // SAFETY: the host's function, for the frame it lent the surface for.
        unsafe { (self.triangle)(self.ctx, a[0], a[1], b[0], b[1], c[0], c[1], w[0], w[1], w[2], w[3]) };
    }
    fn line(&self, a: [f32; 2], b: [f32; 2], thick: f32, with: Colour) {
        Overlay::line(self, a[0], a[1], b[0], b[1], with, thick);
    }
    fn font(&self, px: f32) -> f32 {
        self.text_scale(px / self.height)
    }
    fn measure(&self, text: &str, font: f32) -> (f32, f32) {
        Overlay::measure(self, text, font)
    }
    fn text(&self, x: f32, y: f32, text: &str, font: f32, c: Colour) {
        Overlay::text(self, x, y, text, font, c, 0);
    }
}

const fn colour(rgb: u32, a: f32) -> Colour {
    [(rgb >> 16 & 255) as f32 / 255.0, (rgb >> 8 & 255) as f32 / 255.0, (rgb & 255) as f32 / 255.0, a]
}
const ACCENT: Colour = colour(0xFF8A2A, 1.0);
const WHITE: Colour = colour(0xF8FAFF, 1.0);
const SOFT: Colour = colour(0xC3D1E4, 1.0);
const GREY: Colour = colour(0x93A3BB, 1.0);
const LINE: Colour = colour(0x2A3C55, 1.0);
const BASE: Colour = colour(0x050C16, 0.85);
const LIFTED: Colour = colour(0x132F52, 1.0);
const EDGE: Colour = colour(0x6F8BA8, 1.0);

// at a height of 1080, as in modloader/overlay.cpp
const WIDTH: f32 = 440.0;
const PAD: f32 = 24.0;
const HEAD: f32 = 68.0;
const TABS: f32 = 34.0;
const TOP: f32 = HEAD + TABS + 12.0;
const ROW: f32 = 34.0;
const SEARCH: f32 = 42.0;
const ABOUT: f32 = 62.0;
const FOOT: f32 = 40.0;
const MARGIN: f32 = 24.0;
const TITLES: [&str; 5] = ["All vehicles", "My wheel setups", "New cars", "This car", "Options"];

#[derive(Clone, Copy)]
enum Side {
    Left,
    Right,
    Middle,
}

/// The sheet's own measures, on the canvas.
struct Sheet<'a, C> {
    on: &'a C,
    x: f32,
    y: f32,
    s: f32,
}

impl<C: Canvas> Sheet<'_, C> {
    fn fill(&self, x: f32, y: f32, w: f32, h: f32, r: f32, c: Colour) {
        self.on.fill(self.x + x * self.s, self.y + y * self.s, w * self.s, h * self.s, r * self.s, c);
    }
    fn ring(&self, x: f32, y: f32, w: f32, h: f32, r: f32, thick: f32, c: Colour) {
        self.on.ring(self.x + x * self.s, self.y + y * self.s, w * self.s, h * self.s, r * self.s, (thick * self.s).max(1.0), c);
    }
    fn point(&self, x: f32, y: f32) -> [f32; 2] {
        [self.x + x * self.s, self.y + y * self.s]
    }
    fn wide(&self, text: &str, font: f32) -> f32 {
        self.on.measure(text, font).0 / self.s
    }
    /// The text, or as much of it as there is room for.
    fn cut(&self, text: &str, font: f32, room: f32) -> String {
        if self.wide(text, font) <= room {
            return text.into();
        }
        let mut short = text.to_owned();
        while short.pop().is_some() && self.wide(&format!("{}...", short.trim_end()), font) > room {}
        format!("{}...", short.trim_end())
    }
    #[allow(clippy::too_many_arguments)]
    fn put(&self, text: &str, font: f32, x: f32, y: f32, w: f32, h: f32, side: Side, c: Colour) {
        if text.is_empty() || w <= 0.0 {
            return;
        }
        let text = self.cut(text, font, w);
        let (wide, high) = self.on.measure(&text, font);
        let free = w * self.s - wide;
        let left = match side {
            Side::Left => 0.0,
            Side::Right => free,
            Side::Middle => free / 2.0,
        };
        self.on.text(self.x + x * self.s + left, self.y + y * self.s + (h * self.s - high) / 2.0, &text, font, c);
    }
    /// Several lines, as many as fit.
    fn write(&self, text: &str, font: f32, x: f32, y: f32, w: f32, lines: usize, c: Colour) {
        let mut all = vec![String::new()];
        for word in text.split_whitespace() {
            let last = all.last_mut().unwrap();
            let longer = if last.is_empty() { word.to_owned() } else { format!("{last} {word}") };
            if last.is_empty() || self.wide(&longer, font) <= w {
                *last = longer;
            } else {
                all.push(word.to_owned());
            }
        }
        if all.len() > lines {
            let rest = all.split_off(lines - 1).join(" ");
            all.push(rest);
        }
        for (i, line) in all.iter().enumerate() {
            self.put(line, font, x, y + 16.0 * i as f32, w, 16.0, Side::Left, c);
        }
    }
    /// An arrow's head around a point: to the left, right, up or down.
    fn arrow(&self, x: f32, y: f32, to: [f32; 2], c: Colour) {
        let r = 3.2;
        let across = [to[1], to[0]];
        self.on.triangle(self.point(x + to[0] * r, y + to[1] * r), self.point(x - to[0] * r + across[0] * r, y - to[1] * r + across[1] * r),
            self.point(x - to[0] * r - across[0] * r, y - to[1] * r - across[1] * r), c);
    }
}

enum Cap {
    Sides,
    Ways,
    Name(&'static str),
}

/// Draws the menu; `pad`: it is steered with a controller.
pub fn draw(on: &impl Canvas, v: &View, pad: bool) {
    let (across, down) = on.size();
    if across < 1.0 || down < 1.0 {
        return;
    }
    let s = (down / 1080.0).clamp(0.5, 4.0).min(across / (WIDTH + 2.0 * MARGIN));
    let list = TOP + if v.searches { SEARCH } else { 0.0 };
    let about = list + ROW * v.rows.len().max(1) as f32 + 10.0;
    let foot = about + ABOUT + 10.0;
    let high = foot + FOOT;
    let p = Sheet { on, x: across - (WIDTH + MARGIN) * s, y: if down > (high + MARGIN) * s { MARGIN * s } else { 0.0 }, s };
    let [title, name, text, small, over] = [20.0, 14.0, 14.0, 12.5, 11.0].map(|px| on.font(px * s));
    let (x, right) = (PAD, WIDTH - PAD);
    let inner = right - x;

    p.fill(0.0, 0.0, WIDTH, high, 20.0, colour(0x020307, 0.90));
    p.ring(0.0, 0.0, WIDTH, high, 20.0, 1.0, LINE);
    let whose = if v.car.is_empty() { "VI CAR STUDIO".into() } else { format!("VI CAR STUDIO  -  {}", v.car) };
    p.put(&whose, over, x, 14.0, inner - 70.0, 16.0, Side::Left, ACCENT);
    let shown = if v.inside { format!("Wheels: {}", v.title) } else { TITLES.get(v.tab).map_or(v.title.clone(), |t| (*t).into()) };
    p.put(&shown, title, x, 32.0, inner - 70.0, 28.0, Side::Left, WHITE);
    if v.count > 0 {
        p.put(&format!("{} / {}", v.position, v.count), small, right - 70.0, 33.0, 70.0, 26.0, Side::Right, GREY);
    }

    let bar = inner + 16.0;
    p.fill(x - 8.0, HEAD, bar, TABS, TABS / 2.0, BASE);
    let widths: Vec<f32> = v.tabs.iter().map(|t| p.wide(t, small) + 14.0).collect();
    let sum: f32 = widths.iter().sum();
    let mut at = x - 8.0;
    for (i, tab) in v.tabs.iter().enumerate() {
        let w = if sum > bar { widths[i] * bar / sum } else { widths[i] + (bar - sum) / v.tabs.len() as f32 };
        if i == v.tab {
            p.fill(at + 3.0, HEAD + 3.0, w - 6.0, TABS - 6.0, (TABS - 6.0) / 2.0, LIFTED);
            p.fill(at + w / 2.0 - 12.0, HEAD + TABS - 6.0, 24.0, 2.5, 1.2, ACCENT);
        }
        p.put(tab, small, at + 2.0, HEAD, w - 4.0, TABS, Side::Middle, if i == v.tab { WHITE } else { SOFT });
        at += w;
    }

    if v.searches {
        let used = !v.search.is_empty();
        p.fill(x - 8.0, TOP, bar, 32.0, 10.0, BASE);
        p.ring(x - 8.0, TOP, bar, 32.0, 10.0, 1.0, if used { ACCENT } else { LINE });
        let sign = if used { ACCENT } else { GREY };
        p.ring(x + 5.0, TOP + 9.0, 10.0, 10.0, 5.0, 1.5, sign);
        on.line(p.point(x + 13.5, TOP + 17.5), p.point(x + 17.5, TOP + 21.5), (1.5 * s).max(1.0), sign);
        let (what, c) = match used {
            true => (format!("{}|", v.search), WHITE),
            false => (if pad { "Search with the keyboard" } else { "Type to search" }.into(), GREY),
        };
        p.put(&what, text, x + 28.0, TOP, inner - 40.0, 32.0, Side::Left, c);
    }

    if v.rows.is_empty() {
        p.put("Nothing found", text, x, list, inner, ROW, Side::Left, GREY);
    }
    for (i, r) in v.rows.iter().enumerate() {
        let y = list + ROW * i as f32;
        let lit = i + 1 == v.lit;
        let mut room = inner;
        if lit {
            p.fill(x - 10.0, y + 1.0, inner + 20.0, ROW - 2.0, 10.0, colour(0xFF8A2A, 0.13));
            p.ring(x - 10.0, y + 1.0, inner + 20.0, ROW - 2.0, 10.0, 1.5, ACCENT);
        }
        match r.kind {
            's' => {
                p.arrow(right - 5.0, y + ROW / 2.0, [1.0, 0.0], if lit { ACCENT } else { GREY });
                room -= 22.0;
            }
            '0' | '1' => {
                let (set, ky) = (r.kind == '1', y + (ROW - 18.0) / 2.0);
                p.fill(right - 34.0, ky, 34.0, 18.0, 9.0, if set { ACCENT } else { LIFTED });
                if !set {
                    p.ring(right - 34.0, ky, 34.0, 18.0, 9.0, 1.0, EDGE);
                }
                p.fill(right - if set { 15.0 } else { 31.0 }, ky + 3.0, 12.0, 12.0, 6.0, if set { WHITE } else { SOFT });
                room -= 46.0;
            }
            _ => {}
        }
        let detail = if r.detail.is_empty() { 0.0 } else { p.wide(&r.detail, small).min(150.0) + 1.0 };
        p.put(&r.detail, small, x + room - detail, y, detail, ROW, Side::Right, if lit { WHITE } else { GREY });
        p.put(&r.label, name, x, y, room - detail - 10.0, ROW, Side::Left, if lit { WHITE } else { SOFT });
    }

    let told = !v.notice.is_empty();
    p.fill(x - 10.0, about, inner + 20.0, ABOUT, 14.0, BASE);
    p.ring(x - 10.0, about, inner + 20.0, ABOUT, 14.0, 1.0, if told { ACCENT } else { LINE });
    p.write(if told { &v.notice } else { &v.description }, small, x + 4.0, about + 7.0, inner - 8.0, 3, if told { WHITE } else { SOFT });

    let back = if v.inside { "back" } else { "close" };
    let keys = match pad {
        true => [(Cap::Sides, "tab"), (Cap::Ways, "move"), (Cap::Name("X/A"), "choose"), (Cap::Name("O/B"), back), (Cap::Name("L1 R1"), "page")],
        false => [(Cap::Sides, "tab"), (Cap::Ways, "move"), (Cap::Name("Enter"), "choose"), (Cap::Name("Esc"), back), (Cap::Name("PgDn"), "page")],
    };
    let sizes = keys.iter().map(|(cap, does)| (match cap { Cap::Name(n) => (p.wide(n, over) + 12.0).max(22.0), _ => 34.0 }, p.wide(does, small))).collect::<Vec<_>>();
    // the room between them is what is left
    let gap = ((bar - sizes.iter().map(|(w, d)| w + d + 5.0).sum::<f32>()) / 4.0).clamp(2.0, 14.0);
    let mut kx = x - 8.0;
    for ((cap, does), (w, d)) in keys.iter().zip(sizes) {
        p.ring(kx, foot + 8.0, w, 20.0, 6.0, 1.0, EDGE);
        let (cx, cy) = (kx + w / 2.0, foot + 18.0);
        match cap {
            Cap::Sides => { p.arrow(cx - 7.0, cy, [-1.0, 0.0], WHITE); p.arrow(cx + 7.0, cy, [1.0, 0.0], WHITE) }
            Cap::Ways => { p.arrow(cx - 7.0, cy, [0.0, -1.0], WHITE); p.arrow(cx + 7.0, cy, [0.0, 1.0], WHITE) }
            Cap::Name(n) => p.put(n, over, kx, foot + 8.0, w, 20.0, Side::Middle, WHITE),
        }
        p.put(does, small, kx + w + 5.0, foot + 8.0, d + 1.0, 20.0, Side::Left, GREY);
        kx += w + d + 5.0 + gap;
    }
}

#[cfg(test)]
pub mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::fmt::Write;

    pub const TEXT: &str = "All vehicles\t1\tgt\t2\t339\t2\tGrand “Élève” coupé, the long description of a car that goes on over more than a single line of the card\t\t0\tVehicles|Setups|New cars|This car|Options\tKarin Growler\t0\n\
        s\tMy wheel setups\t12\ns\tNew cars\t3\n1\tImmune car\t\n0\tReplace the last one\t\na\tRepair\t\na\tKarin gt86vi with a name that is far too long to fit in one row\tgrowler\na\tÉlève\tmine\n";

    /// Writes down what is drawn, a call in a line.
    struct Paper(f32, f32, RefCell<String>);
    impl Paper {
        fn note(&self, what: &str, n: &[f32], c: Colour, text: &str) {
            let _ = writeln!(self.2.borrow_mut(), "{what}\t{}\t{}\t{text}", n.iter().map(f32::to_string).collect::<Vec<_>>().join(" "), c.map(|v| v.to_string()).join(" "));
        }
    }
    impl Canvas for Paper {
        fn size(&self) -> (f32, f32) { (self.0, self.1) }
        fn fill(&self, x: f32, y: f32, w: f32, h: f32, r: f32, c: Colour) { assert!(w > 0.0 && h > 0.0); self.note("fill", &[x, y, w, h, r], c, "") }
        fn ring(&self, x: f32, y: f32, w: f32, h: f32, r: f32, t: f32, c: Colour) { self.note("ring", &[x, y, w, h, r, t], c, "") }
        fn triangle(&self, a: [f32; 2], b: [f32; 2], c: [f32; 2], w: Colour) { self.note("triangle", &[a, b, c].concat(), w, "") }
        fn line(&self, a: [f32; 2], b: [f32; 2], t: f32, w: Colour) { self.note("line", &[a[0], a[1], b[0], b[1], t], w, "") }
        fn font(&self, px: f32) -> f32 { px }
        fn measure(&self, text: &str, font: f32) -> (f32, f32) { (text.len() as f32 * font * 0.52, font * 1.2) }
        fn text(&self, x: f32, y: f32, text: &str, font: f32, c: Colour) { assert!(text.is_ascii(), "{text}"); self.note("text", &[x, y, font], c, text) }
    }

    #[test]
    fn it_reads_what_the_menu_writes() {
        let v = View::read(TEXT).unwrap();
        assert_eq!((v.title.as_str(), v.searches, v.position, v.count, v.lit, v.tab, v.inside), ("All vehicles", true, 2, 339, 2, 0, false));
        assert_eq!((v.tabs.len(), v.rows.len(), v.rows[6].label.as_str(), v.rows[2].kind), (5, 7, "Eleve", '1'));
        assert!(View::read("").is_none() && View::read("a\tb\n").is_none());
    }

    #[test]
    fn it_stays_in_the_picture() {
        let mut v = View::read(TEXT).unwrap();
        for (w, h) in [(1280.0, 720.0), (1280.0, 800.0), (1920.0, 1080.0), (2560.0, 1440.0), (3840.0, 2160.0), (3440.0, 1440.0), (640.0, 480.0), (400.0, 900.0), (0.0, 0.0)] {
            for pad in [false, true] {
                v.rows.resize(10, Line { kind: 'a', label: "x".into(), detail: String::new() });
                let paper = Paper(w, h, RefCell::default());
                draw(&paper, &v, pad);
                for line in paper.2.borrow().lines().filter(|l| l.starts_with("fill") || l.starts_with("text")) {
                    let parts: Vec<_> = line.split('\t').collect();
                    let n: Vec<f32> = parts[1].split(' ').map(|n| n.parse().unwrap()).collect();
                    let (wide, high) = if parts[0] == "fill" { (n[2], n[3]) } else { paper.measure(parts[3], n[2]) };
                    assert!(n[0] >= -0.5 && n[1] >= -0.5 && n[0] + wide <= w + 0.5 && n[1] + high <= h + 0.5, "{w}x{h}: {line}");
                }
            }
        }
        // for a look at it: VCS_DRAWN, a file (pengvin/trainer/look.py paints it)
        if let Ok(file) = std::env::var("VCS_DRAWN") {
            let paper = Paper(1920.0, 1080.0, RefCell::default());
            draw(&paper, &View::read(TEXT).unwrap(), false);
            std::fs::write(file, paper.2.into_inner()).unwrap();
        }
    }
}
