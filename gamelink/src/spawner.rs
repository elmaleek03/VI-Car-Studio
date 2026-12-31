// SPDX-License-Identifier: GPL-3.0-only
//! The car trainer: a menu in the game that makes cars with the wheels the player chooses, and repairs, resets and protects the one they drive.
//! It has the wheel setups and new cars of the installed mods, and every vehicle of the game.
//!
//! A setup is a recipe of its own that VICS put into the game's data (app/VICarStudio/Services/WheelMod.cs): a car made from it has
//! that rim, tyre, width, camber, offset and ride height from the start. Nothing is fitted afterwards, so the steps of the game's
//! tuning shops don't matter here. The game's own recipes of a vehicle differ in wheels, paint and trim, so none is taken by chance
//! unless the player asks for it.

use alloc::boxed::Box;
use alloc::format;
use alloc::rc::Rc;
use alloc::string::{String, ToString};
use alloc::vec::Vec;
use core::cell::{Cell, RefCell};
use core::sync::atomic::{AtomicUsize, Ordering};

use zrox::menu::{Event, Menu, MenuHandler, Page, Row};
use zrox::{Error, Flow, Game, Key, Mod, Model, ScriptHandle, Vehicle};

use crate::{name64, of_recipe, recipes};

/// The list the loader gives (`vcs_set_spawner`): UTF-8, one on each line, `setup<tab>vehicle<tab>recipe<tab>name` or `car<tab>name<tab>donor`.
static AT: AtomicUsize = AtomicUsize::new(0);
static LEN: AtomicUsize = AtomicUsize::new(0);

/// Called before the DLL is linked: it only keeps where the list is. Without a call there is no menu, and its key stays free. The loader's
/// first line, `trainer`, is there without any setup or new car too.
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
const WHEELS: u32 = 4;
/// Categories of the overlay (ui.rs) with rows of the first page: which.
const CAR: u32 = 5;
const SPAWNING: u32 = 6;
const CAR_ROWS: [usize; 4] = [row::THIS_CAR, row::IMMUNE, row::REPAIR, row::RESET];
const SPAWNING_ROWS: [usize; 3] = [row::GET_IN, row::REPLACE, row::REMOVE];

/// The rows of the first page.
mod row {
    pub const SETUPS: usize = 0;
    pub const CARS: usize = 1;
    pub const ALL: usize = 2;
    pub const THIS_CAR: usize = 3;
    pub const IMMUNE: usize = 4;
    pub const REPAIR: usize = 5;
    pub const RESET: usize = 6;
    pub const GET_IN: usize = 7;
    pub const REPLACE: usize = 8;
    pub const REMOVE: usize = 9;
}

/// How often the car the player drives is looked at while it should be immune (ms).
const GUARD: u64 = 250;

/// How long a car may take to come, its model from the disk included (ms).
const PATIENCE: u64 = 20_000;
/// How long the player has sat in the new car before the one before goes, when they are put into it again, and how often (ms).
const SEATED: u64 = 400;
const AGAIN: u64 = 1_500;
const TRIES: u32 = 4;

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

/// What a car can be made from: a setup, one of the game's versions, or any of those.
#[derive(Clone, Debug, PartialEq, Eq)]
struct Choice {
    name: String,
    recipe: Option<u32>,
}

/// The setups of the vehicle first, then the game's versions by number, and chance last.
fn choices(setups: &[Setup], model: u64, versions: &[u32]) -> Vec<Choice> {
    let mut all: Vec<Choice> = setups.iter().filter(|s| name64(&s.vehicle) == model).map(|s| Choice { name: s.name.clone(), recipe: Some(s.recipe) }).collect();
    all.extend(versions.iter().enumerate().map(|(i, &r)| Choice { name: format!("Game version {}", i + 1), recipe: Some(r) }));
    if versions.len() > 1 {
        all.push(Choice { name: "Any game version".into(), recipe: None });
    }
    all
}

