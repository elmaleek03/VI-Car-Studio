// SPDX-License-Identifier: GPL-3.0-only
//! The car trainer's menu as the mod loader's overlay shows it (modloader/overlay.cpp).
//!
//! The overlay draws over the finished picture and reads the keys and controllers itself, on a thread of its own. Moving, typing and
//! going back happen here on that thread, at once and without the game. Only what the player chose waits for the game's next tick
//! ([`step`]), as only there the game's functions can be called.

use alloc::string::String;
use alloc::vec::Vec;
use core::sync::atomic::{AtomicBool, AtomicU32, Ordering};

use zrox::host::Mutex;
use zrox::menu::{Event, Input, Menu, MenuHandler, Page, RowKind};
use zrox::{Game, Key};

/// The overlay draws: the loader said so before the mod registered.
static OUTSIDE: AtomicBool = AtomicBool::new(false);
/// The game has ticked: before that the DLL has none of the game's functions, so no lock and no memory either.
static READY: AtomicBool = AtomicBool::new(false);
/// The player steers with a controller.
static PAD: AtomicBool = AtomicBool::new(false);
/// Goes up with everything that changes what is shown.
static VERSION: AtomicU32 = AtomicU32::new(1);
static UI: Mutex<Ui> = Mutex::new(Ui::new());

struct Ui {
    menu: Menu,
    /// The first page, as it would open now. None until the player is in the game.
    home: Option<Page>,
    /// What was chosen and waits for the tick.
    chosen: Vec<Event>,
    /// What was pressed after that and depends on what comes of it.
    later: Vec<Input>,
    notice: String,
}

impl Ui {
    const fn new() -> Self {
        Self { menu: Menu::new(), home: None, chosen: Vec::new(), later: Vec::new(), notice: String::new() }
    }

    fn toggle(&mut self) -> bool {
        self.later.clear();
        if self.menu.is_open() {
            self.menu.close();
        } else if let Some(home) = &self.home {
            self.menu.open(home.clone());
        }
        self.menu.is_open()
    }

    fn press(&mut self, input: Input) {
        let moves = matches!(input, Input::Up | Input::Down | Input::PageUp | Input::PageDown);
        let typing = match input {
            Input::Char(_) => true,
            Input::Erase => self.menu.page().and_then(|p| p.search.as_ref()).is_some_and(|s| !s.is_empty()),
            _ => false,
        };
        let searching = self.chosen.iter().all(|e| matches!(e, Event::Search { .. }));
        if !moves && !self.chosen.is_empty() && !(typing && searching && self.later.is_empty()) {
            self.later.push(input);
            return;
        }
        match self.menu.input(input) {
            None | Some(Event::Closed) => {}
            Some(event) => {
                if matches!(event, Event::Search { .. }) {
                    // only the last text counts
                    self.chosen.retain(|e| !matches!(e, Event::Search { .. }));
                }
                self.chosen.push(event);
            }
        }
    }

    /// Runs what was chosen, and what was pressed after it. Whether there was anything.
    fn work(&mut self, mut run: impl FnMut(&mut Menu, Event)) -> bool {
        let mut any = false;
        while !self.chosen.is_empty() {
            any = true;
            let event = self.chosen.remove(0);
            let open = self.menu.is_open();
            run(&mut self.menu, event);
            if !open {
                // closed since: a page that comes now doesn't open it again
                self.menu.close();
            }
            while self.chosen.is_empty() && !self.later.is_empty() {
                let next = self.later.remove(0);
                self.press(next);
            }
        }
        any
    }

    /// What to draw, a line each: the menu, then its rows. Empty: closed.
    fn text(&self) -> String {
        let Some(v) = self.menu.view() else { return String::new() };
        let mut out = String::new();
        let line = |out: &mut String, parts: &[&str]| {
            for (i, part) in parts.iter().enumerate() {
                if i > 0 {
                    out.push('\t');
                }
                out.extend(part.chars().map(|c| if c.is_control() { ' ' } else { c }));
            }
            out.push('\n');
        };
        let number = |n: usize| alloc::format!("{n}");
        line(&mut out, &[&v.title, if v.search.is_some() { "1" } else { "0" }, v.search.as_deref().unwrap_or(""), &number(v.position), &number(v.count),
            &number(v.highlighted.map_or(0, |h| h + 1)), &v.description, &self.notice]);
        for r in &v.rows {
            let kind = match r.kind {
                RowKind::Action => "a",
                RowKind::Submenu => "s",
                RowKind::Toggle(false) => "0",
                RowKind::Toggle(true) => "1",
            };
            line(&mut out, &[kind, &r.label, &r.detail]);
        }
        out
    }
}

fn changed() {
    VERSION.fetch_add(1, Ordering::AcqRel);
}

pub fn drawn_outside() -> bool {
    OUTSIDE.load(Ordering::Acquire)
}

