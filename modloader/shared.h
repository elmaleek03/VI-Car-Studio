// Mods in one DLL: this loader with vicerpf and the mod's files behind it (shared.cpp).
#pragma once
#include <string>

namespace vcs {

// Whether this copy of the loader is the one that works in this process. Several mods in one DLL are as many copies of it, and
// only the first may change how the game opens its files.
bool firstLoader();

// Builds the archives of the mods in one DLL that are in the folder `dir` with those installed there, for the game in `game`.
// The folder of the archives; empty when no such mod is there or they can't be used (the log says why).
std::wstring sharedArchives(const std::wstring& dir, const std::wstring& game);

}  // namespace vcs
