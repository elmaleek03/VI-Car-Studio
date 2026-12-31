# Game Setup

## VICS - VI Car Studio

- **Accent colour**: the colour of buttons and marks, VICS's orange until you pick another. **Windows colour** takes the one Windows uses.

## Game installation

The folder with `game_scarlett_master.exe` and the `.rpf` archives. VICS reads your own copy of the game and never writes to its archives.

## Launcher and mods folder

Pick the program you start the game with. VICS then puts the mod loader and your installed mods where that program looks for them:

| Launcher | Its mods folder | To do |
| --- | --- | --- |
| [Tequila](https://github.com/recompdev/tequila) | `mods` beside `tequila.exe` | Choose the folder with `tequila.exe` |
| [Vodka Continued](https://codefloe.com/ClemEsBot1/vodka-continued), and VODKA before it | `mods` beside `vodka-continued.exe` (or `vodka.exe`) | Choose the folder with that program |
| [Suspect](https://github.com/DKSus17/Suspect) | `%LOCALAPPDATA%\Suspect\mods` | |
| Darner | `%LOCALAPPDATA%\darner\mods` | |
| Coroq | `%LOCALAPPDATA%\Coroq\mods` | In Coroq, open the game's **Mods** tab and switch on `vicerpf_mods.dll`, once for all mods |
| [VCRR](https://github.com/sh4rron/vcrr) | `%LOCALAPPDATA%\vcrr\mods` | |
| VIctory | `%LOCALAPPDATA%\victory\mods` | |
| Larp, or another one | | Choose **Another one** and pick the folder it loads its own DLL mods from |

Where a launcher has two engines (Classic and Native), the same folder serves both. On Linux, the [Linux app](../app/VICarStudio.Linux/README.md) installs for PengVIn.

Each launcher has a mods folder of its own. After you choose another one here, install your mods again.

**Install mod loader** copies the loader there. The game refuses archives that were changed; the loader hands it the rebuilt ones and switches that check off in memory while the game runs. An early Darner that doesn't load mods itself also gets a small `winmm.dll` beside `darner.exe`, which starts the loader. If another mod already has a `winmm.dll` there, it is left alone and you are told. Starting Darner with `GTS_NO_MODLOADER=1` leaves the loader off. Darner also starts itself again to prepare shaders; the loader stays out of those copies, and `winmm_proxy.log` in the mods folder lists each start.

The loader also runs the [scripts](09-scripts.md) and buttons of mods. An older loader in the folder is replaced when you install a mod.

Installed mods take little room: only what is new in them is kept in the mods folder, and the loader takes the rest from the game's own files. **Install mods as full copies of the game's archives** goes back to complete copies, which can take over 100 GB. Use it only if the game has trouble with your mods without it, then press **Redeploy** in the [Mod Manager](13-mods.md#room-on-the-drive). Drives with exFAT or FAT32 always get full copies.

**Open loader log** shows what the loader did in the last run. If it says that it registered and nothing more, the game was started in a way it doesn't know; send that file with your report.

## File names

The archives hold numbers instead of names. A list with most of the names comes with the program. After a game update, **Update name list** reads your copy of the game for new ones. It takes 15 to 20 minutes and needs a lot of memory.

## Folders

- **Work folder**: scans, previews and converted files. It can be deleted at any time; it fills again.
- **Mod projects folder**: your mods. Keep this one.

## Coming from Vice City Studio

VICS is a fork of Vice City Studio (VCS) and can be installed beside it.

- **Settings and folders are its own**: `%LOCALAPPDATA%\VICS - VI Car Studio` and `Documents\VICS - VI Car Studio`. Nothing of VCS is moved. To work on your VCS mods here, choose its `Mods` folder as the mod projects folder.
- **The mod loader and the installed mods are shared**: both apps install into the same mods folder, and each sees what the other installed. The loader of the app you used last to install it is the one that runs.
- Mods that also change characters, maps or menus still install, but here only their cars can be edited.

## Updates

**Check for updates**, at the bottom of this page and of the Garage, looks for a newer version on GitHub, shows what is new and installs it. VICS closes for that and opens again. It only looks when you press the button.
