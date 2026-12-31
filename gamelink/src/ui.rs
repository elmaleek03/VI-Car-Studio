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
use zrox::menu::{Event, Input, Menu, Page, RowKind};
use zrox::{Game, Key};

use crate::spawner::Spawner;

/// The overlay draws: the loader said so before the mod registered.
static OUTSIDE: AtomicBool = AtomicBool::new(false);
/// The game has ticked: before that the DLL has none of the game's functions, so no lock and no memory either.
static READY: AtomicBool = AtomicBool::new(false);
/// After the menu closes the game stays without its controls for that long (ms): the button that closed it is still down.
const AFTER_MS: u64 = 250;
/// Goes up with everything that changes what is shown.
static VERSION: AtomicU32 = AtomicU32::new(1);
static UI: Mutex<Ui> = Mutex::new(Ui::new());

struct Ui {
    menu: Menu,
    /// The categories, each as the player left it. None until they are in the game.
    tabs: Vec<Page>,
    tab: usize,
    /// The car the player is in.
    car: String,
    /// When that is looked at again (ms).
    look: u64,
    /// What was chosen and waits for the tick.
    chosen: Vec<Event>,
    /// Until when the game gets no controls (ms).
    keeps: u64,
    /// What was pressed after that and depends on what comes of it.
    later: Vec<Input>,
    notice: String,
}

impl Ui {
    const fn new() -> Self {
        Self { menu: Menu::new(), tabs: Vec::new(), tab: 0, car: String::new(), look: 0, chosen: Vec::new(), keeps: 0, later: Vec::new(), notice: String::new() }
    }

    fn toggle(&mut self) -> bool {
        self.later.clear();
        if self.menu.is_open() {
            self.leave();
            self.menu.close();
        } else if let Some(page) = self.tabs.get(self.tab) {
            self.menu.open(page.clone());
        }
        self.menu.is_open()
    }

    /// Keeps the category as it is now: its switches, its search and the row.
    fn leave(&mut self) {
        if let (Some(kept), Some(page)) = (self.tabs.get_mut(self.tab), self.menu.page()) {
            if kept.id == page.id {
                *kept = page.clone();
            }
        }
    }

    /// The next category, or the one before. Not while something chosen in this one is on its way.
    fn turn(&mut self, back: bool) {
        let n = self.tabs.len();
        if n == 0 || !self.menu.is_open() || !self.chosen.is_empty() {
            return;
        }
        self.leave();
        self.tab = (self.tab + if back { n - 1 } else { 1 }) % n;
        self.menu.open(self.tabs[self.tab].clone());
    }

