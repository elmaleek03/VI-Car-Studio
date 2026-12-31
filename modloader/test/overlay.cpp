// The overlay without the game: a hidden D3D12 window shows pictures, a stand-in for the menu is opened, moved and closed, and the
// pictures are read back. overlay.exe [folder]: also writes them there. Exit 1 when something is wrong.
//
// The overlay's own file is part of this one, so that the test can press its keys: nothing is sent to other windows.
#include <windows.h>
HWND WINAPI testForeground();
#define GetForegroundWindow testForeground
#include "../overlay.cpp"

#include <MinHook.h>
#include <cstdarg>
#include <cstdio>
#include <string>

void vcsLog(const wchar_t* fmt, ...) {
    va_list ap;
    va_start(ap, fmt);
    vwprintf(fmt, ap);
    va_end(ap);
    wprintf(L"\n");
}
// (what reads the keys and controllers stays the test's own)
bool vcsHook(void* target, void* detour, void** original, const wchar_t* what) {
    if (*original) return true;
    MH_STATUS s = MH_CreateHook(target, detour, original);
    if (s == MH_OK) s = MH_EnableHook(target);
    if (s != MH_OK) wprintf(L"%s: %S\n", what, MH_StatusToString(s));
    return s == MH_OK;
}

namespace {
int g_bad = 0;
void check(bool ok, const char* what) {
    printf("%s %s\n", ok ? "ok    " : "FAILED", what);
    if (!ok) g_bad++;
}

std::atomic<bool> g_on{false};
std::atomic<int> g_row{0}, g_tab{0};
std::atomic<bool> g_inside{false};
size_t menuText(char* out, size_t room) {
    int row = g_row;
    std::string s = "All vehicles\t1\tgt\t" + std::to_string(row + 1) + "\t339\t" + std::to_string(row + 1) + "\tThe wheels and stance you saved in VICS\tStreet, low: it is there\t" + std::to_string(g_tab) + "\tVehicles|Setups|New cars|This car|Options\tKarin Growler\t" + (g_inside ? "1" : "0") + "\n";
    s += "s\tMy wheel setups\t12\ns\tNew cars\t3\n1\tImmune car\t\n0\tReplace the last one\t\na\tRepair\t\na\tKarin gt86vi with a name that is far too long to fit into the row it is in\tgrowler\na\t\xC3\x89l\xC3\xA8ve\tmine\n";
    if (s.size() > room) return 0;
    memcpy(out, s.data(), s.size());
    return s.size();
}

struct Screen {
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12GraphicsCommandList> list;
    ComPtr<ID3D12Fence> fence;
    ComPtr<ID3D12DescriptorHeap> heap;
    ComPtr<IDXGISwapChain3> chain;
    HWND window = nullptr;
    UINT64 at = 0;
    UINT width = 1920, height = 1080;
    DXGI_FORMAT format = DXGI_FORMAT_R8G8B8A8_UNORM;
    double worst = 0;