/// The car whose wheels are being chosen.
struct Choosing {
    label: String,
    model: Model,
    choices: Vec<Choice>,
    versions: Vec<u32>,
    /// The new one takes the place of this one.
    instead: Option<ScriptHandle>,
}

/// A car the trainer made immune.
struct Guarded {
    car: ScriptHandle,
    /// Its tyres could burst before.
    tyres: bool,
    /// Its damage when it was last looked at.
    mark: u64,
}

/// What the menu and the jobs it starts share.
struct Shared {
    get_in: Cell<bool>,
    replace: Cell<bool>,
    /// The car that came last.
    last: Cell<Option<ScriptHandle>>,
    /// One is on its way.
    busy: Cell<bool>,
    /// Every car the player gets into takes no damage.
    immune: Cell<bool>,
    guarded: RefCell<Vec<Guarded>>,
}

pub struct Spawner {
    setups: Vec<Setup>,
    cars: Vec<NewCar>,
    /// Every vehicle with its label, read when it is first needed, and which of them the page shows.
    all: Vec<(String, Model)>,
    shown: Vec<usize>,
    choosing: Option<Choosing>,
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
    zrox::log!("car trainer: {} setup(s), {} new car(s)", setups.len(), cars.len());
    let shared = Rc::new(Shared { get_in: Cell::new(true), replace: Cell::new(true), last: Cell::new(None), busy: Cell::new(false),
        immune: Cell::new(false), guarded: RefCell::new(Vec::new()) });
    let guarding = shared.clone();
    m.on_start(move |g| {
        let shared = guarding.clone();
        g.every(GUARD, move |g| {
            if shared.immune.get() {
                // no player or car for a moment (loading, say): it is looked at again
                let _ = guard(g, &shared);
            }
            Ok(Flow::Continue)
        });
        Ok(())
    });
    let spawner = Spawner { setups, cars, all: Vec::new(), shown: Vec::new(), choosing: None, shared };
    if !crate::ui::drawn_outside() {
        zrox::log!("car trainer: no overlay: the menu is the game's own, which is slower");
        m.menu(Key::F2, spawner);
        return;
    }
    let mut spawner = Some(spawner);
    m.on_start(move |g| {
        if let Some(mut spawner) = spawner.take() {
            g.every(1, move |g| {
                crate::ui::step(g, &mut spawner);
                Ok(Flow::Continue)
            });
        }
        Ok(())
    });
}

/// The look of VICS: near-black with one orange.
pub const STYLE: &str = "name=VICS\ntag=VI Car Studio\naccent=FF8A2A\naccent_dark=B85A10\nbanner_top=17191D\nbanner_bottom=0B0C0E\npanel=0B0C0E\nhighlight=FF8A2A\ntext_highlight=0B0C0E";

impl Spawner {
    /// The overlay's categories.
    pub fn tabs(&mut self, g: &Game<'_>) -> Vec<Page> {
        self.know_all(g);
        let main = self.main();
        let some = |rows: &[usize]| rows.iter().map(|&i| main.rows[i].clone()).collect();
        let all = self.find("");
        alloc::vec![
            Page::new(ALL, "Vehicles", all).with_search(),
            Page::new(SETUPS, "Setups", self.setup_rows()),
            Page::new(CARS, "New cars", self.car_rows()),
            Page::new(CAR, "This car", some(&CAR_ROWS)),
            Page::new(SPAWNING, "Options", some(&SPAWNING_ROWS)),
        ]
    }

    /// What was chosen in the overlay. It tells the player itself what went wrong.
    pub fn chose(&mut self, g: &Game<'_>, menu: &mut Menu, event: Event) {
        let on_main = |page: u32, row: usize| match page {
            CAR => (MAIN, CAR_ROWS.get(row).copied().unwrap_or(usize::MAX)),
            SPAWNING => (MAIN, SPAWNING_ROWS.get(row).copied().unwrap_or(usize::MAX)),
            _ => (page, row),
        };
        let event = match event {
            Event::Selected { page, row } => { let (page, row) = on_main(page, row); Event::Selected { page, row } }
            Event::Toggled { page, row, on } => { let (page, row) = on_main(page, row); Event::Toggled { page, row, on } }
            other => other,
        };
        let _ = self.event(g, menu, event);
    }

