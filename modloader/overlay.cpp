// VICS: the car trainer's menu, drawn over the game's finished picture.
//
// Drawn by the game itself, the menu was as fast as the script it ran in, and with a controller that Windows' XInput doesn't list (a
// DualSense) it asked the game some 860 questions a tick. This way is the one of the settings menu of Suspect and of DriveHUD
// (github.com/DKSus17/Suspect, github.com/evaildev/DriveHUD, both GPL-3.0; written anew here after reading them):
//   - a thread of its own reads the keyboard and the controllers, and tells the menu (gamelink/src/ui.rs)
//   - the panel is painted on that thread, only when something on it changes
//   - each time a picture is shown (DXGI's Present) the painted panel is laid over it with one draw. While the menu is closed
//     that is one flag read
//   - the presses that steer the menu are kept from the game, everything else still plays
#include "overlay.h"

#include <windows.h>
#undef DrawText  // Direct2D has one of its own
#include <xinput.h>
#include <d2d1.h>
#include <d3d11.h>
#include <d3d12.h>
#include <d3dcompiler.h>
#include <dwrite.h>
#include <dxgi1_6.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <hidsdi.h>
#include <cfgmgr32.h>
#include <algorithm>
#include <atomic>
#include <cmath>
#include <memory>
#include <mutex>
#include <vector>

void vcsLog(const wchar_t* fmt, ...);
bool vcsHook(void* target, void* detour, void** original, const wchar_t* what);

using Microsoft::WRL::ComPtr;

namespace vcs {
namespace {

TrainerUi g_ui{};
Chord g_chord;

// ---- the picture to lay over the game's ----

// Pixels (BGRA, premultiplied) in memory the graphics card reads. It lives until no frame needs it.
struct Picture {
    ComPtr<ID3D12Resource> buffer;
    void* data = nullptr;
    size_t room = 0;
    UINT width = 0, height = 0, left = 0, top = 0;
    UINT64 number = 0;  // of the painting in it
};

std::mutex g_pictureLock;
std::shared_ptr<Picture> g_picture;
std::atomic<bool> g_shown{false};
std::atomic<UINT> g_outHeight{0}, g_outWidth{0};
std::atomic<ULONGLONG> g_presentAt{0};

std::mutex g_deviceLock;
ComPtr<ID3D12Device> g_device;  // the one the game shows its pictures with
std::atomic<HWND> g_window{nullptr};

// ---- drawing on a swap chain ----

const char kShader[] = R"(
ByteAddressBuffer pixels : register(t0);
cbuffer C : register(b0) { uint2 at; uint2 size; uint mode; };
float4 vs(uint i : SV_VertexID) : SV_Position { return float4(i == 1 ? 3 : -1, i == 2 ? 3 : -1, 0, 1); }
float4 ps(float4 pos : SV_Position) : SV_Target {
    // The card also runs this for pixels beside the panel, to fill its groups of four. Nothing checks where a buffer is read, and one
    // read outside of it halts an NVIDIA card for good (0.3.2 at 2560 x 1440, where the panel begins on an odd line).
    uint2 p = min(uint2(pos.xy) - at, size - 1);
    uint v = pixels.Load((p.y * size.x + p.x) * 4);
    float4 c = float4((v >> 16) & 255, (v >> 8) & 255, v & 255, v >> 24) / 255;
    if (mode == 0 || c.a == 0) return c;
    float3 l = c.rgb / c.a;
    l = lerp(l / 12.92, pow((l + 0.055) / 1.055, 2.4), step(0.04045, l));
    if (mode == 1) return float4(l * 2.5 * c.a, c.a);  // scRGB, 200 nits
    l = mul(float3x3(0.6274, 0.3293, 0.0433, 0.0691, 0.9195, 0.0114, 0.0164, 0.0880, 0.8956), l) * 0.02;
    float3 y = pow(saturate(l), 0.1593017578125);
    return float4(pow((0.8359375 + 18.8515625 * y) / (1 + 18.6875 * y), 78.84375) * c.a, c.a);  // HDR10
}
)";

struct Chain {
    void* at = nullptr;  // only to know it by: no reference is held
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    std::vector<ComPtr<ID3D12CommandAllocator>> allocators;
    std::vector<UINT64> sent;
    ComPtr<ID3D12GraphicsCommandList> list;
    ComPtr<ID3D12Fence> fence;
    ComPtr<ID3D12DescriptorHeap> views;
    ComPtr<ID3D12RootSignature> root;
    ComPtr<ID3D12PipelineState> pipeline;
    DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
    HANDLE event = nullptr;
    UINT64 last = 0;
    std::vector<std::pair<UINT64, std::shared_ptr<Picture>>> held;
    // the picture in the card's own memory, copied there when it changes, and which one it is
    ComPtr<ID3D12Resource> local;
    size_t room = 0;
    UINT64 number = 0;

    bool wait(UINT64 value, DWORD ms) {
        if (fence->GetCompletedValue() >= value) return true;
        if (FAILED(fence->SetEventOnCompletion(value, event))) return false;
        WaitForSingleObject(event, ms);
        return fence->GetCompletedValue() >= value;
    }
    ~Chain() {
        if (fence && event) wait(last, 2000);
        if (event) CloseHandle(event);
    }
};

std::mutex g_chainLock;
std::vector<std::unique_ptr<Chain>> g_chains;
std::vector<std::pair<void*, ComPtr<ID3D12CommandQueue>>> g_queues;  // of the swap chains seen being made
std::vector<std::pair<void*, int>> g_spaces;                         // the colour spaces they were given
void* g_refused = nullptr;

void forget(void* chain) {
    g_chains.erase(std::remove_if(g_chains.begin(), g_chains.end(), [&](auto& c) { return c->at == chain; }), g_chains.end());
    g_refused = nullptr;
    g_outHeight = 0;
}

size_t readable(const void* at) {
    MEMORY_BASIC_INFORMATION m;
    if (!VirtualQuery(at, &m, sizeof m) || m.State != MEM_COMMIT || (m.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return 0;
    return static_cast<const uint8_t*>(m.BaseAddress) + m.RegionSize - static_cast<const uint8_t*>(at);
}

// The queue of a swap chain that was made before this loader looked. It tells no one, but holds it: the object in it with the
// functions of a queue. (As DriveHUD finds it.)
ComPtr<ID3D12CommandQueue> queueInside(IDXGISwapChain3* chain) {
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> own;
    D3D12_COMMAND_QUEUE_DESC desc{};
    if (FAILED(chain->GetDevice(IID_PPV_ARGS(&device))) || FAILED(device->CreateCommandQueue(&desc, IID_PPV_ARGS(&own)))) return nullptr;
    void* table = *reinterpret_cast<void**>(own.Get());
    auto from = reinterpret_cast<void**>(chain);
    size_t count = std::min<size_t>(readable(chain), 0x400) / sizeof(void*);
    for (size_t i = 0; i < count; i++) {
        void* object = from[i];
        if (!object || reinterpret_cast<uintptr_t>(object) % sizeof(void*) || readable(object) < sizeof(void*) || *static_cast<void**>(object) != table) continue;
        ComPtr<ID3D12CommandQueue> queue = static_cast<ID3D12CommandQueue*>(object);
        ComPtr<ID3D12Device> its;
        if (SUCCEEDED(queue->GetDevice(IID_PPV_ARGS(&its))) && its == device) return queue;
    }
    return nullptr;
}

bool makePipeline(Chain& c, DXGI_FORMAT format) {
    static ComPtr<ID3DBlob> vs, ps;
    if (!ps) {
        ComPtr<ID3DBlob> errors;
        if (FAILED(D3DCompile(kShader, sizeof kShader - 1, nullptr, nullptr, nullptr, "vs", "vs_5_0", 0, 0, &vs, &errors)) ||
            FAILED(D3DCompile(kShader, sizeof kShader - 1, nullptr, nullptr, nullptr, "ps", "ps_5_0", 0, 0, &ps, &errors))) {
            vcsLog(L"overlay: its shader wasn't made: %S", errors ? static_cast<const char*>(errors->GetBufferPointer()) : "");
            return false;
        }
    }
    if (!c.root) {
        D3D12_ROOT_PARAMETER p[2]{};
        p[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS;
        p[0].Constants.Num32BitValues = 5;
        p[0].ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        p[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV;
        p[1].ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        D3D12_ROOT_SIGNATURE_DESC desc{2, p, 0, nullptr, D3D12_ROOT_SIGNATURE_FLAG_NONE};
        ComPtr<ID3DBlob> blob, errors;
        if (FAILED(D3D12SerializeRootSignature(&desc, D3D_ROOT_SIGNATURE_VERSION_1, &blob, &errors)) ||
            FAILED(c.device->CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(), IID_PPV_ARGS(&c.root))))
            return false;
    }
    D3D12_GRAPHICS_PIPELINE_STATE_DESC d{};
    d.pRootSignature = c.root.Get();
    d.VS = {vs->GetBufferPointer(), vs->GetBufferSize()};
    d.PS = {ps->GetBufferPointer(), ps->GetBufferSize()};
    auto& blend = d.BlendState.RenderTarget[0];
    blend.BlendEnable = TRUE;
    blend.SrcBlend = blend.SrcBlendAlpha = D3D12_BLEND_ONE;
    blend.DestBlend = blend.DestBlendAlpha = D3D12_BLEND_INV_SRC_ALPHA;
    blend.BlendOp = blend.BlendOpAlpha = D3D12_BLEND_OP_ADD;
    blend.RenderTargetWriteMask = D3D12_COLOR_WRITE_ENABLE_ALL;
    d.SampleMask = UINT_MAX;
    d.RasterizerState.FillMode = D3D12_FILL_MODE_SOLID;
    d.RasterizerState.CullMode = D3D12_CULL_MODE_NONE;
    d.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
    d.NumRenderTargets = 1;
    d.RTVFormats[0] = format;
    d.SampleDesc.Count = 1;
    c.pipeline.Reset();
    c.format = format;
    return SUCCEEDED(c.device->CreateGraphicsPipelineState(&d, IID_PPV_ARGS(&c.pipeline)));
}

Chain* attach(IDXGISwapChain3* chain, UINT buffers) {
    for (auto& c : g_chains)
        if (c->at == chain) return c.get();
    if (g_refused == chain) return nullptr;
    g_refused = chain;  // until everything is there
    auto c = std::make_unique<Chain>();
    c->at = chain;
    bool early = true;
    for (auto& q : g_queues)
        if (q.first == chain) c->queue = q.second, early = false;
    if (!c->queue) c->queue = queueInside(chain);
    if (!c->queue) {
        vcsLog(L"overlay: a swap chain without a known queue: not drawn on");
        return nullptr;
    }
    if (c->queue->GetDesc().Type != D3D12_COMMAND_LIST_TYPE_DIRECT || FAILED(c->queue->GetDevice(IID_PPV_ARGS(&c->device)))) return nullptr;
    for (UINT i = 0; i < std::max(buffers, 1u); i++) {
        ComPtr<ID3D12CommandAllocator> a;
        if (FAILED(c->device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&a)))) return nullptr;
        c->allocators.push_back(a);
    }
    c->sent.assign(c->allocators.size(), 0);
    D3D12_DESCRIPTOR_HEAP_DESC heap{D3D12_DESCRIPTOR_HEAP_TYPE_RTV, 1, D3D12_DESCRIPTOR_HEAP_FLAG_NONE, 0};
    if (FAILED(c->device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, c->allocators[0].Get(), nullptr, IID_PPV_ARGS(&c->list))) ||
        FAILED(c->list->Close()) || FAILED(c->device->CreateDescriptorHeap(&heap, IID_PPV_ARGS(&c->views))) ||
        FAILED(c->device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&c->fence))))
        return nullptr;
    c->event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (!c->event) return nullptr;
    vcsLog(L"overlay: draws on the game's swap chain (%u buffers%s)", buffers, early ? L", made before" : L"");
    g_refused = nullptr;
    if (g_chains.size() >= 3) g_chains.erase(g_chains.begin());
    g_chains.push_back(std::move(c));
    return g_chains.back().get();
}