    void run() {
        list->Close();
        ID3D12CommandList* l[] = {list.Get()};
        queue->ExecuteCommandLists(1, l);
        queue->Signal(fence.Get(), ++at);
        while (fence->GetCompletedValue() < at) Sleep(0);
        allocator->Reset();
        list->Reset(allocator.Get(), nullptr);
    }
    void turn(ID3D12Resource* r, D3D12_RESOURCE_STATES a, D3D12_RESOURCE_STATES b) {
        D3D12_RESOURCE_BARRIER x{};
        x.Transition = {r, 0, a, b};
        list->ResourceBarrier(1, &x);
    }
    // One picture: dark blue.
    void show() {
        ComPtr<ID3D12Resource> back;
        chain->GetBuffer(chain->GetCurrentBackBufferIndex(), IID_PPV_ARGS(&back));
        turn(back.Get(), D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET);
        auto v = heap->GetCPUDescriptorHandleForHeapStart();
        device->CreateRenderTargetView(back.Get(), nullptr, v);
        float blue[4] = {0.1f, 0.2f, 0.4f, 1};
        list->ClearRenderTargetView(v, blue, 0, nullptr);
        turn(back.Get(), D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_PRESENT);
        run();
        LARGE_INTEGER a, b, f;
        QueryPerformanceFrequency(&f);
        QueryPerformanceCounter(&a);
        vcs::onPresent(chain.Get(), 0);   // (timed alone: Present itself waits for the screen)
        QueryPerformanceCounter(&b);
        worst = std::max(worst, (b.QuadPart - a.QuadPart) * 1000.0 / f.QuadPart);
        vcs::t_depth++;
        chain->Present(0, 0);
        vcs::t_depth--;
    }
    // The picture as it would be shown, through the hooked Present itself.
    std::vector<uint8_t> read() {
        ComPtr<ID3D12Resource> back, into;
        chain->GetBuffer(chain->GetCurrentBackBufferIndex(), IID_PPV_ARGS(&back));
        turn(back.Get(), D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET);
        auto v = heap->GetCPUDescriptorHandleForHeapStart();
        device->CreateRenderTargetView(back.Get(), nullptr, v);
        float blue[4] = {0.1f, 0.2f, 0.4f, 1};
        list->ClearRenderTargetView(v, blue, 0, nullptr);
        turn(back.Get(), D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_PRESENT);
        run();
        chain->Present(0, 0);
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT foot{};
        UINT64 bytes = 0;
        auto d = back->GetDesc();
        device->GetCopyableFootprints(&d, 0, 1, 0, &foot, nullptr, nullptr, &bytes);
        D3D12_HEAP_PROPERTIES h{D3D12_HEAP_TYPE_READBACK};
        D3D12_RESOURCE_DESC b{};
        b.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
        b.Width = bytes;
        b.Height = b.DepthOrArraySize = b.MipLevels = 1;
        b.SampleDesc.Count = 1;
        b.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        device->CreateCommittedResource(&h, D3D12_HEAP_FLAG_NONE, &b, D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&into));
        turn(back.Get(), D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_COPY_SOURCE);
        D3D12_TEXTURE_COPY_LOCATION from{back.Get(), D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX, {}}, to{into.Get(), D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT, {}};
        to.PlacedFootprint = foot;
        list->CopyTextureRegion(&to, 0, 0, 0, &from, nullptr);
        turn(back.Get(), D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_PRESENT);
        run();
        void* p = nullptr;
        into->Map(0, nullptr, &p);
        size_t pixel = format == DXGI_FORMAT_R16G16B16A16_FLOAT ? 8 : 4;
        std::vector<uint8_t> all(width * height * pixel);
        for (UINT y = 0; y < height; y++) memcpy(&all[y * width * pixel], static_cast<uint8_t*>(p) + y * foot.Footprint.RowPitch, width * pixel);
        return all;
    }
};

void save(const std::wstring& path, const Screen& s, std::vector<uint8_t> rgba) {
    for (size_t i = 0; i < rgba.size(); i += 4) std::swap(rgba[i], rgba[i + 2]), rgba[i + 3] = 255;
    ComPtr<IWICImagingFactory> wic;
    ComPtr<IWICStream> stream;
    ComPtr<IWICBitmapEncoder> png;
    ComPtr<IWICBitmapFrameEncode> frame;
    CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic));
    wic->CreateStream(&stream);
    stream->InitializeFromFilename(path.c_str(), GENERIC_WRITE);
    wic->CreateEncoder(GUID_ContainerFormatPng, nullptr, &png);
    png->Initialize(stream.Get(), WICBitmapEncoderNoCache);
    png->CreateNewFrame(&frame, nullptr);
    frame->Initialize(nullptr);
    frame->SetSize(s.width, s.height);
    GUID f = GUID_WICPixelFormat32bppBGRA;
    frame->SetPixelFormat(&f);
    frame->WritePixels(s.height, s.width * 4, static_cast<UINT>(rgba.size()), rgba.data());
    frame->Commit();
    png->Commit();
}

