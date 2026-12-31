// Keeps the textures mods replace or add in the vehicle stores wholly loaded (game 1.0.2.1 only).
#pragma once
#include <cstdint>
#include <string>

namespace vcs {
// In the title's entry point, before its code runs. `modsDir` is the folder of the loader.
void startPins(uint8_t* base, const std::wstring& modsDir);
}
