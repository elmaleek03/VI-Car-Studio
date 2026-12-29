# VICS - VI Car Studio for Linux

A fork of [VCS - Vice City Studio](https://github.com/DVS-code/Vice-City-Studio) for Linux, for cars only. It shares VCS's mod loader, so the loader keeps the name `vice-city-studio` on disk, and either app sees the mods the other installed.

Makes and installs car mods for GTA VI on [PengVIn](https://radicle.network/nodes/oak.radicle.garden/rad%3Az2K8fticzSEZb5PF9YDFk2GHY3V3b).

    tar xf vi-car-studio-*-x64.tar.gz
    ./vi-car-studio/vi-car-studio

It needs glibc 2.39 or newer (Ubuntu 24.04, Fedora 40, Arch) and an X11 or XWayland desktop.

**Check for updates**, at the bottom left, brings later versions. Unpack the app where you may write, such as your home folder: it is replaced there. Settings and mods are kept elsewhere.

1. **Game Setup**: the game and PengVIn's mods folder are read from PengVIn's settings. Press *Install mod loader*.
2. **File Editor**: open a file of the game, change it, *Save*, *Install*. The first time, making the list of files takes a few minutes.
3. Start the game in PengVIn. *VICS - VI Car Studio* has to be on in its Mods tab.

The game's own files are never changed: rebuilt archives go into `vice-city-studio/rpf` in PengVIn's mods folder. They hold only what a mod changes, some MB for a car, though file managers may show them at full size (`du -sh` tells the room they take). After a game update, press *Rebuild all* in the Mod Manager.
**Export for PengVIn**, beside *Install*, makes one `.so` file of a mod for people without VICS. In PengVIn's Mods tab they press *Add a mod*, choose the file, switch it on and start the game. Each such mod has its own switch there. The first start after a change combines the switched-on ones with the game (some seconds, some MB). They need the same game version and a drive with ext4, Btrfs, XFS or F2FS.

**Export for Windows**, beside it, makes one `.dll` file for players on Windows. They copy it into the `mods` folder of Tequila, Vodka Continued, Suspect, Darner, Coroq or VCRR ([where that is](../../docs/02-setup.md#launcher-and-mods-folder)) and start the game. Coroq needs it switched on in the game's *Mods* tab first. What is combined is in `vcs-shared` there: it looks as large as the game's files, but takes only some MB. Don't copy that folder, share the `.dll`. If a car doesn't show, the reason is in `vice-city-studio.log` in the `mods` folder. The players need the same game version and an NTFS drive.
Mods made on Windows install with *Mod Manager › Install a mod…*. Their scripts and button actions don't run under PengVIn yet.
**Vehicle Browser** shows every vehicle of the game in 3D, in its paints and with its add-on parts. *Export for Blender…* writes the chosen model as a `.glb` with all it has, and *Put back from Blender…* puts the edited file into a mod; what wasn't edited stays exactly as it was ([Cars in Blender](../../docs/07-editing-cars.md#on-linux)). **3D Viewer** opens any `.glb` or `.gltf`, and the models in the Archive Browser. Drag to turn, right-drag to move, wheel to come closer, double click for the whole model. Both need OpenGL 3.0 or newer.

**Car Converter** makes a car model (`.glb`, `.gltf`, `.obj`, `.fbx`, a FiveM, Assetto Corsa (`.kn5`) or Need for Speed pack, a car of your own Forza Horizon 6) into a mod for one of the game's cars. For `.rar` and `.7z` packs, 7-Zip, unrar or bsdtar has to be installed. It can also make a new car, but nothing can put one into the game under PengVIn yet.

**Part Editor** changes the parts, upgrades, lamps, license plates and paint of a car of the game, or of one made with the Car Converter. Click a part and drag its handles, or type the numbers. Keys: G move, R rotate, S scale, Q select, P pieces, F come near, Del remove, Ctrl+D duplicate, Ctrl+Z and Ctrl+Y. [How it works](../../docs/06-parts.md) is written for the Windows app, which has the same tools.

**Car Tuning Shop** runs a car on a dyno and changes its drive (FWD, RWD, AWD), torque, gears, turbo sound and backfire. [How it works](../../docs/09-tuning.md).

**Livery Editor** puts pictures on a car's paint and windows. Press *Build into mod* before *Install*. [How it works](../../docs/09-livery.md).

The other tools (sounds, car lights, UVs, model swap, textures, scripts) are only in the Windows app so far.

The log is `app.log` in the app's data folder (`~/.local/share/VICS - VI Car Studio`); the loader's is `.pengvin/logs/vice-city-studio.log` in PengVIn's mods folder.

## Building

    pengvin/build.sh                      # Rust and a C compiler
    app/VICarStudio.Linux/package.sh   # .NET 8 SDK

The pages are Avalonia; the services are the Windows app's own files. `../VICarStudio.Linux.Check/run.sh <game> <empty folder>` drives the real window without a display.