    /// The car the player is in, or nothing.
    pub fn car_name(&self, g: &Game<'_>) -> String {
        current(g).ok().flatten().and_then(|c| c.model().ok()).map_or_else(String::new, |m| self.name_of(m))
    }

    fn name_of(&self, model: Model) -> String {
        match self.cars.iter().find(|c| name64(&c.name) == model.hash()) {
            Some(c) => c.name.clone(),
            None => self.all.iter().find(|m| m.1.hash() == model.hash()).map_or_else(|| "This car".into(), |m| m.0.clone()),
        }
    }

    fn main(&self) -> Page {
        // in the order of `row`
        Page::new(MAIN, "Car trainer", alloc::vec![
            Row::submenu("My wheel setups").detail(self.setups.len().to_string()).description("Cars with the wheels and stance you saved in VICS"),
            Row::submenu("New cars").detail(self.cars.len().to_string()).description("Cars you added to the game"),
            Row::submenu("All vehicles").description("Every vehicle of the game. Type to search"),
            Row::submenu("Wheels of this car").description("Makes the car you are in again, with the wheels you choose"),
            Row::toggle("Immune car", self.shared.immune.get()).description("No damage and no burst tyres, on every car you get into"),
            Row::action("Repair").description("The car you are in"),
            Row::action("Reset").description("Stops the car you are in, puts it on its wheels and repairs it"),
            Row::toggle("Get in", self.shared.get_in.get()).description("Sit in the car as soon as it is there"),
            Row::toggle("Replace the last one", self.shared.replace.get()).description("Takes the car you spawned before away"),
            Row::action("Remove the last one").description("The car you spawned last"),
        ])
    }

    fn setup_rows(&self) -> Vec<Row> {
        if self.setups.is_empty() {
            return alloc::vec![Row::action("None yet").description("Save one in VICS: Wheels, then Setups")];
        }
        self.setups.iter().map(|s| Row::action(s.name.clone()).detail(s.vehicle.clone()).description("Makes this car with the wheels and stance you saved in VICS")).collect()
    }

    fn car_rows(&self) -> Vec<Row> {
        if self.cars.is_empty() {
            return alloc::vec![Row::action("None yet").description("Tick \"Add it as a new car\" in VICS")];
        }
        self.cars.iter().map(|c| Row::action(c.name.clone()).detail(c.donor.clone()).description("A car you added to the game. Choose it, then its wheels")).collect()
    }

    /// Those whose label holds every word of `text`.
    fn find(&mut self, text: &str) -> Vec<Row> {
        self.shown = matching(self.all.iter().map(|a| a.0.as_str()), text);
        self.shown.iter().map(|&i| Row::action(self.all[i].0.clone()).description("Choose it, then its wheels: your setups first, then the game's versions")).collect()
    }

    /// The game's versions of a vehicle. A new car has its donor's, under names of its own.
    fn versions(&self, model: u64) -> Vec<u32> {
        match self.cars.iter().find(|c| name64(&c.name) == model) {
            Some(c) => recipes::of(name64(&c.donor)).into_iter().map(|r| recipes::on_add_on(&c.name, r)).collect(),
            None => recipes::of(model),
        }
    }

    /// The game's vehicles don't change while it runs, and to read their names takes a moment.
    fn know_all(&mut self, g: &Game<'_>) {
        if self.all.is_empty() {
            self.all = g.vehicle_models().iter().map(|m| (m.label(), m.model)).collect();
            // to be found by eye: the game has them in no order
            self.all.sort_by_key(|m| m.0.to_lowercase());
        }
    }