// 0: as it is, 1: scRGB, 2: HDR10
UINT colours(IDXGISwapChain3* chain, DXGI_FORMAT format) {
    if (format == DXGI_FORMAT_R16G16B16A16_FLOAT) return 1;
    if (format != DXGI_FORMAT_R10G10B10A2_UNORM) return 0;
    for (auto& s : g_spaces)
        if (s.first == chain) return s.second == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 ? 2 : 0;
    // set before this loader looked: that of the screen
    ComPtr<IDXGIOutput> output;
    ComPtr<IDXGIOutput6> six;
    DXGI_OUTPUT_DESC1 d{};
    if (FAILED(chain->GetContainingOutput(&output)) || FAILED(output.As(&six)) || FAILED(six->GetDesc1(&d))) return 0;
    UINT mode = d.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 ? 2 : 0;
    g_spaces.emplace_back(chain, mode ? DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 : DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709);
    return mode;
}

// Before a picture is shown. With the menu closed and the size known there is nothing to do.
void onPresent(IDXGISwapChain* shown, UINT flags) {
    if (flags & DXGI_PRESENT_TEST) return;
    g_presentAt.store(GetTickCount64(), std::memory_order_relaxed);
    if (!g_shown.load(std::memory_order_acquire) && g_outHeight.load(std::memory_order_relaxed)) return;
    std::lock_guard<std::mutex> lock(g_chainLock);
    if (g_refused == shown) return;
    ComPtr<IDXGISwapChain3> chain;
    DXGI_SWAP_CHAIN_DESC1 desc{};
    if (FAILED(shown->QueryInterface(IID_PPV_ARGS(&chain))) || FAILED(chain->GetDesc1(&desc))) return;
    Chain* c = attach(chain.Get(), desc.BufferCount);
    if (!c) return;
    if (!g_outHeight.load()) {
        HWND window = nullptr;
        chain->GetHwnd(&window);
        g_window = window;
        {
            std::lock_guard<std::mutex> one(g_deviceLock);
            g_device = c->device;
        }
        g_outWidth = desc.Width;
        g_outHeight = desc.Height;
    }
    std::shared_ptr<Picture> picture;
    if (g_shown) {
        std::lock_guard<std::mutex> one(g_pictureLock);
        picture = g_picture;
    }
    if (!picture || picture->left >= desc.Width || picture->top >= desc.Height) return;
    ComPtr<ID3D12Device> its;
    if (FAILED(picture->buffer->GetDevice(IID_PPV_ARGS(&its))) || its != c->device) return;
    if (c->format != desc.Format && !makePipeline(*c, desc.Format)) {
        vcsLog(L"overlay: pictures of format %d can't be drawn on", desc.Format);
        g_refused = c->at;
        return;
    }
    if (!c->pipeline) return;
    if (c->room != picture->room) {
        if (!c->wait(c->last, 1000)) return;  // the old one may still be read
        D3D12_HEAP_PROPERTIES heap{D3D12_HEAP_TYPE_DEFAULT};
        D3D12_RESOURCE_DESC d = picture->buffer->GetDesc();
        c->local.Reset();
        c->room = 0;
        c->number = 0;
        if (FAILED(c->device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&c->local)))) return;
        c->room = picture->room;
    }
    UINT index = chain->GetCurrentBackBufferIndex();
    size_t turn = index % c->allocators.size();
    ComPtr<ID3D12Resource> back;
    if (FAILED(chain->GetBuffer(index, IID_PPV_ARGS(&back))) || !c->wait(c->sent[turn], 100)) return;
    UINT64 done = c->fence->GetCompletedValue();
    c->held.erase(std::remove_if(c->held.begin(), c->held.end(), [&](auto& h) { return h.first <= done; }), c->held.end());
    auto allocator = c->allocators[turn].Get();
    if (FAILED(allocator->Reset()) || FAILED(c->list->Reset(allocator, c->pipeline.Get()))) return;
    auto list = c->list.Get();
    D3D12_CPU_DESCRIPTOR_HANDLE view = c->views->GetCPUDescriptorHandleForHeapStart();
    c->device->CreateRenderTargetView(back.Get(), nullptr, view);
    D3D12_RESOURCE_BARRIER b{};
    if (c->number != picture->number) {
        // (a buffer is COMMON again after each list, and becomes what it is used as)
        list->CopyBufferRegion(c->local.Get(), 0, picture->buffer.Get(), 0, picture->room);
        b.Transition = {c->local.Get(), D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE};
        list->ResourceBarrier(1, &b);
        c->number = picture->number;
    }
    b.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    b.Transition = {back.Get(), D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET};
    list->ResourceBarrier(1, &b);
    D3D12_VIEWPORT port{0, 0, static_cast<float>(desc.Width), static_cast<float>(desc.Height), 0, 1};
    D3D12_RECT box{static_cast<LONG>(picture->left), static_cast<LONG>(picture->top), static_cast<LONG>(std::min(desc.Width, picture->left + picture->width)),
                   static_cast<LONG>(std::min(desc.Height, picture->top + picture->height))};
    UINT constants[5] = {picture->left, picture->top, picture->width, picture->height, colours(chain.Get(), desc.Format)};
    list->SetGraphicsRootSignature(c->root.Get());
    list->SetGraphicsRoot32BitConstants(0, 5, constants, 0);
    list->SetGraphicsRootShaderResourceView(1, c->local->GetGPUVirtualAddress());
    list->RSSetViewports(1, &port);
    list->RSSetScissorRects(1, &box);
    list->OMSetRenderTargets(1, &view, FALSE, nullptr);
    list->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    list->DrawInstanced(3, 1, 0, 0);
    std::swap(b.Transition.StateBefore, b.Transition.StateAfter);
    list->ResourceBarrier(1, &b);
    if (FAILED(list->Close())) return;
    ID3D12CommandList* lists[] = {list};
    c->queue->ExecuteCommandLists(1, lists);
    c->queue->Signal(c->fence.Get(), ++c->last);
    c->sent[turn] = c->last;
    c->held.emplace_back(c->last, picture);
}

// ---- DXGI's functions ----

thread_local int t_depth = 0;  // Present1 may call Present inside DXGI
struct Depth {
    Depth() { t_depth++; }
    ~Depth() { t_depth--; }
};

HRESULT(STDMETHODCALLTYPE* g_present)(IDXGISwapChain*, UINT, UINT);
HRESULT(STDMETHODCALLTYPE* g_present1)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
HRESULT(STDMETHODCALLTYPE* g_resize)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
HRESULT(STDMETHODCALLTYPE* g_resize1)(IDXGISwapChain3*, UINT, UINT, UINT, DXGI_FORMAT, UINT, const UINT*, IUnknown* const*);
HRESULT(STDMETHODCALLTYPE* g_space)(IDXGISwapChain3*, DXGI_COLOR_SPACE_TYPE);
HRESULT(STDMETHODCALLTYPE* g_make)(IDXGIFactory*, IUnknown*, DXGI_SWAP_CHAIN_DESC*, IDXGISwapChain**);
HRESULT(STDMETHODCALLTYPE* g_makeHwnd)(IDXGIFactory2*, IUnknown*, HWND, const DXGI_SWAP_CHAIN_DESC1*, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC*, IDXGIOutput*, IDXGISwapChain1**);

