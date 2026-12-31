// The game lowers a texture's detail when memory is short, which leaves liveries blurry on smaller GPUs.
// This asks the texture streamer for the mods' vehicle textures by name and keeps saying all of them is wanted.
// Method and addresses from Czft's loader (loader/src/tex.rs). Settings, both beside the loader:
//   vcs_pin.txt   optional, more texture names, 16 hex digits a line (# starts a comment)
//   vcs_pin.off   when this file is there, nothing is pinned
#include "pins.h"
#include "scripts.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <algorithm>
#include <atomic>
#include <cstring>
#include <cwchar>
#include <cwctype>
#include <filesystem>
#include <fstream>
#include <vector>

namespace {

constexpr uint32_t kEntryTextures = 0x528F2E0;  // "ask for this entry's textures"
constexpr uint32_t kRequest = 0x2EAEB0;         // a request for a list of texture names
constexpr uint32_t kWanted = 0x528F760;         // how much of a request is wanted, 0 to 8
constexpr uint8_t kEntryHead[] = {0x55, 0x41, 0x57, 0x41, 0x56, 0x41, 0x55};
constexpr uint8_t kRequestHead[] = {0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83};
constexpr uint8_t kWantedHead[] = {0x81, 0xE1, 0xFF, 0xFF, 0xFF, 0x1F, 0x74, 0x1C};
constexpr float kWhole = 8.0f;
constexpr size_t kMost = 128;
// Each is held in video memory for good, a byte a pixel and a third for its smaller copies: of the cards this is for, not too much.
constexpr uint64_t kRoom = 384ull << 20;

struct List { const uint64_t* names; uint32_t count; };
using Request = void (*)(uint32_t*, const List*, uint8_t, uint32_t, uint8_t);
using Wanted = void (*)(uint32_t, float);
// Its third argument is a float (in xmm2; its one caller, 0x25937FD, sets ecx, edx and xmm2, and takes no result).
using Ask = void (*)(uint32_t entry, uint32_t kind, float wanted);

uint8_t* g_image = nullptr;
Ask g_ask = nullptr;
std::vector<uint64_t> g_names;  // lives as long as the game: the request points into it
std::atomic<bool> g_asked{false};
uint32_t g_handle = 0x80000000u;
uint64_t g_room = 0;

bool hexName(const std::wstring& s, uint64_t& out) {
    if (s.size() != 16) return false;
    for (wchar_t c : s)
        if (!iswxdigit(c)) return false;
    out = wcstoull(s.c_str(), nullptr, 16);
    return true;
}

void add(uint64_t name) {
    if (g_names.size() < kMost && std::find(g_names.begin(), g_names.end(), name) == g_names.end()) g_names.push_back(name);
}

uint64_t sizeOf(const std::filesystem::path& png) {
    unsigned char h[24] = {};
    std::ifstream in(png, std::ios::binary);
    if (!in.read(reinterpret_cast<char*>(h), sizeof h) || memcmp(h + 12, "IHDR", 4) != 0) return 0;
    auto side = [&](int at) { return uint64_t(h[at]) << 24 | uint64_t(h[at + 1]) << 16 | uint64_t(h[at + 2]) << 8 | h[at + 3]; };
    uint64_t w = side(16), t = side(20);
    return w > 16384 || t > 16384 ? 0 : w * t * 4 / 3;
}

// Every <16 hex>.new.png of a vehicle store in an installed mod's package, then vcs_pin.txt.
void findNames(const std::wstring& modsDir) {
    namespace fs = std::filesystem;
    std::error_code ec;
    fs::recursive_directory_iterator it(fs::path(modsDir) / L"vicerpf" / L"packages", fs::directory_options::skip_permission_denied, ec), end;
    for (; !ec && it != end; it.increment(ec)) {
        const std::wstring file = it->path().filename().wstring();
        const size_t tail = wcslen(L".new.png");
        if (file.size() != 16 + tail || file.compare(16, tail, L".new.png") != 0) continue;
        if (it->path().parent_path().wstring().find(L"vehicles") == std::wstring::npos) continue;
        uint64_t name = 0;
        if (!hexName(file.substr(0, 16), name)) continue;
        uint64_t size = sizeOf(it->path());
        if (!size) continue;
        if (g_room + size > kRoom) {
            vcsLog(L"pins: %016llx is left to the game: enough is held", static_cast<unsigned long long>(name));
            continue;
        }
        size_t before = g_names.size();
        add(name);
        if (g_names.size() > before) g_room += size;
    }
    std::wifstream more(fs::path(modsDir) / L"vcs_pin.txt");
    for (std::wstring line; std::getline(more, line);) {
        uint64_t name = 0;
        if (line.size() >= 16 && hexName(line.substr(0, 16), name)) add(name);
    }
}

void askOnce() {
    if (g_asked.exchange(true)) return;
    static List list{g_names.data(), static_cast<uint32_t>(g_names.size())};
    reinterpret_cast<Request>(g_image + kRequest)(&g_handle, &list, 3, 0, 0);
    reinterpret_cast<Wanted>(g_image + kWanted)(g_handle, kWhole);
    vcsLog(L"pins: asked for %zu textures (request 0x%X)", g_names.size(), g_handle);
    if (!(g_handle & 0x1FFFFFFFu)) return;
    // what the game wants of a request fades unless it is said again
    HANDLE t = CreateThread(nullptr, 0, [](void*) -> DWORD {
        for (;;) {
            Sleep(50);
            reinterpret_cast<Wanted>(g_image + kWanted)(g_handle, kWhole);
        }
    }, nullptr, 0, nullptr);
    if (t) CloseHandle(t);
}

void hkAsk(uint32_t entry, uint32_t kind, float wanted) {
    g_ask(entry, kind, wanted);
    askOnce();
}

}  // namespace

namespace vcs {

void startPins(uint8_t* base, const std::wstring& modsDir) {
    if (GetFileAttributesW((modsDir + L"\\vcs_pin.off").c_str()) != INVALID_FILE_ATTRIBUTES) {
        vcsLog(L"pins: off (vcs_pin.off)");
        return;
    }
    findNames(modsDir);
    if (g_names.empty()) {
        vcsLog(L"pins: no vehicle textures in the installed mods");
        return;
    }
    for (uint64_t n : g_names) vcsLog(L"pins: %016llx", static_cast<unsigned long long>(n));
    // another build of the game, or another loader's hook already there: leave all of it alone
    if (memcmp(base + kEntryTextures, kEntryHead, sizeof kEntryHead) || memcmp(base + kRequest, kRequestHead, sizeof kRequestHead) ||
        memcmp(base + kWanted, kWantedHead, sizeof kWantedHead)) {
        vcsLog(L"pins: off, another build of the game or another loader has the routine");
        return;
    }
    g_image = base;
    vcsHook(base + kEntryTextures, reinterpret_cast<void*>(&hkAsk), reinterpret_cast<void**>(&g_ask), L"pins");
}

}  // namespace vcs
