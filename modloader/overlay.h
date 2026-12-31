// VICS: the car trainer's menu, drawn over the game's finished picture (overlay.cpp).
#pragma once
#include <cstddef>
#include <cstdint>
#include <string>

namespace vcs {

// The menu itself, in vcs_gamelink.dll (gamelink/src/ui.rs). Any thread may call these.
struct TrainerUi {
    void (*on)();                                  // the overlay can draw
    unsigned (*toggle)();                          // opens or closes; whether it is open
    void (*key)(unsigned vk, unsigned shift);
    void (*pad)(unsigned on);                      // a controller steers it
    unsigned (*version)();                         // changes with what is shown
    size_t (*view)(char* out, size_t room);        // UTF-8; 0: closed
};

// Starts the overlay on a thread of its own. `chord`: the key that opens the menu, such as "F2", "Ctrl+F7" or "none".
void overlayStart(const TrainerUi& ui, const std::string& chord);

// Where the game keeps its GameInput object, from the game's start. False: another build.
bool overlayDevices(uint8_t* base);

// Has every reading of this object's devices pass by the menu. False while it has none.
bool quietDevices(void* gameInput);

struct Chord {
    int vk = 0;  // 0: none
    bool ctrl = false, shift = false, alt = false;
};
bool readChord(const std::string& text, Chord* out);

// The buttons held in a report of a PlayStation controller, as XInput numbers them. `size`: the length its reports have.
// False: a report without them.
bool playStationButtons(uint16_t product, const uint8_t* report, size_t size, uint16_t* buttons);

// Takes the presses of the keys that are kept from the game out of a raw input report (RAWINPUT).
void quietRaw(void* report, size_t size, bool (*kept)(int vk));

}  // namespace vcs
