// Checks vicerpf_mods.dll without the game: loads it from a folder with rpf\common.rpf and a rebuilt
// store rpf\data\ttdb\ui\x.ttpf, then the stand-in title image, whose CreateFileW of a path below its
// game folder (<folder>\game, the current folder: VIctory gives the title its folder as a drive, G:\)
// must open the rebuilt copy instead, and of a store of the same name elsewhere (pack\p\...) its own.
// Usage: harness.exe <folder with vicerpf_mods.dll and victory-image-test.dll> [name of the stand-in image [byhand|late|stale|bare]]
#include <windows.h>
#include <cstdio>
#include <string>
#include "small_test.h"

static const std::wstring sep(1, static_cast<wchar_t>(0x5C));

// `path` (folders made as needed) holding `text`.
static bool put(const std::wstring& path, const char* text) {
    for (size_t at = path.find(sep); at != std::wstring::npos; at = path.find(sep, at + 1)) CreateDirectoryW(path.substr(0, at).c_str(), nullptr);
    HANDLE h = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return false;
    DWORD n = 0;
    WriteFile(h, text, static_cast<DWORD>(strlen(text)), &n, nullptr);
    CloseHandle(h);
    return true;
}

static std::string first(HANDLE h) {
    char buf[16] = {};
    DWORD n = 0;
    ReadFile(h, buf, 15, &n, nullptr);
    CloseHandle(h);
    return std::string(buf, n);
}

// Maps a DLL without the system's loader, as a port may: its sections, relocations and imports.
static HMODULE mapByHand(const std::wstring& path) {
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    std::string file(GetFileSize(h, nullptr), 0);
    DWORD n = 0;
    ReadFile(h, &file[0], static_cast<DWORD>(file.size()), &n, nullptr);
    CloseHandle(h);
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS64*>(&file[reinterpret_cast<IMAGE_DOS_HEADER*>(&file[0])->e_lfanew]);
    auto to = static_cast<char*>(VirtualAlloc(nullptr, nt->OptionalHeader.SizeOfImage, MEM_RESERVE | MEM_COMMIT, PAGE_EXECUTE_READWRITE));
    memcpy(to, &file[0], nt->OptionalHeader.SizeOfHeaders);
    auto sec = IMAGE_FIRST_SECTION(nt);
    for (int i = 0; i < nt->FileHeader.NumberOfSections; i++)
        memcpy(to + sec[i].VirtualAddress, &file[sec[i].PointerToRawData], sec[i].SizeOfRawData);
    auto dir = nt->OptionalHeader.DataDirectory;
    long long moved = to - reinterpret_cast<char*>(nt->OptionalHeader.ImageBase);
    for (DWORD at = 0; at < dir[5].Size;) {
        auto block = reinterpret_cast<IMAGE_BASE_RELOCATION*>(to + dir[5].VirtualAddress + at);
        auto item = reinterpret_cast<WORD*>(block + 1);
        for (DWORD i = 0; i < (block->SizeOfBlock - 8) / 2; i++)
            if (item[i] >> 12 == IMAGE_REL_BASED_DIR64) *reinterpret_cast<long long*>(to + block->VirtualAddress + (item[i] & 0xFFF)) += moved;
        at += block->SizeOfBlock;
    }
    Sleep(400);  // the imports come later
    for (auto d = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(to + dir[1].VirtualAddress); d->Name; d++) {
        HMODULE from = LoadLibraryA(to + d->Name);
        auto name = reinterpret_cast<IMAGE_THUNK_DATA64*>(to + d->OriginalFirstThunk);
        auto slot = reinterpret_cast<IMAGE_THUNK_DATA64*>(to + d->FirstThunk);
        for (; name->u1.AddressOfData; name++, slot++)
            slot->u1.Function = reinterpret_cast<ULONGLONG>(GetProcAddress(from, reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(to + name->u1.AddressOfData)->Name));
    }
    Sleep(400);
    return reinterpret_cast<HMODULE>(to);
}

// An export of a mapped image (GetProcAddress wants one the system loaded).
static void* find(HMODULE m, const char* name) {
    auto at = reinterpret_cast<char*>(m);
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS64*>(at + reinterpret_cast<IMAGE_DOS_HEADER*>(at)->e_lfanew);
    auto e = reinterpret_cast<IMAGE_EXPORT_DIRECTORY*>(at + nt->OptionalHeader.DataDirectory[0].VirtualAddress);
    auto names = reinterpret_cast<DWORD*>(at + e->AddressOfNames);
    for (DWORD i = 0; i < e->NumberOfNames; i++)
        if (strcmp(at + names[i], name) == 0) return at + reinterpret_cast<DWORD*>(at + e->AddressOfFunctions)[reinterpret_cast<WORD*>(at + e->AddressOfNameOrdinals)[i]];
    return nullptr;
}