    fn this_car(&mut self, g: &Game<'_>, menu: &mut Menu) -> zrox::Result<()> {
        let Some(car) = driven(g)? else { return Ok(()) };
        let (model, handle) = (car.model()?, car.entity().handle()?);
        self.know_all(g);
        let label = self.name_of(model);
        self.choose(g, menu, label, model, Some(handle))
    }

    /// Asks which wheels the car should have; with nothing to choose from it is made at once.
    fn choose(&mut self, g: &Game<'_>, menu: &mut Menu, label: String, model: Model, instead: Option<ScriptHandle>) -> zrox::Result<()> {
        let versions = self.versions(model.hash());
        let choices = choices(&self.setups, model.hash(), &versions);
        if choices.len() < 2 {
            if instead.is_some() {
                return g.notify("There are no other wheels for this car. Save a setup in VICS");
            }
            return spawn(g, &self.shared, label, model, choices.first().and_then(|c| c.recipe), None);
        }
        let rows = choices.iter().map(|c| {
            let own = c.recipe.is_some_and(|r| !versions.contains(&r));
            Row::action(c.name.clone()).detail(if own { "mine" } else { "" })
                .description(if own { "The wheels and stance you saved in VICS" } else { "Its versions differ in wheels, paint and trim" })
        }).collect();
        menu.push(Page::new(WHEELS, label.clone(), rows));
        self.choosing = Some(Choosing { label, model, choices, versions, instead });
        Ok(())
    }

    fn chosen(&mut self, g: &Game<'_>, menu: &mut Menu, page: u32, row: usize) -> zrox::Result<()> {
        match page {
            SETUPS => {
                let Some(s) = self.setups.get(row) else { return Ok(()) };
                spawn(g, &self.shared, s.name.clone(), Model::from_hash(name64(&s.vehicle)), Some(s.recipe), None)
            }
            CARS => {
                let Some(c) = self.cars.get(row).cloned() else { return Ok(()) };
                self.choose(g, menu, c.name.clone(), Model::from_hash(name64(&c.name)), None)
            }
            ALL => {
                let Some((label, model)) = self.shown.get(row).and_then(|&i| self.all.get(i)).cloned() else { return Ok(()) };
                self.choose(g, menu, label, model, None)
            }
            WHEELS => {
                let Some(now) = &self.choosing else { return Ok(()) };
                let Some(choice) = now.choices.get(row) else { return Ok(()) };
                let recipe = choice.recipe.or_else(|| one_of(&now.versions, g.now_ms()));
                let (label, model, instead) = (format!("{}: {}", now.label, choice.name), now.model, now.instead);
                if instead.is_some() {
                    // the car it was about goes: another choice starts from the new one
                    menu.pop();
                    self.choosing = None;
                }
                spawn(g, &self.shared, label, model, recipe, instead)
            }
            _ => Ok(()),
        }
    }
}

/// The car the player is in.
fn current<'a>(g: &'a Game<'_>) -> zrox::Result<Option<Vehicle<'a>>> {
    let me = g.player()?;
    let handle = match me.vehicle()? {
        Some(car) => car.entity().handle()?,
        None => return Ok(None),
    };
    Ok(g.vehicle_from_handle(handle))
}

/// The car the player is in, or none with a word to them.
fn driven<'a>(g: &'a Game<'_>) -> zrox::Result<Option<Vehicle<'a>>> {
    let car = current(g)?;
    if car.is_none() {
        g.notify("You aren't in a vehicle")?;
    }
    Ok(car)
}