HRESULT STDMETHODCALLTYPE hkPresent(IDXGISwapChain* c, UINT interval, UINT flags) {
    if (!t_depth) onPresent(c, flags);
    Depth inside;
    return g_present(c, interval, flags);
}
HRESULT STDMETHODCALLTYPE hkPresent1(IDXGISwapChain1* c, UINT interval, UINT flags, const DXGI_PRESENT_PARAMETERS* p) {
    if (!t_depth) onPresent(c, flags);
    Depth inside;
    return g_present1(c, interval, flags, p);
}
HRESULT STDMETHODCALLTYPE hkResize(IDXGISwapChain* c, UINT n, UINT w, UINT h, DXGI_FORMAT f, UINT flags) {
    {
        std::lock_guard<std::mutex> lock(g_chainLock);
        forget(c);
    }
    return g_resize(c, n, w, h, f, flags);
}
HRESULT STDMETHODCALLTYPE hkResize1(IDXGISwapChain3* c, UINT n, UINT w, UINT h, DXGI_FORMAT f, UINT flags, const UINT* masks, IUnknown* const* queues) {
    {
        std::lock_guard<std::mutex> lock(g_chainLock);
        forget(c);
    }
    return g_resize1(c, n, w, h, f, flags, masks, queues);
}
HRESULT STDMETHODCALLTYPE hkSpace(IDXGISwapChain3* c, DXGI_COLOR_SPACE_TYPE space) {
    HRESULT r = g_space(c, space);
    if (SUCCEEDED(r)) {
        std::lock_guard<std::mutex> lock(g_chainLock);
        g_spaces.erase(std::remove_if(g_spaces.begin(), g_spaces.end(), [&](auto& s) { return s.first == c; }), g_spaces.end());
        g_spaces.emplace_back(c, space);
    }
    return r;
}
void made(IUnknown* with, IDXGISwapChain* chain) {
    ComPtr<ID3D12CommandQueue> queue;
    if (!with || !chain) return;
    std::lock_guard<std::mutex> lock(g_chainLock);
    // it may lie where an old one did
    forget(chain);
    auto its = [&](auto& p) { return p.first == chain; };
    g_queues.erase(std::remove_if(g_queues.begin(), g_queues.end(), its), g_queues.end());
    g_spaces.erase(std::remove_if(g_spaces.begin(), g_spaces.end(), its), g_spaces.end());
    if (FAILED(with->QueryInterface(IID_PPV_ARGS(&queue)))) return;
    if (g_queues.size() >= 4) g_queues.erase(g_queues.begin());
    g_queues.emplace_back(chain, queue);
}
HRESULT STDMETHODCALLTYPE hkMake(IDXGIFactory* f, IUnknown* with, DXGI_SWAP_CHAIN_DESC* d, IDXGISwapChain** out) {
    HRESULT r = g_make(f, with, d, out);
    if (SUCCEEDED(r) && out) made(with, *out);
    return r;
}
HRESULT STDMETHODCALLTYPE hkMakeHwnd(IDXGIFactory2* f, IUnknown* with, HWND w, const DXGI_SWAP_CHAIN_DESC1* d, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* full, IDXGIOutput* o, IDXGISwapChain1** out) {
    HRESULT r = g_makeHwnd(f, with, w, d, full, o, out);
    if (SUCCEEDED(r) && out) made(with, *out);
    return r;
}

// Finds DXGI's functions on a swap chain of our own, made for a moment without the graphics card.
bool hookScreen() {
    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.lpszClassName = L"VicsOverlayProbe";
    RegisterClassW(&wc);
    HWND window = CreateWindowExW(WS_EX_TOOLWINDOW, wc.lpszClassName, L"", WS_POPUP, 0, 0, 8, 8, nullptr, nullptr, nullptr, nullptr);
    if (!window) return false;
    DXGI_SWAP_CHAIN_DESC d{};
    d.BufferDesc.Width = d.BufferDesc.Height = 8;
    d.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    d.SampleDesc.Count = 1;
    d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    d.BufferCount = 2;
    d.OutputWindow = window;
    d.Windowed = TRUE;
    d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    void* at[7] = {};
    {
        ComPtr<IDXGISwapChain> chain;
        ComPtr<ID3D11Device> device;
        ComPtr<ID3D11DeviceContext> context;
        ComPtr<IDXGISwapChain3> three;
        ComPtr<IDXGIFactory2> factory;
        HRESULT r = E_FAIL;
        for (auto kind : {D3D_DRIVER_TYPE_WARP, D3D_DRIVER_TYPE_HARDWARE}) {
            r = D3D11CreateDeviceAndSwapChain(nullptr, kind, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &d, &chain, &device, nullptr, &context);
            if (SUCCEEDED(r) && chain) break;
        }
        if (chain && SUCCEEDED(chain.As(&three)) && SUCCEEDED(chain->GetParent(IID_PPV_ARGS(&factory)))) {
            void** c = *reinterpret_cast<void***>(three.Get());
            void** f = *reinterpret_cast<void***>(factory.Get());
            void* found[7] = {c[8], c[22], c[13], c[39], c[38], f[10], f[15]};
            memcpy(at, found, sizeof at);
        } else {
            vcsLog(L"overlay: no swap chain to look at (0x%08lX)", r);
        }
    }
    DestroyWindow(window);
    if (!at[0]) return false;
    // the ones that tell of a swap chain first, those that draw last
    vcsHook(at[5], reinterpret_cast<void*>(&hkMake), reinterpret_cast<void**>(&g_make), L"overlay: CreateSwapChain");
    vcsHook(at[6], reinterpret_cast<void*>(&hkMakeHwnd), reinterpret_cast<void**>(&g_makeHwnd), L"overlay: CreateSwapChainForHwnd");
    vcsHook(at[4], reinterpret_cast<void*>(&hkSpace), reinterpret_cast<void**>(&g_space), L"overlay: SetColorSpace1");
    // without these a resize would find a list of ours on the old buffers
    return vcsHook(at[2], reinterpret_cast<void*>(&hkResize), reinterpret_cast<void**>(&g_resize), L"overlay: ResizeBuffers") &&
           vcsHook(at[3], reinterpret_cast<void*>(&hkResize1), reinterpret_cast<void**>(&g_resize1), L"overlay: ResizeBuffers1") &&
           vcsHook(at[1], reinterpret_cast<void*>(&hkPresent1), reinterpret_cast<void**>(&g_present1), L"overlay: Present1") &&
           vcsHook(at[0], reinterpret_cast<void*>(&hkPresent), reinterpret_cast<void**>(&g_present), L"overlay: Present");
}

// ---- what the game doesn't get ----

std::atomic<uint64_t> g_kept[4];
std::atomic<uint16_t> g_padKept{0};
constexpr int kEverything = 0;  // no key has this number: the mouse, the sticks and the triggers, while the menu is open

bool kept(int vk) {
    vk &= 0xFF;
    return g_kept[vk / 64].load(std::memory_order_relaxed) >> (vk % 64) & 1;
}

SHORT(WINAPI* g_asyncKey)(int);
SHORT(WINAPI* g_keyState)(int);
BOOL(WINAPI* g_keyboard)(PBYTE);
UINT(WINAPI* g_raw)(HRAWINPUT, UINT, LPVOID, PUINT, UINT);
UINT(WINAPI* g_rawMany)(PRAWINPUT, PUINT, UINT);
DWORD(WINAPI* g_xinput)(DWORD, XINPUT_STATE*);

SHORT WINAPI hkAsyncKey(int vk) { return kept(vk) ? 0 : g_asyncKey(vk); }
SHORT WINAPI hkKeyState(int vk) { return kept(vk) ? 0 : g_keyState(vk); }
BOOL WINAPI hkKeyboard(PBYTE keys) {
    BOOL r = g_keyboard(keys);
    for (int vk = 0; r && vk < 256; vk++)
        if (kept(vk)) keys[vk] = 0;
    return r;
}
UINT WINAPI hkRaw(HRAWINPUT h, UINT command, LPVOID data, PUINT size, UINT header) {
    UINT r = g_raw(h, command, data, size, header);
    if (command == RID_INPUT && data && r != UINT_MAX) quietRaw(data, r, kept);
    return r;
}
UINT WINAPI hkRawMany(PRAWINPUT data, PUINT size, UINT header) {
    size_t room = data && size ? *size : 0;
    UINT r = g_rawMany(data, size, header);
    if (!room || r == UINT_MAX) return r;
    auto at = reinterpret_cast<uint8_t*>(data);
    for (UINT i = 0; i < r && room >= sizeof(RAWINPUTHEADER); i++) {
        size_t one = reinterpret_cast<RAWINPUT*>(at)->header.dwSize;
        if (one < sizeof(RAWINPUTHEADER) || one > room) break;
        quietRaw(at, one, kept);
        size_t step = std::min((one + 7) & ~size_t(7), room);
        at += step;
        room -= step;
    }
    return r;
}
DWORD WINAPI hkXInput(DWORD user, XINPUT_STATE* s) {
    DWORD r = g_xinput(user, s);
    if (r == ERROR_SUCCESS && s) {
        WORD buttons = s->Gamepad.wButtons & ~g_padKept.load(std::memory_order_relaxed);
        if (kept(kEverything)) s->Gamepad = {};
        s->Gamepad.wButtons = buttons;
    }
    return r;
}

bool mouseActs(UINT message) {
    switch (message) {
        case WM_MOUSEMOVE: case WM_MOUSEWHEEL: case WM_MOUSEHWHEEL: case WM_LBUTTONDOWN: case WM_RBUTTONDOWN: case WM_MBUTTONDOWN: case WM_XBUTTONDOWN:
        case WM_LBUTTONDBLCLK: case WM_RBUTTONDBLCLK: case WM_MBUTTONDBLCLK: case WM_XBUTTONDBLCLK: return true;
        default: return false;
    }
}

// The message of a key or the mouse becomes nothing before the game's window sees it. That something was let go is always told.
LRESULT CALLBACK onMessage(int code, WPARAM w, LPARAM l) {
    auto m = reinterpret_cast<MSG*>(l);
    if (code == HC_ACTION && m) {
        bool down = m->message == WM_KEYDOWN || m->message == WM_SYSKEYDOWN;
        if ((down && kept(static_cast<int>(m->wParam))) || (kept(kEverything) && mouseActs(m->message))) m->message = WM_NULL;
    }
    return CallNextHookEx(nullptr, code, w, l);
}

// ---- the devices as the game reads them ----
//
// The game asks one GameInput object for its controllers, keys and mouse, whichever launcher answers it and however that one reads the
// device: so here the menu can keep all of them. The functions are those of a reading's table (IGameInputReading).