// Mods in one DLL (shared.cpp), as VODKA loads them: `harness.exe <folder> <image> shared <folder>\a game\title.exe`. Two DLLs,
// each the loader with this program behind it, which stands in for vicerpf and is started as it is. `sharedcoroq <game folder>`: the
// folder is in a variable, not on the command line, and only the first DLL is switched on, as Coroq says it.
static int builder(int argc, wchar_t** argv) {
    // --small mod shared <game> --mods <dir>
    if (argc != 7 || wcscmp(argv[2], L"mod") || wcscmp(argv[3], L"shared") || wcscmp(argv[5], L"--mods")) return 2;
    std::wstring dir = argv[6], to = dir + sep + L"vcs-shared" + sep;
    if (GetFileAttributesW((dir + sep + L"refuse").c_str()) != INVALID_FILE_ATTRIBUTES) { fprintf(stderr, "error: told to refuse\n"); return 1; }
    if (GetFileAttributesW((std::wstring(argv[4]) + sep + L"title.exe").c_str()) == INVALID_FILE_ATTRIBUTES) { fprintf(stderr, "error: not the game's folder\n"); return 1; }
    put(to + L"rpf" + sep + L"common.rpf", "MOD");
    HANDLE h = CreateFileW((to + L"runs").c_str(), FILE_APPEND_DATA, 0, nullptr, OPEN_ALWAYS, 0, nullptr);
    DWORD n = 0;
    WriteFile(h, "x", 1, &n, nullptr);
    CloseHandle(h);
    printf("skipped\tbad\tit is damaged\nready\tone, two\n");
    return 0;
}

static std::string whole(const std::wstring& path) {
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return "";
    std::string all(GetFileSize(h, nullptr), 0);
    DWORD n = 0;
    ReadFile(h, &all[0], static_cast<DWORD>(all.size()), &n, nullptr);
    CloseHandle(h);
    return all;
}

