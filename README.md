> **Credits first:** VICS is built on **[VCS - Vice City Studio](https://github.com/DVS-code/Vice-City-Studio)** by DVS-code and its contributors. It started as their work, under the GPL-3.0; thank you.

<div align="center">
  <img src="app/VICarStudio/Assets/logo.png" width="112" alt="VICS logo">

  # VICS - VI Car Studio

  **The car studio for GTA VI.** Build it, paint it, tune it, hear it on the dyno, then drive it in the game.

  [What it does](#the-workshop) · [What is new next to VCS](#what-is-new-next-to-vcs) · [Install](#install) · [Documentation](docs/01-start.md) · [Changelog](CHANGELOG.md)
</div>

![The Car Tuning Shop: an Elegy on the dyno with a flame from its exhaust, and its power before and after](docs/images/car-tuning.png)

## Only cars, on purpose

VICS does one thing: **car modification**. Every page is there to change a car, or to get that car into the game.

It is forked from [VCS - Vice City Studio](https://github.com/DVS-code/Vice-City-Studio) (up to its 0.7.3), an editor for the whole game. VICS keeps the car tools and leaves out the characters, outfits, animations, map, menus and saves. For those, use VCS. The people behind VCS don't make, check or support VICS, so please don't report problems with VICS there.

## The workshop

Pick a car once. **Cars, Parts, Wheels, Livery, Tuning, Lights** and **Sound** are tabs beside each other.

### Part Editor

Move, turn, resize, hide, replace and add parts, from other vehicles or your own 3D models. Open the doors, hood and trunk to see how parts swing with them.

![The Part Editor with an orange Elegy, its doors, hood and trunk open](docs/images/part-editor.png)

| Upgrades | Lights and places |
|---|---|
| ![A tuning hood fitted to the car, with the handles that move it](docs/images/upgrades.png) | ![The car's lamps, exhaust and license plate as points that can be moved](docs/images/lights-and-places.png) |
| Fit the game's hoods, bumpers, skirts, spoilers and cages, and reshape them | Place every lamp, exhaust and license plate |

### Wheel Editor

Rims, tyres, rim colours, sizes, camber, stance and ride height, or a rim of your own. Save them as **setups** and spawn the car with its whole fitment from the car trainer in the game (**F2**).

![The Wheel Editor with a lowered car and the list of street rims](docs/images/wheel-editor.png)

### Car Tuning Shop

Torque, final drive and every gear, on a dyno with the engine's sound. Keep a run and compare the next one with it, as in the picture at the top. Change the turbo, the backfire's colour, size and pops, or put in an engine sound from your copy of Forza Horizon 6.

![The Sound and backfire tab of the Car Tuning Shop](docs/images/sound-and-backfire.png)

### Livery Editor

Your own pictures on paint and windows, the whole car painted as one picture, window stickers, and the liveries of the tuning shops.

| On the car | On the layout |
|---|---|
| ![A Futo in 3D with stripes and a number](docs/images/livery-editor.png) | ![The same livery on the flat views of the car](docs/images/livery-layout.png) |

### Car Converter

Puts a car of your own onto a car of the game: a 3D model, a FiveM car, an Assetto Corsa car, a Need for Speed Unbound car or one from your copy of Forza Horizon 6. It lists the game cars that fit it best and sorts its materials, lamps and rims.

![The Car Converter with the game cars that match a model best](docs/images/car-converter.png)

### Car Lights and Sound Editor

| Car Lights | Sound Editor (beta) |
|---|---|
| ![Car Lights with the pink and blue Vice look](docs/images/car-lights.png) | ![The Sound Editor with the engine recordings of the Elegy](docs/images/sound-editor.png) |
| The colour, brightness and reach of headlights, tail lights, neon and more | Another vehicle's sounds, or recordings of your own |

### Garage and Vehicle Browser

| Garage | Vehicle Browser |
|---|---|
| ![The Garage with three saved cars in their paint](docs/images/garage.png) | ![The Vehicle Browser with the paints and add-on parts of the Banshee](docs/images/vehicle-browser.png) |
| Your saved cars in their paint, one click from where you left off | Every vehicle of the game with its paints and parts, to view, edit or export |

### And around the car

| Page | What it does |
|---|---|
| **Mod Manager** | Installs and removes mods, and exports a mod as one file for others |
| **Asset Library** | Mods and plugins of others on vicecitymodz.com, and a place to share yours |
| **3D Viewer**, **Model Swap**, **UV Editor** | Look at models, replace one with your own from Blender, move its texture |
| **File Editor**, **Texture Editor**, **Archive Browser** | The game's data, texts, textures and files |
| **Scripts** | Lua scripts that run in the game, such as the one that brings a new car into it |
| **Plugins** | Tools made by others, in Python, .NET or any other language |

![The 3D Viewer with a blue Banshee](docs/images/viewer.png)

The pictures show VICS 0.1.0 on Windows with cars of the game. In the converter's picture, a car exported from the game stands in for a model of your own.

## What is new next to VCS

The car tools themselves come from VCS. This is what VICS adds or changes:

| | VCS 0.7.3 | VICS |
|---|---|---|
| **Made for** | The whole game | Cars only |
| **Start page** | Tiles for every editor | The **Garage**: your saved cars in their paint, and the first steps |
| **Finding things** | The menu | **Ctrl+K** finds any tool, saved car or vehicle |
| **Car tools** | Pages in a menu of 25 or so | Tabs of one **Workshop**, which says which car is open |
| **Part Editor** | Panels beside the 3D view | The car fills the page and the panels lie over it; **H** hides them |
| **Car lights** | Half of the Lighting Editor | A page of its own |
| **Launchers in Game Setup** | Darner, VIctory, Vodka | Also **Tequila, Vodka Continued, Suspect, Coroq** and **VCRR**, each with the folder it looks in |
| **Wipers on converted cars** | None that work | The game car's, set to the new windscreen, with the sweep that clears the rain (not tried in the game yet) |
| **Updates on Linux** | Unpack each version by hand | **Check for updates** in the app, as on Windows |
| **Car trainer in the game** | A script for each car | A menu (**F2**) that spawns your wheel setups, new cars and every vehicle, changes wheels, repairs, resets and makes the car immune |
| **Mod loader** | Version 5 | Version 16, also made for the Native engines of those launchers |
| **A mod as one file, on Windows** | Not there | One `.dll` for Windows launchers or one `.so` for PengVIn on Linux, for people without VICS |
| **Saving a new paint alone** | The Windows app lights up **Save mod** and saves nothing | Saved, and you are asked before it is lost |

The new launchers, the car trainer and the one-file exports pass our tests outside the game. They have **not been tried in the running game yet**.

## Install

You need Windows 10 or 11 (64-bit) and your own copy of GTA VI (the Xbox Series build), run on the PC through Tequila, Vodka Continued, Suspect, Darner, Coroq, VCRR, VIctory or Larp.

1. Download **VI-Car-Studio-…-Setup.exe** from the [newest release](https://github.com/elmaleek03/VI-Car-Studio/releases/latest) and run it. No administrator rights are needed.
2. Windows may say it doesn't know the app, because it isn't signed: **More info**, then **Run anyway**.
3. Open the app, go to **Game Setup** and press **Set up**.

To remove it, use Windows' list of apps. Your mods and settings stay.

VICS can be installed beside VCS. They share the mod loader and the installed mods, but not their settings: see [Coming from Vice City Studio](docs/02-setup.md#coming-from-vice-city-studio).

For Linux, with PengVIn, see [the Linux app](app/VICarStudio.Linux/README.md).

## Guides

- [Cars in Blender](docs/07-editing-cars.md): how the game's cars are put together, and how to reshape one or its interior
- [Car Converter](docs/07-cars.md): preparing a car model of your own
- [Car Tuning Shop](docs/09-tuning.md): change a car's handling and compare dyno runs
- [Backfire](docs/09-tuning.md#backfire), in the Car Tuning Shop: the flame's colour, size and how long it lasts, and Forza's backfire sounds, seen and heard on the dyno
- [New cars](docs/18-add-on-vehicles.md): add a car to the game instead of replacing one
- [Scripts](docs/09-scripts.md): what Lua scripts can do in the game
- [Making plugins](docs/17-making-plugins.md): bring your own tool or library into the app

## Good to know

- **Story mode only.** The mod loader turns off the game's check of archive signatures, in memory and only while the game runs. Don't take mods online.
- **The game's archives are never changed.** Mods lie in a folder of their own and can be removed in the Mod Manager. The loader adds one file, `winmm.dll`, to the game folder.
- **Scripts and programs of others.** A mod can bring scripts, and mods made with VCS also buttons that start a program. The app tells you before it installs one. Only install what you trust.
- In the Part Editor, the textures of an imported model aren't carried over; the part takes a material of the game, or a picture you choose. The Car Converter keeps them.

This is an early version.

## Build it yourself

Needs the .NET 8 SDK, Rust (stable), and CMake with the MSVC build tools.

```
powershell -ExecutionPolicy Bypass -File packaging\build.ps1
```

This builds the tools, the mod loader, the app and the installer, `dist\VICS - VI Car Studio Setup.exe`. `packaging\release.ps1` builds both apps this way and publishes them as a release. For work on the app alone, run it once, then use `dotnet build` in `app\VICarStudio`.

| Folder | What is in it |
|---|---|
| `app/VICarStudio` | The Windows app (C#, WinUI 3) |
| `app/VICarStudio.Linux`, `app/VICarStudio.Linux.Check` | The Linux app (Avalonia), and what drives it for tests |
| `backend` | `gta6ts-core`: reads and writes models (Rust) |
| `pengvin` | The mod loader and the car trainer for PengVIn on Linux (Rust) |
| `modloader` | The mod loader, which also runs the scripts, and its starter for Darner (C++) |
| `gamelink` | What scripts can do in the game (Rust) |
| `third_party/zrox` | Z-ROX, the mod runtime that `gamelink` is built on (Rust) |
| `third_party/vicerpf` | vicerpf with a few changes: archives, conversion and building mods (Rust) |
| `plugins` | The helper for plugins in Python, and the example new ones start from |
| `data` | The list of the game's file names, the license plates and the vehicle builds |
| `docs` | The documentation, also shown in the app |
| `packaging` | The installer and the script that builds everything |
| `tools` | Scripts for development |

## Licence and credits

[GPL-3.0](LICENSE), like [VCS - Vice City Studio](https://github.com/DVS-code/Vice-City-Studio), which this is a fork of. Both stand on the work of many others: see [Credits](docs/15-credits.md) and [Third-party notices](THIRD_PARTY_NOTICES.md).

Based on Save Garage by NotHGM (https://github.com/NotHGM/save-garage)

That is for the list of vehicle builds in `data/vehicles`. It is a modified version of a part of Save Garage, not the official one, and NotHGM doesn't make, check or support it. You can support the original at https://savegarage.dev/support.

A fan project, not affiliated with Rockstar Games, Take-Two Interactive, Sony or Microsoft. It contains no files or keys of the game.