struct PadState {
    uint32_t buttons;
    float triggers[2], sticks[4];
};
struct KeyState {
    uint32_t scan, code;
    uint8_t vk;
    bool dead;
};
struct MouseState {
    uint32_t buttons;
    int64_t place[2], wheel[2];
};
static_assert(sizeof(PadState) == 28 && sizeof(KeyState) == 12 && sizeof(MouseState) == 40);

using ReadKeys = uint32_t(WINAPI*)(void*, uint32_t, KeyState*);
using ReadMouse = bool(WINAPI*)(void*, MouseState*);
using ReadPad = bool(WINAPI*)(void*, PadState*);
constexpr int kKeysAt = 0x78 / 8, kMouseAt = 0x80 / 8, kPadAt = 0xB0 / 8;

struct Table {
    std::atomic<void**> at{nullptr};
    ReadKeys keys;
    ReadMouse mouse;
    ReadPad pad;
};
Table g_tables[8];
void* const* g_devices = nullptr;  // where the game has its object
std::atomic<uint32_t> g_padHeld{0};
std::atomic<ULONGLONG> g_padHeldAt{0};
std::atomic<unsigned> g_padKeptReads{0}, g_keysKept{0};  // for the log
bool g_atSource = false;  // the game's own code asks us (overlayDevices): the tables are left alone but for the mouse
constexpr uint32_t kPadRB = 0x800, kPadLeft = 0x100;  // as GameInput numbers them: together they open the menu

const Table* tableOf(void* reading) {
    void** at = *static_cast<void***>(reading);
    for (auto& t : g_tables)
        if (t.at.load(std::memory_order_acquire) == at) return &t;
    return nullptr;
}

uint32_t dropKeys(uint32_t n, uint32_t room, KeyState* keys) {
    if (!keys) return n;
    uint32_t left = 0, all = std::min(n, room);
    for (uint32_t i = 0; i < all; i++)
        if (!kept(keys[i].vk)) keys[left++] = keys[i];
    // the game goes on to the number it asked for before, or to an empty one: what is behind must not be the old ones
    for (uint32_t i = left; i < all; i++) keys[i] = {};
    if (left < all) g_keysKept.fetch_add(1, std::memory_order_relaxed);
    return left;
}
uint32_t WINAPI quietKeys(void* reading, uint32_t room, KeyState* keys) {
    const Table* t = tableOf(reading);
    return t ? dropKeys(t->keys(reading, room, keys), room, keys) : 0;
}
bool WINAPI quietMouse(void* reading, MouseState* s) {
    const Table* t = tableOf(reading);
    if (!t || !t->mouse(reading, s)) return false;
    // its places add up from the start: what it did meanwhile is taken off for good, else the camera jumps when the menu closes
    static SRWLOCK lock = SRWLOCK_INIT;
    static int64_t last[4], off[4];
    int64_t* now[4] = {&s->place[0], &s->place[1], &s->wheel[0], &s->wheel[1]};
    AcquireSRWLockExclusive(&lock);
    bool ours = kept(kEverything);
    for (int i = 0; i < 4; i++) {
        if (ours) off[i] += *now[i] - last[i];
        last[i] = *now[i];
        *now[i] -= off[i];
    }
    ReleaseSRWLockExclusive(&lock);
    if (ours) s->buttons = 0;
    return true;
}
void restPad(PadState* s) {
    ULONGLONG now = GetTickCount64();
    if (kept(kEverything)) {
        if (s->buttons) g_padKeptReads.fetch_add(1, std::memory_order_relaxed);
        g_padHeld.fetch_or(s->buttons, std::memory_order_relaxed);
        g_padHeldAt.store(now, std::memory_order_relaxed);
        *s = {};
        return;
    }
    // the two that open it are the menu's from the first moment
    if ((s->buttons & (kPadRB | kPadLeft)) == (kPadRB | kPadLeft)) {
        g_padHeld.fetch_or(kPadRB | kPadLeft, std::memory_order_relaxed);
        g_padHeldAt.store(now, std::memory_order_relaxed);
    }
    // One that closed the menu stays the menu's until it is let go. Several controllers are read in turn, often the same one twice, so
    // that one of them doesn't have it says nothing.
    if (uint32_t held = g_padHeld.load(std::memory_order_relaxed)) {
        if (s->buttons & held) g_padHeldAt.store(now, std::memory_order_relaxed);
        else if (now > g_padHeldAt.load(std::memory_order_relaxed) + 60) g_padHeld.store(0, std::memory_order_relaxed);
        s->buttons &= ~held;
    }
}
bool WINAPI quietPad(void* reading, PadState* s) {
    const Table* t = tableOf(reading);
    if (!t || !t->pad(reading, s)) return false;
    restPad(s);
    return true;
}

// What the game's code calls in place of the reading's functions, whatever launcher made the reading.
bool WINAPI askPad(void* reading, PadState* s) {
    if (!reinterpret_cast<ReadPad>((*static_cast<void***>(reading))[kPadAt])(reading, s)) return false;
    restPad(s);
    return true;
}
uint32_t WINAPI askKeys(void* reading, uint32_t room, KeyState* keys) {
    return dropKeys(reinterpret_cast<ReadKeys>((*static_cast<void***>(reading))[kKeysAt])(reading, room, keys), room, keys);
}

