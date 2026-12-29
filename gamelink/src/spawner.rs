// SPDX-License-Identifier: GPL-3.0-only
//! The spawner: a menu in the game with the wheel setups and new cars of the installed mods, and every vehicle of the game.
//!
//! A setup is a recipe of its own that VICS put into the game's data (app/VICarStudio/Services/WheelMod.cs): a car made from it has
//! that rim, tyre, width, camber, offset and ride height from the start. Nothing is fitted afterwards, so the steps of the game's
//! tuning shops don't matter here.

use alloc::boxed::Box;
use alloc::format;
use alloc::rc::Rc;
use alloc::string::{String, ToString};
use alloc::vec::Vec;
use core::cell::Cell;
use core::sync::atomic::{AtomicUsize, Ordering};

use zrox::menu::{Event, Menu, MenuHandler, Page, Row};
use zrox::{Error, Flow, Game, Key, Mod, Model, ScriptHandle};

use crate::{name64, of_recipe, recipes};

/// The list the loader gives (`vcs_set_spawner`): UTF-8, one on each line, `setup<tab>vehicle<tab>recipe<tab>name` or `car<tab>name<tab>donor`.
static AT: AtomicUsize = AtomicUsize::new(0);
static LEN: AtomicUsize = AtomicUsize::new(0);

/// Called before the DLL is linked: it only keeps where the list is. With none there is no menu, and its key stays free.
///
/// # Safety
/// `len` bytes at `text`, for as long as the game runs.
#[no_mangle]
pub unsafe extern "C" fn vcs_set_spawner(text: *const u8, len: usize) {
    LEN.store(len, Ordering::Release);
    AT.store(text as usize, Ordering::Release);
}

const MAIN: u32 = 0;
const SETUPS: u32 = 1;
const CARS: u32 = 2;
const ALL: u32 = 3;

/// How long a car may take to come, its model from the disk included (ms).
const PATIENCE: u64 = 20_000;

#[derive(Clone, Debug, PartialEq, Eq)]
struct Setup {
    vehicle: String,
    recipe: u32,
    name: String,
}

#[derive(Clone, Debug, PartialEq, Eq)]
struct NewCar {
    name: String,
    donor: String,
}

/// Lines that aren't as they should be are left out.
fn read(list: &str) -> (Vec<Setup>, Vec<NewCar>) {
    let (mut setups, mut cars) = (Vec::new(), Vec::new());
    for line in list.lines() {
        let mut p = line.split('\t').map(str::trim);
        match (p.next(), p.next(), p.next(), p.next()) {
            (Some("setup"), Some(vehicle), Some(recipe), Some(name)) if !vehicle.is_empty() && !name.is_empty() => {
                if let Ok(recipe @ 1..) = u32::from_str_radix(recipe, 16) {
                    setups.push(Setup { vehicle: vehicle.into(), recipe, name: name.into() });
                }
            }
            (Some("car"), Some(name), Some(donor), None) if !name.is_empty() && !donor.is_empty() => cars.push(NewCar { name: name.into(), donor: donor.into() }),
            _ => {}
        }
    }
    (setups, cars)
}

/// What the menu and the jobs it starts share.
struct Shared {
    get_in: Cell<bool>,
    replace: Cell<bool>,
    /// The car that came last.
    last: Cell<Option<ScriptHandle>>,
    /// One is on its way.
    busy: Cell<bool>,
}

struct Spawner {
    setups: Vec<Setup>,
    cars: Vec<NewCar>,
    /// Every vehicle with its label, read when the page opens, and which of them the page shows.
    all: Vec<(String, Model)>,
    shown: Vec<usize>,
    shared: Rc<Shared>,
}

/// Registers the menu when the loader gave a list.
pub fn register(m: &mut Mod) {
    let (at, len) = (AT.load(Ordering::Acquire), LEN.load(Ordering::Acquire));
    if at == 0 || len == 0 {
        return;
    }
    // SAFETY: the loader's promise (`vcs_set_spawner`).
    let Ok(list) = core::str::from_utf8(unsafe { core::slice::from_raw_parts(at as *const u8, len) }) else { return };
    let (setups, cars) = read(list);
    zrox::log!("spawner: {} setup(s), {} new car(s)", setups.len(), cars.len());
    let shared = Rc::new(Shared { get_in: Cell::new(true), replace: Cell::new(true), last: Cell::new(None), busy: Cell::new(false) });
    m.menu(Key::F7, Spawner { setups, cars, all: Vec::new(), shown: Vec::new(), shared });
}

/// The look of VICS: near-black with one orange.
pub const STYLE: &str = "name=VICS\ntag=VI Car Studio\naccent=FF8A2A\naccent_dark=B85A10\nbanner_top=17191D\nbanner_bottom=0B0C0E\npanel=0B0C0E\nhighlight=FF8A2A\ntext_highlight=0B0C0E";

