//! gamelink/vcs_gamelink.dll in PengVIn: what modloader/scripts.cpp (linkGame) does for it on Windows.
//!
//! It calls the game's functions and, through the game's own import slots, those of Windows that PengVIn gives the game. The
//! few it would look for in Windows itself come from here ([`resolve`]): PengVIn has no list of loaded modules to find them in.

use std::ffi::c_void;
use std::fs::File;
use std::io::Write;
use std::sync::Mutex;

use crate::pe::{self, Library};

/// Built from this repository's gamelink before this library (pengvin/build.sh).
static GAMELINK: &[u8] = include_bytes!("../../../gamelink/target/x86_64-pc-windows-msvc/release/vcs_gamelink.dll");

// the link block (third_party/zrox/crates/zrox-layout/src/lib.rs)
const LINKED: usize = 12;
const BASE: usize = 16;
const RESUME: usize = 24;
const TIMESTAMP: usize = 40;
const MODS: usize = 44;
const SLOTS: usize = 48;

// what a tick did (script_tick::host in third_party/zrox)
pub const NO_SCRIPT: u32 = 0;
pub const RAN: u32 = 1;

pub struct Dll {
    /// Where the DLL is.
    pub base: usize,
    toggle: extern "win64" fn() -> u32,
    ready: extern "win64" fn() -> u32,
    host_tick: extern "win64" fn() -> u32,
    key: extern "win64" fn(u32, u32),
    pad: extern "win64" fn(u32),
    version: extern "win64" fn() -> u32,
    view: unsafe extern "win64" fn(*mut u8, usize) -> usize,
    /// Runs when a script calls [`Self::command`].
    pub script_tick: extern "win64" fn(),
    /// Where the game has the command its scripts call all the time.
    pub command: usize,
    /// Starts the DLL the first time it runs. On Windows the game's input function leads there.
    start: extern "win64" fn() -> usize,
}
// SAFETY: addresses that stay as they are. The menu has a lock of its own, and the mod calls it from one thread.
unsafe impl Send for Dll {}
unsafe impl Sync for Dll {}

impl Dll {
    /// Links it to the game at `base`, whose unchanged image is `image`. `list` is what the menu lists.
    pub fn link(image: &[u8], base: usize, list: &'static str) -> Result<Self, String> {
        let head = pe::Headers::of(image).ok_or("the game's file isn't a Windows program")?;
        let dll = Library::load(GAMELINK).map_err(|why| format!("vcs_gamelink.dll: {why}"))?;
        let get = |name| dll.get(name).map_err(|why| format!("vcs_gamelink.dll: {why}"));
        // SAFETY (all of these): the exports of gamelink/src with these signatures; built together with this library.
        unsafe {
            let link = get("ZROX_LINK")?;
            std::mem::transmute::<usize, extern "win64" fn(usize)>(get("vcs_host")?)(resolve as *const () as usize);
            let import: extern "win64" fn(usize) -> *const i8 = std::mem::transmute(get("vcs_import")?);
            let mut slots = Vec::new();
            while let Some(name) = Some(import(slots.len())).filter(|n| !n.is_null()) {
                let name = std::ffi::CStr::from_ptr(name.cast());
                let slot = pe::import_slot(image, name.to_bytes()).ok_or_else(|| format!("the game has no {}", name.to_string_lossy()))?;
                // until the game's are there: the comparison below needs a few of them
                let stand_in = Box::into_raw(Box::new(own(name.to_bytes())));
                ((link + SLOTS + 8 * slots.len()) as *mut usize).write(stand_in as usize);
                slots.push(slot);
            }
            let fits: extern "win64" fn(*const u8, usize) -> i32 = std::mem::transmute(get("vcs_fits")?);
            if fits(image.as_ptr(), image.len()) == 0 {
                return Err("another version of the game".into());
            }
            for (i, slot) in slots.iter().enumerate() {
                ((link + SLOTS + 8 * i) as *mut usize).write(base + slot);
            }
            ((link + BASE) as *mut usize).write(base);
            ((link + TIMESTAMP) as *mut u32).write(head.timestamp);
            ((link + MODS) as *mut u32).write(1 << 16);
            let config = b"[zrox]\nlog_file = false\nlog_path = \"C:\\\\vcs\\\\gamelink.log\"\n";
            std::ptr::copy_nonoverlapping(config.as_ptr(), (link + SLOTS + 8 * slots.len()) as *mut u8, config.len());
            std::mem::transmute::<usize, extern "win64" fn(*const u8, usize)>(get("vcs_set_spawner")?)(list.as_ptr(), list.len());
            std::mem::transmute::<usize, extern "win64" fn()>(get("vcs_ui_on")?)();
            // it goes on there after its own work: to the game's function on Windows, to nothing here
            ((link + RESUME) as *mut usize).write(nothing as *const () as usize);
            ((link + LINKED) as *mut u32).write(1);
            Ok(Self {
                base: dll.base,
                toggle: std::mem::transmute(get("vcs_ui_toggle")?),
                ready: std::mem::transmute(get("vcs_ui_ready")?),
                host_tick: std::mem::transmute(get("vcs_host_tick")?),
                key: std::mem::transmute(get("vcs_ui_key")?),
                pad: std::mem::transmute(get("vcs_ui_pad")?),
                version: std::mem::transmute(get("vcs_ui_version")?),
                view: std::mem::transmute(get("vcs_ui_view")?),
                script_tick: std::mem::transmute(get("vcs_script_tick")?),
                command: base + std::mem::transmute::<usize, extern "win64" fn() -> u32>(get("vcs_script_command")?)() as usize,
                start: std::mem::transmute(get("zrox_input_hook")?),
            })
        }
    }