void parsers() {
    vcs::Chord c;
    check(vcs::readChord("Ctrl+F7", &c) && c.vk == VK_F7 && c.ctrl && !c.shift, "a key with Ctrl reads");
    check(vcs::readChord("none", &c) && c.vk == 0, "no key reads");
    check(!vcs::readChord("Ctrl", &c) && !vcs::readChord("F2+F3", &c) && !vcs::readChord("Fx", &c), "what is no key is refused");
    uint16_t b = 0;
    uint8_t usb[64] = {1}, blue[78] = {0x31}, plain[78] = {1}, four[64] = {1};
    usb[8] = 0x28, blue[9] = 0x04, blue[10] = 0x02, plain[5] = 0x46, plain[6] = 0x01, four[5] = 0x18;
    check(vcs::playStationButtons(0x0CE6, usb, 64, &b) && b == XINPUT_GAMEPAD_A, "a DualSense over USB");
    check(vcs::playStationButtons(0x0CE6, blue, 78, &b) && b == (XINPUT_GAMEPAD_DPAD_DOWN | XINPUT_GAMEPAD_RIGHT_SHOULDER), "a DualSense over Bluetooth");
    check(vcs::playStationButtons(0x0CE6, plain, 78, &b) && b == (XINPUT_GAMEPAD_DPAD_LEFT | XINPUT_GAMEPAD_B | XINPUT_GAMEPAD_LEFT_SHOULDER), "a DualSense over Bluetooth, plain");
    check(vcs::playStationButtons(0x09CC, four, 64, &b) && b == XINPUT_GAMEPAD_X, "a DualShock 4 over USB");
    RAWINPUT r{};
    r.header.dwType = RIM_TYPEKEYBOARD;
    r.data.keyboard.VKey = VK_UP;
    r.data.keyboard.Message = WM_KEYDOWN;
    vcs::quietRaw(&r, sizeof r, [](int vk) { return vk == VK_DOWN; });
    check(!(r.data.keyboard.Flags & RI_KEY_BREAK), "another key's report stays");
    vcs::quietRaw(&r, sizeof r, [](int vk) { return vk == VK_UP; });
    check((r.data.keyboard.Flags & RI_KEY_BREAK) && r.data.keyboard.Message == WM_KEYUP, "a kept key's report says it is up");
    RAWINPUT mouse{};
    mouse.header.dwType = RIM_TYPEMOUSE;
    mouse.data.mouse.lLastX = 9;
    mouse.data.mouse.usButtonFlags = RI_MOUSE_LEFT_BUTTON_DOWN | RI_MOUSE_RIGHT_BUTTON_UP;
    vcs::quietRaw(&mouse, sizeof mouse, [](int) { return false; });
    check(mouse.data.mouse.lLastX == 9, "the mouse moves while the menu is closed");
    vcs::quietRaw(&mouse, sizeof mouse, [](int) { return true; });
    check(!mouse.data.mouse.lLastX && mouse.data.mouse.usButtonFlags == RI_MOUSE_RIGHT_BUTTON_UP, "a kept mouse neither moves nor presses, but lets go");
    vcs::Held h;
    int fired = 0;
    for (ULONGLONG t = 0; t < 800; t += 10) fired += h.press(true, true, t);
    check(fired >= 9 && fired <= 12, "a held key repeats after a moment");
}

// ---- the game's devices, with an object of the test's own ----

void* g_table[25];
struct FakeReading { void** table = g_table; } g_reading;
void* g_inputTable[22];
struct FakeInput { void** table = g_inputTable; } g_input;
int64_t g_mouseAt = 100;
uint32_t g_fakeButtons = 0;
struct FakePad { uint32_t buttons; float axes[6]; };
struct FakeKey { uint32_t scan, code; uint8_t vk; bool dead; };
struct FakeMouse { uint32_t buttons; int64_t at[4]; };
ULONG WINAPI fakeRelease(void*) { return 1; }
HRESULT WINAPI fakeCurrent(void*, uint32_t kind, void*, void** out) { *out = kind == 0x20 ? nullptr : &g_reading; return *out ? S_OK : E_FAIL; }
uint32_t WINAPI fakeKeys(void*, uint32_t, FakeKey* k) { k[0] = {17, 0, 'W', false}; k[1] = {68, 0, VK_F10, false}; return 2; }
bool WINAPI fakeMouse(void*, FakeMouse* s) { *s = {1, {g_mouseAt, 0, 0, 0}}; return true; }
bool WINAPI fakePad(void*, FakePad* s) { *s = {g_fakeButtons, {0, 1, .5f, 0, 0, 0}}; return true; }

FakePad readFakePad() { FakePad p{}; reinterpret_cast<bool(WINAPI*)(void*, FakePad*)>(g_table[22])(&g_reading, &p); return p; }
FakeMouse readFakeMouse() { FakeMouse s{}; reinterpret_cast<bool(WINAPI*)(void*, FakeMouse*)>(g_table[16])(&g_reading, &s); return s; }
uint32_t readFakeKeys(FakeKey* k) { return reinterpret_cast<uint32_t(WINAPI*)(void*, uint32_t, FakeKey*)>(g_table[15])(&g_reading, 8, k); }