/// Keeps the car the player is in free of damage, and takes off what marks it got.
fn guard(g: &Game<'_>, shared: &Shared) -> zrox::Result<()> {
    let Some(car) = current(g)? else { return Ok(()) };
    let handle = car.entity().handle()?;
    let mut all = shared.guarded.borrow_mut();
    let Some(known) = all.iter_mut().find(|c| c.car.0 == handle.0) else {
        // one that something else protects is left to it
        if !car.is_invincible()? {
            all.retain(|c| g.vehicle_from_handle(c.car).is_some());
            car.set_invincible(true)?;
            let tyres = car.tyres_can_burst().unwrap_or(false);
            if tyres {
                car.set_tyres_can_burst(false)?;
            }
            all.push(Guarded { car: handle, tyres, mark: car.damage_mark()? });
        }
        return Ok(());
    };
    if !car.is_invincible()? {
        car.set_invincible(true)?;
    }
    let mark = car.damage_mark()?;
    if mark != known.mark {
        known.mark = mark;
        car.fix_looks()?;
    }
    Ok(())
}

/// The cars the trainer made immune take damage again.
fn unguard(g: &Game<'_>, shared: &Shared) {
    for one in shared.guarded.take() {
        if let Some(car) = g.vehicle_from_handle(one.car) {
            let _ = car.set_invincible(false);
            if one.tyres {
                let _ = car.set_tyres_can_burst(true);
            }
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
                row::SETUPS => { menu.push(Page::new(SETUPS, "My wheel setups", self.setup_rows())); Ok(()) }
                row::CARS => { menu.push(Page::new(CARS, "New cars", self.car_rows())); Ok(()) }
                row::ALL => {
                    self.know_all(g);
                    let rows = self.find("");
                    menu.push(Page::new(ALL, "All vehicles", rows).with_search());
                    Ok(())
                }
                row::THIS_CAR => self.this_car(g, menu),
                row::REPAIR => driven(g).and_then(|car| car.map_or(Ok(()), |c| c.repair())),
                row::RESET => driven(g).and_then(|car| car.map_or(Ok(()), |c| {
                    // a boat or aircraft may refuse either: it is repaired all the same
                    let _ = c.boost(0.0);
                    let _ = c.flip_upright();
                    c.repair()
                })),
                row::REMOVE => match self.shared.last.take() {
                    Some(car) => remove(g, car),
                    None => g.notify("You haven't spawned one"),
                },
                _ => Ok(()),
            },
            Event::Selected { page, row } => self.chosen(g, menu, page, row),
            Event::Toggled { page: MAIN, row, on } => {
                match row {
                    row::IMMUNE => {
                        self.shared.immune.set(on);
                        if !on {
                            unguard(g, &self.shared);
                        }
                    }
                    row::GET_IN => self.shared.get_in.set(on),
                    row::REPLACE => self.shared.replace.set(on),
                    _ => {}
                }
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

/// The way into a new car: the game's own task puts the player in it, some ticks later. The car before goes only when they really sit
/// in this one: one taken away from under them left them stuck.
#[derive(Default)]
struct Seating {
    tries: u32,
    asked: u64,
    since: Option<u64>,
}

#[derive(Debug, PartialEq)]
enum Step {
    Wait,
    Warp,
    Seated,
    GiveUp,
}

impl Seating {
    fn next(&mut self, inside: bool, now: u64) -> Step {
        if inside && self.tries > 0 {
            let since = *self.since.get_or_insert(now);
            return if now >= since + SEATED { Step::Seated } else { Step::Wait };
        }
        self.since = None;
        if self.tries > 0 && now < self.asked + AGAIN {
            return Step::Wait;
        }
        if self.tries == TRIES {
            return Step::GiveUp;
        }
        self.tries += 1;
        self.asked = now;
        Step::Warp
    }
}

/// Puts a car ahead of the player: from `recipe`, as the cars in the streets are made, or without one. It comes some ticks later.
/// `instead`: the car the player sits in, which goes when they are in the new one.
fn spawn(g: &Game<'_>, shared: &Rc<Shared>, label: String, model: Model, recipe: Option<u32>, instead: Option<ScriptHandle>) -> zrox::Result<()> {
    if shared.busy.get() {
        return g.notify("The last one is still on its way");
    }
    let me = g.player()?;
    // clear of the car they are in, and a little up: on a slope it would come into the ground
    let mut at = me.ahead(if me.vehicle()?.is_some() { 9.0 } else { 6.0 })?;
    at.z += 1.0;
    let heading = me.heading()?;
    let shared = shared.clone();
    let until = g.now_ms() + PATIENCE;
    // those of the recipe that were there before: not the new one. None: not asked for yet
    let mut before: Option<Vec<[u64; 2]>> = None;
    let mut came: Option<ScriptHandle> = None;
    let mut seat = Seating::default();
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
                    zrox::log!("car trainer: {label} is there");
                    // the one before goes only now, and not from under the player: they are moved first
                    if !shared.get_in.get() && instead.is_none() {
                        if let (Some(old), true) = (shared.last.replace(Some(car)), shared.replace.get()) {
                            remove(g, old).map_err(say)?;
                        }
                        return Ok(true);
                    }
                }
                return Ok(false);
            };
            let Some(it) = g.vehicle_from_handle(car) else { return Err("it is gone again".into()) };
            if !g.vehicle_ready(&it) {
                return Ok(false);
            }
            let inside = current(g).map_err(say)?.and_then(|c| c.entity().handle().ok()).is_some_and(|c| c.0 == car.0);
            match seat.next(inside, g.now_ms()) {
                Step::Wait => return Ok(false),
                Step::Warp => {
                    it.unlock().map_err(say)?;
                    it.warp_player(g).map_err(say)?;
                    it.set_engine_on(true, true, false).map_err(say)?;
                    return Ok(false);
                }
                Step::GiveUp => {
                    zrox::log!("car trainer: the player didn't get into {label}");
                    // the car stays, and so does the one before
                    shared.last.set(Some(car));
                    return Err("it is there, but you could not be put in it".into());
                }
                Step::Seated => {}
            }
            if let Some(old) = instead {
                remove(g, old).map_err(say)?;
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
        assert_eq!(read("trainer\n"), (Vec::new(), Vec::new()));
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
    fn own_wheels_come_first_and_chance_last() {
        let setup = |v: &str, r, n: &str| Setup { vehicle: v.into(), recipe: r, name: n.into() };
        let setups = [setup("zion2", 9, "Street"), setup("elegy", 8, "Other")];
        let named = |versions: &[u32]| choices(&setups, name64("zion2"), versions).into_iter().map(|c| (c.name, c.recipe)).collect::<Vec<_>>();
        assert_eq!(named(&[5, 6]), [("Street".into(), Some(9)), ("Game version 1".into(), Some(5)), ("Game version 2".into(), Some(6)), ("Any game version".into(), None)]);
        assert_eq!(named(&[5]).len(), 2);
        assert!(choices(&setups, name64("comet7"), &[]).is_empty());
    }

    #[test]
    fn the_player_sits_in_it_before_the_old_one_goes() {
        let mut s = Seating::default();
        assert_eq!(s.next(false, 1000), Step::Warp);
        assert_eq!(s.next(false, 1025), Step::Wait);
        assert_eq!(s.next(true, 1050), Step::Wait);
        // thrown out again: it starts anew
        assert_eq!(s.next(false, 1075), Step::Wait);
        assert_eq!(s.next(false, 1000 + AGAIN), Step::Warp);
        assert_eq!(s.next(true, 3000), Step::Wait);
        assert_eq!(s.next(true, 3000 + SEATED), Step::Seated);
        let mut never = Seating::default();
        let warps = (0..100).map(|k| never.next(false, k * 100)).take_while(|s| *s != Step::GiveUp).filter(|s| *s == Step::Warp).count();
        assert_eq!(warps, TRIES as usize);
    }

    #[test]
    fn a_recipe_is_picked_only_where_there_is_one() {
        assert_eq!(one_of(&[], 5), None);
        assert_eq!((0..3).map(|t| one_of(&[7, 8], t).unwrap()).collect::<Vec<_>>(), [7, 8, 7]);
    }
}
