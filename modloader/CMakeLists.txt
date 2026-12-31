cmake_minimum_required(VERSION 3.21)
project(vicerpf_mods CXX C)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")  # no VC++ redist needed
add_compile_definitions(NOMINMAX WIN32_LEAN_AND_MEAN)
include(FetchContent)
FetchContent_Declare(minhook GIT_REPOSITORY https://github.com/TsudaKageyu/minhook.git GIT_TAG 9fbd087432700d73fc571118d6a9697a36443d88)  # v1.3.3; a commit can't be moved, as a tag can
FetchContent_GetProperties(minhook)
if(NOT minhook_POPULATED)
  FetchContent_Populate(minhook)  # v1.3.3 has no CMake build of its own
endif()
add_library(minhook STATIC ${minhook_SOURCE_DIR}/src/buffer.c ${minhook_SOURCE_DIR}/src/hook.c
  ${minhook_SOURCE_DIR}/src/trampoline.c ${minhook_SOURCE_DIR}/src/hde/hde64.c)
target_include_directories(minhook PUBLIC ${minhook_SOURCE_DIR}/include)

# Vice City Studio: Lua (MIT) for the scripts a menu's buttons start (scripts.cpp)
FetchContent_Declare(lua GIT_REPOSITORY https://github.com/lua/lua.git GIT_TAG 1ab3208a1fceb12fca8f24ba57d6e13c5bff15e3)  # v5.4.7
FetchContent_GetProperties(lua)
if(NOT lua_POPULATED)
  FetchContent_Populate(lua)
endif()
file(GLOB LUA_SOURCES ${lua_SOURCE_DIR}/*.c)
list(FILTER LUA_SOURCES EXCLUDE REGEX "/(lua|onelua|ltests)[.]c$")
add_library(lua STATIC ${LUA_SOURCES})
target_include_directories(lua PUBLIC ${lua_SOURCE_DIR})

add_library(vicerpf_mods SHARED vicerpf_mods.cpp scripts.cpp small.cpp shared.cpp overlay.cpp pins.cpp)
target_link_libraries(vicerpf_mods PRIVATE minhook lua shell32 ole32 user32)
target_compile_options(vicerpf_mods PRIVATE /W4 /EHsc)
# the car trainer's menu over the picture (overlay.cpp). What it draws with is loaded when it starts, not with the loader: the port
# may bring a D3D12 of its own, and a mod without the trainer needs none of it
set(OVERLAY_DLLS d3d11 d3d12 dxgi d2d1 dwrite d3dcompiler hid cfgmgr32 xinput)
target_link_libraries(vicerpf_mods PRIVATE ${OVERLAY_DLLS} windowscodecs delayimp)
target_link_options(vicerpf_mods PRIVATE /DELAYLOAD:d3d11.dll /DELAYLOAD:d3d12.dll /DELAYLOAD:d2d1.dll /DELAYLOAD:dwrite.dll
  /DELAYLOAD:d3dcompiler_47.dll /DELAYLOAD:hid.dll /DELAYLOAD:cfgmgr32.dll /DELAYLOAD:xinput1_4.dll)

# A check without the game: build/Release/harness.exe build/Release (see test/harness.cpp)
add_library(fakegame SHARED test/fakegame.cpp)
set_target_properties(fakegame PROPERTIES OUTPUT_NAME "victory-image-test")
add_executable(harness test/harness.cpp)
# and one for the Native engines: build/Release/nativegame.exe build/Release LARP_GAME_DIR (see test/nativegame.cpp)
add_executable(nativegame test/nativegame.cpp)
# the overlay on a D3D12 window of its own: build/Release/overlay.exe [folder for pictures] (see test/overlay.cpp)
add_executable(overlay test/overlay.cpp)
target_link_libraries(overlay PRIVATE minhook ${OVERLAY_DLLS} windowscodecs ole32 user32)
target_compile_options(overlay PRIVATE /W4 /EHsc)

# Vice City Studio: winmm.dll beside darner.exe starts vicerpf_mods.dll from Darner's mods folder (proxy/winmm_proxy.cpp)
add_library(winmm_proxy SHARED proxy/winmm_proxy.cpp)
set_target_properties(winmm_proxy PROPERTIES OUTPUT_NAME "winmm")
target_compile_options(winmm_proxy PRIVATE /W4)