// The places in the game's code that read a controller's state or the keys. No game code runs yet.
struct Site {
    size_t at;
    std::vector<uint8_t> was, now;
    size_t call;  // where in `now` the call's distance is
    void* to;
    DWORD old = 0;
};
uint8_t* roomNear(uint8_t* base) {
    SYSTEM_INFO info;
    GetSystemInfo(&info);
    size_t step = info.dwAllocationGranularity;
    for (size_t away = step; away < 0x60000000; away += step) {
        if (reinterpret_cast<size_t>(base) <= away) break;
        auto at = reinterpret_cast<uint8_t*>((reinterpret_cast<size_t>(base) - away) / step * step);
        MEMORY_BASIC_INFORMATION there{};
        if (!VirtualQuery(at, &there, sizeof there)) break;
        if (there.State == MEM_FREE)
            if (void* p = VirtualAlloc(at, 4096, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE)) return static_cast<uint8_t*>(p);
    }
    return nullptr;
}
bool askAtSource(uint8_t* base) {
    // call [rax+B0h]; test al, al
    const std::vector<uint8_t> pad{0xFF, 0x90, 0xB0, 0, 0, 0, 0x84, 0xC0}, padNow{0xE8, 0, 0, 0, 0, 0x90, 0x84, 0xC0};
    // mov rax, [rdi]; mov rcx, rdi; mov edx, ebx; call [rax+78h]; test eax, eax
    const std::vector<uint8_t> keys{0x48, 0x8B, 0x07, 0x48, 0x89, 0xF9, 0x89, 0xDA, 0xFF, 0x50, 0x78, 0x85, 0xC0};
    const std::vector<uint8_t> keysNow{0x48, 0x89, 0xF9, 0x89, 0xDA, 0xE8, 0, 0, 0, 0, 0x90, 0x85, 0xC0};
    Site sites[] = {{0x7A4255, pad, padNow, 1, reinterpret_cast<void*>(&askPad)},    // each frame: all controllers into one
                    {0x6AEDA4, pad, padNow, 1, reinterpret_cast<void*>(&askPad)},    // which controller is the player's
                    {0x6AEE59, pad, padNow, 1, reinterpret_cast<void*>(&askPad)},    // the reading before that
                    {0x43A1DCD, keys, keysNow, 6, reinterpret_cast<void*>(&askKeys)}};  // each frame: the keyboard
    for (auto& s : sites) {
        MEMORY_BASIC_INFORMATION there{};
        if (!VirtualQuery(base + s.at, &there, sizeof there) || there.State != MEM_COMMIT || (there.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return false;
        if (memcmp(base + s.at, s.was.data(), s.was.size()) != 0) return false;
    }
    uint8_t* near_ = roomNear(base);
    if (!near_) return false;
    DWORD before = 0, unused = 0;
    uint8_t* stub = near_;
    for (auto& s : sites) {
        // jmp [rip+0]; the function
        static const uint8_t jump[] = {0xFF, 0x25, 0, 0, 0, 0};
        memcpy(stub, jump, 6);
        memcpy(stub + 6, &s.to, 8);
        int32_t far_ = static_cast<int32_t>(stub - (base + s.at + s.call + 4));
        memcpy(&s.now[s.call], &far_, 4);
        stub += 16;
    }
    if (!VirtualProtect(near_, 4096, PAGE_EXECUTE_READ, &before)) return false;
    // all or none
    for (auto& s : sites)
        if (!VirtualProtect(base + s.at, s.was.size(), PAGE_EXECUTE_READWRITE, &s.old)) {
            for (auto* o = sites; o != &s; o++) VirtualProtect(base + o->at, o->was.size(), o->old, &unused);
            return false;
        }
    for (auto& s : sites) memcpy(base + s.at, s.now.data(), s.now.size());
    for (size_t i = std::size(sites); i-- > 0;) VirtualProtect(base + sites[i].at, sites[i].was.size(), sites[i].old, &unused);
    FlushInstructionCache(GetCurrentProcess(), nullptr, 0);
    return true;
}

bool quietTable(void* reading) {
    void** at = *static_cast<void***>(reading);
    if (tableOf(reading)) return true;
    for (auto& t : g_tables) {
        if (t.at.load()) continue;
        DWORD before = 0, unused = 0;
        if (!VirtualProtect(at, (kPadAt + 1) * sizeof(void*), PAGE_READWRITE, &before)) return false;
        t.keys = reinterpret_cast<ReadKeys>(at[kKeysAt]);
        t.mouse = reinterpret_cast<ReadMouse>(at[kMouseAt]);
        t.pad = reinterpret_cast<ReadPad>(at[kPadAt]);
        t.at.store(at, std::memory_order_release);
        if (!g_atSource) InterlockedExchangePointer(&at[kKeysAt], reinterpret_cast<void*>(&quietKeys));
        InterlockedExchangePointer(&at[kMouseAt], reinterpret_cast<void*>(&quietMouse));
        if (!g_atSource) InterlockedExchangePointer(&at[kPadAt], reinterpret_cast<void*>(&quietPad));
        VirtualProtect(at, (kPadAt + 1) * sizeof(void*), before, &unused);
        vcsLog(L"overlay: the game's devices pass by the menu (table %p)", at);
        return true;
    }
    return false;
}

// While the game starts: each hook halts every thread for a moment. Until the menu opens they only pass everything on.
void hookInput() {
    HMODULE user = GetModuleHandleW(L"user32.dll");
    auto put = [&](const char* name, void* detour, auto* original, const wchar_t* what) {
        if (auto f = GetProcAddress(user, name)) vcsHook(reinterpret_cast<void*>(f), detour, reinterpret_cast<void**>(original), what);
    };
    put("GetAsyncKeyState", reinterpret_cast<void*>(&hkAsyncKey), &g_asyncKey, L"overlay: GetAsyncKeyState");
    put("GetKeyState", reinterpret_cast<void*>(&hkKeyState), &g_keyState, L"overlay: GetKeyState");
    put("GetKeyboardState", reinterpret_cast<void*>(&hkKeyboard), &g_keyboard, L"overlay: GetKeyboardState");
    put("GetRawInputData", reinterpret_cast<void*>(&hkRaw), &g_raw, L"overlay: GetRawInputData");
    put("GetRawInputBuffer", reinterpret_cast<void*>(&hkRawMany), &g_rawMany, L"overlay: GetRawInputBuffer");
    if (HMODULE x = LoadLibraryW(L"xinput1_4.dll"))
        if (auto f = GetProcAddress(x, "XInputGetState")) vcsHook(reinterpret_cast<void*>(f), reinterpret_cast<void*>(&hkXInput), reinterpret_cast<void**>(&g_xinput), L"overlay: XInputGetState");
}

bool keyDown(int vk) { return ((g_asyncKey ? g_asyncKey(vk) : GetAsyncKeyState(vk)) & 0x8000) != 0; }

// ---- controllers ----

constexpr int kPads = 4;
std::atomic<uint16_t> g_playStation[kPads];  // held on each PlayStation controller
std::atomic<bool> g_padThere[kPads];

struct Reader {
    HANDLE device;
    uint16_t product;
    USHORT size;
    int slot;
};

DWORD WINAPI readPad(void* given) {
    std::unique_ptr<Reader> r(static_cast<Reader*>(given));
    std::vector<uint8_t> report(r->size);
    OVERLAPPED o{};
    o.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    while (o.hEvent) {
        DWORD got = 0;
        ResetEvent(o.hEvent);
        if (!ReadFile(r->device, report.data(), r->size, nullptr, &o) && GetLastError() != ERROR_IO_PENDING) break;
        if (!GetOverlappedResult(r->device, &o, &got, TRUE)) break;  // it was turned off
        uint16_t buttons = 0;
        if (got && playStationButtons(r->product, report.data(), r->size, &buttons)) g_playStation[r->slot] = buttons;
    }
    if (o.hEvent) CloseHandle(o.hEvent);
    CloseHandle(r->device);
    g_playStation[r->slot] = 0;
    g_padThere[r->slot] = false;
    return 0;
}

// Looks for PlayStation controllers, which XInput doesn't list, every few seconds.
DWORD WINAPI findPads(void*) {
    GUID hid;
    HidD_GetHidGuid(&hid);
    std::wstring paths[kPads];
    for (;; Sleep(3000)) {
        ULONG length = 0;
        if (CM_Get_Device_Interface_List_SizeW(&length, &hid, nullptr, CM_GET_DEVICE_INTERFACE_LIST_PRESENT) != CR_SUCCESS || length < 2) continue;
        std::vector<wchar_t> all(length);
        if (CM_Get_Device_Interface_ListW(&hid, nullptr, all.data(), length, CM_GET_DEVICE_INTERFACE_LIST_PRESENT) != CR_SUCCESS) continue;
        for (const wchar_t* path = all.data(); *path; path += wcslen(path) + 1) {
            std::wstring name = path;
            for (auto& c : name) c = static_cast<wchar_t>(towlower(c));
            if (name.find(L"054c") == std::wstring::npos) continue;  // Sony
            int free = -1;
            bool known = false;
            for (int i = 0; i < kPads; i++) {
                if (!g_padThere[i]) free = i;
                else if (paths[i] == name) known = true;
            }
            if (known || free < 0) continue;
            HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
            if (h == INVALID_HANDLE_VALUE) continue;
            HIDD_ATTRIBUTES a{sizeof a};
            PHIDP_PREPARSED_DATA data = nullptr;
            HIDP_CAPS caps{};
            bool ok = HidD_GetAttributes(h, &a) && a.VendorID == 0x054C && HidD_GetPreparsedData(h, &data) && HidP_GetCaps(data, &caps) == HIDP_STATUS_SUCCESS &&
                      caps.UsagePage == 1 && (caps.Usage == 4 || caps.Usage == 5) && caps.InputReportByteLength >= 10;
            if (data) HidD_FreePreparsedData(data);
            if (!ok) {
                CloseHandle(h);
                continue;
            }
            vcsLog(L"overlay: PlayStation controller %04X, reports of %u bytes", a.ProductID, caps.InputReportByteLength);
            paths[free] = name;
            g_padThere[free] = true;
            HANDLE t = CreateThread(nullptr, 0, readPad, new Reader{h, a.ProductID, caps.InputReportByteLength, free}, 0, nullptr);
            if (t) CloseHandle(t);
        }
    }
}

// Every controller's buttons together.
uint16_t padDown() {
    static ULONGLONG again[kPads] = {};  // asking for one that isn't there takes Windows long
    uint16_t all = 0;
    ULONGLONG now = GetTickCount64();
    for (DWORD i = 0; i < kPads; i++) {
        all |= g_playStation[i].load(std::memory_order_relaxed);
        if (now < again[i]) continue;
        XINPUT_STATE s{};
        if ((g_xinput ? g_xinput(i, &s) : XInputGetState(i, &s)) == ERROR_SUCCESS) all |= s.Gamepad.wButtons;
        else again[i] = now + 2000 + i * 100;
    }
    return all;
}

// ---- painting ----

struct Line {
    char kind = 'a';
    std::wstring label, detail;
};
struct View {
    std::wstring title, search, description, notice, car;
    std::vector<std::wstring> tabs;
    size_t tab = 0;
    bool searches = false, inside = false;  // inside: a page below its category
    int position = 0, count = 0, lit = 0;  // lit: 1 and up, 0 none
    std::vector<Line> rows;
};

std::wstring wide(const std::string& s) {
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
    std::wstring w(n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), w.data(), n);
    return w;
}

std::vector<std::string> split(const std::string& s, char by) {
    std::vector<std::string> parts;
    for (size_t at = 0;;) {
        size_t end = s.find(by, at);
        parts.push_back(s.substr(at, end == std::string::npos ? end : end - at));
        if (end == std::string::npos) return parts;
        at = end + 1;
    }
}

bool readView(View* v) {
    static std::vector<char> room(64 << 10);
    size_t n = g_ui.view(room.data(), room.size());
    if (!n) return false;
    auto lines = split(std::string(room.data(), n), '\n');
    auto head = split(lines[0], '\t');
    if (head.size() < 12) return false;
    *v = View();
    v->title = wide(head[0]);
    v->searches = head[1] == "1";
    v->search = wide(head[2]);
    v->position = atoi(head[3].c_str());
    v->count = atoi(head[4].c_str());
    v->lit = atoi(head[5].c_str());
    v->description = wide(head[6]);
    v->notice = wide(head[7]);
    v->tab = static_cast<size_t>(atoi(head[8].c_str()));
    for (auto& t : split(head[9], '|')) v->tabs.push_back(wide(t));
    v->car = wide(head[10]);
    v->inside = head[11] == "1";
    for (size_t i = 1; i < lines.size(); i++) {
        auto p = split(lines[i], '\t');
        if (p.size() == 3 && p[0].size() == 1) v->rows.push_back({p[0][0], wide(p[1]), wide(p[2])});
    }
    return true;
}

// The sheet at a height of 1080, after Suspect's F10 one: a head, the categories as tabs, their rows, what the row is about, and the keys.
// It is as high as what is in it; kHeight is the most.
constexpr float kWidth = 440, kPad = 24, kHead = 68, kTabs = 34, kTop = kHead + kTabs + 12, kRow = 34, kSearch = 42, kAbout = 62, kFoot = 40;
constexpr size_t kRows = 10;
constexpr float kHeight = kTop + kSearch + kRow * kRows + 10 + kAbout + 10 + kFoot;
constexpr float kMargin = 24;

class Painter {
    ComPtr<ID2D1Factory> d2d_;
    ComPtr<IDWriteFactory> write_;
    ComPtr<IWICImagingFactory> wic_;
    ComPtr<IWICBitmap> bitmap_;
    ComPtr<ID2D1RenderTarget> target_;
    ComPtr<ID2D1SolidColorBrush> brush_;
    ComPtr<IDWriteTextFormat> title_, name_, text_, small_, tabs_, over_, about_, signs_;
    std::vector<std::shared_ptr<Picture>> pool_;
    UINT width_ = 0, height_ = 0;
    UINT64 paintings_ = 0;

    ID2D1Brush* colour(UINT rgb, float a = 1) {
        brush_->SetColor(D2D1::ColorF(rgb, a));
        return brush_.Get();
    }
    void box(float x, float y, float w, float h, float r, ID2D1Brush* with) {
        target_->FillRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(x, y, x + w, y + h), r, r), with);
    }
    void put(const std::wstring& s, IDWriteTextFormat* f, float x, float y, float w, float h, ID2D1Brush* with, bool right = false, bool centred = false) {
        f->SetTextAlignment(centred ? DWRITE_TEXT_ALIGNMENT_CENTER : right ? DWRITE_TEXT_ALIGNMENT_TRAILING : DWRITE_TEXT_ALIGNMENT_LEADING);
        target_->DrawText(s.c_str(), static_cast<UINT32>(s.size()), f, D2D1::RectF(x, y, x + w, y + h), with, D2D1_DRAW_TEXT_OPTIONS_CLIP);
    }
    bool size(UINT w, UINT h, float scale) {
        if (w == width_ && h == height_ && target_) return true;
        target_.Reset();
        brush_.Reset();
        auto props = D2D1::RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_SOFTWARE, D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED), 96 * scale, 96 * scale);
        if (FAILED(wic_->CreateBitmap(w, h, GUID_WICPixelFormat32bppPBGRA, WICBitmapCacheOnLoad, &bitmap_)) ||
            FAILED(d2d_->CreateWicBitmapRenderTarget(bitmap_.Get(), props, &target_)) || FAILED(target_->CreateSolidColorBrush(D2D1::ColorF(0), &brush_)))
            return false;
        target_->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        width_ = w;
        height_ = h;
        return true;
    }