void devices() {
    g_table[2] = reinterpret_cast<void*>(&fakeRelease), g_table[15] = reinterpret_cast<void*>(&fakeKeys), g_table[16] = reinterpret_cast<void*>(&fakeMouse), g_table[22] = reinterpret_cast<void*>(&fakePad);
    g_inputTable[4] = reinterpret_cast<void*>(&fakeCurrent);
    check(vcs::quietDevices(&g_input) && vcs::quietDevices(&g_input) && g_table[22] != reinterpret_cast<void*>(&fakePad), "the game's devices pass by the menu");
    static uint8_t other[16];
    check(!vcs::overlayDevices(other - 0x59258A0), "another build of the game is left alone");
    FakeKey k[8];
    g_fakeButtons = 0x40;
    check(readFakePad().buttons == 0x40 && readFakePad().axes[2] == .5f && readFakeKeys(k) == 2 && readFakeMouse().at[0] == 100, "closed, the game gets them as they are");
    vcs::g_kept[0] = ~0ull, vcs::g_kept[1] = 1ull << ('W' - 64);
    FakePad p = readFakePad();
    check(!p.buttons && !p.axes[1] && !p.axes[2], "open, the controller is at rest: no walking, no phone");
    check(readFakeKeys(k) == 1 && k[0].vk == VK_F10, "W is not down, F10 is");
    g_mouseAt = 175;
    check(readFakeMouse().at[0] == 100 && !readFakeMouse().buttons, "the mouse stands still");
    check(!k[1].scan && !k[1].vk, "and nothing of W is left behind F10");
    vcs::g_kept[0] = 0, vcs::g_kept[1] = 0;
    check(!readFakePad().buttons && readFakePad().axes[2] == .5f, "closed again, a button still held stays kept");
    // another controller, read in turn, doesn't have it
    g_fakeButtons = 0;
    readFakePad();
    g_fakeButtons = 0x40;
    check(!readFakePad().buttons, "also with a second controller");
    g_fakeButtons = 0;
    Sleep(90);
    readFakePad();
    g_fakeButtons = 0x40;
    check(readFakePad().buttons == 0x40, "until it was let go");
    g_mouseAt = 180;
    check(readFakeMouse().at[0] == 105, "and the camera doesn't jump");
    g_fakeButtons = 0x900;
    check(!readFakePad().buttons, "RB and left, which open the menu, never reach the game");
    g_fakeButtons = 0;
    Sleep(90);
    readFakePad();
}

// The game's own code at its places, around the calls it makes.
void source() {
    constexpr size_t kSize = 0x5930000;
    auto game = static_cast<uint8_t*>(VirtualAlloc(nullptr, kSize, MEM_RESERVE, PAGE_NOACCESS));
    auto put = [&](size_t at, std::vector<uint8_t> code) {
        VirtualAlloc(game + at, code.size(), MEM_COMMIT, PAGE_EXECUTE_READWRITE);
        memcpy(game + at, code.data(), code.size());
    };
    put(0x59258A0, {0x56, 0x48, 0x83, 0xEC, 0x30, 0x48, 0x8B, 0x05, 0x3C, 0xBD, 0x18, 0x04, 0x48, 0x85, 0xC0, 0x74});
    const size_t pads[] = {0x7A4255, 0x6AEDA4, 0x6AEE59};
    // sub rsp, 28h; mov rax, [rcx]; call [rax+B0h]; test al, al; add rsp, 28h; ret
    for (size_t at : pads) put(at - 7, {0x48, 0x83, 0xEC, 0x28, 0x48, 0x8B, 0x01, 0xFF, 0x90, 0xB0, 0, 0, 0, 0x84, 0xC0, 0x48, 0x83, 0xC4, 0x28, 0xC3});
    // push rdi; push rbx; sub rsp, 28h; mov rdi, rcx; mov ebx, edx; the call; add rsp, 28h; pop rbx; pop rdi; ret
    constexpr size_t kKeys = 0x43A1DCD;
    put(kKeys - 11, {0x57, 0x53, 0x48, 0x83, 0xEC, 0x28, 0x48, 0x89, 0xCF, 0x89, 0xD3, 0x48, 0x8B, 0x07, 0x48, 0x89, 0xF9, 0x89, 0xDA, 0xFF, 0x50, 0x78, 0x85, 0xC0,
                     0x48, 0x83, 0xC4, 0x28, 0x5B, 0x5F, 0xC3});
    game[pads[2]] ^= 1;
    check(vcs::overlayDevices(game) && !vcs::g_atSource && game[pads[0]] == 0xFF, "one place differs: none is touched");
    game[pads[2]] ^= 1;
    check(vcs::overlayDevices(game) && vcs::g_atSource && game[pads[0]] == 0xE8, "the game asks the menu at its own places");
    // another launcher's reading, whose table nobody touched
    static void* table[25];
    table[15] = reinterpret_cast<void*>(&fakeKeys), table[22] = reinterpret_cast<void*>(&fakePad);
    FakeReading other{table};
    auto pad = [&](size_t at) { FakePad p{}; bool ok = reinterpret_cast<bool(WINAPI*)(void*, FakePad*)>(game + at - 7)(&other, &p); return ok ? p : FakePad{~0u, {}}; };
    auto keys = [&](FakeKey* k) { return reinterpret_cast<uint32_t(WINAPI*)(void*, uint32_t, FakeKey*)>(game + kKeys - 11)(&other, 2, k); };
    FakeKey k[8]{};
    g_fakeButtons = 0x40;
    bool through = true, rest = true;
    for (size_t at : pads) through = through && pad(at).buttons == 0x40 && pad(at).axes[2] == .5f;
    check(through && keys(k) == 2 && k[0].vk == 'W', "closed, they come through");
    vcs::g_kept[0] = ~0ull, vcs::g_kept[1] = 1ull << ('W' - 64);
    for (size_t at : pads) rest = rest && !pad(at).buttons && !pad(at).axes[1] && !pad(at).axes[2];
    check(rest && keys(k) == 1 && k[0].vk == VK_F10 && !k[1].vk, "open, all of them are at rest");
    vcs::g_kept[0] = 0, vcs::g_kept[1] = 0;
    g_fakeButtons = 0;
    Sleep(90);
    pad(pads[0]);
    vcs::g_devices = nullptr, vcs::g_atSource = false;
}