    // The rest runs on the script thread: the menu keeps its text with the game's malloc.

    /// Starts what the DLL runs. Once, before the first tick.
    pub fn start(&self) {
        (self.start)();
    }
    /// A tick inside the script that runs now: what came of it, one of [`NO_SCRIPT`], [`RAN`] and others.
    pub fn tick(&self) -> u32 {
        (self.host_tick)()
    }
    /// Whether the menu can open: a tick found the player in the game.
    pub fn ready(&self) -> bool {
        (self.ready)() != 0
    }
    /// Opens or closes the menu; whether it is open.
    pub fn toggle(&self) -> bool {
        (self.toggle)() != 0
    }
    pub fn key(&self, vk: u8, shift: bool) {
        (self.key)(vk.into(), shift.into());
    }
    pub fn pad(&self, on: bool) {
        (self.pad)(on.into());
    }
    /// Another number whenever there is something else to draw.
    pub fn version(&self) -> u32 {
        (self.version)()
    }
    /// What to draw; empty while the menu is closed.
    pub fn view(&self) -> String {
        let mut text = vec![0u8; 64 << 10];
        // SAFETY: as much room as is said.
        let len = unsafe { (self.view)(text.as_mut_ptr(), text.len()) };
        text.truncate(len);
        String::from_utf8_lossy(&text).into_owned()
    }
}

unsafe extern "C" {
    fn malloc(len: usize) -> *mut c_void;
    fn realloc(at: *mut c_void, len: usize) -> *mut c_void;
    fn free(at: *mut c_void);
}

extern "win64" fn nothing() -> usize {
    0
}
unsafe extern "win64" fn own_malloc(len: usize) -> *mut c_void {
    unsafe { malloc(len) }
}
unsafe extern "win64" fn own_realloc(at: *mut c_void, len: usize) -> *mut c_void {
    unsafe { realloc(at, len) }
}
unsafe extern "win64" fn own_free(at: *mut c_void) {
    unsafe { free(at) }
}
unsafe extern "win64" fn copy(to: *mut u8, from: *const u8, len: usize) -> *mut u8 {
    unsafe { std::ptr::copy(from, to, len) };
    to
}
unsafe extern "win64" fn set(to: *mut u8, with: i32, len: usize) -> *mut u8 {
    unsafe { std::ptr::write_bytes(to, with as u8, len) };
    to
}
unsafe extern "win64" fn compare(a: *const u8, b: *const u8, len: usize) -> i32 {
    unsafe { std::slice::from_raw_parts(a, len).cmp(std::slice::from_raw_parts(b, len)) as i32 }
}

/// What stands in for one of the game's imports before the game runs.
fn own(name: &[u8]) -> usize {
    match name {
        b"malloc" => own_malloc as *const () as usize,
        b"realloc" => own_realloc as *const () as usize,
        b"free" => own_free as *const () as usize,
        b"memcpy" | b"memmove" => copy as *const () as usize,
        b"memset" => set as *const () as usize,
        b"memcmp" => compare as *const () as usize,
        _ => nothing as *const () as usize,
    }
}

// ---- the functions of Windows ----

/// Where the DLL's log goes.
pub static LOG: Mutex<Option<File>> = Mutex::new(None);
const LOG_HANDLE: usize = 0x5643;
const APPEND: u32 = 4;
const CURRENT_PROCESS: usize = usize::MAX;