public:
    bool start() {
        if (FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic_))) ||
            FAILED(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, d2d_.GetAddressOf())) ||
            FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory), reinterpret_cast<IUnknown**>(write_.GetAddressOf()))))
            return false;
        auto font = [&](float size, DWRITE_FONT_WEIGHT weight, ComPtr<IDWriteTextFormat>& f, const wchar_t* face = L"Segoe UI") {
            if (FAILED(write_->CreateTextFormat(face, nullptr, weight, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, size, L"en-us", &f))) return false;
            f->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
            f->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
            DWRITE_TRIMMING trim{DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0};
            ComPtr<IDWriteInlineObject> dots;
            write_->CreateEllipsisTrimmingSign(f.Get(), &dots);
            f->SetTrimming(&trim, dots.Get());
            return true;
        };
        const auto thin = DWRITE_FONT_WEIGHT_NORMAL, half = DWRITE_FONT_WEIGHT_SEMI_BOLD;
        if (!font(20, half, title_) || !font(14, half, name_) || !font(14, thin, text_) || !font(12.5f, thin, small_) || !font(12.5f, half, tabs_) ||
            !font(11, half, over_) || !font(12.5f, thin, about_) || !font(13, thin, signs_, L"Segoe MDL2 Assets"))
            return false;
        about_->SetWordWrapping(DWRITE_WORD_WRAPPING_WRAP);
        about_->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_NEAR);
        return true;
    }

    // Words on more than one line.
    void write(const std::wstring& s, float x, float y, float w, float h, ID2D1Brush* with) {
        target_->DrawText(s.c_str(), static_cast<UINT32>(s.size()), about_.Get(), D2D1::RectF(x, y, x + w, y + h), with, D2D1_DRAW_TEXT_OPTIONS_CLIP);
    }
    float wide(const std::wstring& s, IDWriteTextFormat* f, float most) {
        ComPtr<IDWriteTextLayout> layout;
        DWRITE_TEXT_METRICS m{};
        if (FAILED(write_->CreateTextLayout(s.c_str(), static_cast<UINT32>(s.size()), f, most, 40, &layout)) || FAILED(layout->GetMetrics(&m))) return 0;
        return std::min(most, std::ceil(m.widthIncludingTrailingWhitespace) + 2);
    }
    void ring(float x, float y, float w, float h, float r, float thick, ID2D1Brush* with) {
        float in = thick / 2;
        target_->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(x + in, y + in, x + w - in, y + h - in), r - in, r - in), with, thick);
    }
    void flat(float x, float y, float w, float h, ID2D1Brush* with) { target_->FillRectangle(D2D1::RectF(x, y, x + w, y + h), with); }

    // `lit`: where the highlight is, in rows; it glides to the next one.
    bool paint(const View& v, float lit, bool pad, UINT outHeight) {
        ComPtr<ID3D12Device> device;
        {
            std::lock_guard<std::mutex> lock(g_deviceLock);
            device = g_device;
        }
        if (!device) return false;
        // as large as it is at 1080, but never wider than the picture (4:3, a tall one)
        float scale = std::max(0.5f, outHeight / 1080.0f);
        if (UINT outWidth = g_outWidth) scale = std::min(scale, outWidth / (kWidth + 2 * kMargin));
        if (!size(static_cast<UINT>(std::ceil(kWidth * scale)), static_cast<UINT>(std::ceil(kHeight * scale)), scale)) return false;
        const UINT accent = 0xFF8A2A, white = 0xF8FAFF, soft = 0xC3D1E4, grey = 0x93A3BB, line = 0x2A3C55, base = 0x050C16, lifted = 0x132F52;
        const float x = kPad, right = kWidth - kPad, inner = right - x;
        const size_t rows = std::max<size_t>(v.rows.size(), 1);
        const float list = kTop + (v.searches ? kSearch : 0), about = list + kRow * static_cast<float>(rows) + 10, foot = about + kAbout + 10, high = foot + kFoot;
        target_->BeginDraw();
        target_->Clear(D2D1::ColorF(0, 0.0f));
        box(0, 0, kWidth, high, 20, colour(0x020307, 0.90f));
        ring(0, 0, kWidth, high, 20, 1, colour(line));
        // the head: whose menu, and what is shown
        put(v.car.empty() ? L"VI CAR STUDIO" : L"VI CAR STUDIO  \x00B7  " + v.car, over_.Get(), x, 14, inner - 70, 16, colour(accent));
        static const wchar_t* const kTitles[] = {L"All vehicles", L"My wheel setups", L"New cars", L"This car", L"Options"};
        put(v.inside ? L"Wheels: " + v.title : v.tab < std::size(kTitles) ? kTitles[v.tab] : v.title, title_.Get(), x, 30, inner - 70, 30, colour(white));
        if (v.count) put(std::to_wstring(v.position) + L" / " + std::to_wstring(v.count), small_.Get(), right - 70, 33, 70, 26, colour(grey), true);
        // the categories, each as wide as its name needs
        box(x - 8, kHead, inner + 16, kTabs, kTabs / 2, colour(base, 0.85f));
        float sum = 0, at = x - 8;
        std::vector<float> widths;
        for (auto& t : v.tabs) widths.push_back(wide(t, tabs_.Get(), 200) + 14), sum += widths.back();
        for (size_t i = 0; i < v.tabs.size(); i++) {
            float w = sum > inner + 16 ? widths[i] * (inner + 16) / sum : widths[i] + (inner + 16 - sum) / static_cast<float>(v.tabs.size());
            bool on = i == v.tab;
            if (on) box(at + 3, kHead + 3, w - 6, kTabs - 6, (kTabs - 6) / 2, colour(lifted)), box(at + w / 2 - 12, kHead + kTabs - 6, 24, 2.5f, 1.2f, colour(accent));
            put(v.tabs[i], tabs_.Get(), at, kHead - 1, w, kTabs, colour(on ? white : soft), false, true);
            at += w;
        }
        if (v.searches) {
            box(x - 8, kTop, inner + 16, 32, 10, colour(base, 0.85f));
            ring(x - 8, kTop, inner + 16, 32, 10, 1, colour(v.search.empty() ? line : accent));
            put(L"\xE721", signs_.Get(), x + 4, kTop, 20, 32, colour(v.search.empty() ? grey : accent));
            if (v.search.empty()) put(pad ? L"Search with the keyboard" : L"Type to search", text_.Get(), x + 28, kTop - 1, inner - 40, 32, colour(grey));
            else put(v.search + L"|", text_.Get(), x + 28, kTop - 1, inner - 40, 32, colour(white));
        }
        // the rows
        if (v.rows.empty()) put(L"Nothing found", text_.Get(), x, list, inner, kRow, colour(grey));
        if (v.lit && !v.rows.empty()) {
            float y = list + lit * kRow;
            box(x - 10, y + 1, inner + 20, kRow - 2, 10, colour(accent, 0.13f));
            ring(x - 10, y + 1, inner + 20, kRow - 2, 10, 1.5f, colour(accent));
        }
        for (size_t i = 0; i < v.rows.size(); i++) {
            auto& r = v.rows[i];
            float y = list + kRow * static_cast<float>(i), room = inner;
            bool on = v.lit && std::fabs(lit - static_cast<float>(i)) < 0.5f;
            if (r.kind == 's') {
                put(L"\x203A", title_.Get(), right - 12, y - 3, 12, kRow, colour(on ? accent : grey), true);
                room -= 22;
            } else if (r.kind == '0' || r.kind == '1') {
                bool set = r.kind == '1';
                float ky = y + (kRow - 18) / 2;
                box(right - 34, ky, 34, 18, 9, colour(set ? accent : lifted));
                if (!set) ring(right - 34, ky, 34, 18, 9, 1, colour(0x6F8BA8));
                box(right - (set ? 16 : 31), ky + 3, 12, 12, 6, colour(set ? white : soft));
                room -= 46;
            }
            float detail = r.detail.empty() ? 0 : wide(r.detail, small_.Get(), 150);
            if (detail) put(r.detail, small_.Get(), x + room - detail, y, detail, kRow, colour(on ? white : grey), true);
            put(r.label, name_.Get(), x, y - 1, room - detail - 10, kRow, colour(on ? white : soft));
        }
        // what the row is about, or what just happened
        box(x - 10, about, inner + 20, kAbout, 14, colour(base, 0.85f));
        ring(x - 10, about, inner + 20, kAbout, 14, 1, colour(v.notice.empty() ? line : accent));
        if (!v.notice.empty()) write(v.notice, x + 4, about + 13, inner - 8, kAbout - 16, colour(white));
        else write(v.description, x + 4, about + 13, inner - 8, kAbout - 16, colour(soft));
        // the keys
        float kx = x - 8;
        auto key = [&](const wchar_t* cap, const wchar_t* does) {
            float w = std::max(22.0f, wide(cap, over_.Get(), 200) + 12), d = wide(does, small_.Get(), 200);
            ring(kx, foot + 8, w, 20, 6, 1, colour(0x6F8BA8));
            put(cap, over_.Get(), kx, foot + 7, w, 20, colour(white), false, true);
            put(does, small_.Get(), kx + w + 5, foot + 7, d + 4, 21, colour(grey));
            kx += w + d + 13;
        };
        if (pad) {
            key(L"\x2190 \x2192", L"tab");
            key(L"\x2191 \x2193", L"move");
            key(L"\x2715/A", L"choose");
            key(L"\x25CB/B", v.inside ? L"back" : L"close");
            key(L"L1 R1", L"page");
        } else {
            key(L"\x2190 \x2192", L"tab");
            key(L"\x2191 \x2193", L"move");
            key(L"Enter", L"choose");
            key(L"Esc", v.inside ? L"back" : L"close");
            key(L"PgDn", L"page");
        }
        if (FAILED(target_->EndDraw())) {
            target_.Reset();
            return false;
        }
        // into memory of the card that no frame reads now
        size_t bytes = static_cast<size_t>(width_) * height_ * 4;
        ComPtr<ID3D12Device> its;
        pool_.erase(std::remove_if(pool_.begin(), pool_.end(), [&](auto& p) {
            return p->room != bytes || FAILED(p->buffer->GetDevice(IID_PPV_ARGS(its.ReleaseAndGetAddressOf()))) || its != device;
        }), pool_.end());
        std::shared_ptr<Picture> picture;
        for (auto& p : pool_)
            if (p.use_count() == 1) picture = p;
        if (!picture) {
            picture = std::make_shared<Picture>();
            D3D12_HEAP_PROPERTIES heap{D3D12_HEAP_TYPE_UPLOAD};
            D3D12_RESOURCE_DESC d{};
            d.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
            d.Width = bytes;
            d.Height = d.DepthOrArraySize = d.MipLevels = 1;
            d.SampleDesc.Count = 1;
            d.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
            if (FAILED(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_GENERIC_READ, nullptr, IID_PPV_ARGS(&picture->buffer))) ||
                FAILED(picture->buffer->Map(0, nullptr, &picture->data)))
                return false;
            picture->room = bytes;
            pool_.push_back(picture);
        }
        WICRect all{0, 0, static_cast<INT>(width_), static_cast<INT>(height_)};
        if (FAILED(bitmap_->CopyPixels(&all, width_ * 4, static_cast<UINT>(bytes), static_cast<BYTE*>(picture->data)))) return false;
        picture->width = width_;
        picture->height = height_;
        picture->number = ++paintings_;
        // at the right, as Suspect's: the car, the map and the messages stay in view
        UINT margin = static_cast<UINT>(kMargin * scale), outWidth = g_outWidth;
        picture->left = outWidth > width_ + margin ? outWidth - width_ - margin : 0;
        picture->top = outHeight > height_ + margin ? margin : 0;
        std::lock_guard<std::mutex> lock(g_pictureLock);
        g_picture = picture;
        g_shown.store(true, std::memory_order_release);
        return true;
    }

    UINT width() const { return width_; }
    UINT height() const { return height_; }
    void hide() {
        g_shown = false;
        std::lock_guard<std::mutex> lock(g_pictureLock);
        g_picture.reset();
    }
};