// ---- the whole thread, with keys of the test's own ----

std::atomic<bool> g_down[256];
std::atomic<uint16_t> g_pad{0};
std::atomic<bool> g_open{false};
std::atomic<unsigned> g_version{1};
std::atomic<int> g_presses[256];
SHORT WINAPI testKey(int vk) { return g_down[vk & 255] ? static_cast<SHORT>(0x8000) : 0; }
DWORD WINAPI testPad(DWORD user, XINPUT_STATE* s) {
    if (user) return ERROR_DEVICE_NOT_CONNECTED;
    s->Gamepad.wButtons = g_pad;
    s->Gamepad.bRightTrigger = 255;
    s->Gamepad.sThumbLX = 20000;
    return ERROR_SUCCESS;
}
unsigned toggleIt() { g_version++; return g_open = !g_open; }
void pressIt(unsigned vk, unsigned) {
    g_presses[vk]++;
    if (vk == VK_DOWN) g_row = (g_row + 1) % 7;
    g_version++;
}
size_t viewIt(char* out, size_t room) { return g_open ? menuText(out, room) : 0; }

void wholeThread(Screen& s) {
    vcs::g_asyncKey = testKey;
    vcs::g_xinput = testPad;
    vcs::TrainerUi ui{[] { g_on = true; }, toggleIt, pressIt, [](unsigned) {}, [] { return g_version.load(); }, viewIt};
    vcs::overlayStart(ui, "F2");
    auto pass = [&](int ms) { for (ULONGLONG end = GetTickCount64() + ms; GetTickCount64() < end;) s.show(), Sleep(2); };
    auto tap = [&](int vk) { g_down[vk] = true; pass(60); g_down[vk] = false; pass(60); };
    pass(1500);
    check(g_on, "it says that it can draw");
    tap(VK_DOWN);
    check(!g_open && !g_presses[VK_DOWN] && !vcs::g_shown && !vcs::kept(VK_DOWN), "closed, it takes no key");
    tap(VK_F2);
    check(g_open && vcs::g_shown, "F2 opens it");
    check(vcs::kept(VK_UP) && vcs::kept('W') && vcs::kept(VK_SPACE) && vcs::kept(VK_SHIFT) && vcs::kept(VK_LBUTTON), "the game gets no key and no mouse button");
    check(!vcs::kept(VK_F10) && !vcs::kept(VK_MENU) && !vcs::kept(VK_LWIN), "Alt+Tab, the Windows key and the F keys still work");
    check(!vcs::hkAsyncKey('W'), "W doesn't walk");
    LARGE_INTEGER a, b, f;
    QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&a);
    g_down[VK_DOWN] = true;
    while (!g_presses[VK_DOWN] && GetTickCount64() < 1000 + static_cast<ULONGLONG>(a.QuadPart * 1000 / f.QuadPart)) Sleep(0);
    QueryPerformanceCounter(&b);
    double took = (b.QuadPart - a.QuadPart) * 1000.0 / f.QuadPart;
    printf("       a key is taken after %.1f ms\n", took);
    pass(60);
    g_down[VK_DOWN] = false;
    pass(60);
    check(g_presses[VK_DOWN] == 1 && took < 40, "a key moves once, at once");
    g_down[VK_DOWN] = true;
    tap(VK_F2);
    check(!g_open && !vcs::g_shown && vcs::kept(VK_DOWN) && !vcs::kept(VK_UP), "closed, a key still held stays kept");
    g_down[VK_DOWN] = false;
    pass(60);
    check(!vcs::kept(VK_DOWN), "and is the game's again once let go");
    g_pad = XINPUT_GAMEPAD_RIGHT_SHOULDER;
    pass(60);
    g_pad = vcs::kPadOpens;
    pass(60);
    check(g_open && !g_presses[VK_NEXT] && !g_presses[VK_RIGHT] && !g_presses[VK_PRIOR], "RB and left on the D-pad open it, and press nothing in it");
    g_pad = 0;
    pass(60);
    g_pad = XINPUT_GAMEPAD_A;
    pass(60);
    XINPUT_STATE x{};
    vcs::hkXInput(0, &x);
    check(g_presses[VK_RETURN] == 1 && !x.Gamepad.wButtons, "A chooses, and the game doesn't get it");
    check(!x.Gamepad.bRightTrigger && !x.Gamepad.sThumbLX, "nor the sticks and triggers");
    g_pad = 0;
    pass(60);
    g_pad = XINPUT_GAMEPAD_RIGHT_SHOULDER;
    pass(60);
    check(g_presses[VK_NEXT] == 1, "RB turns the page");
    g_pad = XINPUT_GAMEPAD_DPAD_RIGHT;
    pass(60);
    check(g_presses[VK_RIGHT] == 1, "right on the D-pad shows the next category");
    g_pad = 0;
    pass(60);
    vcs::g_playStation[2] = XINPUT_GAMEPAD_B;
    pass(60);
    check(g_presses[VK_ESCAPE] == 1, "a circle on a PlayStation controller goes back");
    vcs::g_playStation[2] = 0;
    g_pad = vcs::kPadOpens;
    pass(60);
    check(!g_open, "and the same two buttons close it");
    g_pad = 0;
    pass(60);
    vcs::hkXInput(0, &x);
    check(!vcs::g_padKept && x.Gamepad.bRightTrigger == 255 && x.Gamepad.sThumbLX == 20000, "the controller is the game's again");
}

