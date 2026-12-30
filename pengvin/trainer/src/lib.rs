//! VICS's car trainer for PengVIn: the menu the Windows mod loader draws over the game's picture with Direct3D (modloader/overlay.cpp),
//! which there is none of here.
//!
//! What the menu does is the same code as on Windows, gamelink/vcs_gamelink.dll, carried in this library and linked to the game
//! by it (`dll`). PengVIn gives the rest: the hooks, the keys and controllers (`keys`), and what the menu is drawn with (`menu`).
//! A mod of its own beside the loader of the car mods: it can be switched off, and can't stop them from loading.

mod dll;
mod keys;
mod menu;
mod pe;

use std::ffi::c_void;
use std::fs::File;
use std::io::Read;
use std::path::Path;
use std::sync::atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering};
use std::sync::{Mutex, MutexGuard, OnceLock};
use std::time::Instant;

use pengvin_mod::actions::{ActionId, KeyChord, PadChord};
use pengvin_mod::detours::{DetourDesc, HOOK_OK};
use pengvin_mod::overlay::Overlay;
use pengvin_mod::input::{PAD_DPAD_LEFT, PAD_RIGHT_SHOULDER, Pad, VK_F2};
use pengvin_mod::{Host, LogLevel, NativeMod, declare_mod, gate, native_hook};

use dll::Dll;
use keys::Keys;
use menu::View;

/// The folder of the loader, with what the installed mods say about themselves.
const STUDIO: &str = "vice-city-studio";
/// Without a tick for so long (a pause, a loading screen) the menu can't answer: it isn't drawn, and the keys are the game's.
const ALIVE_MS: u64 = 500;

/// The game's own code behind the hooked command.
static COMMAND: AtomicUsize = AtomicUsize::new(0);
static SCRIPT_TICK: AtomicUsize = AtomicUsize::new(0);

native_hook!(fn on_command => command);

/// What the game's command takes, up to the number of its arguments (negative: only its hash is asked for).
#[repr(C)]
struct Call {
    args: usize,
    ret: usize,
    count: i32,
}

extern "win64" fn command(call: *mut c_void, caller: usize) {
    let tick = SCRIPT_TICK.load(Ordering::Acquire);
    // SAFETY: the game's call. PengVIn and other mods call it as well, outside of any script.
    if tick != 0 && gate::is_title_code(caller) && !call.is_null() && unsafe { (*call.cast::<Call>()).count } >= 0 {
        // SAFETY: only `hook` stores there.
        unsafe { std::mem::transmute::<usize, extern "win64" fn()>(tick)() };
    }
    let original = COMMAND.load(Ordering::Acquire);
    if original != 0 {
        // SAFETY: set by PengVIn before the hook is live.
        unsafe { std::mem::transmute::<usize, extern "win64" fn(*mut c_void)>(original)(call) };
    }
}

fn hook(host: &Host, dll: &Dll) -> Result<(), String> {
    let api = &host.raw().detours;
    let install = |what: &str, target: usize, detour: usize, out_original: *mut usize| {
        let desc = DetourDesc { size: size_of::<DetourDesc>() as u32, flags: 0, target, expected: std::ptr::null(), expected_len: 0, detour, out_original };
        let mut handle = 0;
        // SAFETY: the host's table; the places for the originals stay for good.
        match unsafe { (api.install)(api.ctx, &desc, &mut handle) } {
            HOOK_OK => Ok(handle),
            why => Err(format!("{what} can't be hooked ({why})")),
        }
    };
    let input = install("the game's input function", dll.input, dll.input_hook, dll.resume)?;
    install("the scripts' command", dll.command, on_command as *const () as usize, COMMAND.as_ptr()).inspect_err(|_| {
        // SAFETY: as above.
        unsafe { (api.remove)(api.ctx, input) };
    })?;
    SCRIPT_TICK.store(dll.script_tick as *const () as usize, Ordering::Release);
    Ok(())
}

/// The game's executable, from its folder; with `is` (its timestamp and size in memory) the one that runs.
fn executable(folder: &Path, is: Option<(u32, usize)>) -> Result<Vec<u8>, String> {
    let files = std::fs::read_dir(folder).map_err(|why| format!("{}: {why}", folder.display()))?;
    let mut programs: Vec<_> = files.flatten().map(|f| f.path()).filter(|p| p.extension().is_some_and(|e| e.eq_ignore_ascii_case("exe"))).collect();
    programs.sort_by_key(|p| std::cmp::Reverse(p.metadata().map_or(0, |m| m.len())));
    for path in programs {
        let mut head = Vec::new();
        let read = File::open(&path).and_then(|f| f.take(8192).read_to_end(&mut head));
        let Some(h) = read.ok().and_then(|_| pe::Headers::of(&head)) else { continue };
        if is.is_none_or(|is| is == (h.timestamp, h.size)) {
            return std::fs::read(&path).map_err(|why| format!("{}: {why}", path.display()));
        }
    }
    Err(format!("the game's program isn't in {}", folder.display()))
}