    fn press(&mut self, input: Input) {
        let moves = matches!(input, Input::Up | Input::Down | Input::PageUp | Input::PageDown);
        let typing = match input {
            Input::Char(_) => true,
            Input::Erase => self.menu.page().and_then(|p| p.search.as_ref()).is_some_and(|s| !s.is_empty()),
            _ => false,
        };
        // Backspace closes no menu
        if input == Input::Erase && !typing && self.menu.page().map(|p| p.id) == self.tabs.get(self.tab).map(|p| p.id) {
            return;
        }
        if input == Input::Back {
            self.leave();
        }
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

    /// Whether the game is to have no controls now: while the menu is open, and a moment longer.
    fn keeps(&mut self, now: u64) -> bool {
        if self.menu.is_open() {
            self.keeps = now + AFTER_MS;
        }
        now < self.keeps
    }

    /// Runs what was chosen, and what was pressed after it. Whether there was anything.
    fn work(&mut self, mut run: impl FnMut(&mut Menu, Event)) -> bool {
        let mut any = false;
        while !self.chosen.is_empty() {
            any = true;
            let event = self.chosen.remove(0);
            let open = self.menu.is_open();
            if !open {
                // closed since: a search still has to reach the rows of its page
                if let Some(page) = self.tabs.get(self.tab) {
                    self.menu.open(page.clone());
                }
            }
            // the rows of a page and what the trainer takes them for change together, so the category is kept before and after
            self.leave();
            run(&mut self.menu, event);
            self.leave();
            if !open {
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
            &number(v.highlighted.map_or(0, |h| h + 1)), &v.description, &self.notice, &number(self.tab),
            &self.tabs.iter().map(|t| t.title.as_str()).collect::<Vec<_>>().join("|"), &self.car,
            if self.menu.page().map(|p| p.id) == self.tabs.get(self.tab).map(|p| p.id) { "0" } else { "1" }]);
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
pub fn step(g: &Game<'_>, trainer: &mut Spawner) {
    READY.store(true, Ordering::Release);
    let mut ui = UI.lock();
    let open = ui.menu.is_open();
    // messages go above the menu while it is open
    zrox::menu::OPEN.store(open, Ordering::Relaxed);
    let now = g.now_ms();
    if ui.keeps(now) {
        zrox::keep_all_controls();
    }
    let first = ui.tabs.is_empty();
    if first {
        ui.tabs = trainer.tabs(g);
    }
    let any = ui.work(|menu, event| trainer.chose(g, menu, event));
    let mut told = false;
    if open && now >= ui.look {
        ui.look = now + 500;
        let car = trainer.car_name(g);
        told = car != ui.car;
        ui.car = car;
    }
    let notice = if open { zrox::menu::notice(now).unwrap_or_default() } else { String::new() };
    told |= notice != ui.notice;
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

/// Whether the menu can open: the player is in the game.
#[no_mangle]
pub extern "C" fn vcs_ui_ready() -> u32 {
    READY.load(Ordering::Acquire).into()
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
    // Tab and the arrows to the sides: another category
    if matches!(vk, 0x09 | 0x25 | 0x27) {
        UI.lock().turn(vk == 0x25 || (vk == 0x09 && shift != 0));
        changed();
        return;
    }
    let Some(input) = Key::ALL.iter().find(|k| u32::from(k.vk()) == vk).and_then(|&k| Input::from_key(k, shift != 0)) else { return };
    UI.lock().press(input);
    changed();
}

#[no_mangle]
pub extern "C" fn vcs_ui_pad(_on: u32) {}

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
        ui.tabs = alloc::vec![Page::new(0, "Main", alloc::vec![Row::submenu("List").detail("2"), Row::toggle("Get\tin", true)]), Page::new(7, "Other", alloc::vec![Row::action("x")])];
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
        assert_eq!(ui.text(), "Main\t0\t\t1\t2\t1\t\t\t0\tMain|Other\t\t0\ns\tList\t2\n1\tGet in\t\n");
        assert!(!ui.toggle() && ui.text().is_empty());
    }

    #[test]
    fn the_game_has_no_controls_while_it_is_open() {
        let mut ui = ui();
        assert!(!ui.keeps(1000));
        ui.toggle();
        assert!(ui.keeps(1016) && ui.keeps(9000));
        ui.toggle();
        assert!(ui.keeps(9016) && !ui.keeps(9000 + AFTER_MS));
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
    fn a_category_is_as_it_was_left() {
        let mut ui = ui();
        ui.toggle();
        ui.press(Input::Down);
        ui.press(Input::Select);
        ui.work(|_, _| {});
        ui.turn(false);
        assert_eq!(ui.menu.page().unwrap().id, 7);
        ui.press(Input::Erase);
        assert!(ui.menu.is_open(), "Backspace doesn't close it");
        ui.turn(true);
        let page = ui.menu.page().unwrap();
        assert_eq!((page.id, page.selected(), page.rows[1].kind), (0, 1, RowKind::Toggle(false)));
        // and after it was closed
        ui.toggle();
        ui.toggle();
        assert_eq!(ui.menu.page().unwrap().selected(), 1);
        ui.press(Input::Select);
        ui.turn(false);
        assert_eq!(ui.menu.page().unwrap().id, 0, "what was chosen comes first");
    }

    #[test]
    fn a_search_is_kept_with_its_rows() {
        let found = |menu: &mut Menu, event: Event| match event {
            Event::Search { .. } => menu.page_mut().unwrap().set_rows(alloc::vec![Row::action("found")]),
            Event::Selected { .. } => menu.push(Page::new(9, "Wheels", alloc::vec![Row::action("w")])),
            _ => {}
        };
        // closed on the page after it, then closed before the game took the search
        for early in [false, true] {
            let mut ui = Ui::new();
            ui.tabs = alloc::vec![Page::new(3, "All", alloc::vec![Row::action("a"), Row::action("b")]).with_search()];
            ui.toggle();
            ui.press(Input::Char('f'));
            if !early {
                ui.work(found);
                ui.press(Input::Select);
                ui.work(found);
                assert_eq!(ui.menu.page().unwrap().id, 9);
            }
            ui.toggle();
            ui.work(found);
            assert!(!ui.menu.is_open());
            ui.toggle();
            let page = ui.menu.page().unwrap();
            assert_eq!((page.id, page.rows.len(), page.rows[0].label.as_str()), (3, 1, "found"));
        }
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