// The trainer's own DLL before the game has linked and ticked it, when the overlay may already call it.
void ownMenu(const std::wstring& dll) {
    HMODULE m = LoadLibraryW(dll.c_str());
    check(m != nullptr, "vcs_gamelink.dll loads");
    if (!m) return;
    auto get = [&](const char* n) { return GetProcAddress(m, n); };
    auto on = reinterpret_cast<void (*)()>(get("vcs_ui_on"));
    auto toggle = reinterpret_cast<unsigned (*)()>(get("vcs_ui_toggle"));
    auto key = reinterpret_cast<void (*)(unsigned, unsigned)>(get("vcs_ui_key"));
    auto version = reinterpret_cast<unsigned (*)()>(get("vcs_ui_version"));
    auto view = reinterpret_cast<size_t (*)(char*, size_t)>(get("vcs_ui_view"));
    check(on && toggle && key && version && view && get("vcs_ui_pad"), "it has what the overlay calls");
    if (!on || !toggle || !key || !version || !view) return;
    char text[256];
    on();
    version();
    key(VK_DOWN, 0);
    check(!toggle() && !view(text, sizeof text), "before the player is in the game it stays closed");
}
}  // namespace

HWND WINAPI testForeground() { return FindWindowW(L"VicsOverlayTest", nullptr); }