static bool carrying(const std::wstring& to, const std::string& loader, const std::string& tool, unsigned long long version) {
    unsigned long long n[5] = {version, loader.size(), tool.size(), loader.size() + tool.size(), 7};
    std::string all = loader + tool + "the mod" + "VCSDLL01" + std::string(reinterpret_cast<char*>(n), sizeof n);
    HANDLE h = CreateFileW(to.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    DWORD put = 0;
    bool ok = h != INVALID_HANDLE_VALUE && WriteFile(h, all.data(), static_cast<DWORD>(all.size()), &put, nullptr) && put == all.size();
    CloseHandle(h);
    return ok;
}

static int sharedMods(const std::wstring& dir, const std::wstring& image, const std::wstring& exe, bool refuse, bool coroq) {
    std::wstring game = exe.substr(0, exe.find_last_of(sep)), mods = dir + sep + L"mods";
    put(game + sep + L"common.rpf", "ORIG");
    put(game + sep + L"other.rpf", "OTHER");
    put(mods + sep + L"rpf" + sep + L"other.rpf", "INSTALLED");  // by the studio: used by itself only when the cars can't be
    put(mods + sep + L"menu.dll", "not one of ours, and long enough to be looked at");
    if (refuse) put(mods + sep + L"refuse", "");
    wchar_t self[MAX_PATH];
    GetModuleFileNameW(nullptr, self, MAX_PATH);
    std::string loader = whole(dir + sep + L"vicerpf_mods.dll"), tool = whole(self);
    // the newer program is in the second one
    if (!carrying(mods + sep + L"one.dll", loader, tool, 4) || !carrying(mods + sep + L"two.dll", loader, tool, 5)) { printf("FAIL: the DLLs were not made\n"); return 1; }
    if (coroq) {
        put(game + sep + L"title.exe", "");
        put(game + sep + L"game_scarlett_master.exe", "");
        SetEnvironmentVariableW(L"COROQ_GAME_DIR", game.c_str());
        SetEnvironmentVariableW(L"COROQ_MODS", L"menu.dll; One.dll");
    }
    for (auto name : {L"one.dll", L"two.dll"})
        if ((name[0] == L'o' || !coroq) && !LoadLibraryW((mods + sep + name).c_str())) { printf("FAIL: a DLL did not load (error %lu)\n", GetLastError()); return 1; }
    HMODULE title = LoadLibraryW(image.c_str());
    if (!title) { printf("FAIL: the stand-in image did not load\n"); return 1; }
    auto open = reinterpret_cast<HANDLE (*)(const wchar_t*)>(find(title, "openIt"));
    SetCurrentDirectoryW(game.c_str());
    // VODKA's own functions stand in the title's import table: they open the file by its path on the PC
    std::string a = first(open((game + sep + L"common.rpf").c_str())), b = first(open((game + sep + L"other.rpf").c_str()));
    std::string runs = whole(mods + sep + L"vcs-shared" + sep + L"runs"), log = whole(mods + sep + L"vice-city-studio.log");
    const unsigned char* s = reinterpret_cast<const unsigned char* (*)()>(find(title, "sigSwitch"))();
    bool patched = s[5] == 0x30 && s[6] == 0xD2;
    bool newer = GetFileAttributesW((mods + sep + L"vcs-shared" + sep + (coroq ? L"vicerpf-4.exe" : L"vicerpf-5.exe")).c_str()) != INVALID_FILE_ATTRIBUTES;
    bool ok = newer && patched && !log.empty() && (refuse ? a == "ORIG" && b == "INSTALLED" && runs.empty() : a == "MOD" && b == "OTHER" && runs == "x");
    printf("%s: mods in one DLL%s: common.rpf read %s, other.rpf read %s, built %zu time(s), by the %s program, signature check %s\n", ok ? "PASS" : "FAIL",
           refuse ? " that can't be used" : "", a.c_str(), b.c_str(), runs.size(), newer ? coroq ? "switched on" : "newer" : "WRONG", patched ? "off" : "on");
    return ok ? 0 : 1;
}

int wmain(int argc, wchar_t** argv) {
    if (argc < 2) return 2;
    if (wcscmp(argv[1], L"--small") == 0) return builder(argc, argv);
    wchar_t full[MAX_PATH];  // the current folder changes below
    GetFullPathNameW(argv[1], MAX_PATH, full, nullptr);
    std::wstring dir = full;
    if (argc > 4 && wcsncmp(argv[3], L"shared", 6) == 0) {
        bool coroq = wcscmp(argv[3], L"sharedcoroq") == 0;
        return sharedMods(dir, dir + sep + argv[2], coroq ? argv[4] + sep + L"title" : std::wstring(argv[4]), !coroq && wcscmp(argv[3], L"shared") != 0, coroq);
    }
    std::wstring store = L"data" + sep + L"ttdb" + sep + L"ui" + sep + L"x.ttpf";
    put(dir + sep + L"rpf" + sep + L"common.rpf", "MOD");
    put(dir + sep + L"rpf" + sep + store, "STORE");
    put(dir + sep + L"game" + sep + L"common.rpf", "ORIG");
    put(dir + sep + L"game" + sep + L"other.rpf", "OTHER");
    put(dir + sep + L"game" + sep + store, "GAMESTORE");
    put(dir + sep + L"game" + sep + L"pack" + sep + L"p" + sep + store, "PACKSTORE");
    put(dir + sep + L"rpf" + sep + L"gone.rpf", "GONE");
    put(dir + sep + L"game" + sep + L"gone.rpf", "GAMEGONE");
    // small rebuilt files, two that are good; stale: the game file of one has changed since; bare: one lost its map. Then neither
    // may be used
    small_test::Small small, other2;
    std::wstring mode = argc > 3 ? argv[3] : L"";
    bool spoilt = mode == L"stale" || mode == L"bare";
    bool made = small.put(dir, L"small.rpf") && other2.put(dir, L"small2.rpf");
    if (mode == L"bare") made = made && DeleteFileW((dir + sep + L"rpf" + sep + L"small2.rpf:vcsmap").c_str());
    if (mode == L"stale") put(dir + sep + L"game" + sep + L"small2.rpf", "CHANGED");
    if (!made) printf("FAIL: the small files were not made (error %lu)\n", GetLastError());
    // Vice City Studio: the game folder for the host's own opens (Darner opens DirectStorage files by their PC path)
    SetEnvironmentVariableW(L"DARNER_GAME_DIR", (dir + sep + L"game").c_str());
    // byhand: the image is mapped as a port may, without the system's loader; late: so, and then the mods are loaded and the
    // title runs at once, as under larp-more-better (the loader has to be in when LoadLibrary returns)
    bool late = mode == L"late", byHand = late || mode == L"byhand";
    std::wstring image = dir + sep + (argc > 2 ? argv[2] : L"victory-image-test.dll");
    HMODULE game = late ? mapByHand(image) : nullptr;
    if (!LoadLibraryW((dir + sep + L"vicerpf_mods.dll").c_str())) { printf("FAIL: vicerpf_mods.dll did not load\n"); return 1; }
    // listed at load, removed before the game opens it (an uninstall while the game runs)
    DeleteFileW((dir + sep + L"rpf" + sep + L"gone.rpf").c_str());
    if (!late) game = byHand ? mapByHand(image) : LoadLibraryW(image.c_str());
    if (!game) { printf("FAIL: the stand-in image did not load\n"); return 1; }
    using Open = HANDLE (*)(const wchar_t*);
    auto open = reinterpret_cast<Open>(find(game, "openIt"));
    using Sig = const unsigned char* (*)();
    const unsigned char* sig = reinterpret_cast<Sig>(find(game, "sigSwitch"))();
    SetCurrentDirectoryW((dir + sep + L"game").c_str());
    wchar_t cwd[MAX_PATH];
    GetCurrentDirectoryW(MAX_PATH, cwd);
    std::wstring drive(cwd, 2);  // "C:": "C:common.rpf" is common.rpf in the current folder, as VIctory's G:\common.rpf
    // nobody tells the loader of an image mapped by hand: it finds it by itself, later on a busy computer. The title's own opens are
    // the last it takes over. The game takes far longer to start
    if (byHand && !late) {
        ULONGLONG since = GetTickCount64();
        while (first(open(L"common.rpf")) != "MOD" && GetTickCount64() - since < 10000) Sleep(1);
        printf("the loader was in %llu ms after the 400 it had\n", GetTickCount64() - since);
    }
    std::string a = first(open(L"common.rpf"));
    std::string d = first(open((drive + L"common.rpf").c_str()));
    std::string b = first(open(L"other.rpf"));
    std::string s = first(open((L"." + sep + store).c_str()));
    std::string p = first(open((L"pack" + sep + L"p" + sep + store).c_str()));
    std::string g = first(open(L"gone.rpf"));
    bool patched = sig[5] == 0x30 && sig[6] == 0xD2 && sig[7] == 0x90;  // sete dl -> xor dl,dl; nop
    // Vice City Studio: the host's own opens, by the full path on the PC, not through the title's imports
    auto hostOpen = [](const std::wstring& path, DWORD access) {
        return CreateFileW(path.c_str(), access, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    };
    std::wstring longForm = sep + sep + L"?" + sep;
    std::string ha = first(hostOpen(dir + sep + L"game" + sep + L"common.rpf", GENERIC_READ));
    std::string hl = first(hostOpen(longForm + dir + sep + L"game" + sep + L"common.rpf", GENERIC_READ));
    std::string hp = first(hostOpen(dir + sep + L"game" + sep + L"pack" + sep + L"p" + sep + store, GENERIC_READ));
    std::string hw = first(hostOpen(dir + sep + L"game" + sep + L"common.rpf", GENERIC_READ | GENERIC_WRITE));
    bool host = ha == "MOD" && hl == "MOD" && hp == "PACKSTORE" && hw == "ORIG";
    printf("host opens: common.rpf read %s (long-path form %s), the pack's store read %s, common.rpf opened for writing read %s: %s\n",
           ha.c_str(), hl.c_str(), hp.c_str(), hw.c_str(), host ? "ok" : "WRONG");
    std::string wrong = "not made";
    if (made && !spoilt) wrong = small_test::check(dir + sep + L"game" + sep + L"small.rpf", small);
    if (made && spoilt) wrong = first(open(L"small.rpf")) == small.game.substr(0, 15) && first(open(L"small2.rpf")) == (mode == L"stale" ? "CHANGED" : other2.game.substr(0, 15)) ? "" : "used all the same";
    bool smallOk = wrong.empty();
    printf("small files: %s%s\n", smallOk ? spoilt ? "none used, as one is spoilt: ok" : "every read ok" : "WRONG: ", wrong.c_str());
    bool ok = smallOk && a == "MOD" && d == "MOD" && b == "OTHER" && s == "STORE" && p == "PACKSTORE" && g == "GAMEGONE" && patched && host;
    printf("%s: common.rpf read %s (with a drive %s), other.rpf read %s, the store read %s, the pack's store of that name read %s, a rebuilt file removed after load read %s, signature check %s\n",
           ok ? "PASS" : "FAIL", a.c_str(), d.c_str(), b.c_str(), s.c_str(), p.c_str(), g.c_str(), patched ? "off" : "on");
    return ok ? 0 : 1;
}