impl Spawner {
    fn main(&self) -> Page {
        Page::new(MAIN, "Spawner", alloc::vec![
            Row::submenu("Wheel setups").detail(self.setups.len().to_string()).description("Cars with the wheels and stance you saved in VICS"),
            Row::submenu("New cars").detail(self.cars.len().to_string()).description("Cars you added to the game"),
            Row::submenu("All vehicles").description("Every vehicle of the game. Type to search"),
            Row::toggle("Get in", self.shared.get_in.get()).description("Sit in the car as soon as it is there"),
            Row::toggle("Replace the last one", self.shared.replace.get()).description("Takes the car you spawned before away"),
            Row::action("Repair").description("The car you are in"),
            Row::action("Flip upright").description("The car you are in"),
            Row::action("Remove the last one").description("The car you spawned last"),
        ])
    }

    fn setup_rows(&self) -> Vec<Row> {
        if self.setups.is_empty() {
            return alloc::vec![Row::action("None yet").description("Save one in VICS: Wheels, then Setups")];
        }
        self.setups.iter().map(|s| Row::action(s.name.clone()).detail(s.vehicle.clone())).collect()
    }

    fn car_rows(&self) -> Vec<Row> {
        if self.cars.is_empty() {
            return alloc::vec![Row::action("None yet").description("Tick \"Add it as a new car\" in VICS")];
        }
        self.cars.iter().map(|c| Row::action(c.name.clone()).detail(c.donor.clone())).collect()
    }

    /// Those whose label holds every word of `text`.
    fn find(&mut self, text: &str) -> Vec<Row> {
        self.shown = matching(self.all.iter().map(|a| a.0.as_str()), text);
        self.shown.iter().map(|&i| Row::action(self.all[i].0.clone())).collect()
    }

    fn chosen(&mut self, g: &Game<'_>, page: u32, row: usize) -> zrox::Result<()> {
        match page {
            SETUPS => {
                let Some(s) = self.setups.get(row) else { return Ok(()) };
                spawn(g, &self.shared, s.name.clone(), Model::from_hash(name64(&s.vehicle)), Some(s.recipe))
            }
            CARS => {
                let Some(c) = self.cars.get(row) else { return Ok(()) };
                // a new car has its donor's recipes under names of its own
                let all = recipes::of(name64(&c.donor)).into_iter().map(|r| recipes::on_add_on(&c.name, r)).collect::<Vec<_>>();
                spawn(g, &self.shared, c.name.clone(), Model::from_hash(name64(&c.name)), one_of(&all, g.now_ms()))
            }
            ALL => {
                let Some((label, model)) = self.shown.get(row).and_then(|&i| self.all.get(i)) else { return Ok(()) };
                spawn(g, &self.shared, label.clone(), *model, one_of(&recipes::of(model.hash()), g.now_ms()))
            }
            _ => Ok(()),
        }
    }
}

/// Another one each time, as in the streets; none for a vehicle without.
fn one_of(all: &[u32], turn: u64) -> Option<u32> {
    if all.is_empty() { None } else { Some(all[(turn % all.len() as u64) as usize]) }
}

fn matching<'a>(labels: impl Iterator<Item = &'a str>, text: &str) -> Vec<usize> {
    let text = text.to_lowercase();
    labels.enumerate().filter(|(_, l)| { let l = l.to_lowercase(); text.split_whitespace().all(|w| l.contains(w)) }).map(|(i, _)| i).collect()
}

impl MenuHandler for Spawner {
    fn open(&mut self, g: &Game<'_>) -> zrox::Result<Page> {
        g.set_menu_style(STYLE);
        Ok(self.main())
    }

    fn event(&mut self, g: &Game<'_>, menu: &mut Menu, event: Event) -> zrox::Result<()> {
        let done = match event {
            Event::Selected { page: MAIN, row } => match row {
                0 => { menu.push(Page::new(SETUPS, "Wheel setups", self.setup_rows())); Ok(()) }
                1 => { menu.push(Page::new(CARS, "New cars", self.car_rows())); Ok(()) }
                2 => {
                    self.all = g.vehicle_models().iter().map(|m| (m.label(), m.model)).collect();
                    let rows = self.find("");
                    menu.push(Page::new(ALL, "All vehicles", rows).with_search());
                    Ok(())
                }
                5 | 6 => match g.player()?.vehicle()? {
                    Some(car) => if row == 5 { car.repair() } else { car.flip_upright() },
                    None => g.notify("You aren't in a vehicle"),
                },
                7 => match self.shared.last.take() {
                    Some(car) => remove(g, car),
                    None => g.notify("You haven't spawned one"),
                },
                _ => Ok(()),
            },
            Event::Selected { page, row } => self.chosen(g, page, row),
            Event::Toggled { page: MAIN, row, on } => {
                if row == 3 { self.shared.get_in.set(on) } else { self.shared.replace.set(on) }
                Ok(())
            }
            Event::Search { page: ALL, text } => {
                let rows = self.find(&text);
                if let Some(p) = menu.page_mut() {
                    p.set_rows(rows);
                }
                Ok(())
            }
            _ => Ok(()),
        };
        if let Err(why) = &done {
            let _ = g.notify(&format!("{why}"));
        }
        done
    }
}