/// What the menu lists (gamelink/src/spawner.rs), from the notes of the installed mods. As spawnerList in modloader/scripts.cpp.
fn list(mods: &Path) -> String {
    let mut all = String::from("trainer\n");
    let mut folders: Vec<_> = std::fs::read_dir(mods).into_iter().flatten().flatten().map(|f| f.path()).filter(|p| p.is_dir()).collect();
    folders.sort();
    for folder in folders.iter().filter(|f| !f.file_name().is_some_and(|n| n.to_string_lossy().starts_with('.'))) {
        for (file, kind) in [("setups.txt", "setup"), ("cars.txt", "car")] {
            let Ok(text) = std::fs::read_to_string(folder.join(file)) else { continue };
            for line in text.trim_start_matches('\u{FEFF}').lines().filter(|l| l.contains('\t')) {
                all += &format!("{kind}\t{line}\n");
            }
        }
    }
    all
}

fn now() -> u64 {
    static START: OnceLock<Instant> = OnceLock::new();
    START.get_or_init(Instant::now).elapsed().as_millis() as u64 + ALIVE_MS
}

fn lock<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(|broken| broken.into_inner())
}

#[derive(Default)]
struct Shown {
    view: Option<View>,
    pad: bool,
}

struct Trainer {
    host: Host,
    dll: Option<Dll>,
    /// Set while the hooks aren't in: PengVIn may refuse them before the game runs.
    unhooked: AtomicBool,
    keys: Mutex<Keys>,
    shown: Mutex<Shown>,
    open: AtomicBool,
    searches: AtomicBool,
    /// A controller was used last, and what the menu was told about it.
    by_pad: AtomicBool,
    told_pad: AtomicBool,
    toggle: AtomicBool,
    version: AtomicU64,
    ticked: AtomicU64,
}

impl Trainer {
    fn answers(&self) -> bool {
        self.open.load(Ordering::Acquire) && now() < self.ticked.load(Ordering::Acquire) + ALIVE_MS
    }

    fn off(&self, why: &str) {
        self.host.log(LogLevel::Error, &format!("no car trainer: {why}"));
        self.host.toast(&format!("VICS car trainer not started: {why}"), 10_000);
    }
}

/// The action of the menu. On the script thread; the next tick does it.
unsafe extern "C" fn on_toggle(user: usize, _: ActionId) {
    // SAFETY: the mod, which PengVIn keeps until after its last call.
    if let Some(trainer) = unsafe { (user as *const Trainer).as_ref() } {
        trainer.toggle.store(true, Ordering::Release);
    }
}

impl NativeMod for Trainer {
    const HAS_OVERLAY: bool = true;
    const HAS_KEY_LISTENER: bool = true;
    const HAS_GAMEPAD_LISTENER: bool = true;
    const HAS_MOUSE_LISTENER: bool = true;

    fn init(host: Host) -> Result<Self, String> {
        *lock(&dll::LOG) = File::create(Path::new(host.data_dir()).join("gamelink.log")).ok();
        let mods = Path::new(host.mod_dir()).with_file_name(STUDIO).join("vcs");
        let list = list(&mods);
        host.log(LogLevel::Info, &format!("{} setup(s) and new car(s) from {}", list.lines().count() - 1, mods.display()));
        let dll = executable(Path::new(host.title_dir()), Some((host.title_timestamp(), host.title_image_size() as usize)))
            .and_then(|file| pe::image(&file).ok_or_else(|| "the game's program is damaged".into()))
            // the menu reads the list for as long as the game runs
            .and_then(|image| Dll::link(&image, host.title_base(), list.leak()));
        let trainer = Self {
            host,
            dll: None,
            unhooked: AtomicBool::new(false),
            keys: Mutex::default(),
            shown: Mutex::default(),
            open: AtomicBool::new(false),
            searches: AtomicBool::new(false),
            by_pad: AtomicBool::new(false),
            told_pad: AtomicBool::new(false),
            toggle: AtomicBool::new(false),
            version: AtomicU64::new(u64::MAX),
            ticked: AtomicU64::new(0),
        };
        match dll {
            Ok(dll) => {
                if let Err(why) = hook(&host, &dll) {
                    host.log(LogLevel::Info, &format!("{why}: tried again when the game runs"));
                    trainer.unhooked.store(true, Ordering::Release);
                }
                Ok(Self { dll: Some(dll), ..trainer })
            }
            Err(why) => {
                trainer.off(&why);
                Ok(trainer)
            }
        }
    }