// ---- the thread ----

void tellKept() {
    static int told = 0;
    unsigned pads = g_padKeptReads.exchange(0), keys = g_keysKept.exchange(0);
    if (told++ < 12) vcsLog(L"overlay: the menu closed; kept from the game meanwhile: %u readings of a controller with buttons down, %u of the keyboard", pads, keys);
}

constexpr uint16_t kPadOpens = XINPUT_GAMEPAD_RIGHT_SHOULDER | XINPUT_GAMEPAD_DPAD_LEFT;
const std::pair<int, int> kPadKeys[] = {{XINPUT_GAMEPAD_DPAD_UP, VK_UP},  {XINPUT_GAMEPAD_DPAD_DOWN, VK_DOWN},          {XINPUT_GAMEPAD_A, VK_RETURN},
                                             {XINPUT_GAMEPAD_B, VK_ESCAPE},    {XINPUT_GAMEPAD_LEFT_SHOULDER, VK_PRIOR},  {XINPUT_GAMEPAD_RIGHT_SHOULDER, VK_NEXT},
                                             {XINPUT_GAMEPAD_DPAD_LEFT, VK_LEFT}, {XINPUT_GAMEPAD_DPAD_RIGHT, VK_RIGHT}};

bool menuKey(int vk) {
    switch (vk) {
        case VK_UP: case VK_DOWN: case VK_LEFT: case VK_RIGHT: case VK_RETURN: case VK_ESCAPE: case VK_BACK: case VK_PRIOR: case VK_NEXT: case VK_TAB:
        case VK_NUMPAD0: case VK_NUMPAD2: case VK_NUMPAD5: case VK_NUMPAD8: return true;
        default: return false;
    }
}
bool typedKey(int vk) {
    return (vk >= '0' && vk <= '9') || (vk >= 'A' && vk <= 'Z') || vk == VK_SPACE || vk == VK_OEM_MINUS || vk == VK_OEM_PERIOD || vk == VK_OEM_COMMA || vk == VK_SUBTRACT || vk == VK_DECIMAL;
}
// What stays Windows' and other programs' while the menu is open: Alt+Tab, the Windows keys, the F keys, pictures of the screen, the sound's keys.
bool passes(int vk) {
    return vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU || vk == VK_LWIN || vk == VK_RWIN || (vk >= VK_F1 && vk <= VK_F24) || vk == VK_SNAPSHOT || vk == VK_CAPITAL ||
           vk == VK_NUMLOCK || vk == VK_SCROLL || (vk >= VK_BROWSER_BACK && vk <= VK_LAUNCH_APP2);
}
bool repeats(int vk) { return vk == VK_UP || vk == VK_DOWN || vk == VK_PRIOR || vk == VK_NEXT || vk == VK_NUMPAD8 || vk == VK_NUMPAD2 || vk == VK_BACK; }

bool focused() {
    DWORD process = 0;
    HWND w = GetForegroundWindow();
    return w && GetWindowThreadProcessId(w, &process) && process == GetCurrentProcessId();
}

// A key held down: at once, after 350 ms again and then quickly.
struct Held {
    bool down = false;
    ULONGLONG next = 0;
    bool press(bool now, bool again, ULONGLONG at) {
        bool fires = now && (!down || (again && at >= next));
        if (fires) next = at + (down ? 45 : 350);
        down = now;
        return fires;
    }
};

DWORD WINAPI overlayThread(void*) {
    if (FAILED(CoInitializeEx(nullptr, COINIT_MULTITHREADED))) return 0;
    if (!hookScreen()) {
        vcsLog(L"overlay: not there: the car trainer's menu is the game's own");
        return 0;
    }
    Painter painter;
    if (!painter.start()) {
        vcsLog(L"overlay: nothing to paint with: the car trainer's menu is the game's own");
        return 0;
    }
    while (!g_outHeight) Sleep(50);  // the first picture that can be drawn on
    hookInput();
    g_ui.on();
    vcsLog(L"overlay: ready, pictures of %u x %u", g_outWidth.load(), g_outHeight.load());
    CloseHandle(CreateThread(nullptr, 0, findPads, nullptr, 0, nullptr));
    HANDLE timer = CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
    Held keys[256], buttons[std::size(kPadKeys)];
    bool open = false, pad = false, chordWas = false, padChordWas = false;
    uint16_t padWas = 0;
    unsigned seen = 0;
    UINT painted = 0;
    float lit = 0;
    std::wstring page;
    View view;
    HHOOK messages = nullptr;
    ULONGLONG before = GetTickCount64();
    for (;;) {
        LARGE_INTEGER wait;
        wait.QuadPart = -80000;  // 8 ms
        if (timer && SetWaitableTimer(timer, &wait, 0, nullptr, nullptr, FALSE)) WaitForSingleObject(timer, 100);
        else Sleep(8);
        ULONGLONG now = GetTickCount64();
        bool here = focused();
        bool ctrl = keyDown(VK_CONTROL), shift = keyDown(VK_SHIFT), alt = keyDown(VK_MENU);
        bool chord = here && g_chord.vk && keyDown(g_chord.vk) && ctrl == g_chord.ctrl && shift == g_chord.shift && alt == g_chord.alt;
        uint16_t held = here ? padDown() : 0;
        bool padChord = (held & kPadOpens) == kPadOpens;
        // while no picture comes, a menu could not be seen
        bool alive = g_presentAt.load() + 3000 > now;
        if ((chord && !chordWas) || (padChord && !padChordWas)) {
            if (open || alive) {
                pad = padChord && !padChordWas;
                bool was = open;
                open = g_ui.toggle() != 0;
                static int told = 0;
                if (told++ < 6) vcsLog(L"overlay: the menu is %s with the %s", open ? L"opened" : was ? L"closed" : L"asked for, but the player isn't in the game,", pad ? L"controller" : L"keyboard");
                if (!open && was) tellKept();
                if (open && !was) {
                    g_ui.pad(pad);
                    // what is held now was not pressed for the menu
                    for (int vk = 0; vk < 256; vk++) keys[vk].press(keyDown(vk), false, now), keys[vk].next = ~0ull;
                    for (size_t i = 0; i < std::size(kPadKeys); i++) buttons[i].press((held & kPadKeys[i].first) != 0, false, now), buttons[i].next = ~0ull;
                }
            }
        } else if (open && here) {
            auto driven = [&](bool by) {
                if (pad != by) g_ui.pad(pad = by), painted = 0;
            };
            for (int vk = 8; vk < 256; vk++) {
                bool ours = menuKey(vk) || (view.searches && typedKey(vk));
                if (ours && keys[vk].press(keyDown(vk), repeats(vk), now) && !alt) driven(false), g_ui.key(vk, shift);
            }
            for (size_t i = 0; i < std::size(kPadKeys); i++) {
                int vk = kPadKeys[i].second;
                if (buttons[i].press((held & kPadKeys[i].first) != 0, repeats(vk), now)) driven(true), g_ui.key(vk, 0);
            }
        }
        chordWas = chord;
        padChordWas = padChord;
        // before anything is drawn, which may take long the first time
        // what the game doesn't get: everything while the menu is open, and after that what is held until it is let go
        bool any = false;
        for (int part = 0; part < 4; part++) {
            uint64_t bits = 0, old = g_kept[part].load(std::memory_order_relaxed);
            for (int bit = 0; bit < 64 && (open || old); bit++) {
                int vk = part * 64 + bit;
                if ((open && !passes(vk)) || ((old >> bit & 1) && keyDown(vk))) bits |= 1ull << bit;
            }
            any = any || bits;
            g_kept[part].store(bits, std::memory_order_relaxed);
        }
        padWas = open ? 0xFFFF : static_cast<uint16_t>(padWas & held);
        g_padKept.store(padWas, std::memory_order_relaxed);
        if (any && !messages && g_window.load()) {
            DWORD thread = GetWindowThreadProcessId(g_window, nullptr);
            HMODULE self = nullptr;
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, reinterpret_cast<LPCWSTR>(&onMessage), &self);
            if (thread) messages = SetWindowsHookExW(WH_GETMESSAGE, onMessage, self, thread);
        } else if (!any && messages) {
            UnhookWindowsHookEx(messages);
            messages = nullptr;
        }
        unsigned version = g_ui.version();
        if (open && version != seen) {
            open = readView(&view);
            if (!open) tellKept();
            painted = 0;
            // another page: the highlight is there at once
            if (open && view.title + std::to_wstring(view.tab) != page) page = view.title + std::to_wstring(view.tab), lit = static_cast<float>(view.lit - 1);
        }
        seen = version;
        if (!open) {
            if (g_shown) painter.hide();
            page.clear();
            view = View();
        } else {
            float to = static_cast<float>(std::max(view.lit - 1, 0));
            bool glides = lit != to;
            if (glides) {
                // past the end and back to the start it jumps
                if (std::fabs(to - lit) > 2.5f) lit = to;
                else lit += (to - lit) * std::min(1.0f, (now - before) / 28.0f);
                if (std::fabs(to - lit) < 0.02f) lit = to;
            }
            UINT height = g_outHeight;
            if (height && (glides || painted != height) && painter.paint(view, lit, pad, height)) painted = height;
        }
        before = now;
        // a controller may come later, with a table of its own
        static ULONGLONG look = 0;
        if (g_devices && now >= look) {
            look = now + 1000;
            if (void* devices = *g_devices) quietDevices(devices);
        }
    }
}

}  // namespace

