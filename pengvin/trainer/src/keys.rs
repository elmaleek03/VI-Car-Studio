//! The menu's keys: which of them are its own, how held ones repeat, and that the game doesn't get them.

use pengvin_mod::input::*;

/// How long a key is held before it repeats, how fast then, and when it stops: its release may have been missed.
const FIRST_MS: u64 = 350;
const AGAIN_MS: u64 = 45;
const LONGEST_MS: u64 = 10_000;

const PAD_KEYS: [(u32, u8); 8] = [
    (PAD_DPAD_UP, VK_UP),
    (PAD_DPAD_DOWN, VK_DOWN),
    (PAD_DPAD_LEFT, VK_LEFT),
    (PAD_DPAD_RIGHT, VK_RIGHT),
    (PAD_A, VK_RETURN),
    (PAD_B, VK_ESCAPE),
    (PAD_LEFT_SHOULDER, VK_PRIOR),
    (PAD_RIGHT_SHOULDER, VK_NEXT),
];
/// The whole controller, its sticks and triggers too: what the game doesn't get while the menu is open.
const PAD_ALL: u32 = u32::MAX;
const PADS: usize = 8;

fn menu_key(vk: u8) -> bool {
    matches!(vk, VK_UP | VK_DOWN | VK_LEFT | VK_RIGHT | VK_RETURN | VK_ESCAPE | VK_BACK | VK_PRIOR | VK_NEXT | VK_TAB | VK_NUMPAD0 | VK_NUMPAD2 | VK_NUMPAD5 | VK_NUMPAD8)
}
fn typed_key(vk: u8) -> bool {
    // and - . , of the main keys and the number block
    matches!(vk, VK_0..=VK_9 | VK_A..=VK_Z | VK_SPACE | 0xBC..=0xBE | VK_SUBTRACT | VK_DECIMAL)
}
/// What stays the game's and other programs' while the menu is open: Alt, the Windows keys and the F keys.
fn passes(vk: u8) -> bool {
    matches!(vk, VK_MENU | VK_LMENU | VK_RMENU | 0x5B | 0x5C | 0x70..=0x87)
}
fn repeats(vk: u8) -> bool {
    matches!(vk, VK_UP | VK_DOWN | VK_PRIOR | VK_NEXT | VK_NUMPAD8 | VK_NUMPAD2 | VK_BACK)
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Press {
    pub vk: u8,
    pub shift: bool,
    pub pad: bool,
}

struct Held {
    press: Press,
    since: u64,
    next: u64,
}

#[derive(Default)]
pub struct Keys {
    pressed: Vec<Press>,
    held: Option<Held>,
    /// The keys that went down for the menu: their release isn't the game's either.
    kept: [u64; 4],
    /// The buttons of each controller that are down, and those of them that are kept.
    pads: [(u32, u32); PADS],
}

impl Keys {
    fn press(&mut self, press: Press, now: u64) {
        // a menu that isn't asked for its keys has stopped
        if self.pressed.len() < 64 {
            self.pressed.push(press);
        }
        self.held = repeats(press.vk).then_some(Held { press, since: now, next: now + FIRST_MS });
    }

    fn release(&mut self, vk: u8, pad: bool) {
        if self.held.as_ref().is_some_and(|h| h.press.vk == vk && h.press.pad == pad) {
            self.held = None;
        }
    }

    /// A key of the keyboard; whether the game is not to have it.
    pub fn key(&mut self, vk: u8, down: bool, modifiers: u8, open: bool, searches: bool, now: u64) -> bool {
        let (part, bit) = (usize::from(vk / 64), 1u64 << (vk % 64));
        let was = self.kept[part] & bit != 0;
        if !down {
            self.kept[part] &= !bit;
            self.release(vk, false);
            return was;
        }
        if was {
            return true; // the keyboard's own repeats
        }
        if !open || modifiers & MOD_ALT != 0 || passes(vk) {
            return false;
        }
        self.kept[part] |= bit;
        if menu_key(vk) || (searches && typed_key(vk)) {
            self.press(Press { vk, shift: modifiers & MOD_SHIFT != 0, pad: false }, now);
        }
        true
    }

    /// A controller's buttons; those the game is not to have.
    pub fn pad(&mut self, slot: u32, connected: bool, buttons: u32, open: bool, now: u64) -> u32 {
        let Some(&(was, kept)) = self.pads.get(slot as usize) else { return 0 };
        let buttons = if connected { buttons } else { 0 };
        for (button, vk) in PAD_KEYS {
            match (was & button != 0, buttons & button != 0) {
                (false, true) if open => self.press(Press { vk, shift: false, pad: true }, now),
                (true, false) => self.release(vk, true),
                _ => {}
            }
        }
        // one that closed the menu stays kept until it is let go
        let kept = if open { buttons } else { buttons & kept };
        self.pads[slot as usize] = (buttons, kept);
        if open { PAD_ALL } else { kept }
    }

    /// What was pressed since the last time.
    pub fn take(&mut self, open: bool, now: u64) -> Vec<Press> {
        if !open {
            self.held = None;
            self.pressed.clear();
            return Vec::new();
        }
        if let Some(h) = &mut self.held {
            if now >= h.since + LONGEST_MS {
                self.held = None;
            } else if now >= h.next {
                h.next = now + AGAIN_MS;
                self.pressed.push(h.press);
            }
        }
        std::mem::take(&mut self.pressed)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn vks(k: &mut Keys, now: u64) -> Vec<u8> {
        k.take(true, now).iter().map(|p| p.vk).collect()
    }

    #[test]
    fn the_game_keeps_its_keys() {
        let mut k = Keys::default();
        assert!(!k.key(VK_UP, true, 0, false, true, 0), "closed");
        // held from before the menu was there: its release is the game's
        assert!(!k.key(VK_UP, false, 0, true, true, 0));
        assert!(k.key(VK_W, true, 0, true, false, 0), "W doesn't walk");
        assert!(k.take(true, 0).is_empty(), "nor does it do anything in the menu without a search");
        assert!(!k.key(0x79, true, 0, true, false, 0), "F10");
        assert!(k.key(VK_G, true, MOD_SHIFT, true, true, 0));
        assert!(!k.key(VK_TAB, true, MOD_ALT, true, true, 0), "Alt+Tab");
        assert_eq!(k.take(true, 0), [Press { vk: VK_G, shift: true, pad: false }]);
        assert!(k.key(VK_G, false, 0, false, false, 1), "its release after the menu closed");
        assert!(!k.key(VK_G, true, 0, false, false, 2));
    }

    #[test]
    fn a_held_key_repeats() {
        let mut k = Keys::default();
        k.key(VK_DOWN, true, 0, true, false, 0);
        k.key(VK_DOWN, true, 0, true, false, 30);
        assert_eq!(vks(&mut k, 30), [VK_DOWN]);
        assert!(vks(&mut k, 300).is_empty());
        assert_eq!(vks(&mut k, 350), [VK_DOWN]);
        assert!(vks(&mut k, 360).is_empty());
        assert_eq!(vks(&mut k, 400), [VK_DOWN]);
        k.key(VK_DOWN, false, 0, true, false, 410);
        assert!(vks(&mut k, 900).is_empty());
        k.key(VK_RETURN, true, 0, true, false, 1000);
        assert_eq!(vks(&mut k, 1000), [VK_RETURN]);
        assert!(vks(&mut k, 5000).is_empty(), "Enter doesn't");
        k.key(VK_DOWN, true, 0, true, false, 6000);
        vks(&mut k, 6000);
        assert!(vks(&mut k, 17_000).is_empty(), "a release that was missed");
    }

    #[test]
    fn a_controller_steers() {
        let mut k = Keys::default();
        // the buttons that opened it press nothing, and stay kept until they are let go
        let chord = PAD_RIGHT_SHOULDER | PAD_DPAD_LEFT;
        assert_eq!(k.pad(0, true, chord, false, 0), 0);
        assert_eq!(k.pad(0, true, chord, true, 1), PAD_ALL);
        assert_eq!(k.pad(0, true, chord, false, 1), chord, "until they are let go");
        assert!(vks(&mut k, 1).is_empty());
        assert_eq!(k.pad(0, true, 0, true, 2), PAD_ALL, "nor does the game get the sticks");
        k.pad(0, true, PAD_DPAD_RIGHT, true, 3);
        k.pad(0, true, 0, true, 4);
        k.pad(0, true, PAD_LEFT_SHOULDER, true, 5);
        assert_eq!(vks(&mut k, 5), [VK_RIGHT, VK_PRIOR]);
        // B closes it: the game doesn't get that press
        k.pad(0, true, PAD_B, true, 6);
        assert_eq!(k.pad(0, true, PAD_B, false, 7), PAD_B);
        assert_eq!(k.pad(0, true, 0, false, 8), 0);
        assert_eq!(k.pad(0, true, PAD_B, false, 9), 0);
        assert_eq!(k.pad(99, true, PAD_B, true, 9), 0);
    }
}