int wmain(int argc, wchar_t** argv) {
    std::wstring folder = argc > 1 ? argv[1] : L"";
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    setvbuf(stdout, nullptr, _IONBF, 0);
    MH_Initialize();
    parsers();
    devices();
    source();
    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.lpszClassName = L"VicsOverlayTest";
    RegisterClassW(&wc);
    bool hooked = false;
    struct Way { DXGI_FORMAT format; bool early; const char* name; };
    // a swap chain made before the overlay looked, then ones it saw being made
    for (auto way : {Way{DXGI_FORMAT_R8G8B8A8_UNORM, true, "made before"}, Way{DXGI_FORMAT_R8G8B8A8_UNORM, false, "seen made"}, Way{DXGI_FORMAT_R10G10B10A2_UNORM, false, "HDR10"},
                     Way{DXGI_FORMAT_R16G16B16A16_FLOAT, false, "scRGB"}}) {
        printf("-- %s\n", way.name);
        Screen s;
        s.format = way.format;
        ComPtr<IDXGIFactory4> factory;
        CreateDXGIFactory2(0, IID_PPV_ARGS(&factory));
        // the fast card, as games take it: what hangs an NVIDIA one may pass on another
        ComPtr<IDXGIFactory6> six;
        ComPtr<IDXGIAdapter1> fast;
        if (SUCCEEDED(factory.As(&six))) six->EnumAdapterByGpuPreference(0, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, IID_PPV_ARGS(&fast));
        DXGI_ADAPTER_DESC1 about{};
        if (fast) fast->GetDesc1(&about);
        printf("       on %ls\n", about.Description);
        if (FAILED(D3D12CreateDevice(fast.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&s.device)))) {
            ComPtr<IDXGIAdapter> warp;
            factory->EnumWarpAdapter(IID_PPV_ARGS(&warp));
            D3D12CreateDevice(warp.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&s.device));
        }
        D3D12_COMMAND_QUEUE_DESC q{};
        s.device->CreateCommandQueue(&q, IID_PPV_ARGS(&s.queue));
        s.device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&s.allocator));
        s.device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, s.allocator.Get(), nullptr, IID_PPV_ARGS(&s.list));
        s.device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&s.fence));
        D3D12_DESCRIPTOR_HEAP_DESC h{D3D12_DESCRIPTOR_HEAP_TYPE_RTV, 1, D3D12_DESCRIPTOR_HEAP_FLAG_NONE, 0};
        s.device->CreateDescriptorHeap(&h, IID_PPV_ARGS(&s.heap));
        s.window = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, wc.lpszClassName, L"", WS_POPUP, 0, 0, 1920, 1080, nullptr, nullptr, nullptr, nullptr);
        if (!way.early && !hooked) check(hooked = vcs::hookScreen(), "DXGI's functions are hooked");
        DXGI_SWAP_CHAIN_DESC1 d{};
        d.Width = s.width;
        d.Height = s.height;
        d.Format = way.format;
        d.SampleDesc.Count = 1;
        d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        d.BufferCount = 3;
        d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        ComPtr<IDXGISwapChain1> one;
        HRESULT made = factory->CreateSwapChainForHwnd(s.queue.Get(), s.window, &d, nullptr, nullptr, &one);
        check(SUCCEEDED(made), "a swap chain");
        if (FAILED(made)) break;
        one.As(&s.chain);
        if (way.early) check(hooked = vcs::hookScreen(), "DXGI's functions are hooked");
        if (way.format == DXGI_FORMAT_R10G10B10A2_UNORM) s.chain->SetColorSpace1(DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020);
        if (way.format == DXGI_FORMAT_R16G16B16A16_FLOAT) s.chain->SetColorSpace1(DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709);
        vcs::Painter painter;
        check(painter.start(), "what it paints with is there");
        auto plain = s.read();
        check(vcs::g_outHeight == s.height, "the size of the pictures is known");
        vcs::g_ui.view = menuText;
        vcs::View v;
        g_row = 0;
        check(vcs::readView(&v) && v.rows.size() == 7 && v.tabs.size() == 5 && v.tab == 0 && v.car == L"Karin Growler" && !v.inside && v.searches && v.search == L"gt" && v.rows[2].kind == '1', "the menu's text reads");
        check(painter.paint(v, 0, false, s.height), "the menu is painted");
        auto shown = s.read();
        size_t pixel = shown.size() / (s.width * s.height), changed = 0;
        for (size_t i = 0; i < shown.size(); i += pixel) changed += memcmp(&shown[i], &plain[i], pixel) != 0;
        size_t whole = static_cast<size_t>(painter.width()) * painter.height();
        check(changed > whole * 7 / 10 && changed <= whole, "the menu is on the picture, and only there");
        if (!folder.empty() && pixel == 4 && way.format == DXGI_FORMAT_R8G8B8A8_UNORM) save(folder + (way.early ? L"\\keys.png" : L"\\first.png"), s, shown);
        // moving through it, a new painting each picture
        LARGE_INTEGER a, b, f;
        double paint = 0;
        QueryPerformanceFrequency(&f);
        s.show();
        s.worst = 0;
        for (int i = 0; i < 120; i++) {
            g_row = i / 4 % 7;
            vcs::readView(&v);
            QueryPerformanceCounter(&a);
            painter.paint(v, i % 28 / 4.0f, i > 60, s.height);
            QueryPerformanceCounter(&b);
            paint = std::max(paint, (b.QuadPart - a.QuadPart) * 1000.0 / f.QuadPart);
            s.show();
        }
        printf("       slowest: painting %.2f ms (on its own thread), laying it over a picture %.2f ms\n", paint, s.worst);
        if (way.early && !folder.empty()) {
            g_inside = true, g_tab = 0, g_row = 5;
            vcs::readView(&v);
            painter.paint(v, 5, true, s.height);
            save(folder + L"\\pad.png", s, s.read());
            g_inside = false, g_tab = 0;
        }
        painter.hide();
        check(s.read() == plain, "closed, nothing of it is left");
        s.worst = 0;
        for (int i = 0; i < 60; i++) s.show();
        printf("       closed: %.4f ms at most\n", s.worst);
        // another size: none of the old buffers may be held
        s.width = 1280, s.height = 720;
        s.run();
        check(SUCCEEDED(s.chain->ResizeBuffers(3, 1280, 720, way.format, 0)), "the pictures change their size");
        s.show();
        check(vcs::g_outHeight == 720 && painter.paint(v, 0, true, 720), "it is painted for the new size");
        s.show();
        if (!way.early) {
            const UINT sizes[][2] = {{2560, 1440}, {1920, 1080}, {3840, 2160}, {3440, 1440}, {1366, 768}, {1280, 1024}, {1600, 900}, {2560, 1080}, {1281, 721}, {1080, 1920}, {800, 600}};
            bool all = true;
            for (auto& z : sizes) {
                painter.hide();
                s.show();
                s.width = z[0], s.height = z[1];
                s.run();
                all = all && SUCCEEDED(s.chain->ResizeBuffers(3, z[0], z[1], way.format, 0));
                s.show();
                all = all && painter.paint(v, 1, false, z[1]);
                for (int i = 0; i < 12; i++) s.show();
                s.run();
                HRESULT gone = s.device->GetDeviceRemovedReason();
                if (gone != S_OK) printf("       %u x %u: %08lX\n", z[0], z[1], gone), all = false;
                if (!folder.empty() && hooked && pixel == 4 && way.format == DXGI_FORMAT_R8G8B8A8_UNORM && (z[0] == 2560 || z[0] == 1280 || z[0] == 3440))
                    save(folder + L"\\" + std::to_wstring(z[0]) + L"x" + std::to_wstring(z[1]) + L".png", s, s.read());
            }
            check(all, "the card lives through every size of picture");
            painter.hide();
            s.show();
            s.width = 1280, s.height = 720;
            s.run();
            s.chain->ResizeBuffers(3, 1280, 720, way.format, 0);
        }
        painter.hide();
        s.show();
        s.run();
        {
            std::lock_guard<std::mutex> lock(vcs::g_chainLock);
            vcs::forget(s.chain.Get());
        }
        if (way.format == DXGI_FORMAT_R16G16B16A16_FLOAT) wholeThread(s);
        else {
            one.Reset();
            s.chain.Reset();
            DestroyWindow(s.window);
        }
    }
    wchar_t here[MAX_PATH];
    GetModuleFileNameW(nullptr, here, MAX_PATH);
    std::wstring dll = here;
    dll = dll.substr(0, dll.find_last_of(L'\\')) + L"\\..\\..\\..\\gamelink\\target\\x86_64-pc-windows-msvc\\release\\vcs_gamelink.dll";
    if (GetFileAttributesW(dll.c_str()) != INVALID_FILE_ATTRIBUTES) ownMenu(dll);
    else printf("       vcs_gamelink.dll isn't built: not tried\n");
    // controllers that are there now (the thread looks for them)
    int pads = 0;
    for (auto& p : vcs::g_padThere) pads += p;
    printf("       PlayStation controllers now: %d, buttons held %04X\n", pads, vcs::padDown());
    printf(g_bad ? "%d failed\n" : "all passed\n", g_bad);
    fflush(stdout);
    TerminateProcess(GetCurrentProcess(), g_bad ? 1 : 0);
}
