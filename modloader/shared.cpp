// Vice City Studio: mods in one DLL, for people without the studio. Such a DLL is this loader, and behind it vicerpf.exe and
// the mod. The first copy of the loader that a port loads takes the newest vicerpf.exe among the DLLs beside it and has it build
// the game's archives with all of these mods (`vicerpf mod shared`, third_party/vicerpf/src/shared.rs, which also says how the
// DLL ends). It runs in DllMain, before the port maps the game: it starts no thread and waits for none, as Windows'
// loader lock is held; another process doesn't need that lock.
#include "shared.h"
#include <windows.h>
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <vector>
#include "small.h"

namespace {

const std::wstring kSep(1, static_cast<wchar_t>(0x5C));

struct End {
    char mark[8];
    unsigned long long version, exeAt, exeLen, modAt, modLen;
};
static_assert(sizeof(End) == 48, "as shared.rs reads it");

HANDLE openToRead(const std::wstring& path) {
    return CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
}

bool readEnd(const std::wstring& path, End* e) {
    HANDLE h = openToRead(path);
    if (h == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER size{}, at{};
    DWORD got = 0;
    bool ok = GetFileSizeEx(h, &size) && size.QuadPart >= static_cast<long long>(sizeof *e);
    at.QuadPart = size.QuadPart - static_cast<long long>(sizeof *e);
    ok = ok && SetFilePointerEx(h, at, nullptr, FILE_BEGIN) && ReadFile(h, e, sizeof *e, &got, nullptr) && got == sizeof *e;
    CloseHandle(h);
    auto end = static_cast<unsigned long long>(at.QuadPart);
    return ok && memcmp(e->mark, "VCSDLL01", 8) == 0 && e->modLen <= end && e->modAt == end - e->modLen
        && e->exeLen && e->exeLen <= e->modAt && e->exeAt <= e->modAt - e->exeLen;
}

// Copies a part of `from` to the new file `to`.
bool copyPart(const std::wstring& from, unsigned long long at, unsigned long long len, const std::wstring& to) {
    std::wstring part = to + L".partial";
    HANDLE in = openToRead(from);
    HANDLE out = CreateFileW(part.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    LARGE_INTEGER where;
    where.QuadPart = static_cast<long long>(at);
    bool ok = in != INVALID_HANDLE_VALUE && out != INVALID_HANDLE_VALUE && SetFilePointerEx(in, where, nullptr, FILE_BEGIN);
    std::vector<char> buf(1 << 20);
    while (ok && len) {
        DWORD want = static_cast<DWORD>(len < buf.size() ? len : buf.size()), got = 0, put = 0;
        ok = ReadFile(in, buf.data(), want, &got, nullptr) && got && WriteFile(out, buf.data(), got, &put, nullptr) && put == got;
        len -= got;
    }
    DWORD error = GetLastError();
    if (in != INVALID_HANDLE_VALUE) CloseHandle(in);
    if (out != INVALID_HANDLE_VALUE) CloseHandle(out);
    if (ok) ok = MoveFileExW(part.c_str(), to.c_str(), MOVEFILE_REPLACE_EXISTING), error = GetLastError();
    if (!ok) {
        DeleteFileW(part.c_str());
        SetLastError(error);
    }
    return ok;
}

// Said in the log, and where the port says things: VODKA's launcher shows that in its own logs.
void tell(const std::wstring& what) {
    vcsLog(L"%s", what.c_str());
    int n = WideCharToMultiByte(CP_UTF8, 0, what.c_str(), -1, nullptr, 0, nullptr, nullptr);
    std::string s(static_cast<size_t>(n), 0);
    WideCharToMultiByte(CP_UTF8, 0, what.c_str(), -1, &s[0], n, nullptr, nullptr);
    s = "VICS: " + std::string(s.c_str()) + "\n";
    DWORD put = 0;
    HANDLE err = GetStdHandle(STD_ERROR_HANDLE);
    if (err && err != INVALID_HANDLE_VALUE) WriteFile(err, s.data(), static_cast<DWORD>(s.size()), &put, nullptr);
}

std::wstring withError(const std::wstring& what) { return what + L" (Windows error " + std::to_wstring(GetLastError()) + L")"; }

// Runs `line`, what it says going to the file `said`. False when it could not be started.
bool run(const std::wstring& exe, std::wstring line, const std::wstring& folder, const std::wstring& said) {
    SECURITY_ATTRIBUTES inherit{sizeof inherit, nullptr, TRUE};
    HANDLE out = CreateFileW(said.c_str(), GENERIC_WRITE, FILE_SHARE_READ, &inherit, CREATE_ALWAYS, 0, nullptr);
    if (out == INVALID_HANDLE_VALUE) return false;
    // only this handle goes to the program, none of the port's
    SIZE_T size = 0;
    InitializeProcThreadAttributeList(nullptr, 1, 0, &size);
    std::vector<char> room(size);
    STARTUPINFOEXW si{};
    si.StartupInfo.cb = sizeof si;
    si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
    si.StartupInfo.hStdOutput = si.StartupInfo.hStdError = out;
    si.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(room.data());
    PROCESS_INFORMATION pi{};
    bool ok = InitializeProcThreadAttributeList(si.lpAttributeList, 1, 0, &size)
        && UpdateProcThreadAttribute(si.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, &out, sizeof out, nullptr, nullptr)
        && CreateProcessW(exe.c_str(), &line[0], nullptr, nullptr, TRUE, CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT, nullptr, folder.c_str(), &si.StartupInfo, &pi);
    DWORD error = GetLastError();
    CloseHandle(out);
    if (ok) {
        WaitForSingleObject(pi.hProcess, INFINITE);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
    SetLastError(error);
    return ok;
}

std::vector<std::wstring> linesOf(const std::wstring& path) {
    std::vector<std::wstring> out;
    HANDLE h = openToRead(path);
    if (h == INVALID_HANDLE_VALUE) return out;
    std::string all;
    char buf[4096];
    for (DWORD got = 0; ReadFile(h, buf, sizeof buf, &got, nullptr) && got;) all.append(buf, got);
    CloseHandle(h);
    for (size_t at = 0; at < all.size();) {
        size_t end = all.find('\n', at);
        if (end == std::string::npos) end = all.size();
        std::string l = all.substr(at, end - at);
        at = end + 1;
        while (!l.empty() && l.back() == '\r') l.pop_back();
        if (l.empty()) continue;
        int n = MultiByteToWideChar(CP_UTF8, 0, l.data(), static_cast<int>(l.size()), nullptr, 0);
        std::wstring w(static_cast<size_t>(n), 0);
        MultiByteToWideChar(CP_UTF8, 0, l.data(), static_cast<int>(l.size()), &w[0], n);
        out.push_back(w);
    }
    return out;
}

// Coroq loads only the DLLs switched on in it, which COROQ_MODS lists (names between semicolons, or "all"); the others stay in the
// same folder and are not to be taken along. The other ports rename or move what is switched off. shared.rs asks the same.
bool switchedOff(const std::wstring& name) {
    wchar_t buf[8192];
    DWORD n = GetEnvironmentVariableW(L"COROQ_MODS", buf, 8192);
    if (!n || n >= 8192 || _wcsicmp(buf, L"all") == 0) return false;
    std::wstring all(buf, n);
    for (size_t at = 0; at <= all.size();) {
        size_t end = (std::min)(all.find(L';', at), all.size());
        std::wstring one = all.substr(at, end - at);
        while (!one.empty() && one.front() == L' ') one.erase(0, 1);
        while (!one.empty() && one.back() == L' ') one.pop_back();
        if (_wcsicmp(one.c_str(), name.c_str()) == 0) return false;
        at = end + 1;
    }
    return true;
}

bool begins(const std::wstring& s, const wchar_t* with) { return s.compare(0, wcslen(with), with) == 0; }

}  // namespace

namespace vcs {

bool firstLoader() {
    // kept until the process ends
    HANDLE h = CreateMutexW(nullptr, FALSE, (L"Local" + kSep + L"vice-city-studio-loader-" + std::to_wstring(GetCurrentProcessId())).c_str());
    return !h || GetLastError() != ERROR_ALREADY_EXISTS;
}

std::wstring sharedArchives(const std::wstring& dir, const std::wstring& game) {
    std::wstring newest;
    End best{};
    WIN32_FIND_DATAW fd;
    HANDLE find = FindFirstFileW((dir + kSep + L"*.dll").c_str(), &fd);
    if (find == INVALID_HANDLE_VALUE) return L"";
    do {
        // Windows finds names that only begin with .dll too
        std::wstring name = fd.cFileName;
        End e{};
        if (name.size() < 4 || _wcsicmp(name.c_str() + name.size() - 4, L".dll") != 0 || switchedOff(name) || !readEnd(dir + kSep + name, &e)) continue;
        vcsLog(L"a mod in one DLL: %s", name.c_str());
        if (newest.empty() || e.version > best.version) newest = dir + kSep + name, best = e;
    } while (FindNextFileW(find, &fd));
    FindClose(find);
    if (newest.empty()) return L"";
    if (game.empty()) {
        tell(L"the game's folder was not found, so the car mods are not loaded");
        return L"";
    }

    std::wstring to = dir + kSep + L"vcs-shared", said = to + kSep + L"vicerpf.log";
    CreateDirectoryW(to.c_str(), nullptr);
    std::wstring exe = to + kSep + L"vicerpf-" + std::to_wstring(best.version) + L".exe";
    WIN32_FILE_ATTRIBUTE_DATA have{};
    bool there = GetFileAttributesExW(exe.c_str(), GetFileExInfoStandard, &have)
        && ((static_cast<unsigned long long>(have.nFileSizeHigh) << 32) | have.nFileSizeLow) == best.exeLen;
    if (!there) {
        // those of older versions go
        if (HANDLE f = FindFirstFileW((to + kSep + L"vicerpf-*.exe").c_str(), &fd); f != INVALID_HANDLE_VALUE) {
            do DeleteFileW((to + kSep + fd.cFileName).c_str()); while (FindNextFileW(f, &fd));
            FindClose(f);
        }
        if (!copyPart(newest, best.exeAt, best.exeLen, exe)) {
            tell(withError(L"the car mods are not loaded: " + exe + L" could not be written"));
            return L"";
        }
    }
    auto since = GetTickCount64();
    tell(L"getting the car mods ready. The first time takes a while");
    if (!run(exe, L"\"" + exe + L"\" --small mod shared \"" + game + L"\" --mods \"" + dir + L"\"", to, said)) {
        tell(withError(L"the car mods are not loaded: " + exe + L" did not start. An antivirus may have stopped it"));
        return L"";
    }
    bool ready = false;
    std::wstring last;
    for (auto& l : linesOf(said)) {
        if (begins(l, L"ready\t")) {
            ready = true;
            vcsLog(L"%s", l.c_str());
        } else if (begins(l, L"skipped\t")) {
            tell(L"not loaded: " + l.substr(8));
        } else {
            vcsLog(L"  %s", l.c_str());
            last = l;
        }
    }
    if (!ready) {
        tell(L"the car mods are not loaded: " + (last.empty() ? std::wstring(L"vicerpf ended without a word") : last));
        return L"";
    }
    tell(L"the car mods are ready, after " + std::to_wstring((GetTickCount64() - since) / 1000) + L" s");
    return to + kSep + L"rpf";
}

}  // namespace vcs
