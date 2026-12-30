# VICS for PengVIn (Linux)

Installs mods of VICS and Vice City Studio (folders with a `vicerpf-mod.json`) for [PengVIn](https://radicle.network/nodes/oak.radicle.garden/rad%3Az2K8fticzSEZb5PF9YDFk2GHY3V3b)
0.3.2 or later. The desktop app for Linux is in `app/VICarStudio.Linux`.

**A car replaced with a converted one works in the running game** (2026-12-26). Other kinds of mods have only been checked with PengVIn's own mod host and file calls against
the executable and archives of Xbox 1.0.2.1 (`check/`). Story mode only.

## Use

1. In PengVIn, choose the game's folder. Mods go to its own mods folder (`~/.local/share/PengVIn/mods`), or the one
   you chose on the **Mods** page.
2. `./vcs-pengvin setup`, then see that **VICS - VI Car Studio** is on in the Mods page.
3. `./vcs-pengvin install <mod folder>`, and start the game.

`./vcs-pengvin --help` lists the other commands. If PengVIn's settings aren't found, give `--game` and `--mods`.

To see whether it works, run `./vcs-pengvin test` and start the game. That it starts shows that changed archives
load; the controller in the controls menu is plain magenta when textures do. `./vcs-pengvin uninstall vcs-test`
puts it back. PengVIn writes what the loader did to
`<mods folder>/.pengvin/logs/vice-city-studio.log`.

## Build

`./build.sh`, with Rust and a C compiler. `./package.sh` packs what it built. In a package the tools are in `bin/` already; they need
the glibc of the system they were built on, or a later one (2.39 when built on Ubuntu 24.04).

## How it works

- `vicerpf` rebuilds each archive a mod changes into `<mods folder>/vice-city-studio/rpf`. Only what
  changed is stored: the file has the archive's full size, with holes where the game's own bytes go. `ls` shows
  76 GB for `levels.rpf`, `du` what it takes (some MB for a car). The drive needs sparse files and extended
  attributes: ext4, Btrfs, XFS and F2FS have both. `--whole` writes whole archives. When copying the mods folder,
  use `cp -a` or `rsync -aSX`; or install the mods again.
- `loader/` is a PengVIn mod. Before the game starts it shows those files in place of the game's own
  (`files.overlay`) and turns off the check of archive signatures in memory. If anything of that fails, no
  mod is loaded. The game's folder is never written to.
- `loader/src/shared.rs` is for mods made with *Export for PengVIn*, each this same loader with the mod's
  files and `vicerpf` behind it in one `.so` (`carried.rs`). PengVIn shows an archive for one mod only, so the first to start combines all that are
  switched on (`vicerpf mod combine`), with those the studio installed, and the others leave it at that.
- `loader/src/small.rs` fills the holes: PengVIn's own calls of `pread64` and `read` go through it, and get the
  bytes from the game's file. When that has changed since the install (a game update), no mod is loaded until they
  are installed again.

- `trainer/` is the car trainer (F2), a PengVIn mod of its own: it carries `vcs_gamelink.dll`, the same code as on Windows,
  links it to the game, and gives it PengVIn's hooks, keys and drawing in place of those of Windows. `gamelink` has to be built first.
  `trainer/look.py` paints what its test drew. It lists the setups of mods installed with the app; `vcs-pengvin install` doesn't bring them.

## Not there yet

- Lua scripts and the menu editor's buttons (`modloader/scripts.cpp`).
- Changes to `shaders.rpf` may not show: PengVIn prepares its shaders from the game's own file.
