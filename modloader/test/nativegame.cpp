// A stand-in for the program of a Native engine (Tequila, Vodka Continued, Darner, Suspect): the title itself, made into a program
// Windows starts, which loads the mods before the title's own code runs and gets the game's folder in a variable only.
//   nativegame.exe <folder with vicerpf_mods.dll> <the variable> [off | changed]
// off: another mod has turned the signature check off before; changed: its code is another one there, so nothing can be told by it.
// The game folder is <folder>\native game, which holds a copy of this program as the title's own executable.
#include <windows.h>
#include <cstdio>
#include <cstring>
#include <string>

static char g_big[65 << 20];  // .bss: image size, not file size

// The game's archive signature switch, as in fakegame.cpp
#pragma section(".text$vrpf", read, execute)
extern "C" __declspec(allocate(".text$vrpf")) const unsigned char g_sig[] = {0x8A, 0x42, 0x08, 0xA8, 0x01, 0x0F, 0x94, 0xC2, 0xE9, 0, 0, 0, 0};

static const std::wstring sep(1, static_cast<wchar_t>(0x5C));

static void put(const std::wstring& path, const char* text) {
    HANDLE h = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    DWORD n = 0;
    WriteFile(h, text, static_cast<DWORD>(strlen(text)), &n, nullptr);
    CloseHandle(h);
}

static std::string first(const std::wstring& path) {
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    char buf[16] = {};
    DWORD n = 0;
    ReadFile(h, buf, 15, &n, nullptr);
    CloseHandle(h);
    return std::string(buf, n);
}

int wmain(int argc, wchar_t** argv) {
    if (argc < 3) return 2;
    g_big[0] = 1;
    wchar_t full[MAX_PATH], self[MAX_PATH];
    GetFullPathNameW(argv[1], MAX_PATH, full, nullptr);
    GetModuleFileNameW(nullptr, self, MAX_PATH);
    std::wstring dir = full, game = dir + sep + L"native game", mods = dir + sep + L"native mods";
    for (auto& d : {game, mods, mods + sep + L"rpf"}) CreateDirectoryW(d.c_str(), nullptr);
    put(game + sep + L"common.rpf", "ORIG");
    put(game + sep + L"other.rpf", "OTHER");
    put(mods + sep + L"rpf" + sep + L"common.rpf", "MOD");
    if (!CopyFileW(self, (game + sep + L"game_scarlett_master.exe").c_str(), FALSE) || !CopyFileW((dir + sep + L"vicerpf_mods.dll").c_str(), (mods + sep + L"vicerpf_mods.dll").c_str(), FALSE)) {
        printf("FAIL: the files were not copied (error %lu)\n", GetLastError());
        return 1;
    }
    bool exe = wcscmp(argv[2], L"LARP_GAME_EXE") == 0;
    SetEnvironmentVariableW(argv[2], (exe ? game + sep + L"game_scarlett_master.exe" : game).c_str());
    std::wstring before = argc > 3 ? argv[3] : L"";
    if (!before.empty()) {
        auto at = const_cast<unsigned char*>(g_sig) + (before == L"off" ? 5 : 0);
        DWORD was;
        VirtualProtect(at, 3, PAGE_EXECUTE_READWRITE, &was);
        memcpy(at, before == L"off" ? "\x30\xD2\x90" : "\xCC\xCC\xCC", 3);
        VirtualProtect(at, 3, was, &was);
    }
    if (!LoadLibraryW((mods + sep + L"vicerpf_mods.dll").c_str())) { printf("FAIL: vicerpf_mods.dll did not load\n"); return 1; }
    // at once: the title runs as soon as the mods are loaded
    const volatile unsigned char* s = g_sig;
    bool patched = before == L"changed" || s[5] == 0x30 && s[6] == 0xD2 && s[7] == 0x90;
    std::string a = first(game + sep + L"common.rpf"), b = first(game + sep + L"other.rpf");
    bool ok = patched && a == "MOD" && b == "OTHER";
    printf("%s: the program is the title, its folder in %S: common.rpf read %s, other.rpf read %s, signature check %s\n", ok ? "PASS" : "FAIL", argv[2], a.c_str(), b.c_str(), patched ? "off" : "on");
    return ok ? 0 : 1;
}