    fn register(&self, host: Host) -> Result<(), String> {
        let action = host.actions().action("menu", "Car trainer").description("Opens and closes the menu of VICS's car trainer")
            .default_key(KeyChord::key(VK_F2)).default_pad(PadChord::new(PAD_RIGHT_SHOULDER | PAD_DPAD_LEFT));
        action.on_trigger(on_toggle, std::ptr::from_ref(self) as usize).map(drop).ok_or_else(|| "PengVIn didn't take the menu's key".into())
    }

    fn tick(&self, _: u32, _: f64, _: bool) {
        let Some(dll) = &self.dll else {
            if self.toggle.swap(false, Ordering::AcqRel) {
                self.host.toast("VICS car trainer: it couldn't start with this game, see its log", 6_000);
            }
            return;
        };
        if self.unhooked.swap(false, Ordering::AcqRel) && let Err(why) = hook(&self.host, dll) {
            self.off(&why);
        }
        let now = now();
        self.ticked.store(now, Ordering::Release);
        if self.toggle.swap(false, Ordering::AcqRel) {
            let was = self.open.load(Ordering::Acquire);
            let open = dll.toggle();
            if !open && !was {
                self.host.toast("VICS car trainer: it opens when you are in the game", 4_000);
            }
        }
        let pressed = lock(&self.keys).take(self.open.load(Ordering::Acquire), now);
        for p in pressed {
            dll.key(p.vk, p.shift);
        }
        let pad = self.by_pad.load(Ordering::Relaxed);
        let turned = self.told_pad.swap(pad, Ordering::Relaxed) != pad;
        if turned {
            dll.pad(pad);
        }
        let version = u64::from(dll.version());
        if turned || self.version.swap(version, Ordering::AcqRel) != version {
            let view = View::read(&dll.view());
            self.searches.store(view.as_ref().is_some_and(|v| v.searches), Ordering::Release);
            self.open.store(view.is_some(), Ordering::Release);
            *lock(&self.shown) = Shown { view, pad };
        }
    }

    fn overlay(&self, surface: &Overlay) {
        if self.answers() {
            let shown = lock(&self.shown);
            if let Some(view) = &shown.view {
                menu::draw(surface, view, shown.pad);
            }
        }
    }

    fn on_key(&self, vk: u8, down: bool, _: u16, modifiers: u8) -> bool {
        if down {
            self.by_pad.store(false, Ordering::Relaxed);
        }
        lock(&self.keys).key(vk, down, modifiers, self.answers(), self.searches.load(Ordering::Acquire), now())
    }

    /// The game gets no mouse either while the menu is open.
    fn on_mouse(&self, _: u8, _: i32, _: i32, _: i32) -> bool {
        self.answers()
    }

    fn on_gamepad(&self, slot: u32, connected: bool, pad: &mut Pad) -> u32 {
        if connected && pad.buttons != 0 {
            self.by_pad.store(true, Ordering::Relaxed);
        }
        lock(&self.keys).pad(slot, connected, pad.buttons, self.answers(), now())
    }

    fn shutdown(&self) {
        SCRIPT_TICK.store(0, Ordering::Release);
        self.open.store(false, Ordering::Release);
    }
}

declare_mod!(Trainer);

#[cfg(test)]
mod tests {
    #[test]
    fn it_lists_the_installed_setups() {
        let dir = std::env::temp_dir().join(format!("vcs-trainer-list-{}", std::process::id()));
        for (file, text) in [("b/setups.txt", "\u{FEFF}elegy\t0BADCAFE\tStreet\r\n\r\nno tab\n"), ("a/cars.txt", "gt86vi\tgrowler\n"), (".hidden/cars.txt", "x\ty\n")] {
            let path = dir.join(file);
            std::fs::create_dir_all(path.parent().unwrap()).unwrap();
            std::fs::write(path, text).unwrap();
        }
        assert_eq!(super::list(&dir), "trainer\ncar\tgt86vi\tgrowler\nsetup\telegy\t0BADCAFE\tStreet\n");
        std::fs::remove_dir_all(&dir).unwrap();
        assert_eq!(super::list(&dir), "trainer\n");
    }
}