/// Inside the game's tick.
pub fn step(g: &Game<'_>, handler: &mut impl MenuHandler) {
    READY.store(true, Ordering::Release);
    let mut ui = UI.lock();
    let open = ui.menu.is_open();
    // messages go above the menu while it is open
    zrox::menu::OPEN.store(open, Ordering::Relaxed);
    if open {
        zrox::keep_menu_buttons(PAD.load(Ordering::Relaxed));
    }
    let any = ui.work(|menu, event| {
        // it tells the player itself what went wrong
        let _ = handler.event(g, menu, event);
    });
    let first = ui.home.is_none();
    if any || first {
        // its switches as they are now
        ui.home = handler.open(g).ok();
    }
    let now = g.now_ms();
    let notice = if open { zrox::menu::notice(now).unwrap_or_default() } else { String::new() };
    let told = notice != ui.notice;
    ui.notice = notice;
    drop(ui);
    if !open {
        if let Some(text) = zrox::menu::take_notice(now) {
            let _ = g.notify(&text);
        }
    }
    if any || first || told {
        changed();
    }
}

/// The overlay can draw. Called before the game first reads input; later it changes nothing.
#[no_mangle]
pub extern "C" fn vcs_ui_on() {
    OUTSIDE.store(true, Ordering::Release);
}

/// Opens or closes the menu; whether it is open now. It stays closed until the player is in the game.
#[no_mangle]
pub extern "C" fn vcs_ui_toggle() -> u32 {
    if !READY.load(Ordering::Acquire) {
        return 0;
    }
    let open = UI.lock().toggle();
    changed();
    open.into()
}

/// A key went down or repeats, as Windows numbers them. A controller's buttons come as the keys that do the same.
#[no_mangle]
pub extern "C" fn vcs_ui_key(vk: u32, shift: u32) {
    if !READY.load(Ordering::Acquire) {
        return;
    }
    let Some(input) = Key::ALL.iter().find(|k| u32::from(k.vk()) == vk).and_then(|&k| Input::from_key(k, shift != 0)) else { return };
    UI.lock().press(input);
    changed();
}

#[no_mangle]
pub extern "C" fn vcs_ui_pad(on: u32) {
    PAD.store(on != 0, Ordering::Relaxed);
}

#[no_mangle]
pub extern "C" fn vcs_ui_version() -> u32 {
    VERSION.load(Ordering::Acquire)
}

/// Writes what to draw ([`Ui::text`], UTF-8) to `out`; its length, 0 while the menu is closed or when it doesn't fit.
///
/// # Safety
/// `room` bytes at `out`.
#[no_mangle]
pub unsafe extern "C" fn vcs_ui_view(out: *mut u8, room: usize) -> usize {
    if !READY.load(Ordering::Acquire) {
        return 0;
    }
    let text = UI.lock().text();
    if text.len() > room {
        return 0;
    }
    core::ptr::copy_nonoverlapping(text.as_ptr(), out, text.len());
    text.len()
}

#[cfg(test)]
mod tests {
    use super::*;
    use zrox::Row;

    fn ui() -> Ui {
        let mut ui = Ui::new();
        ui.home = Some(Page::new(0, "Main", alloc::vec![Row::submenu("List").detail("2"), Row::toggle("Get\tin", true)]));
        ui
    }
    fn sub(menu: &mut Menu) {
        menu.push(Page::new(1, "List", alloc::vec![Row::action("a"), Row::action("b")]).with_search());
    }

    #[test]
    fn it_opens_only_in_the_game() {
        let mut none = Ui::new();
        assert!(!none.toggle() && none.text().is_empty());
        let mut ui = ui();
        assert!(ui.toggle());
        assert_eq!(ui.text(), "Main\t0\t\t1\t2\t1\t\t\ns\tList\t2\n1\tGet in\t\n");
        assert!(!ui.toggle() && ui.text().is_empty());
    }

    #[test]
    fn moving_needs_no_tick_and_later_presses_wait_for_it() {
        let mut ui = ui();
        ui.toggle();
        ui.press(Input::Down);
        ui.press(Input::Up);
        assert!(ui.chosen.is_empty());
        // into the list, down and choose, all before the game ticks
        ui.press(Input::Select);
        ui.press(Input::Select);
        assert_eq!((ui.chosen.len(), ui.later.len()), (1, 1));
        let mut seen = Vec::new();
        assert!(ui.work(|menu, e| { if seen.is_empty() { sub(menu) } seen.push(e) }));
        assert_eq!(seen, [Event::Selected { page: 0, row: 0 }, Event::Selected { page: 1, row: 0 }]);
        assert!(!ui.work(|_, _| panic!("nothing is left")));
    }

    #[test]
    fn a_closed_menu_stays_closed() {
        let mut ui = ui();
        ui.toggle();
        ui.press(Input::Select);
        ui.toggle();
        let mut ran = false;
        ui.work(|menu, _| { ran = true; sub(menu) });
        assert!(ran && ui.text().is_empty());
    }

    #[test]
    fn typing_asks_once_with_the_last_text() {
        let mut ui = ui();
        ui.toggle();
        sub(&mut ui.menu);
        for c in "abc".chars() {
            ui.press(Input::Char(c));
        }
        ui.press(Input::Erase);
        assert_eq!(ui.chosen, [Event::Search { page: 1, text: "ab".into() }]);
        // Enter is for what the search finds
        ui.press(Input::Select);
        assert_eq!(ui.later, [Input::Select]);
    }
}