/// Takes a car away, if it is still there. The one the player sits in stays.
fn remove(g: &Game<'_>, car: ScriptHandle) -> zrox::Result<()> {
    if zrox::commands::player_vehicle(g).0 == car.0 {
        return g.notify("You are sitting in it: it stays");
    }
    match g.entity_from_handle(car) {
        Ok(it) => it.delete(),
        Err(_) => Ok(()),
    }
}

/// Puts a car 6 m ahead of the player: from `recipe`, as the cars in the streets are made, or without one. It comes some ticks later.
fn spawn(g: &Game<'_>, shared: &Rc<Shared>, label: String, model: Model, recipe: Option<u32>) -> zrox::Result<()> {
    if shared.busy.get() {
        return g.notify("The last one is still on its way");
    }
    let me = g.player()?;
    let (at, heading) = (me.ahead(6.0)?, me.heading()?);
    let shared = shared.clone();
    let until = g.now_ms() + PATIENCE;
    // those of the recipe that were there before: not the new one. None: not asked for yet
    let mut before: Option<Vec<[u64; 2]>> = None;
    let mut came: Option<ScriptHandle> = None;
    shared.busy.set(true);
    let mut step: Box<dyn FnMut(&Game<'_>) -> Result<bool, String>> = {
        let (shared, label) = (shared.clone(), label.clone());
        Box::new(move |g| {
            let say = |e: Error| e.to_string();
            if g.now_ms() > until {
                // one that came but can't be got into stays: it is the last one
                return if came.is_some() { Ok(true) } else { Err("it didn't come in time".into()) };
            }
            let Some(car) = came else {
                match (recipe, &before) {
                    (Some(recipe), None) => {
                        let there = of_recipe(g, recipe).into_iter().map(|c| c.0.0).collect();
                        match g.spawn_vehicle_configured(model, recipe, 0, at, heading) {
                            Ok(_) => before = Some(there),
                            Err(Error::ModelStreaming) => {}
                            Err(e) => return Err(say(e)),
                        }
                    }
                    (Some(recipe), Some(there)) => {
                        came = of_recipe(g, recipe).into_iter().filter(|c| !there.contains(&c.0.0) && c.1.distance(at) < 8.0)
                            .min_by(|a, b| a.1.distance(at).total_cmp(&b.1.distance(at))).map(|c| c.0);
                    }
                    (None, _) => match g.spawn_vehicle(model, at, heading) {
                        Ok(car) => came = Some(car.entity().handle().map_err(say)?),
                        Err(Error::ModelStreaming) => {}
                        Err(e) => return Err(say(e)),
                    },
                }
                if let Some(car) = came {
                    zrox::log!("spawner: {label} is there");
                    // the one before goes only now, and not from under the player: they are moved first
                    if !shared.get_in.get() {
                        if let (Some(old), true) = (shared.last.replace(Some(car)), shared.replace.get()) {
                            remove(g, old).map_err(say)?;
                        }
                        return Ok(true);
                    }
                }
                return Ok(false);
            };
            let Some(it) = g.vehicle_from_handle(car) else { return Err("it is gone again".into()) };
            if !g.vehicle_ready(&it) || g.player().map_err(say)?.enter(&it).is_err() {
                return Ok(false);
            }
            if let (Some(old), true) = (shared.last.replace(Some(car)), shared.replace.get()) {
                remove(g, old).map_err(say)?;
            }
            Ok(true)
        })
    };
    g.every(25, move |g| {
        let said = match step(g) {
            Ok(false) => return Ok(Flow::Continue),
            Ok(true) => label.clone(),
            Err(why) => format!("{label}: {why}"),
        };
        shared.busy.set(false);
        let _ = g.notify(&said);
        Ok(Flow::Stop)
    });
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_list_reads() {
        let (setups, cars) = read("setup\telegy\t0BADCAFE\tStreet, low\r\ncar\tmycar\tzion2\nsetup\telegy\tnothing\tx\nsetup\telegy\t00000000\tx\nsetup\t\t1\tx\ncar\tonly\n\nother\ta\tb\tc\n");
        assert_eq!(setups, [Setup { vehicle: "elegy".into(), recipe: 0x0BAD_CAFE, name: "Street, low".into() }]);
        assert_eq!(cars, [NewCar { name: "mycar".into(), donor: "zion2".into() }]);
        assert_eq!(read(""), (Vec::new(), Vec::new()));
    }

    #[test]
    fn a_search_takes_every_word() {
        let all = ["Annis Elegy", "Annis '90 Elegy", "Bravado Banshee"];
        assert_eq!(matching(all.into_iter(), "ele 90"), [1]);
        assert_eq!(matching(all.into_iter(), "ANNIS"), [0, 1]);
        assert_eq!(matching(all.into_iter(), "").len(), 3);
        assert!(matching(all.into_iter(), "boat").is_empty());
    }

    #[test]
    fn a_recipe_is_picked_only_where_there_is_one() {
        assert_eq!(one_of(&[], 5), None);
        assert_eq!((0..3).map(|t| one_of(&[7, 8], t).unwrap()).collect::<Vec<_>>(), [7, 8, 7]);
    }
}