bool readChord(const std::string& text, Chord* out) {
    Chord c;
    std::string s;
    for (char ch : text)
        if (ch != ' ') s += static_cast<char>(tolower(static_cast<unsigned char>(ch)));
    if (s == "none") {
        *out = c;
        return true;
    }
    static const std::pair<const char*, int> names[] = {
        {"insert", VK_INSERT}, {"delete", VK_DELETE}, {"home", VK_HOME}, {"end", VK_END}, {"pageup", VK_PRIOR}, {"pagedown", VK_NEXT}, {"tab", VK_TAB}, {"pause", VK_PAUSE},
        {"scrolllock", VK_SCROLL}, {"numpadadd", VK_ADD}, {"numpadsubtract", VK_SUBTRACT}, {"numpadmultiply", VK_MULTIPLY}, {"numpaddivide", VK_DIVIDE}};
    for (auto& part : split(s, '+')) {
        if (part == "ctrl" || part == "control") { c.ctrl = true; continue; }
        if (part == "shift") { c.shift = true; continue; }
        if (part == "alt") { c.alt = true; continue; }
        if (c.vk || part.empty()) return false;
        int f = part[0] == 'f' && part.size() > 1 ? atoi(part.c_str() + 1) : 0;
        if (part.size() == 1 && isalnum(static_cast<unsigned char>(part[0]))) c.vk = toupper(part[0]);
        else if (f >= 1 && f <= 24) c.vk = VK_F1 + f - 1;
        else if (part.size() == 7 && part.compare(0, 6, "numpad") == 0 && isdigit(static_cast<unsigned char>(part[6]))) c.vk = VK_NUMPAD0 + part[6] - '0';
        else
            for (auto& n : names)
                if (part == n.first) c.vk = n.second;
        if (!c.vk) return false;
    }
    if (!c.vk) return false;
    *out = c;
    return true;
}

bool playStationButtons(uint16_t product, const uint8_t* r, size_t size, uint16_t* buttons) {
    bool five = product == 0x0CE6 || product == 0x0DF2;  // DualSense, DualSense Edge
    size_t at;
    if (r[0] == 0x01) at = five && size == 64 ? 8 : 5;  // over USB; or over Bluetooth, before a program asked for more
    else if (five && r[0] == 0x31) at = 9;
    else if (!five && r[0] >= 0x11 && r[0] <= 0x19) at = 7;
    else return false;
    if (at + 1 >= size) return false;
    static const uint16_t kWays[8] = {XINPUT_GAMEPAD_DPAD_UP, XINPUT_GAMEPAD_DPAD_UP | XINPUT_GAMEPAD_DPAD_RIGHT, XINPUT_GAMEPAD_DPAD_RIGHT, XINPUT_GAMEPAD_DPAD_RIGHT | XINPUT_GAMEPAD_DPAD_DOWN,
                                      XINPUT_GAMEPAD_DPAD_DOWN, XINPUT_GAMEPAD_DPAD_DOWN | XINPUT_GAMEPAD_DPAD_LEFT, XINPUT_GAMEPAD_DPAD_LEFT, XINPUT_GAMEPAD_DPAD_LEFT | XINPUT_GAMEPAD_DPAD_UP};
    uint8_t a = r[at], b = r[at + 1];
    uint16_t out = (a & 15) < 8 ? kWays[a & 15] : 0;
    if (a & 0x10) out |= XINPUT_GAMEPAD_X;
    if (a & 0x20) out |= XINPUT_GAMEPAD_A;
    if (a & 0x40) out |= XINPUT_GAMEPAD_B;
    if (a & 0x80) out |= XINPUT_GAMEPAD_Y;
    if (b & 0x01) out |= XINPUT_GAMEPAD_LEFT_SHOULDER;
    if (b & 0x02) out |= XINPUT_GAMEPAD_RIGHT_SHOULDER;
    *buttons = out;
    return true;
}

void quietRaw(void* report, size_t size, bool (*isKept)(int vk)) {
    auto r = static_cast<RAWINPUT*>(report);
    if (size >= sizeof(RAWINPUTHEADER) + sizeof(RAWMOUSE) && r->header.dwType == RIM_TYPEMOUSE && isKept(kEverything)) {
        auto& m = r->data.mouse;
        // it doesn't move; a button that was let go still is
        m.usFlags = MOUSE_MOVE_RELATIVE;
        m.lLastX = m.lLastY = 0;
        m.usButtonFlags &= RI_MOUSE_LEFT_BUTTON_UP | RI_MOUSE_RIGHT_BUTTON_UP | RI_MOUSE_MIDDLE_BUTTON_UP | RI_MOUSE_BUTTON_4_UP | RI_MOUSE_BUTTON_5_UP;
        m.usButtonData = 0;
        return;
    }
    if (size < sizeof(RAWINPUTHEADER) + sizeof(RAWKEYBOARD) || r->header.dwType != RIM_TYPEKEYBOARD) return;
    auto& k = r->data.keyboard;
    if ((k.Flags & RI_KEY_BREAK) || !isKept(k.VKey)) return;
    // as if it were let go
    k.Flags |= RI_KEY_BREAK;
    k.Message = k.Message == WM_SYSKEYDOWN ? WM_SYSKEYUP : WM_KEYUP;
}

bool overlayDevices(uint8_t* base) {
    // the function that makes the object when it is first asked for: push rsi; sub rsp, 30h; mov rax, [object]; test rax, rax; je
    static const uint8_t code[] = {0x56, 0x48, 0x83, 0xEC, 0x30, 0x48, 0x8B, 0x05, 0x3C, 0xBD, 0x18, 0x04, 0x48, 0x85, 0xC0, 0x74};
    constexpr size_t at = 0x59258A0;
    MEMORY_BASIC_INFORMATION there{};
    if (!VirtualQuery(base + at, &there, sizeof there) || there.State != MEM_COMMIT || (there.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return false;
    if (memcmp(base + at, code, sizeof code) != 0) return false;
    g_devices = reinterpret_cast<void* const*>(base + at + 12 + 0x418BD3C);
    g_atSource = askAtSource(base);
    vcsLog(g_atSource ? L"overlay: the game asks the menu for its controllers and keys" : L"overlay: the game reads its controllers and keys elsewhere: only the launcher's readings are kept");
    return true;
}

bool quietDevices(void* gameInput) {
    using Current = HRESULT(WINAPI*)(void*, uint32_t, void*, void**);
    auto current = reinterpret_cast<Current>((*static_cast<void***>(gameInput))[4]);
    bool any = false;
    for (uint32_t kind : {0x40000u, 0x10u, 0x20u}) {  // controllers, keys, the mouse
        void* reading = nullptr;
        if (FAILED(current(gameInput, kind, nullptr, &reading)) || !reading) continue;
        any |= quietTable(reading);
        static_cast<IUnknown*>(reading)->Release();
    }
    return any;
}

void overlayStart(const TrainerUi& ui, const std::string& chord) {
    g_ui = ui;
    if (!readChord(chord, &g_chord)) {
        vcsLog(L"overlay: %S isn't a key it knows: F2", chord.c_str());
        g_chord = Chord();
        g_chord.vk = VK_F2;
    }
    if (HANDLE t = CreateThread(nullptr, 0, overlayThread, nullptr, 0, nullptr)) CloseHandle(t);
}

}  // namespace vcs