/// Its log is the only file it opens this way; it keeps none of its own beside it.
unsafe extern "win64" fn create_file(_: *const u16, access: u32, _: u32, _: usize, _: u32, _: u32, _: usize) -> usize {
    if access == APPEND && LOG.lock().is_ok_and(|l| l.is_some()) { LOG_HANDLE } else { usize::MAX }
}
unsafe extern "win64" fn write_file(handle: usize, data: *const u8, len: u32, done: *mut u32, _: usize) -> i32 {
    if handle != LOG_HANDLE {
        return 0;
    }
    // SAFETY: as WriteFile has it.
    let data = unsafe { std::slice::from_raw_parts(data, len as usize) };
    let ok = LOG.lock().is_ok_and(|mut l| l.as_mut().is_some_and(|f| f.write_all(data).is_ok()));
    if ok && !done.is_null() {
        // SAFETY: as above.
        unsafe { done.write(len) };
    }
    ok.into()
}
extern "win64" fn process() -> usize {
    CURRENT_PROCESS
}
extern "win64" fn process_id() -> u32 {
    std::process::id()
}

/// Asked for by the DLL, by name. The keys, the window and the environment of Windows are "nothing there": the menu is steered from
/// here. So are the protection of memory and new memory near the game's code: all hooks are PengVIn's.
unsafe extern "win64" fn resolve(name: *const u8, len: usize) -> usize {
    // SAFETY: the DLL's text.
    match unsafe { std::slice::from_raw_parts(name, len) } {
        b"CreateFileW" => create_file as *const () as usize,
        b"WriteFile" => write_file as *const () as usize,
        b"GetCurrentProcess" => process as *const () as usize,
        b"GetCurrentProcessId" => process_id as *const () as usize,
        b"VirtualAlloc" | b"VirtualFree" | b"VirtualProtect" | b"FlushInstructionCache" | b"GetEnvironmentVariableW" | b"GetAsyncKeyState"
        | b"GetForegroundWindow" | b"GetWindowThreadProcessId" | b"GetWindowLongPtrW" | b"SetWindowLongPtrW" | b"CallWindowProcW" => nothing as *const () as usize,
        _ => 0,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// VCS_GAME: the folder of the game.
    fn game() -> Option<Vec<u8>> {
        let folder = std::env::var_os("VCS_GAME")?;
        Some(crate::executable(std::path::Path::new(&folder), None).unwrap())
    }

    extern "win64" fn thread() -> u32 {
        7
    }
    extern "win64" fn counter(at: *mut i64) -> i32 {
        static N: std::sync::atomic::AtomicI64 = std::sync::atomic::AtomicI64::new(1);
        // SAFETY: the DLL's number.
        unsafe { at.write(N.fetch_add(20_000, std::sync::atomic::Ordering::Relaxed)) };
        1
    }
    extern "win64" fn frequency(at: *mut i64) -> i32 {
        // SAFETY: as above.
        unsafe { at.write(1_000_000) };
        1
    }
    extern "win64" fn no_file() -> usize {
        usize::MAX
    }
    /// Says where the DLL or the game's image was when it went wrong: there is nothing else to tell it by.
    static PLACES: [std::sync::atomic::AtomicUsize; 2] = [const { std::sync::atomic::AtomicUsize::new(0) }; 2];
    unsafe extern "C" fn crashed(signal: i32, info: *const usize, context: *const usize) {
        let [image, dll] = [&PLACES[0], &PLACES[1]].map(|p| p.load(std::sync::atomic::Ordering::Relaxed));
        // SAFETY: siginfo_t and ucontext_t of x86-64 Linux: the address, and the registers from their 40th byte on.
        let (at, pc, sp) = unsafe { (info.add(2).read(), context.add(5 + 16).read(), context.add(5 + 15).read()) };
        eprintln!("signal {signal} for {at:#x} at {pc:#x}: game + {:#x}, DLL + {:#x}", pc.wrapping_sub(image), pc.wrapping_sub(dll));
        for i in 0..400 {
            // SAFETY: the stack, which goes on for more than that.
            let v = unsafe { (sp as *const usize).add(i).read() };
            if (dll..dll + 0x90000).contains(&v) {
                eprint!(" DLL+{:#x}", v - dll);
            }
        }
        std::process::abort();
    }
    unsafe extern "C" {
        fn mprotect(at: *mut c_void, len: usize, prot: i32) -> i32;
        fn sigaction(signal: i32, new: *const [usize; 19], old: *mut c_void) -> i32;
    }
    fn tell_crashes(image: usize, dll: usize) {
        PLACES[0].store(image, std::sync::atomic::Ordering::Relaxed);
        PLACES[1].store(dll, std::sync::atomic::Ordering::Relaxed);
        let mut new = [0usize; 19];
        new[0] = crashed as *const () as usize;
        new[17] = 4; // SA_SIGINFO
        for signal in [4, 7, 11] {
            // SAFETY: struct sigaction of x86-64 Linux: the handler, 128 bytes of mask, the flags.
            unsafe { sigaction(signal, &new, std::ptr::null_mut()) };
        }
    }

    /// With the real game's file: the DLL links, starts and runs its ticks, as it does before a player is there. The game itself
    /// doesn't run, its memory is what its file has.
    #[test]
    fn it_runs_with_the_games_file() {
        let Some(file) = game() else { return eprintln!("skipped: VCS_GAME isn't set") };
        let image = pe::image(&file).unwrap();
        let mut memory = image.clone();
        let base = memory.as_ptr() as usize;
        let names: [(&[u8], usize); 13] = [
            (b"GetCurrentThreadId", thread as *const () as usize), (b"QueryPerformanceCounter", counter as *const () as usize), (b"QueryPerformanceFrequency", frequency as *const () as usize),
            (b"CreateFileW", no_file as *const () as usize), (b"malloc", own(b"malloc")), (b"realloc", own(b"realloc")), (b"free", own(b"free")),
            (b"memcpy", own(b"memcpy")), (b"memmove", own(b"memmove")), (b"memset", own(b"memset")), (b"memcmp", own(b"memcmp")),
            (b"GetModuleFileNameW", own(b"")), (b"OutputDebugStringA", own(b"")),
        ];
        let head = pe::Headers::of(&image).unwrap();
        // every import, so that none leads nowhere: 0 is "it failed" for nearly all of them
        pe::imports(&image, |_, slot| {
            memory[slot..slot + 8].copy_from_slice(&own(b"").to_le_bytes());
            false
        });
        for (name, to) in names {
            let slot = pe::import_slot(&image, name).unwrap_or_else(|| panic!("{}", String::from_utf8_lossy(name)));
            memory[slot..slot + 8].copy_from_slice(&to.to_le_bytes());
        }
        assert_eq!(head.size, memory.len());
        // the one function of the game that is called without a player: which script runs. "None": xor eax,eax; ret.
        // Later number 5: mov dword [rcx],5; mov eax,5; ret
        const CURRENT_SCRIPT: usize = 0x04F6_1F00;
        const SCRIPT_5: [u8; 12] = [0xC7, 0x01, 5, 0, 0, 0, 0xB8, 5, 0, 0, 0, 0xC3];
        memory[CURRENT_SCRIPT..CURRENT_SCRIPT + 3].copy_from_slice(&[0x31, 0xC0, 0xC3]);
        // SAFETY: its page, in our own memory.
        assert_eq!(unsafe { mprotect(((base + CURRENT_SCRIPT) & !4095) as *mut c_void, 4096, 7) }, 0);
        let log = std::env::temp_dir().join(format!("vcs-trainer-test-{}.log", std::process::id()));
        *LOG.lock().unwrap() = Some(File::create(&log).unwrap());

        let dll = Dll::link(&image, base, "trainer\nsetup\televy\t0BADCAFE\tStreet\n").unwrap();
        tell_crashes(base, dll.base);
        assert_eq!(dll.command - base, 0x0450_4480);
        assert!(![NO_SCRIPT, RAN].contains(&dll.tick()), "not started");
        dll.start();
        for _ in 0..50 {
            assert_eq!(dll.tick(), NO_SCRIPT);
            (dll.script_tick)();
        }
        // SAFETY: our own memory, made writable above.
        unsafe { std::ptr::copy_nonoverlapping(SCRIPT_5.as_ptr(), (base + CURRENT_SCRIPT) as *mut u8, SCRIPT_5.len()) };
        for _ in 0..50 {
            assert_eq!(dll.tick(), RAN);
        }
        // no player: no menu
        assert!(!dll.ready());
        assert!(!dll.toggle() && dll.view().is_empty());
        dll.key(0x28, false);
        dll.pad(true);
        *LOG.lock().unwrap() = None;
        let text = std::fs::read_to_string(&log).unwrap();
        let _ = std::fs::remove_file(&log);
        println!("{text}");
        assert!(text.contains("vcs-gamelink"), "{text}");
    }

    #[test]
    fn another_game_is_refused() {
        // the DLL is a Windows file too, but no game
        let image = pe::image(GAMELINK).unwrap();
        assert!(Dll::link(&image, 0x10000, "").is_err());
        assert!(pe::image(b"MZ").is_none() && pe::image(&GAMELINK[..5000]).is_none());
        assert_eq!(resolve_name(b"LoadLibraryW"), 0);
    }
    fn resolve_name(name: &[u8]) -> usize {
        // SAFETY: a name.
        unsafe { resolve(name.as_ptr(), name.len()) }
    }
}
