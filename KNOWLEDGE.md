# What is known about the game, and where it is written down

Most detail lives in the code's own doc comments and in vicerpf's format notes. This page gives the main facts
and says where each is written down in full. Tags: **[game]** means seen in a game run; **[offline]** means
checked on the files or with the tools; **[assumed]** means not checked.

## VICS and Vice City Studio

**VICS - VI Car Studio is a fork of [VCS - Vice City Studio](https://github.com/DVS-code/Vice-City-Studio)** 0.7.1, with its 0.7.5 (acbf252) merged since (Linux app 0.7.1-linux.20, commit
9d938cf), made on 2026-12-29 for car modification only. Notes older than that were written for VCS; "the owner" in them is VCS's.

**What is in it.** Vehicle Browser, Part Editor (parts, wheels, upgrades, lights, plates), Car Converter, Livery Editor, Car Tuning Shop, Car Lights,
Sound Editor, UV Editor, Model Swap, 3D Viewer, File, Texture and Archive pages, Scripts (a new car needs one: `vehicle.spawn`, docs/18), Mod Manager, Asset
Library, Plugins. **Taken out**: characters, outfits, animations, the map, menus, saves, weather light and reading the game ahead, with their backend commands.
What was known about those is in this file up to commit 9d938cf (`git show 9d938cf:KNOWLEDGE.md`); so is their code.

**Where things went when the rest was cut:**

| Was | Is |
|---|---|
| `Outfits.Json`, names of folders and files other editors leave in a mod | `Services/ModFormat.cs`, for both apps (the Linux app's `Compat.cs` is gone) |
| `SaveTool.FindPython`, `JsonRead` in `SaveTool.cs` | `Services/Python.cs`, `Services/JsonRead.cs` |
| `GizmoPaint`, `ToolLine`, `ToolCorner` in `Services/World` | `Services/GizmoPaint.cs`, still in the namespace `Services.World` |
| the car half of the Lighting Editor | `Views/CarLightsPage`, over `Services/CarLights.cs` |
| what "Render car" shares with the Map Editor's renderer (`WorldRenderer*.cs`, `WorldShaders.cs` in `Services/World`) | `Services/Render/WorldRenderer.cs` and `WorldShaders.cs`, only those pieces, still in the namespace `Services.World` |
| the dyno room of before 0.7.5, which the Linux app still draws: the new one needs Direct3D | `app/VICarStudio.Linux/Scene/DynoRoom*.cs` |
| the FBX records in `motion.rs` | `backend/src/fbx.rs`, for Need for Speed cars |
| the desktop app of OpenVI, SixNG's viewer and command line, in `third_party` | gone: only the crates the backend links are kept |
| `scan`, `texture-png`, `save-textures`, `model-glb`, `save-model`, `model-scale`, `model-import`, `model-replace`, `obj-glb` of the backend, and the three `gltf` tools | gone: nothing here used them. `model-edit` does what import and replace did |
| `savetool/gta6save/data/vehicles.json` | `data/vehicles/vehicles.json`, with the notices its licence wants kept beside it |

**Names that stay VCS's, on purpose.** VICS and VCS share one mod loader and one set of installed mods: two loaders in one game would each hand it their own
rebuilt archives. So nothing that is on the disk of a game or in a mod was renamed:

- the PengVIn package `vice-city-studio` and `libvice_city_studio.so`, `vicerpf_mods.dll`, `vcs_gamelink.dll`, the log `vice-city-studio.log`
- the folders `vcs` and `vcs-shared` in the mods folder, the maps of small files (`:vcsmap`, `user.vcsmap`), `.vcsadd` files, the `VCSLIKE` and `VCSVIRT` tags,
  the `564353` keys, `plugins/sdk/vcs.py` (plugins import it)
- the variables for tests (`VCS_TEST`, `VCS_DATA`, `VCS_DOCUMENTS`, `VCS_SITE`)
- the C# namespace `GTA6TechStudio`, an older name still, so that changes of VCS can be taken over with few conflicts

The loaders' numbers have gone apart since 0.7.4: VCS's 6 is not VICS's 6. VICS's 16 has what VCS's 6 brought.

Whoever changes the loader's version or its files has to keep both apps in mind. `ModFormat` has the names VCS's other editors use, so that their mods still install.

**The Windows shell**: `ShellPage.Tools` is the one list of pages (rail section, tab, search words); a new page goes there and in `ShellPage.Pages`.
The Wheels tab is the Part Editor with its wheels shown, so `PartsPage` calls `ShellPage.ShowPlace`. The colours are in `App.xaml` (`StageBrush`,
`PanelBrush`, …), the accent in `Services/Accent.cs` (setting empty = VICS's orange, `windows` = Windows' own). The app is always dark. In the Part Editor the panels lie over
the viewport: `PutCube` keeps the view cube beside them. The Linux app still has the old look.

**What is its own**: the name, the logo, the exe and installer (`VICS - VI Car Studio`, Linux `vi-car-studio`), the uninstall key `VICarStudio`, the data folder and
the Documents folder `VICS - VI Car Studio`. No folder of VCS is moved or read; a VCS user picks their mods folder in Game Setup.

**Updates** (`Services/Updates.cs`): from the newest release of `Repository`, by tag `v<version>`; the file is the one whose name ends in `Setup.exe` or, on Linux,
`-x64.tar.gz`, checked against the digest GitHub gives. A release needs both files. Never point it at VCS's repository: its numbers are higher. Only the button asks GitHub.
Windows starts the setup program with `/update`. Linux (`VICarStudio.Linux/Updating.cs`) unpacks beside the app's folder; a shell script swaps the folders when the app has
ended, starts the new one with `--updated <file>`, which it writes when its window opens, and swaps back if it ends before that. `files.txt` in the package (package.sh) says
what is the app's: only that is deleted. Without it (a build, 0.2.1 or older) the button leads to the download page. Debug builds take `VCS_UPDATES=<url of a JSON like GitHub's>`.
Tested 2026-12-29 in a container with Xvfb: a good update, one that doesn't start, a wrong digest, a read-only folder; on Windows up to starting the setup program.

## Where to read first

- `third_party/vicerpf/docs/FORMAT.md`: RPF9 archives, the TOC, its columns and chunks, resources and their
  memory map, models, PSO/PSIN metadata, texture stores. Executable addresses are given for what was traced
  in the game's code. `docs/REFERENCE.md` covers the command line. `VCS-CHANGES.md` lists what we changed in vicerpf.
- The `//!` header of every `backend/src/*.rs` file explains its format and method (parts.rs: car parts;
  car_convert.rs, forza.rs, fivem.rs, kn5.rs and nfs.rs: cars from outside the game; wheel.rs: rims and tyres;
  livery.rs: liveries; mesh_store.rs and geometry_edit.rs: changing model geometry; backfire.rs: the backfire; sounds.rs, bank.rs, xma.rs, opus.rs, grains.rs: audio).
- `modloader/README.md`: the loader, scripts and gamelink.
- Local only: `IMPORTANT ARTIFACTS - KEEP/findings/FINDINGS-2026-12-11*.md` and `FINDINGS-2026-12-12.md`
  record the first proofs in game (loader under Darner, texture stores, car and character model edits) and the
  dead ends (forge9, VISE).

## Game and ports

- The game is the Xbox Series build (`game_scarlett_master.exe`), run on PC by a port. Darner (`darner.exe`,
  mods in `%LOCALAPPDATA%\darner\mods`; our `winmm.dll` beside darner.exe starts the loader) **[game]**.
  VIctory (`%LOCALAPPDATA%\victory\mods`) **[game]**. Larp (the user picks Larp's own `mods` folder; fixed
  in 0.4.1) **[game]**. VODKA (a `mods` folder beside `vodka.exe`, added in 0.5.0) **[external docs; VODKA not
  seen here]**. The others: "Launchers", below.
- The loader finds the title image by its contents, not its name, so it works under any port that loads DLLs
  from a mods folder **[game, for Darner, VIctory and Larp]**.
- Darner maps the title as `darner-image-<hash>.dll` with the system's loader. It also starts `darner.exe` again for work of its own
  (`shader-model`, `hardware-rt`, `preload`, `warm --these ...`); each copy loads our `winmm.dll` and wiped `vicerpf_mods.log`. Since 0.7.5
  `winmm.dll` leaves the loader out of them, by their command; an unknown command still gets it **[source of two public forks, 2026-12-30;
  tested with a stand-in, not with Darner]**.
- **larp-more-better** (0.8.0, 2026-12-20) loads the DLLs of `<root>\mods`, `bin\mods` and `%LOCALAPPDATA%\larp\mods` only after the title
  is mapped and its imports bound, just before its first thread (`apps/larp/src/run.rs`, `deferred_mods.load()`). The loader's search thread
  was too late: the title mounted the rebuilt data.rpf with the signature check on and stopped at System Init (0x80000003, 7 s in).
  Loader 3 looks once in DllMain and goes in there (`installed before the title runs`); its entry point hook still runs, so
  scripts start **[game, own copy of 0.8.0, hidden: past init to the account picker, scripts: 1 mod(s), 1 action(s)]**. The
  harness's `late` mode checks this order. Its launcher refuses a `mods` folder that is a link (`ensure_mods_dirs`).
- **Launchers** (`Services/Launchers.cs`; read in their source on 2026-12-29, none run with our loader **[source only]**):
  - Tequila 0.8.2: `mods` beside `tequila.exe`, and `LARP_MODS_DIR`. `all-off.txt` in it turns everything off, `disabled\` holds what is off. Its `native\` folder
    has a program also called `tequila.exe`, made of the game.
  - Vodka Continued 1.1.3: `mods` beside `vodka-continued.exe`. Off is `.off`/`.disabled`. Suspect 3.1.0: `%LOCALAPPDATA%\Suspect\mods` for both engines
    (`VIctorySuspect` up to 2.4.0; `SUSPECT_HOME`). VCRR: `%LOCALAPPDATA%\vcrr\mods`.
  - Darner loads `%LOCALAPPDATA%\darner\mods` itself now; `DARNER_NO_MODS` in the exe tells such a version, which gets no `winmm.dll`.
  - Coroq 1.5.1: `%LOCALAPPDATA%\Coroq\mods`, but only what is switched on: its launcher passes the names in `COROQ_MODS`, from `%APPDATA%\Coroq\settings`. We
    read that file and never write it. A shared DLL takes along only the mods in `COROQ_MODS` (shared.cpp, shared.rs).
  - PengVIn 0.3.3 offers mod interface 1.9; our loader asks for 1.8, which it still takes.
  - **Native engines** (Tequila, Vodka Continued, Darner, Suspect): the process's main module is the title, with sections `.pcdata` and `.pctext` added and nothing of
    the original moved. Its header names the engine's entry point, so the title's own is read from `game_scarlett_master.exe`. That may be named only by a variable
    (`LARP_GAME_DIR`, `DARNER_GAME_DIR`, `SUSPECT_NATIVE_GAME_DIR`, …). Loader 7 does both; `modloader/test/nativegame.cpp` checks it with a stand-in.
    Up to loader 8 the title was known only by the untouched bytes of its signature check. Where another mod or the port had turned the check off first, it
    was never found: the archives were built, but the game opened its own ("not the title: …" and nothing after it in the log; the log of a run on Suspect Native 3.1.0 looks like that,
    2026-12-29; reproduced outside the game only). Loader 9 also takes the check when it is off, and the process's program by its date and first section. Suspect loads mods by name,
    capitals first (`mods.rs`), before its own changes. Which mod had changed the check there isn't known: ViceHook alone doesn't (Dec 20 build).
- The archive keys come from the user's own executable. vicerpf always needs `--exe`.

## Names and hashes

- Entries are named by **name64** = the low 64 bits of MurmurHash3 x64_128 of the path, lowercase and without the
  extension (`vicerpf hash <text>` prints it and joaat). `data/names.txt` maps hashes back to names.
- **joaat** (32-bit Jenkins one-at-a-time) names archetypes, bones, presets and many metadata fields.
- In the XML forms of metadata, a 64-bit id is shown as the hex of its little-endian bytes
  (`<_0x8BFB6095 hex="1">636f53dd9f659faa</...>` is name64 0xAA9F659FDD536F63). A 32-bit hash is a number or `0x...`.
  Unknown field names show as `_0x<joaat of the name>`.

## Archives (RPF9) and rebuilding

- An archive is a header, an encrypted TOC (chunk directory, chunks, column descriptors, per-entry value
  indexes, values, trailer), then the entries' data. The TOC is a column store: each entry has an index into
  each column's dictionary of values (FORMAT.md, "Sections").
- Entries are **not** sorted by name. Only some entries have a hash32 (joaat) value. Each resource has a location
  value (`COL_LOC_RSC`) that gives its virtual and physical block sizes. The game builds the resource's memory
  map from that value alone.
- Chunk 4 (in 1,398 archives) is a sorted list of u64 hashes. **They are not the entry names** (1 of 476 matched
  in am_utilities.rpf). Column 0x97C27D974803FFEC holds per-entry arrays of u16 indexes into chunk 4, which is
  probably a list of what the entry depends on. Column 0xD07A10F04686160D holds arrays of two floats. Column
  0x90456C0FBC4D5746 is a group tag that the game files entries under **[offline]**.
- vicerpf rebuilds an archive with entries replaced or added (`core/src/write.rs`, `plan`). Replaced entries keep
  their other columns. **Replaced entries are proven in game** (cars, characters, clothes, menus, texture stores,
  map and type files).
- An **added** resource takes the location value of a stock resource of its type, with its own sizes, plus that
  resource's inline and array columns. It copies the first entry of its type, or the entry named by a `VCSLIKE`
  tag at the end of the file. A file must also say where its virtual block ends (`VCSVIRT` tag); so does a mod's model whose length differs from
  the game's, and whoever reads one must ask `mesh_store::virt_of`, not the game's TOC (the UV Editor didn't, and refused every converted car). An added resource
  is stored in the form (resource or file) of the entry its `VCSLIKE` names (2026-12-18: vehicle_metadata.rpf's
  first .zmt is PSIN, every vehicleinfo a resource; an added vehicleinfo stored as a file crashed loading, ad1/ad2).
  **Added resources are loaded by the game when something names them** (add-on cars: added vehicleinfo, its own
  files and three fragments read and drawn, ad16-ad22) **[game]**.
- An archive that is a file of its own gets 1 MiB of zeros after its TOC when it is rebuilt (`write.rs` `SPARE`), so a later patch with more entries fits instead
  of writing the whole file (up to 77 GB) again. Patches up to 1 GiB wait in memory (`modpack.rs` `HELD`), larger ones on the disk. Installed whole 2 m 53 s,
  a second car 1 m 17 s (2026-12-23) **[game]**.
- `vicerpf mod install` rebuilds the top-level archive with nested ones inside. A levels.rpf mod means writing
  ~76 GB (about 3 minutes). Never point `add`/`replace` at a nested path of the real levels.rpf.
- **Patching a deployed archive (2026-12-17).** A later install or uninstall patches the deployed top-level archive in
  place (`modpack::build_with`, `write::patch`). The changed nested archives are appended at the end; one that no mod
  changes any more gets the game's bytes back; then the TOC is rewritten in its old room. The old start and length are
  kept in `<archive>.undo.old` until the change is kept. `vicerpf/base/<rel>.json` records the game archive's and the
  output's size and time, and which entries are not stock. If anything differs, the archive is rebuilt whole, and
  also when the TOC doesn't fit or more than 64 MB and a fifth of the file is unused. Test host: whole levels.rpf
  169 s; adding a car mod (333 MB) 6 s; uninstalling it 4 s; `verify` 0 problems; the game ran on the twice-patched
  file (g27) **[game]**.

### Small checks around mods (2026-12-26, **[app]**, hidden app)

- A livery's file still opens as empty when damaged.
- A mod with scripts and a name with a space is refused before anything is built; if only the scripts can't be copied it says the mod is in the game (`ModInstaller.WithoutScripts`).
- `Community.Private` looks in the files that would be shared, those in vicerpf-mod.json, for the Windows user's name (texts only) and any `Users` folder (UTF-8, UTF-16, JSON).

### Small installs (0.6.9)

- Rebuilding moves the game's data by whole 4 KiB pages and changes little of it: five car mods took 109 GB installed, 118 MB of it new. levels.rpf is
  63 stretches of the game's own, audio.rpf 77, packs.rpf 12.
- `vicerpf --small mod install` (`core/src/thin.rs`) writes a **sparse** file of the full length. Its holes are whole pages that stand in the game's own file;
  which, is in the named stream `<file>:vcsmap`: `VCSTHIN1`, then u64s (file length, the game file's length and FILETIME, number of ranges, length of the
  path), the ranges (at, from, length), the game file's path in UTF-8, FNV-1a 64 of it all. Not at the file's end: a texture store must be as long as its table says.
- The loader (`modloader/small.cpp`, version 5) answers at `NtReadFile`: a read in one stretch goes to a second handle, of the game's file, one over several is put
  together. It follows handles through NtCreateFile, NtOpenFile (ReOpenFile is an open relative to a handle with an empty name), NtDuplicateObject and NtClose.
  Sections and I/O rings of small files are refused and logged.
- If the game's file has another length or time than the map says, or a sparse file has no map, no small file is used: the game starts without the mods.
- larp-more-better reads most of levels.rpf through reopened handles: 41,776 reads seen with loader 5, 31 with loader 4. Five cars' models, paint, livery and
  sounds loaded from 126 MB, and the cars looked as with whole archives **[game, 2026-12-24, larp-more-better 0.8.0]**. Darner, VIctory and VODKA: not tried.
- **A completion port belongs to the opened file, not to the handle**: set through one handle, it is the port of all its duplicates. Loader 5 kept it for each
  handle, so with a port set through one and a read through another, a read of the game's part was never reported as done; one of the file's own part was. Loader 6
  keeps it once for them all (`Shared` in small.cpp) **[offline, harness]**. Found from a log of larp AMD 4.7.4 that didn't start (2026-12-28): 82 sound banks'
  first pages were read and none had the follow-up read that 27 to 29 have in five starts of larp-more-better. **Not the cause there**: loader 6 stops
  at the same stage. Its log: no failed read, the signature switch is already `30 D2 90` (larp AMD patches it itself), and the reads that a working start makes through its
  second handles (0x10 heads, 0x10000 blocks) never show. Guess: larp AMD opens the small file again in a way we don't know by name (file id, volume path) or reads through
  an I/O ring made before we load, and so gets the holes' zeros.
- Loader 6 also writes the bytes when the signature switch is not as expected (so on larp AMD, unexplained), small reads that fail, and each of the first 2,000 reads at once.
- MinHook stops every thread for each hook it turns on; the hooks are queued and turned on together, as the game may already run.
- exFAT and FAT32 have no sparse files: whole archives there. `mod pack` and `mod live` always write whole ones.

## Metadata (PSO / PSIN)

- `.zmt`, `.ztyp`, `.zmap`, `.zkit` and others are PSO resources. vicerpf turns them into XML and back
  (`*.zmt.xml` etc. in a mod). Items may be added at the end of an array: copy an `<Item>` and set `n`.
  References may not change.
- The game's PSIN index files have a stride (struct size) per type. New items must be padded to it. When this
  was wrong, the game crashed. vicerpf's `pso.rs` does it right **[game]**.
- **Nothing in a PSO resource may lie across the line between its whole 64 KiB parts and the rest** (2026-12-20, the owner's crash after
  installing `NIS-GTR-17-on-zion2`: eight runs, 04:23 to 05:22, all at image+0x4E95730). The game gives a virtual block two pieces of memory,
  `virtual & 0x7FFF0000` and `virtual & 0xFFF0` (vicerpf `docs/FORMAT.md`, "Memory map of a resource"), which need not be neighbours. The
  line moves with the size, so a resource that grows can get a list across it. `am_lights_proxy.ztyp` (2,692,736 bytes, line at
  2,686,976): region 6, 24-byte records, a record 8 bytes before the line; `common_vehicle.zmt` (17,937,248, line 17,891,328): region 92, 64-byte
  records, one 32 before it. The crash registers say the same: struct at ...fff8, its array field at the 64 KiB boundary, memory there never
  committed **[game, the owner's crash logs]**. The loader 0x4E95360 (image base 0) walks each region of structs, 0x4E95680 fixes the pointers.
  Now whatever grows is padded to whole 64 KiB, one piece (`pso::one_block`), `verify --deep` and every
  install refuse a list across the line (`pso::across`), and a mod's tagged file is padded on the way in (`modpack::settled`).
  The game loads the repaired files and runs on **[game, the owner's run of 05:42 and its loader log]**.
- **A region is a whole number of its structs.** vicerpf's `Regions::append`/`append` put added bytes at a
  multiple of 16, which left 8 bytes over in regions of 24 and 40 byte structs. Every region of structs in the three stock files is whole
  (306 of 306) **[offline]**. Fixed (`Doc::unit`; one that isn't whole is refused). This was taken for the cause of the crash above at first:
  the mod was repaired for it at 04:44 and the game crashed at the same address. Compare the registers with the file before saying why.
- The lists of these files are not sorted by name in the game's own data (common_vehicle: 46,184 of 92,126 steps go up), so an item
  added at the end is fine **[offline]**.
- To look into a crash: the runner's `data/7952987A/crashes.log` has the address, registers and stack of each; the image is
  `cache/images/larp-image-<hash>.dll` (RVAs match), disassembled with capstone. Compare `+0x…` across runs first.
- **A modded Forza car can have its engine only at the driving detail (2026-12-29).** A ZR1 mod's `engine_a__slod` (showroom) had 2,436 triangles left, its `engine_a` 303,943; the converter takes the showroom's
  and got an empty bay. `forza::without_emptied` takes the driving one when it has 5,000 triangles or more and ten times the showroom's. The game's own ZR1: 23,637 against 3,907. A change in how cars are read needs a new
  `Forza.Version`, or the app keeps its earlier reading. The engine is painted like the car, so the hood cut out of the body took the tops of the turbos along **[game]**: its parts are named `MOTOR` now, and
  `cut::open` leaves them alone.
- **Outside paint made like a place in the cabin [game, 2026-12-29].** The Thrax's outside meshes have a white 4x4 picture (`e2a94fec5fcbceb5`) where most cars have none (`5d7a3a87cc19967d`), so they didn't count as `bare`,
  and every new part took its finish from a cabin mesh (UV set 29 below 0). Up close all looked right; with a 300,000-triangle engine beside them the doors, hood, wings and tyres' surroundings were gone at 25 m. `WHITE` counts as
  bare now, `surface` prefers a place outside for paint, and an engine is thinned to 50,000 triangles (`ENGINE`, forza.rs). To look at a built or stock model: test `what_is_in_the_cabins_meshes`.
- **Lamps on doors [game, 2026-12-29].** The Thrax has `indicator_lm/rm` on its door mirrors; the ZR1's front side markers were hung there and swung out with the doors. `car_convert::beside`: a lamp on a door is only for a
  lamp of that door. Seen after: they stay on the bumper with the doors open, and aren't too bright at night.
- **Converted cars have no reversing lamps [game, 2026-12-29].** The ZR1 on the Thrax reversed at 20 m/s at night with nothing white lit: none of the 11 converted cars looked at has a part or a point of light on a `reversinglight` bone.
  Why (names in Forza's files, or how they are read) was not looked into. `glow::plan` lets indicators and brake lights shine through a neighbour's glass; reversing lamps would need the same.
- **int3 at image+0x1330A44** (image `b99f876b74d4a77f`; the launcher says "Corrupted or truncated .rpf archive"): the game reads an archive in 64 KiB pieces and unpacking one failed
  (0x13308E0 reads, 0x1330A50 unpacks). Not the signature check. So the bytes were wrong: a damaged file, or a small install read past our loader (its holes are zeros, which don't unpack).
  From a user's screenshot of 2026-12-29, cause there not known **[offline, disassembly]**.
- **Two caches said "unchanged" after vicerpf was fixed**: `archive_signatures` in mods.json (inputs only) and the app's
  `SameInstalledPackage`. Both know the writer now: raise `WRITER` (`mods.rs`) and `Vicerpf.Writer` together whenever the same mod would be
  written differently. The Mod Manager then offers **Build again**.
- A map file lists the ids of the type files it needs, in an array beside its header (`more_ids` in vicerpf
  `src/pso.rs`). An entity whose archetype comes from a type file not on that list is probably not drawn **[assumed]**.

## Cars

- A vehicle's body is one model skinned to one bone per piece (parts.rs). Parts are moved, removed and
  replaced, with recipes naming the parts (model name64 + bone joaat). Car model edits were proven in game on
  2026-12-11 (findings); check the findings and changelog before assuming any one feature was seen in game.
- Forza Horizon 6 cars: `.carbin` scene + `.modelbin` bundles in the car's zip (forza.rs) **[offline]**.
- Forza factory liveries (2026-12-18): 208 car zips of `media/cars` (707 files there) have `Textures/Livery/Swatches/*_Livery_*` pictures,
  75 of them with glass livery models too. The livery meshes are in `*Livery*.modelbin` files (on BMW_98_325iFD_89 on
  in the stock scene, no upgrade), material `carpaint_default/livery_sticker`, bucket 56; their first UV set lies on the
  material's `...\textures\livery\swatches\..._basecoloralpha_....swatchbin` (BMW_98_325iFD_89: every mesh's
  triangles land on artwork of that sheet; 1024 square, 37% clear) **[offline]**. Until 2026-12-18 `look` made them
  Paint: opaque body-coloured panels over the windows, no picture. Now they are a "Livery" group with UVs and the
  picture embedded in the .glb, `car_convert` gives them the finish `livery`, and `part-build` prints them into the
  donor's 0x412DA645 geometry (as livery.rs) with the plan's `livery` texture. fl3 (BMW on futo, the cars at the spawn
  distance: futo_mid) and fl4 (one next to the camera: futo_hi) show door logos, window banners and quarter-window
  stickers in place with the glass around them clear **[game]**. Evidence `2026-12-18-run-fl-forza-livery`.
  NIS_Skyline400R_96 has livery files but got no livery part (why not checked; likely not on the stock car).
- Small parts went missing at a distance when the LOD had "no room left": fixed in 0.4.1 **[game]**.
- A converted car's parts open (doors, bonnet, boot) only when the source has them as objects of their own, named so
  (`car_convert.rs` `opens_with`, test `only_separate_parts_open`). A joined mesh / .obj export opens nothing and its
  paint can come out patchy (wrld, 2026-12-16; the same car as a .glb in parts came out right) **[game, a user's report]**.
- A converted finish is plain on purpose: `parts.rs` gives every vertex of an added part the donor's one UV point for
  that finish, so a converted body's UVs are all at one point until the UV Editor lays them out (Flatten)
  **[offline]**. Part-build files are the stock virtual block plus a grown physical block with a `VCSVIRT` tag;
  `vicerpf convert <entry> --from <file>` reads such a file with the archive's textures, and `model-uv`/`model-uv-read`
  work on it in place, tag kept **[offline]**.

### Lamps and lights of cars (0.6.1), 2026-12-19, all **[offline]**

- Where a lamp's light is kept, all in `packs.rpf/packs/base/data/vehicles/vehicle_metadata.rpf`: recipe -> its part
  `_0x0CAEF606` -> light record `_0xDA592D57` (list `DD466DFE` of groups) -> group `_0x865400AA` (name, slot, list
  `804FDCA7` of lamps) -> lamp (name, bone `079BABA7`, light model `Archetype`, which of its lights `066532DD`, turn,
  place) -> `am_lights_proxy.ztyp` (`018A3B1B`: 55 light models) -> `Extensions` 0x7AF058F7, `10579DF2`, a list of `_0x76402C3C`:
  colour `5BDC13E3`, `intensity`, reach `CC6806E8`, inner and outer cone `455C3938`/`F8D9E344`. Groups and records are shared by
  many vehicles. 12,679 of the 19,213 lamps counted over the cars name a bone the car hasn't got. A lamp shines along its own -Z.
- So moving a lamp's bone moves its light, for add-on cars too. That the game does so is UNVERIFIED.
- **The lamps' light (2026-12-22) [game], `Services/NightLights.cs` ("Generate lights").** A light's `3593C602` (u64) is a picture of the texture stores,
  BC6H, that it shines: 64 of them on vehicle lights (headlights 17, with the cut-off; tail, fog, reversing, drl, neon others); 0: a plain beam.
  `CC6806E8` is joaat("falloff"). Lamps are named by what they do: 5D4B97DB/A00944D4 left and right low beam, 4A73392D/AEB7B5CC high (futo 11,000 and
  27,000, comet7 11,000 and 31,000). Measured with rig `beams.lua`: a car on the lot at 23:00 seen from 20 m above, lamps on less lamps off (the player
  gets in by the game's own way; the low beams come on by themselves about 10 s later; `vehicle.lights` makes the lamps glow but throws no beam).
  Best for both cars at once, no tilt: colour as it stands (linear) x power x picture / d2 x (1 - (d/falloff)2)2 x cos, the picture as wide as tan of 1.2 x
  the outer angle, a cone that ends softly at 0.48 to 0.68 of it. Explains 0.88 (futo) and 0.79 (comet7) of the light added. **Not settled:** the
  brightness (the two ask for 52 and 17 per 11,000; half a degree of the car's lean changes it by up to half): 30 is taken. High beams, tail and the rest are drawn
  by the same rule but were not measured; the pad's RIGHT did not change the futo's beam. Evidence `agents/evidence-2026-12-22/night-lights`.
- Slots of the groups: 78AC02BC headlights, F2F2C98B tail, 998545C4 clusters, 3BFDCA20 brake, FCB5CE0A rear indicators,
  2FC72B89 front indicators, FD337276 reversing, 63A0C8BF plate, 2CAAD537 daytime, 00C86367 fog, 3709387E markers, 7F93C8A3 middle
  brake, A7A65C7F middle indicators, F3708993 interior, 288EA1F3 boot, 67F6B0FE door, 3DEC12D2 dash glow, C1A61532/0EE698D4/
  FB11F65C/2F218D26 neon, AAA63C6C wheel lights, 54CCDEF5 roof, 636FB8FE truck bed, 6A05BC23 navigation/strobe, 1A36725F fixed
  cabin lights, 3925A1D1 aux, 84D57723 sirens. The names are ours, told by the bones.
- The Lights tab (`Views/PartsPage.Lights.cs`, `Services/Lamps.cs`) moves the bones in the model (`part-build`'s `lights`) and
  writes colour, power, reach and cone as copies of the lights under new names, in copies of their groups, which only that
  vehicle's record names (`.vcsadd`, below). An off lamp has no bone the game finds (backend `shine.rs`,
  test `a_lamp_that_is_off_is_not_found`).
- Forza's own lights: `Lights.bin` (0xDEADBEEF, 1, models, lights of 76 bytes) and `LightPresets.bin` (LDFB; field 0 = 1:
  a beam, 2 beam colour, 17 glow colour, 3 reach, 5/6 cone). Kinds: 13/71/37 headlight, 17 high beam, 15 daytime, 70 front/side
  running, 18 fog, 48 rear fog, 69/32 tail, 0 brake, 1 reversing, 47 plate, 20/21 indicators, 49-52 emergency. Those of all
  705 cars are read; a converted car's lamps shine from there, else from the middle of their glass.
- Skeleton of a drawable (+0x18): bones +0x28 (0x50 each), inverse bind +0x30, local +0x38 (floats 3, 7, 11, 15 stay),
  parents +0x40, count +0x6C. `<lamp>_glass` is a child of `<lamp>` at 0,0,0.
- Lamp glass is shader 389206d1. Vertex stream 24's third byte is the kind of lamp (headlight/fog 04,
  tail/brake/reverse 05, front indicator 06, rear indicator 07, marker 08, else ff), stream 25's first byte the tint
  (clear 02, amber 0a, red 0e); its last byte is unknown. UV (0.315, 0.425) of picture 70fdc96dc6b44b63 is a smooth spot.
  Some cars also have an emitter shader, 29648098.
- The converter's finishes `lamp:red|amber|clear` put such glass on the donor's `*_glass` bones; `part-build`'s `lights`
  move the bones; `part-scene` lists them. Lights go to the median of their glass, so one high brake light doesn't
  pull the others.
- Forza's lamps: `glassL/RHL_a`, `glassL/RTL_a`, `glassCHMSL`, `bumperFSideMarkers*`, `fendersSideMarkers*`,
  `bumperFTurnSignal*`, `plateLightUS*`; materials `glass/glass*`, `lamp/emitter*`, `reflector/reflector`.
- A body's plastic names a 4x4 picture of (0, 255, 127): no colour. `vehicle-finish` shows it as dark plastic.
- Forza's materials alone don't tell a lamp: modified cars use lamp glass for side windows, mirrors and black trim. The place decides too (3,581
  lamp meshes of 57 modified cars looked at). A mod's author takes a mesh off by giving it no size (`Mesh::nothing`), or empties the
  file (7,364 bytes): a car without side windows is meant that way.

### Surfaces of a vehicle's model (0.6.1), 2026-12-19, all **[offline]**

- The last byte of vertex stream 24 picks one of 256 surfaces: `vehicle_metadata.rpf/_common/presetmaterialtemplate.zmt`,
  template 0x73F6267C, 256 slots -> `materialpresetpalettes` (763) -> `materialpalettes` (102). `tintnames.zmt` "caR" has the joaats
  of 256 names for them.
- What some are, by those names and by what wears them: 06 body chassis, 09/0a/0b plastic smooth/satin/chrome, 0f exhaust pipes, 10 exhaust
  manifold, 13 engine paint (on 125 of 143 cars), 15 engine cables, 1e rubber, 20/21 caliper/disc, 22 mirror, 23 tyre, 28/29/2b/2c/2d
  cabin plastics, 2a/2e/2f/30/37 leather-like, 31/32/33 carpet, 34/36 fabric, 3a springs, 55/56 gloss/matte plastic, 5b stainless,
  5e/5f grill, 80 headlight housing, 8b fuel tank, 90 fan, 93 belt, 98/a5/a6/a7/a8 engine aluminium/carbon/stainless/plastic/
  cover, 9c/9d hoses, a4 radiator housing, fb wheel cap. Chrome: 0b, 0c, 11, 39. Metal: 0f, 10, 16, 17, 18, 1d, 1f, 27. 12 is not a metal.
- A body material can have pictures of its own, which then show through converted paint: 23 of 327 vehicles on the paint mesh the converter
  takes, 84 on some body mesh (test `materials_of_the_body`). The converter takes a paint mesh without them where there is one (`bare`).
- The bytes beside it are by far most often `[0, 0, 0, id]` and `[0, 128, 128, 63]`; paint (00) has `64, 128, 128, 155` and `63`.
- `car_convert.rs` `FINISHES` (23) are these, with the words in material and part names that choose one. That each looks like
  its name in the game is UNVERIFIED.

- **On the dyno (2026-12-22, [app])**: `part-scene` hands these numbers on, a byte a point, in an accessor named by a primitive's `extras.surfaces` (body
  shaders only; vicerpf's glTF gives all of them the paint's colour). `Services/CarSurfaces.cs` says which number is what; a number it doesn't know
  is black plastic. The roughness and metal are near `materialpalettes` (preset field `2CC72F7C`: metal from/to, roughness from/to); the
  preset's `5CFFE5E0` is an `albedopalettes` colour of what is worn (rust brown, primer), not the surface's own, which comes from the recipe: not read.
  A saved converted car was all in its paint before this (Silvia on penumbraff). UNVERIFIED which of 06, 08, 89 and de the game paints (shown painted).
- **The paint shader's picture (`C8E8C282` of 4AA38282) is no colour (2026-12-22)**: 310 vehicles name a plain one no store has; the rest are bumps, dirt and holes
  packed in channels (`162c3ae4..`, `6661cc66..`, `e7eecdd4..`), or stripes: `9516591515734bbe`, dark green with pinstripes, is shared by 8 (comet7, sugoi,
  hermes, windsor2, elegy, sandking..), dominator9's `52962118499c09c2` is flat grey with alpha 0 above and 255 below. **[game]**: the owner's GT-R on dominator9
  is one colour, comet7's body has its recipe's paint. The app drew it as the colour: hood and bumpers grey, doors red. `vehicle::finish` now takes it
  off (but for the plastic's (0, 255, 127)). What switches the stripes on is not known.
- dominator9's panels are there twice, one side facing in, in the same place (2,904 of 2,904 on the hood). With both sides drawn the inner ones come through;
  the dyno draws such a mesh from its front only (`CarSurface.IsShell`).
- A wheel's axle is measured from its shape (`DynoRoom.AxleOf`): with the owner's camber (8.8 and 6.9 degrees) the tyre's top swung 22 to 47 mm
  sideways when turned about x, 0.1 mm at most about the measured axle.

### What converting four more Forza cars showed (2026-12-27: RX-7 on growler, 911 GT3 RS on comet7, Aventador SVJ on zorrusso, M5 CS on animus)

- **`bonnet` is the lid over the engine and `boot` the one over the luggage, wherever they are.** With the engine behind (comet7, zorrusso, thrax, italirsx, cometretro)
  `bonnet` hinges at the back and `boot` at the front. By name, Forza's front hood went on the hinge at the back and opened inside out. `opens_with`
  (car_convert.rs) takes the lid at the same end of the car; the app names them engine lid and front trunk, and puts such a car's hoods into the trunk's options.
- **Pop-up headlights**: Forza keeps them shut and says how they open in animations, which aren't read. In 37 of 705 cars the lamp's own reflector or lens, on a
  headlight's bone, looks 20 to 70 degrees up when shut: turning the lid until it looks ahead raises it (`Facing`, forza.rs). Two Corvettes turn over by 180. `--lamps-shut` leaves them.
- **The wheels' height**: Forza's file has the suspension hanging. Low cars whose tightest arch leaves over 8 cm get their wheels up to 3 cm under it (the SVJ stood 9 cm
  too high). Only cars up to 1.26 m high: trucks, rally and desert cars are meant to stand so (40 of 705 have such gaps, 6 of them low cars).
- **Parts named "antenna"** are dropped only when they are whips (over 15 cm high, under 7 cm wide): the M5's fuel flap is in `bodyAntenna_a`.
- **Paint in the inside list**: outside paint that only finds room in the cabin's mesh (list 2, not drawn from beside the car) now counts as not fitting, so the car is
  made lighter (`crowded`, parts.rs). VICS's `astray` counts only what isn't `crowded`, and stops at half. The R34 on ruiner: 81 %, nothing left in the inside list.
- **The driver goes to the model's cabin [game]**: the donor's driver, seat and wheel bones move along the car by as much as the two steering wheels differ (`ahead`, driver.rs;
  `Plan.ahead`, parts.rs; `DriverAhead` in vcs-parts.json). Moving the model's wheel and seats to the donor's driver put the RX-7's driver in the dashboard.
- **Lamp glass has two namings**: `taillight_l_glass`, and `taillight_glass_l` on zorrusso and others. `lamp_of_glass` (parts.rs) and `LampBoneOf` (app) know both.

### Where a car is heard from (2026-12-27, 1.0.2.1; addresses are RVAs of game_scarlett_master.exe)

- **The engine is heard at the bone `engine`** (id 0x78; 0x8ba2d0) **and an offset, the exhaust at the car's origin and an offset, not at its bones [game]**. Both offsets are in the
  engine's object (first byte 139, table 1f59393d72ae05bb): three floats x, y ahead, z up at +16 (engine) and at +32 (exhaust). 253 such objects; 236 have 0, eleven (0, 0, -0.5), and
  1183584f, 21885b96 (0, -3.5, 1), e484e505 (0, -5.5, 1), c04c6c4c (0, -3, 1), 9f55fdb5 (0, 1.5, 0), cafeb768 only for the exhaust. The owner's Corvette borrowed 1183584f, so
  both came from the back. The rest of +48 on (-200, 60, 165; -200, 45, 160) reads as the cones of the two: how much quieter, and from which to which angle.
- How it was measured (`rigs/where.lua` with KIT_WAV=1, a tone of 750 Hz for the engine and 1,620 Hz for the exhaust, left ear less right ear from the side, + is the front):
  offsets as they were -13 | -23 dB; all bones but the wheels and seats 15 m ahead +27 | -23; exhaust offset (0, 10, 0) +7 | +35; both offsets 0 +7 | 0, the same with the exhausts' bones
  15 m ahead; exhaust offset (0, 1.17, 0.63), where the Corvette's exhausts are, +7 | +7. RX-7 on growler: engine +6, exhaust to the rear right, where its pipe is.
- 0x8bad70 does fill places from the bones `exhaust`, `exhaust_2`.. (ids 0x68 to 0x77); what they are for is not known.
- **`place` (sounds.rs)** writes them: `places` in the sound plan, `Places` in sounds.json (`SoundEdits.PlaceAsync`), the middle of the exhausts that are on, at every save of a converted car
  or one with moved exhausts (`ExhaustPlace`, PartsPage). The engine's goes to 0. Not where another car has the same engine object, as it would move for both.
- The app has the bone as a place, `Engine sound`. The converter puts it at the middle of what has an engine's finish or name (`engine_of`, car_convert.rs), or at Forza's engine
  smoke when that is over 0.5 m from the middle (the ZR1's is by the windscreen).

### Which mesh a converted part goes into (2026-12-22, the owner's Silvia on penumbraff)

- **Materials differ in more than their colour.** UV 28 picks from the shade sheet (346394EA), the masks (7D4F12E2) and the small bumps (84C69350) at once. Its right
  door was in a material with the same shades as the driver's door but the bump sheet `9fdffaaf..`, which at the paint's place (0, 0.99) is (66, 163, 233): a tilted
  normal, another white. Its window rubbers were on `0ed11ec1..`, white (255) where it is plain, where the body's `162c3ae4..` is (128, 128, 0). `Skin` has all five now.
- When the body's meshes (65,535 points each) are full, the next parts go into a mesh the old body left empty, which gets the body's material (`vacant`, `glow::dress`).
  No stock list of meshes seen has two of one material (penumbraff), so such a mesh gets a copy of the material (`graft`). That the game needs that is UNVERIFIED: the
  run that seemed to show it had the next cause.
- **The game doesn't draw cabin meshes from the side [game]**: a mesh whose points are the cabin's (UV 29 u below 0; penumbraff_hi geometries 23 and 24, sun visors and
  door cards) was drawn from the front and up close (3 m), and not at 90, 145 and 270 degrees from 5.6 m, whatever was in it: the right door, both mirrors and the turbo were
  gone. The same parts with the same material in geometry 17 (an outside one) were there from every angle. How the game marks such a mesh is not known. `cabins` keeps
  what is outside out of them. Evidence: `agents/evidence-2026-12-22/silvia`.
  Until 0.7.0-linux.11 `cabins` was only asked once the finish's own mesh was full. lasso_mid has black plastic (07) only in a cabin mesh, so a Tourer's grille,
  bumper openings, plate recess, arches and window trim went there: 5 to 12 % of what is seen of `_mid` (what the driving camera sees), 1 % of `_hi` **[offline]**.
  The owner saw holes in both bumpers, at random, while driving **[game]**. `out_and_in` now parts what is outside from what is in the cabin first.
  That was the smaller part. Still holes in linux.11 **[game]**: up close and at `_mid` the meshes come in three lists, and stock lasso has both bumpers, hood, wings and body in list 1,
  doors and glass in list 0, only the underbody and cabin in list 2 **[offline]**. The Tourer's front bumper and hood were in list 2 of `_mid`, 24 % of what is seen from the front of a
  `_hi` built anew. `Level::home` puts the list before the likeness of materials: 0 % from the front and back, 1 % (the hubs) from the side **[offline]**. What overflows makes the car
  lighter (`stray`), down to half, rather than going into the wrong list.
  The far skin has 6,000 triangles always (`SKIN`): with as many as lasso's 2,500 it was crumpled.
- Surface 13 (engine paint) has the recipe's engine colour and its chips: wipers with it came out white and chipped. Forza names some wipers' material so.

### Which surfaces wear (2026-12-24, **[game]**)

- A board of 32 plates, one surface each, over a converted GT-R on zion2 (`agents/test-kit/swatch.py`, `rigs/swatch.lua`), clean paint on, dirt 0, in four
  colour schemes (931D854C, 65806164, D2C642A6, B4B288A3), alike in all four: **13 and a8 flake to bare white**; 0f, 11 and 17 are blotchy; 16 and 98 only grainy.
  Whole: 00, 07, 09, 0a, 0b, 0c, 10, 12, 15, 18, 1d (copper), 1e, 1f, 25, 27, 2d, 39, 55, 56, 5b, a4, a5, a6, a7. 90 is nearly white.
- Clean paint doesn't stop it: the place on the shade sheet (UV 28) moved to the paint's flaked the same in 931D854C. How a car looks is
  picked at random when it spawns, its colour even within one scheme (65806164 came grey, then pink), so one clean picture shows nothing: compare
  surfaces side by side on the same car (the board), or several spawns of each build (`rigs/schemes.lua`).
- `PartFinishes` therefore gives metals 5b, a6, 27 or 1f, 18, 10, chrome 0b, 39, 0c, engine metal 10, 16, 98, engine paint a7. A list with a plastic at its end
  takes that before it makes the first one, so the metals have none. Mods saved with the old lists get the new ones when saved again (`Earlier`).

### The marks beside a surface's number (2026-12-24, **[offline]**)

- A point's stream 24 is (a, b, c, surface) and stream 25 (d, e, f, g). Most of the stock paint has (0, 0, 0, id) and (any, 128, 128, 63 or 155);
  near edges and creases the others change along the panel. A new part took all eight bytes from one point, the first of its surface: on 105 of 142
  cars a marked one, so the whole new body had an edge's marks (`marks_new_paint_takes`). dominator9's is (136, 0, 0, 0, 157, 128, 184, 63).
- The converted Mustang GT on dominator9 was blotchy at the nose **[game]**; the M4 GTS and GT-R, whose points were plain, were not. Its pictures' place, wear, dirt
  and the material's constants were the same as theirs: only these bytes differed. `unmarked` (parts.rs) gives new body parts the plain ones when clean paint
  is on. That this ends the blotches is inferred: not seen in the game yet.

### Black or yellow shade around converted cars: a second count of vertices (2026-12-26)
- A geometry's vertex declaration has its **count of vertices at +0x138, bits 10 and up** (the low 10 bits stay as they are). It is what the
  streams have in 2,944 of 2,944 stock geometries (all 1,941 wheel models, eleven cars' models) **[offline]**. `mesh_store::write` didn't know it.
- With too low a count there, the game's bounced light goes bad while the model is near: noisy yellow on lit ground and paint, pitch black in the
  shade, on every car around it; gone a moment after the car is deleted **[game]**. It showed with rims finer than the stock one they replace: only
  their `_hi` model does it (`_mid` and the farthest alone were clean), and rims with fewer points than the stock one never did.
- It isn't the number of triangles: 12,000 were bad and stock rims go up to 17,844; with the count right 46,000 are clean **[game]**. Nor vertex colours,
  bones, tangents or the grain (each tried alone). FurrVI's car was clean until it wore our rims.
- Fixed in the writer, and `vicerpf mod install` puts the count right in any model it installs (`model::recount`, WRITER 6), so mods made before are
  repaired when they are installed again: the same mod folder was yellow and black before, clean after **[game]**.
- Before that, and apart from it: outside parts have to be in list 1 of a level and the cabin in list 2, with tangents as the game's; else the car itself has black patches.

### The tangents of a vehicle's mesh (2026-12-26, **[offline]**; ours made so look right, **[game]**)

- The plain one (slot 9 or 11, three 10-bit numbers) runs along UV set 29; its top two bits are 3 where the bitangent is on its right. The packed one (slot 4, format 0x29: bit 31
  set, bits 20-29 the angle, bit 30 the side) runs along UV set 28, its flag means left. Props have only the packed one. Both are square to the normal at every vertex.
- UV set 29 is the grain: 0.15 repeats a metre on bodies, 0.36 of the model's width on wheels.
- Rims have no ray-tracing copies in `core_bvh4`; bodies do (add-ons of ours need the pool 7eb40e0f raised for theirs: not done).

### A livery in the paint of a converted car (2026-12-26, **[game]** runs n6 and n7)

- The paint draws a livery through UV set 30 and the last byte of stream 25 (0 takes it, 63 none). Written on the paint of a converted Wraith, our own livery and the donor's stock
  "Redi Racer" both show, on doors that open as well. The bare paint keeps its colour where our mask has red 128. Checked near only, not far off or dirty.
  Where two views meet, corners are doubled (1,900 to 2,700 a mesh on the Wraith), so a converted car leaves 6,000 corners free in each mesh of paint (`LIVERY_ROOM`): in a full
  mesh 1 % of the paint showed strips of the whole picture and 8 % ran into bare paint.
- **A recipe wears the first part of each livery slot** (`805D8F10`, `46268FEE`). Most recipes without a livery list a shared part of common_vehicle.zmt there that stands for none
  (1,712 in the picture slot, 4 in the other): a livery added after it isn't worn. The app takes those out and puts its own first (`VehicleData.Liveries`, `Liveries.WearAsync`):
  a converted dominator9 spawned by three of its recipes, with no livery put on by hand, wears it **[game]** (runs n8, n9; 435796FE, 251BC33F, ED70C929).
- `vehicle.item(car, <part>, true)` puts a livery on a car that stands there.

### A far model as one closed skin (`parts/shell.rs`), 2026-12-26

- Stock dominator9's farthest body has 4,828 triangles and no gaps. Ours had 7,852, and up to 8 % of what is seen from 8 sides was the inside of something. The new one, made of
  2.5 cm cubes, has 6,541 in all and next to no gaps **[offline]**; at 14 to 55 m it looks whole **[game]**.

### Lamps that flash (2026-12-26, **[offline]**)

- Numbered `siren<n>` bones are only on ambulance, ambulance2, buzzard, crake and polmav. Police cars have mounts (`siren_grill_bar1`, `siren_roof_round_1`), and their light bars are
  parts of their own. So a converted police car flashes only on an ambulance. The flashing itself wasn't seen: the test scripts can't start a siren.

### A converted car in a crash, and how far a wheel goes out (2026-12-26)
- A converted car (Wraith on dominator9) after two hits into a truck (14 and 26 m/s) and one backwards (22): nothing tore, doors and trunk still open, plates stay. The hood is pushed
  and stands off a little; the body itself doesn't dent, where a stock hood (elegy, 14 m/s) bends **[game]**.
- Why: all our vertices are on bones in stream 33. In a stock car (dominator9) every panel is in cells, and each bone's in **one piece of the cage** only: `bodyshell`, `chassis`, `interior` in the first, `bonnet_mesh`,
  `boot_mesh`, both bumpers, each door with its card, each arch liner in one of their own; lamps in front, suspension, pedals and roof parts on bones. The cell gives the vertex's place to 0.1 mm, up to 3.7 cm off
  where it is outside the cage (on its wall) **[offline]**, `held.rs` `what_is_in_the_cage`.
- So ours could dent only if the cage were stretched to the new body, with all that is in it (kept stock vertices of all three models, the held list) written anew. Not tried. Half of a panel in cells would tear.
- **Further out**: spacing `161B797E` and offset `534C819F` both count whole, for each wheel. Measured on comet7 from behind: options of 0+10, 10+10, 0+30, 10+30 and 10+19 cm moved each wheel 10, 20, 31, 41 and 30 cm **[game]**.
  (FurrVI's "half the spacing" is wrong.)

### What a vehicle's farthest model says about its bones: held list, damage cage, part matrices (2026-12-25)

- **The held list** (`parts/held.rs`), in the farthest model only: 48 bytes a bone, in the bones' order: +0 u32 `parent << 16 | kind`, +4 its part of the vehicle, +8 u16 its cell
  of the damage cage and 3 x u16 its place in that, +16 place in the vehicle, +28 tag 0xD418625E, +32 its turn (quaternion). It agrees with the skeleton on 80 of 80 stock
  vehicles **[offline]**. Once the cage is in use (a kerb is enough) the game goes by it: a plate, lamp or seat moved in the skeleton alone jumped back.
  With the list written too both plates of two cars stayed after a 1.3 m drop and three hits **[game]**.
- **Its kinds** (56 vehicles): bit 1 it has a cell and a part, 2 it is on what opens or comes off, 0x200 it rides on its parent as one piece, 0x400 a part's own bone. The
  first of a chain that rides has a cell and a part (0x201, 0x203), its parent never rides; all below have neither (0x200, 0x202). Without exception but `chassis_dummy`.
- **The game climbs to the first that rides and takes its cell without a look.** A bone outside the cage was written as 0x202 under one that doesn't ride: cell 0xFFFF,
  a read at image+0xC17787 (once +0xC17790) about 2 s after the car appears, in 4 of 6 starts **[game]**. Read in the image: 0x3D4F945 the climb, 0x47F2E90 the cell of a record, 0xC17450
  the reader. Now such a bone is 0x201/0x203 with the nearest cell, held by its wall, and what is on it rides: 6 of 6 starts clean, 72 cars, and plates still in place after the drop and three hits **[game]**.
- **What a cell does to a bone** (image+0x52A6D60, read 2026-12-27): the bone is put at the place in the *bent* cell itself, not moved by how far that went (that is a second way, with flag 2 at the
  cage's +2, 0 in the three built cars looked at). So a bone past the cage's wall jumps to the wall at the first knock, and one on a body that is on bones leaves it: in a simulated knock of 5 cm plates went 21 to 26 cm,
  `brakelight_m` 20, rear lamps 4 to 12 **[offline]**, seen by a user as plates and red glass out of place after light damage **[game]**.
- **A bone that stays with its parent**: kind 0 (2 on a lid), a part, no cell, as `chassis` is in 56 of 56. All four callers of the above look at bit 1 and pass it over. It must not ride: the climb would find no cell.
  Lamps that don't ride break by sample points of their own (0x3D4FA02). `held.rs` `still` writes the body's bone, lamps, plates, bumpers and what is on lids so where the body is on bones: 0 of 54 leave it in the
  same knock, and all 232 vehicles keep the rules above **[offline]**. The lids' own bones (0x400) still go by the cage. Plates and lamps stay **[game]**.
- **The collision is dented too** (2026-12-28). In the header that has the held list at +0x20 (a list each 16 bytes): +0x80 pieces (12 bytes; +4 u16 the bone, +6 its piece), +0x90 records of the collision's
  parts (48 bytes; +12 u16 the part, +14 u16 the piece in the low ten bits, 0x400 it bends, 0x800 it is on what opens; +32 u16 its points, +34 u16 the first of them in +0xA0), +0xA0 cell and place of each point
  (0.01 mm from the bound's own), +0xC0 by part its record or 0xFFFF **[offline]**. Read in the image: 0x47E5750 pairs parts and records, 0x52A7BD0 takes those with 0x400 for a dent, 0x491EC0 puts the points where the
  bent cells are; without 0x400 the shape stays and goes with its bone. The boxes at the door hinges are so in stock cars.
  On a body that is on bones the hitbox so left what is drawn: up to 49 mm in a simulated knock of 5 cm, 32 of 36 parts bending; with 0x400 off (`to_keep_shape`, all but the seats) nothing over 1 mm **[offline]**.
  Seen by a user as a hitbox ahead of the car or inside it after a crash **[game]**; the cure isn't seen in game yet.
- **What has a cell hangs only on what has one, or on `chassis`** (232 of 232 stock vehicles). The game works out a bone's place on its parent from where the cage put the parent, and passes over a parent without a cell. linux.16
  wrote `interior` so: the seats (0x407) on it went up by its height, 0.42 m on lasso, and the driver's head came through the roof after a hit **[game]**. The cabin keeps its cells now, and `keeps_the_rules` looks for it.
- **The damage cage**: three lists of (address, u16 count, u16 room, u32): corners (12 bytes), one a cell, cells (32 bytes, eight u16 corners first, the first axis the slowest).
- **How a car's collision is built** (2026-12-31, all 327 vehicles read, code read too): fragment +0x10 -> +0x20 is a composite (type byte +0x10 = 6; pieces +0x70, matrices +0x78, flags +0x88 of 16 bytes, tree +0xA0,
  count +0x98), the children at +0x28 (80 bytes) point to the same pieces. Of 18,242 pieces 14,748 are type 4 (points and triangles, median 16 points, most 736), 2,154 type 8 (wheels, brakes), 858 type 3 (boxes), 482 type 5.
  Type 4: points i16 +0xB0 (count +0xD0), the same moved in by the margin +0x78 (count +0x84), step +0x90, middle +0xA0, margin +0x2C, triangles +0x88 (count +0xD4; 16 bytes: 4 unknown, 3 points u16 (15 bits), 3 neighbours u16: right in all).
  +0xC0 counts and +0xC8 lists (u32) of the outermost *inset* points for each of the 8 directions (bit 0 x, 1 y, 2 z negative): exact in all 4,335 checked; 1,360 pieces (byte +0x11 = 0x41) have none.
  Code: 0x50A8040 gives the outermost point in a direction from those lists, 0x29C7E0 brings two pieces together and adds their margins. So there a piece counts as the convex hull of its points, dents and all. New points need new inset points, lists, boxes, trees.
  Triangles: 16 bytes: how far each of its three edges stands out (a byte each: angle / pi * 255, rounded down, 0 for flat or inward, 255 for an open edge), 0, 3 points, 3 neighbours.
  17 % of the pieces are open, many are dented. A dented one (40 %) has at +0xF8 `{n, n, points, n, n, inset points, ptr, ptr to the piece, u32, f32}`: points of its own and, at +0x20, two meshes of 0x60 bytes
  (box +0x10/+0x20, corners u32 +0x30, triangles +0x40, count +0x48). At +0xD0 behind them can be pairs of u16 with a float: not known what of. The composite's box is that of its pieces' boxes, to 1e-6; its tree is
  i16 boxes in it, each branch before its two (index = how many nodes with them; leaf: the piece). Not known: what tells the three chassis pieces apart, type 5.
  The game's own fit: median 3 to 14 cm between body and collision on 8 cars (rays from five sides).
- **A hitbox for a new body** (`hitbox.rs`, 2026-12-31, **[offline]**): the old body's box onto the new one's, then what each side still differs by, evened out over 12 cm. On game cars with one another's bodies: 4 to 6 cm
  (15 cm with the donor's own). Following the body more closely than that made it worse (8 cm) and folded thin pieces. Not lower than the donor's. A GT86 on growler: 9.2 to 4.0 cm. The add-on models emptied for a new body keep
  their own small pieces (elegy's kits have one each).
- **The parts' matrices**: 64 bytes a part of the physics (groups at +0x20, 0x70 each; children at +0x28, 0x50 each), each its bone's place in the vehicle.
- **Stream 33 of a vehicle's vertices** says what each follows when the car is dented: a bone (0x8000 | bone, its place there in 1/8192 m) or a cell. Moved or new vertices
  need it written anew (`mesh_store.rs` `rebind`), or they go to their old place.
- Three numbers of a skeleton at +0x60 are its own: no two of 89 stock models share them, and the three levels of a part have the same. An add-on car has new ones (`own_skeletons`, model.rs).
- Eleven cars have the front plate on a small part of its own with its own bone `plate_f` (elegy_bumpf_00_platemount, comet7_platemount_f, dominator9): emptied, it still held a
  plate in the air. Its bone is made a thousandth of its size.

### Lamp glass, plates and paint kinds (2026-12-25, **[offline]** unless it says otherwise)

- Lamp glass, stream 25: the first byte is the tint, the last its strength. Median of the stock's: clear (04) 6, red (05) 25, amber (06) 18. Ours had all far too strong.
- **The kind of paint** is a part for each of the three layers (`C22B0BD3`, `1FD596CB`, `DD9E4400`); 3,778 of 3,879 recipes have exactly one a layer. Chrome in blue seen **[game]**.
- **Plates without letters**: seven dealers' signs' styles have no record for letters. An own picture on one shows alone **[game]**. 240 stock versions have a plate style and no holder, so the
  holder may be left out **[game]**.
- A model's own panel is often 2 to 6 mm in front of where its plate was, and came through ours (Wraith, **[game]**). `car_convert/plate.rs` moves the plate out by as much as uncovers it, up to 2.5 cm.

### The driver (`car_convert/driver.rs`), 2026-12-25

- The bone `steeringwheel` (221 of 327 vehicles) is in the middle of the wheel, its y goes down the column. From the seat bone: 35 cm ahead (21 to 57), 33 cm up (143 cars).
- Forza has the wheel in `steeringWheel_*.modelbin` (518 cars) or inside `steeringColumn_*` on a bone like `boneSteeringWheelSpindle`; 15 cars have none. Seats are `seatL`, `seatR`, `seatF`.
- The model's wheel is moved, turned and scaled (0.85 to 1.25) onto the donor's and hangs on its bone, the front seats go by up to 20 cm. On two cars the hands hold it, and its spokes turn when they steer **[game]**.
- Its own left front wheel becomes a rim (`own_wheel`, `<model>.rim.glb`), whose face is at the low end of its axle. It goes into a rim no recipe has, and waits in the work folder until the
  car is saved: imported at once it was left in whatever mod was open.

### A car hanging in the air is the test's doing (2026-12-24, **[offline]**)

- In several test pictures the GT-R hangs over its shadow, wheels and all. The built files have the wheel bones of the stock cars to the millimetre (zion2,
  dominator9, sentinelclassic2; test `stance_of_the_cars`), an RS3 did the same, and the same cars stand on their wheels once a door opened. The rig puts a car at the
  player's middle + 0.3 m, and `entity.move` leaves it asleep there. `head.lua` now opens and shuts a door after the move.

### A save that never ended (2026-12-24)

- `part-build` stood still once with all its threads waiting, 4 s of work done; not again in 22 runs of the same plan. `once` (parts.rs) kept pictures in a `OnceLock`,
  and to decode one takes rayon's pool (`texture::to_rgba`): the thread that waits for its bands takes on another model, which asks for the same picture
  and waits for itself. That shape by itself hung in 3 of 20 rounds, with nobody waiting 0 of 3,444. In 0.6.9 and before. Never hold a lock or a
  `OnceLock` over something that uses rayon.

### Forza's material pictures (research 2026-12-21, **[offline]**, `forza.rs` test `pictures_of_the_materials`)

- A material instance (`MatI` blob) holds an `MTPR` blob whose parameters name their pictures as `Game:\media\cars\...swatchbin`
  paths; the template (`MATI`/`MATL`, e.g. `carbonfiber/carbonfiber`) says what it is made of. `forza.rs` reads only the template (and a
  livery's or diffuse picture by name).
- The owner's GT-R (NIS_GTR_17 pack): 170 picture uses, **158 in the shared `media\Cars\_library\Textures.zip`** (18,706 files; a path
  `...\_library\textures\_fmnext\carbonfiber\...` is `_fmnext/carbonfiber/...` in it), 7 in the car's own zip (symbols, gauges,
  interior LOD, radiosity mask), 5 elsewhere (not found). `swatch()` decodes them.
- What they are: tiled patterns per finish, each `basecoloralpha` / `normal` (`nrml`) / `rmao` (roughness, metal, AO) / `alpha` / `mask`:
  carbon fibre (`carbonfiber_001_mask` + normal), leather grain and perforation, fabric (headliner), plastic grains (corrugated, fine,
  pyramid), rubber grain, metals (brushed, sandblasted, die-cast, mirror finish, oxidizing), detail decals (screws, rivets, stitches,
  grille meshes, perforated patterns), lamp patterns (`lgt_bucket_016`, `light_023_mask`, gradients, glow `lite` maps), glass (tint,
  defrost lines). Car paint has only flat masks (no pattern).
- **Badges since 0.6.5** (`forza/prints.rs`): materials `badge/*` and `label/*` outside the car, all on the first UV set. A picture's format is
  field 16 of its `TXCH` head: 3 BC4 (masks), 5 BC5 (normal maps), 9 BC7 (colours). `_alpha`/`_opac` is the outline (red), the colour is the
  `basecolor`, or a plain metal's 16² picture. UVs can be one or more pictures to the side (GT-R's badge: 0.98 to 2.04). They are cropped and
  packed with the livery into one 2048² picture, for the stickers' shader; relief is baked in as light from above.
  Seen on the M4 GTS, the GT-R NISMO and the RS3 **[game]** 2026-12-23. 50 of 143 donors have that shader on their closest model only.
- Not yet read: each parameter's name (which picture is which slot) and its tiling (UV scale) in `MTPR`. To bring them over, a converted
  car needs textures of its own for those materials (the game's finishes are fixed shaders with their own maps), most simply a baked
  base colour per material on the car's own UV0, as the livery does (`Liveries.ConvertedPlanAsync`). Work left: TODO, Forza's material patterns.

### What the game does with a converted car (0.6.1), 2026-12-20, **[game]** unless it says otherwise

Filmed with the GT-R 17 mod (NIS_GTR_17) on zion2 in the own test runner, and on stock cars. Addresses are offsets from the image base
of `game_scarlett_master.exe`, build 1.0.2.1.

- **Bone sets.** A model's +0x28 points to one set of 144 bytes a mesh, a bit a bone: the bones the mesh's triangles follow, plus the root
  (bit 0). The game draws nothing on a bone that none of the sets has, so a part on a bone its donor mesh did not follow was invisible
  (boot lid, spoiler). `geometry_edit.rs` writes them anew. 2,247 of the 2,249 stock vehicle models with sets match this rule;
  clothes, people and props have other forms.
- **Boxes.** +0x18 has the whole model's box first, then one for each mesh (only the one if there is one mesh).
- **Plain surfaces.** A part with all of its UV 28 on one point shows what the bump sheet has there. On a bevel the whole cabin got
  smears. The plain places of the sheets (parameters `84c69350`, `58b6e707`, `1e77bf4c`; shades `346394ea`, `7d4f12e2`, `4d56d7fe`,
  `2bb2ede8`) are looked for (`parts.rs`, plain places).
- **The donor's cabin colours.** Recipe -> kit items `_0x0CAEF606` (slots 4B9516FD, 5C667635, FAD87EE4, 6D856DCA = swatch 1-4) -> swatch
  `_0xB94308F5` -> option `_0x501FF112` -> `respraylayouts` `_0x6225734F` -> surface numbers `_0xE9BF9F2D`. Over 282 vehicles the surfaces
  2e/2f/30/32/33/34 are coloured on about 270, 31 on 200, 2d on 12, 2c on 1, and 25/36/07/09/0a on none: converted cabins use those.
- **Lamps.** The glass (shader 389206d1) only tints. What shines is the emitter shader 29648098 on the lamp's own bone: stream 24
  (255, 255, 255, 255), stream 25 (255, 0, 15, 15), UV 28 at about (0.624, 0.736) of picture `1918f352de57c135`. Brake, tail, indicators on
  both sides, headlights, daytime and plate lights were seen working. zion2's only brake lamps are `brakelight_m1` and `_m2`.
- **The bulb of a headlight [game, 2026-12-27].** The emitter is plain white while the lamp is off, so a round of it behind clear glass was a white dot by day (converted cars up to 0.7.1).
  The game's cars have a third material there, 03b27476 (`BULB`, parts/glow.rs): on 251 of 252 cars (not `neon`), in the most detailed level of `_hi` and `_mid` only. `glow.rs` takes the
  donor's own, scaled to the room behind the glass, with all its streams (24, 25, 26, 28 to 31: `Piece.more`). The emitter is the way out only when no stock bulb is found.
- **A strip as a lamp's own shape (`LampShapes.cs`, `LampSpots.cs`, 2026-12-31, [offline])**: makers model projector, strips and housing as one headlight, and all of that went onto `headlight_l_glass`. A loose piece is a strip by its length along itself (it may bend back) against how wide it is seen from ahead or the side: many are centimetres deep behind the glass. Cut out and hung on `indicator_lf_glass` or `drlight_lf_glass` as lamp glass, `glow.rs` gives it an emitter of its own (GT86: 45 cm line, 33 cm hook; a part of the hook is a piece of its own).
- **How dense the points of light are (2026-12-31, [offline], all class lists)**: of 1,036 stock lamps with three and more, 594 are straight rows, 383 bent ones or groups, 20 whole circles (48 in a ring of 15 cm).
  12 is the middle, 199 the most, 429 have over 24; typically 1.0 to 2.8 cm apart, 1.2 in the middle. `along` (parts/glow.rs) has them every 1.2 cm on what is slim, `leds` one an LED, `MOST_POINTS` is 99.
  LEDs less than about 1 cm apart run together in `along`, so `leds` comes first. `LampShapes.cs` tells rings, blocks and bulbs apart; `LampShapeCheck.cs` has the forms it must and mustn't find.
- **An emitter that is off is black at night and hides what is behind it [game, 2026-12-27].** The brake light's copy of the tail light lay 1.5 mm in front of it: the
  GT3 RS had no tail lights until it braked. A round rear indicator was a black ball in the tail lights of the RX-7 and the SVJ. Lamps that share a glass now
  each have every second 4 mm line of it: brake and tail in level lines, the indicator in upright ones 12 cm wide (`bands`, parts/glow.rs).
- **What lights up at night is not that mesh but the points of light** (`lit` in the class list's `.zmt.vcsadd`): with the bulb's streams the same as stock's to the bit and no points it stayed
  dark; with a point at its front it has the stock cars' glare. By day, off and on, no dot on the RX-7, GT3 RS, SVJ, M5 and Corvette (`rigs/headoff.lua`).
  A car spawned without a recipe has no working lamps: `vehicle.spawn` takes one of the car's stock recipes now.
  `Services/Lamps.cs` gives each lamp of the donor the nearest light of the model on its side and end. The ones between the axles (`_lm`, `_rm`) often
  sit on the front wing (sentinelclassic2): counted as front ones they took the only front light, and the front indicators were switched off.
- **Points of light.** The game draws a small bright dot per bulb or LED of a lamp that is on. They are not in the models: they are in the vehicle's
  class list, `vehicles_<class>.rpf/vehicles_<class>.zmt`, in the model's LOD set (type `35113883`): `D54FAEAC` (at 0x70) is a list of x, y, z and
  which of its lamp's the point is (0 to 1), and the map at 0xA0 gives for a lamp bone's joaat the first point and how many. zion2 has 179 points on 22
  lamps, sentinelclassic2 33 on 23. Of 12,779 LOD sets in the 48 class lists 11,322 have both empty, 12 vehicles among them (bikes, trailers); of
  12,451 option models 1,141 have points. They follow the lamp's state and stay put when its bone moves, so on a converted car they shone where the
  donor's bulbs were. `{"unlit": [models]}` in the class list's `.vcsadd` empties both (addon.rs `unlight`, after every mod's new cars), and
  `VehicleLamps.PutOutOldPoints` writes it for each model of a converted car. Seen in the game: dots before, none after, the car's own lamps still shine.
  - The points (`D54FAEAC`, block type 0x34) are x, y, z in the model's space and w = (i + 0.5) / n along its lamp (all 4,361 lamps of
    15 class lists). The map at 0xA0 is { u32 groups, u32 lamps, ref } to a hash table (block type 0x101): groups of 16 tag bytes
    (key & 0x7F, 0x80 empty) and 16 slots { u32 joaat(bone), u32 pad, u16 first, u16 count, u32 pad }, in insertion (first-point)
    order; home group (key >> 7) & (groups - 1), the next one when full; groups = the least power of two >= 2 with lamps < 14 x
    groups. `lamp_table` rebuilds all 426 tables of those lists byte for byte (pads aside: the game leaves garbage there).
  - Converted lamps get their own (2026-12-20): `glow::plan` puts one at the middle of each island behind a lamp's
    glass (>= 2 mm2, those within 1.5 cm one, at most 24), the bulb's for a headlight with nothing behind, else spread every 6 cm
    over what shines. `part-build` reports them per entry, `PutOutOldPoints` writes `{"lit": {model: {bone: [[x,y,z]]}}}` and
    `addon::light` appends them after `unlit`. The owner's GT-R (R35 on zion2): 36 points on 10 lamps in place of zion2's 179 on 22.
    **[game]** (own runner copy, a mods folder of that mod alone): no crash; at night a dot on each headlight, the DRL LEDs and in
    each of the four tail light rings, none off the car. Its bonnet is on the `zion2_bonnet_01` upgrade, so a stock spawn has none.
  - **Not every island is a light (2026-12-31).** An Assetto Corsa GT86 on the growler had some 10 scattered dots a lamp: housing, chrome and reflectors are islands too (16 to 28 behind a glass).
    `points_of` takes rows of 3 or more like LEDs (up to 5 cm) and round pieces (up to 16 cm, at least 0.75 of the largest); a headlight's round piece within 5 cm of its bulb is the bulb's. The GT86: one a
    lamp, its projector and its tail ring. Not seen in game yet, nor the GT-R's rings again.
  - **A lamp missing from the table lights another's point (2026-12-21, [game], own runner copy).** The owner's BMW on the willard showed a
    white dot at the foot of the rear window at all times, engine off too, day (best seen by day; at night not picked out). It was point 4,
    our third brake light (`brakelight_m`, 1 point), the first slot of table group 0. willard's own table has 29 lamps; point 4 there is
    `bootlight_m`'s (1 point, inside the boot), a lamp the game keeps on, and its home group is 0 too. Ours had 13 lamps, no `bootlight_m`.
    Runs: without our `brakelight_m` point, no dot; with a `bootlight_m` of 2 points at the plate added (our third brake light then point 6),
    no dot on the deck; with every lamp willard had kept in the table with no points (`unlight` and `light` now do so, `lamps_of`), no dot
    by day or night, though the third brake light is point 4 again and first in group 0 again. Tail, plate and reflector lamps still light.
    So a lamp the game lights that the table lacks got another lamp's points; which one it picks is UNVERIFIED (group 0's first slot fits).
    The night GT-R picture's white bar at the top of its rear window (owner-fixes 2026-12-20 round2, gtr-points-rear.png) is likely the same.
- **Plates.** `plate_r`/`plate_f` face their bone's +y, up is z. With a plate fitted and its bone missing or renamed the game crashes (a write to
  null at +0x2215c35), so an unwanted one is shrunk to a thousandth. 189 plate styles = 94 designs in two sizes (cars `6A26F0C2`, `E01C8C71`,
  motorcycles `AEA7F28E`) and "no plate" 6ACCED78. Style: type 0CAEF606, slot A239AC32, list `61E1E572` -> 27118382 (`A89914E5`) -> set AF8B78F0.
  The picture is `48D0CECA/5D97C6EC` (8 bytes, lowest first), the embossing `AA94CF1F`. Mount slot E6190438, front-plate switch 18ACF659, text
  A622A940, its control 5F2AC772. A text is 8 characters + 7 zeros + 0x88; lower case shows as capitals, `- . / !` as blanks; a recipe without
  one gets a random text. The game's own plate pictures were not found, so the License plates tab draws likenesses.
- **Exhaust.** `exhaust_vfxs.zmt` names the bones `exhaust`, `exhaust_2` to `_4`; they blow along -y. Of 327 vehicles 242 have the first,
  148 the second, 29 and 27 the others; `plate_r` 206, `plate_f` 170; `overheat` 252, `overheat_2` 238.
- **Far shapes.** Near the car the game never read the `.zbft`.
- **Upgrades.** A stock option hides the bone it hangs on (of 14,745 option models: bumper_f 197, wing_lf 143, bumper_r 122, bonnet 39).
  **[offline]**
- **Wheel on the right.** Of 327 vehicles the driver's seat is on the left on 218, in the middle on 24, on the right on 17 (boats and a crane),
  68 have none: there is no right-hand-drive car, so no way of getting into one. `forza.rs` mirrors the cabin instead (positions, normals and
  winding; the gauges keep their UVs). An R32 on zion2: the driver sits on the left with both hands on its wheel. Forza's side is the x of `boneSteeringWheelSpindle` in the gauge or wheel model's skeleton: 517 cars left,
  175 right, 10 middle, 60 without. **[offline]**
- **Hood and trunk of the owner's GT-R (2026-12-20/21).** The owner **[game]**: nothing opened but the game car's hood struts, the bike-rack
  upgrade went down as the trunk opened, and brake lamp parts rose with it. Found **[offline]** in their mod:
  - The GT-R's car parts had no `bonnet` or `bumper_f` unit: the mod had changed both ("changed", same size), so Forza's own (upgrades 1 and 2,
    `original`) were all there was, and `Assign` put them into options (zion2_bonnet_01, zion2_bumf_offr_04). The hood seen was upgrade 6's
    "Front bumper: body paint", which holds a hood-like surface (1.134 m2 facing up at the hood) on the bumper's bone: it can't open.
    `Silhouette.Covered` did not tell, as engine-bay covers lie within 4 cm of the hood line. Fixed: an `original` upgrade of a kind the car has
    none of goes on the car (`PartsPage.Upgrades.cs`).
  - The donor's `strut_female_*`/`strut_male_*` (under `bonnet` and `boot`) were kept with the suspension (`PartNames.Group` matches "strut").
    Now hidden with the body (`IsBodyStrut`; since 2026-12-28 also `strut_01_male` and the like, which hold the wing of comet7, emerus, furia and thrax, and
    `strut_brace` over the engine of dominator9 and vigero3: the names in all the game's `_hi` models were looked through).
  - zion2's `boot` carries `brakelight_m1/m2` (its only brake lamps), `reversinglight_l/r`, `platelight`, `plate_r`. The GT-R's tail-ring glass
    is on `brakelight_m*_glass`: it rises with the boot, and lights when braking ([game], 0.6.1). Kept so; `lamp_of` now takes a lamp of the same
    kind on the same part where the donor has one (`Model::opens`). Moving the lamp bones onto the body would need the skeleton reordered:
    a bone record's i16s are +0x44 next sibling, +0x46 parent, +0x48 own number, +0x4E the end of its subtree (boot 17 -> 41); subtrees are
    contiguous. Not done blind.
  - Upgrade options are rigid on their attach bone: the bike rack (upgrade 4, on `mod_spoiler_attach` under `boot_mesh`) reaches 2.24 m
    ahead of it, ahead of the hinge, so it goes down as the lid goes up. An option can't be split between lid and body.
  - The GT-R's trunk lid begins at z 1.62 (glTF axes), the donor's hinge is at 1.79: 17 cm. Its hood's back edge is about 4 cm off. Moving `boot`
    would need the physics joint checked in game (where the game takes the hinge from is not known).

### Fresh conversions checked in the game (2026-12-21, rig `check.lua`, evidence `agents/evidence-2026-12-21/car-*`) **[game]**

- GT-R on zion2, Golf R on sentinelclassic2, Silvia on penumbraff, an RS3 .glb on tailgater2: hood, doors and trunk open; one steering
  wheel; lamps lit at night; a converted car's ground shadow like stock comet7's beside it. The rig's cabin camera takes its height
  from player Z - 0.95 (taken as the ground): zion2's origin read 1.25 m above that, and `c.z + 0.75` put the camera over the roof.
- BMW M4 GTS pack on willard: trunk lid stays shut. The pack is a shell: `body_a.modelbin` 24,971,784 bytes (stock 1,228,748), all
  874,140 triangles (finest level) on bone `root`; the stock `trunk_a` (bone 46 `boneTrunk`) is left out as the shell covers it.
- penumbraff and tailgater2 spawn with one door white, penumbraff rusty (wear UVs 30/31 over most of its paint: stock far model 1,632 of
  2,798 points worn, converted 3,901 of 9,122); from 30 m the converted Silvia was all rust-brown (stock not seen beside it).
- E46 M3 on futo: door skins and trunk lid not drawn in the overnight build; converted anew on 2026-12-21 both doors and the trunk lid
  are drawn and open in the game (`agents/evidence-2026-12-21/car-e46-futo-*`). futo has 314 bones, but the doors use low ones.

### Cars that are one mesh: cut doors, seats, layers (0.6.5), 2026-12-22

- `car_convert/cut.rs`: where the donor has a door, bonnet or boot and the model has none, the panel is cut out of the body along the gaps and
  creases near the donor's outline (a min cut over the triangles), with its glass, handles and trim. Against the true panels of the GT-R, M4 GTS
  and RS3 with their names taken off: they match by eye **[offline]**; the M4 GTS body shell's bonnet, four doors and boot open **[game]**.
- `car_convert/room.rs`: when a head would go through the roof the seats go down, 10 cm at most (Countach on dominator9: 5.5 cm). The seat
  bones of the built model moved by exactly that **[offline]**. Layers up to 4 mm behind the paint are taken off.
- A badge is kept whole when a model is made lighter (`parts.rs` `badges`).
- **What lies under a cut hood (2026-12-24)**: the cut took everything up to 7 cm below the hood's surface, and an engine bay's covers and hoses are
  no deeper (4,000 to 17,000 triangles too many on each of 12 cars). Now `cut.rs` `whose` gives each loose piece of one material to one side:
  the hood's lining faces down (mean normal along the hood's -0.8 to -0.97), the bay's covers face up (+0.15 to +0.8), and what faces every way
  (hoses, clips) goes with what it touches: with the hood only within 1 cm, along 15% of its points and at most two pieces away. Measured with
  `agents/test-kit/hoodcut.py`, Forza cars with their hood named as body against the true hood: 21 cars, 0.83 m2 taken wrongly in all.
  The `boot` keeps the old rule: its wing stands over the lid, which then counts as under something.
- **A car without a hood**: the owner's ReVIved GT-R has its hoods as upgrades only, and the rim of the bay and the strut towers were cut out as one.
  What is cut has to cover 63% of the donor's hood (`COVERS`): true hoods cover 71 to 100%, the same cars without theirs 56% at most.
- **A hood far larger than the donor's (2026-12-24)**: the Viper ACR's, with its hood named as body, wasn't cut: it is 1.0 m to a side and ends at the
  windshield, coquette's 0.74 m and 57 cm shorter, so every line near the donor's crosses smooth paint. Now, when the donor's outline gives no hood,
  a piece of paint by itself over 63% of it that reaches no lower than it (10 cm) and no further back than 80 cm behind it is the outline instead
  (`whole_front`). 0.10 m2 wrongly taken, 0.93 of 8.92 left behind; the 21 bench cars open as before, and all 22 stay shut without their hoods **[offline]**.
  Forza's own Viper names its hood, and always had it on the donor's `bonnet`. It turns about the donor's hinge, 57 cm ahead of its back edge
  (at most 21 cm on the other 21), so that edge dips into the car as it opens: the donor's hinge can't be moved (see above).
- **Wings on the body's bone (2026-12-24)**: 33 of the 445 Forza cars with a wing model in `Exterior/Trunk` have it on a bone that isn't the
  trunk's (M4 GTS, GT-R Nismo, 911 GT3 RS 2012, Mustang GTD). `forza.rs` `rides`: over the lid for most of its length, it goes to the trunk. Each model by
  itself: the 2005 WRX has a roof vane too, which stays. No triangle lost on any of the 445 **[offline]**.
- **A lamp lent to a trunk lid (2026-12-24, [offline])**: 95 of 143 cars have no tail or brake lamp under `boot` (28 have no `boot`), and there the trunk half of
  a lamp stayed on the body, where it lights up. sentinelclassic2 alone has a bone to spare on its lid: `boot_badges`, empty in all three of its files. Its
  data names `taillight_m` to `_m3` without the car having them, and stock cars have `taillight_m` on their lid (sultan, dominator9). So
  `lend_lid_lamp` (parts.rs) gives the bone that name (as long, so in place) when the mod uses it. In the built M4 GTS the lid has 896 triangles
  of lamp glass and 336 that shine on it. The lid's brake light goes there too and shines with the tail lights. That it lights up is UNVERIFIED in the game.
  The other donors: as before, their skeleton would have to be reordered.

### Clean paint and opening doors in the Part Editor (0.6.3), 2026-12-21

- **Clean paint** (`Plan::clean`, on for a converted car): the new parts take no wear, and their paint panels go on the body's paint
  (panels a recipe can paint apart: bonnet 01, bumpers 02/03/04, boot 05, doors and wings 3b-40, door edges 4a-4d, `is_panel`).
  UV set 28 points into a shade sheet (shader parameter 0x346394EA) that colours the paint: in all the game's cars the stock paint
  points at a corner, about (0, 1) (`paint_places`); the most common colour of a sheet (`plain_places`) is not the paint's on a
  shade sheet, which made a converted Silvia's panels white or rust-brown. A material is matched by its colour and bump pictures
  and its shade sheet together: penumbraff's driver door went into a mesh with the body's pictures but another shade sheet and
  came out white. Silvia on penumbraff, before and after: rust patches and a white door, then clean
  (`agents/evidence-2026-12-21/clean-paint`) **[game]**. The game's own penumbraff spawns with a white door too: that is its recipe.
- Not fixed: a colour scheme with heavy rust, which the game picks at random (walton), leaves the mirrors, handles, wiper panel and engine bay of a converted car
  white. The wear preset is the donor's.
- **Animations tab** (`PartsPage.Animations.cs`): the hinges are the scene pieces' `origin` and `parent` (`Vehicles.cs` ScenePiece),
  not `_view.Bones` (skin joints only). Doors `door_dside_f` and the rest turn about Y (65 degrees), the hood `bonnet_mesh` (50) and
  trunk `boot_mesh` (55) about X, each the way that moves the middle of its parts out or up. Open all moved 32 parts on zion2, 53
  on a converted GT-R, 19 on penumbraff **[app]**. Not looked at on a car with rear doors.

### Single pieces of a converted part (`Services/LoosePieces.cs`, `Views/PartsPage.Pieces.cs`), 2026-12-24

- A converted part is everything of one material in one place, one mesh. Its loose pieces are found by joining triangles whose points are at **exactly** the same position. Joining within 0.1 mm is too much: on a Forza GT-R the body paint then stays one piece of 17,218 triangles, with exact positions it is 61 (rear bumper, door sides, roof …) **[offline]**.
- Cutting writes the rest and the taken pieces as new GLBs (`<work folder>/parts/cut`, named by their content), copied into `vcs-sources` on save like the converter's. The backend needs no change.
- A part turns and scales about the centre of its box. A cut part has another centre, so its Move is corrected for it: the picture before and after is the same to the pixel.
- The view keeps drawn parts by id: when a part's file changes under the same id its models must be made anew (`Sync`).

### Pictures of one's own on a part (`parts/pictures.rs`, `PartPictures.cs`), 2027-01-01, all **[offline]**

From the game's files (143 cars, 429 models); the streaming table was found with the help of Vehicle Forge Studio's `streaming_rows`.

- **Lit screens and head units**: shader 5a693bbe, flags `[0,0,168,1,1,255,0,0]`, bone `interior`, one sheet as colour (c8e8c282) and glow (8e0d63ee), emissiveMultiplier 5eebed48 = 1, streams 24 and 25 `ffffffff`.
  The clear variant of the same shader is the needles', multiplier 30. All 320 lit ones of the `_hi` models are in the level's third list. Labels: 412da645, clear `[0,3,80,1,8..]` or solid `[0,0,80,1,1..]` (gauntlet5).
- **Neutral pictures**: c9490fac736ffb5a for the overlays 7485dafb and cc155f4b, ad54f974b44dd962 for the bump 1e77bf4c.
- **Lists**: a level of `_hi` and `_mid` has three (1 the outside, 2 the cabin), the far model one. The game draws only the first mesh of a list that has a material twice, so each picture has a material and a mesh of its own in each list.
- **A new mesh** (first time the app adds one; elsewhere it fills the car's own): geometry 0x50, vertex buffer 0x50 with view 0x20 and declaration 0x140, object 0x10 to the meshlets' buffer 0x50 with view 0x20. Geometry +0x30 is a mark that no two meshes share. The list
  counts at +0x10, +0x12, +0x36 and has meshes at +8, boxes +0x18 (32 bytes, the whole list's first; one mesh has only one), materials +0x20, bone sets +0x28 (144 bytes).
- **Drawable +0xB0, the streaming table** (form 3 at +0xB8): five rows of (pointer, u16 count, u16 room): four floats a mesh (m² per UV² of the sets 28 to 31), level to lists, list to meshes, mesh to boxes, boxes of 80 bytes. A mesh without a line there would be read past the end.
- **How the app does it**: `part-picture` lays the picture on the part and writes both as one glTF (material `VICS picture`), which becomes the part's source, so the editor shows what is built. Looks `picture` and `screen`. `PartPicture` keeps the picture, what the part was before and how it lies;
  all of it is saved in `vcs-sources`. A click on a small flat textured piece copies its shape 2 mm in front of it (`ScreenAt`).
- Textures are `<store>/<key>.new.png`, key `564353` and a hash of the pixels.
- Tests with the game: `a_picture_in_every_list` (every list of all 429 models; only bison's far model has no mesh to copy from, and goes without), `what_a_built_model_shows` (VCS_BUILT).
- HelixToolkit's `Bound` of a perfectly flat mesh is 10 cm too large on every side: `SceneBuilder.BoxOf`.
- To see in the game: that the added mesh is drawn, how bright it is at night, and that the picture is sharp.

### Gauges (0.6.1, `parts/dials.rs`, `forza/gauges.rs`), 2026-12-20

- A vehicle's `vehicleinfo.zmt` names its instruments' movie in `_0x13B8309F` (joaat; zion2 3B6FB1D1 = `vit_decades_90s_10s_set_1`):
  `data.rpf/data/ui/scaleform/scaleform_vehicle_instruments.rpf/vit_*.gfx`, table `data/ui/loose/vehicleinstrumentdata.zmt` (29 entries).
- Two layers on model level 0, shader `5a693bbe`: a printed sheet with the dials (texture parameter `c8e8c282`, most often on bone
  `interior`), and 1 to 1.5 mm before it a live sheet (texture `a800afccf01aa36b`, replaced by the movie; most often on bone `dials`).
  Both have the same UVs, so a piece of a dial shows its needle wherever it lies. `SHEETS` has the places of the dials on 19 print sheets,
  told by the stock cars' own UVs.
- Converted: the stock meshes are emptied and get the car's own dials, round where the pivots `boneSpeed`, `boneTach`, `boneFuel`, `boneTemp`
  are, as large as the faces there, or the whole sheet on a screen. Of 762 cars 691 have gauges or a screen that is found.
- The needles are drawn (+0x3d3c3a0) in some states only: another kind of vehicle or camera (camera state +0x98 = 2), two named game
  states, or the setting 0xB1A44B74, which is 0. **With a script's camera there are no needles, on stock cars either.** For tests a
  loader built aside set it to 1; the dials of a stock sultan then had needles, and those of the
  converted GT-R followed its engine: 0 off, 1 idling, 6 while it pulled away **[game]**. UNVERIFIED in the game's own first-person view.
  Instruments: manager at +0x74f8b08, update +0x27f90a0, its queues register +0x28, release +0x48, data +0x68.

### Changing the vehicles' data: `.vcsadd`, `vicerpf vehicles` (0.6.1), 2026-12-20

- `lights_and_vehicleinfo.zmt` is 130 MB as XML. An `<entry>.vcsadd` names only the items changed (`copies`, `lists`, `values`;
  third_party/vicerpf/src/pso/items.rs), is a few KB, and several mods' are put together at install: wheels, lamps and options
  all use it (`Services/VehicleData.cs` `VehicleChanges`). Each editor takes out what is its own and leaves the rest.
- `vicerpf vehicles <game> -o <json>` reads recipes, wheels, lamps, lights and options of all vehicles in 0.8 s (8.1 MB). With
  `--with <mod folder>` as the mod changes them; an add-on car isn't listed.
- An add-on car's changes are for its own `vehicleinfo.zmt`: kept in the mod as `vcs-sources/new-car-data.json`, written for the donor's
  names, and put in by `mod addon --changes`.
- A list that grew leaves its old copy in the file: harmless.
- Times on the owner's PC, the same mod before and after: first install 118 -> 13 s, a second wheel mod 6.5 s, `mod check` 110 -> 5 s. Saving
  the RX-7 (150 model files) 181 -> 15 s: `part-build` reads and writes its models in parallel, 157 -> 4.6 s, the same files byte for byte.

### What a car is painted with, 2026-12-24

- **The body's paint is parts of the recipe, as a rim's is.** Three layers, each with a slot for the colour (`FDB508CB`, `96853611`, `5A3D8325`), the
  tint of its shine (`ACE68306`, `7F520968`, `05271C29`) and the finish (`C22B0BD3`, `1FD596CB`, `DD9E4400`). A colour part's `61E1E572` names a
  `C328E66E`, whose `C8D27281` names a palette (`F1379639`), whose `5BDC13E3` is the colour, red the lowest byte, **as on the screen, not
  linear**. A tint part names an `84F5099B`, whose `B2E15619` is a palette `E50EFCDE` of the same name. 3,636 of the 3,870 recipes have all three
  directly, 134 have some in a set (`F5E9D7DF`, list `BF340AAB`) **[offline]**.
- The recipe's own `5BDC13E3` only stands for that paint (linear, and darker for bright ones): with it changed alone zion2 stayed white **[game]**.
- With the parts changed zion2 is navy in all nine of its recipes, near and at 20 m, by day and at night; a livery on the windscreen (a banner) shows too **[game]**.
- The game has 250 body colours, none near #10142C (nearest 001029). `VehiclePaint` (Services/VehicleData.cs) copies the nearest one's palette, `C328E66E`
  and parts under names of its own into `common_vehicle.zmt.vcsadd` and puts them on every recipe.
- Black (0D0D0D, palette 2A13D29A) has five tint parts a layer: its own (D063CED8, puts an `84F5099B` on) and four of colour-shift paints, which put a shared
  `C328E66E` on. 0.6.8 took the first, so a car painted near-black came out glittering orange **[game]**; the one whose thing nothing else puts on is the paint's own.
- **The shine is a part on its own**: a tint part's palette `E50EFCDE` has its colour in `8D7D1121` (as on the screen), whatever the base is. 28 of them are purple, the
  strongest 862ECC (palette 4EC91249). The four colour-shift paints are black with a shine of gold FFE8A5, white FAFEFF, copper FDBA8F and yellow FFEE8F. `VehiclePaint`
  takes the game's own tint part nearest to the project's `Shine` for every layer; the game mixes bases and shines itself (323B47 with 4 vehicles' C2309293) **[offline]**.
- A converted car's race wing on the bone `spoiler` wasn't there in the game: 18 of elegy's 23 recipes come with an option of the slot spoiler, whose filled ones hide that bone.
  `CarOptions.WriteFittedAsync` takes a slot's options out of the recipes when a part of that kind was made the car's own (`PartState.Always`) **[game]**.
- The violet shine over a livery on near-black shows as purple flashes in the sun and near-black in the shade, as a midnight purple does **[game]**.
- `84F5099B`'s `6CEF9D0B` and its list of four are numbers of the shine (n, n + 676): whether a palette of a mod's own would do there isn't known, so none is made.
- **Rims**: which piece number takes which colour differs between recipes of one car (`respray_wheel_options`, `respraylayouts`): 240 is the second
  colour on zion2's 5C5447A2, the first on its others. An imported rim uses 240, 244 and 246, and its options go on every recipe (`PutPlaces`).
- **A car made without its front right wheel (stock zion2: its wing as well) is the game's doing**: 2 of 16 untouched zion2 and 4 of 14 with a mod, the same recipe
  with the wheel one time and without it another. Compare with the stock car before looking for the fault in a mod **[game]**.
- **The Livery Editor's layout** kept its size only while nothing moved: a car 3 cm lower had another one, and a picture painted on the old no longer
  fitted. Its room round the paint is in steps now (`beyond`, livery.rs).

### Fitted upgrades in every vehicle tool (0.6.1), 2026-12-20, **[offline]**

- `Services/CarUpgrades.cs` keeps what each car has on (`FittedUpgrades`: the bones it hides, the models it adds, the paint), in memory for the
  app's run and, for a saved converted car, in `<work>/vehicles/fitted/<vehicle>@<mod>.json`. The Part Editor tells it (`TellFitted`);
  `CarLook` = changed wheels + upgrades is what the other tools ask for. Nothing of it goes into a mod.
- `gta6ts-core vehicle-dress` (`fitted.rs`) makes the car's glTF with them, cached as `<stem>~<key>.glb`; `livery-guide --hide` leaves the
  hidden bones' paint out of the mask. A livery's layer positions come from the paint's box, not the car's, so the layout may show upgrades.

### Tuning options (Upgrades tab, 0.6.1), 2026-12-20, all **[offline]**

- Kit `_0x78814510` (parts `381BAF1B`), named by a recipe's `7204A391` (its vehicle is `FB1F80FF`); part `_0x0CAEF606` (slot, elements); element
  `_0x77F2B89E` (list `B411FA7E`: model name64 `8605BF0E`, bone `079BABA7`, hidden bones `2B490AB7`). 339 vehicles have options: 8,492
  with 14,745 models. 7,775 of the 11,604 elements hide nothing.
- Hidden bones are named one by one; their children stay drawn. 186 front bumpers hang on the bone they hide.
- Bones that neither move nor come off, of the 166 vehicles with a bonnet, front bumper and wheels: `overheat` 165, `overheat_2` 163, `fuel_tank` 162,
  `archliner_rf` 96, `sill_r` 24. Pieces that only go with an upgrade hang there (fenders in Forza's bumper group, 20 of its 705 cars).
- The rest, with the Forza side, the mapping and what the owner's run has to show: `UPGRADE-PARTS-CONVERSION.md`.

### Window stickers (0.6.1), 2026-12-20, all **[offline]** unless it says otherwise

- `vicerpf stickers <game> -o <json> [--free <list>] [--pictures <folder>] [--with <mod folder>]` (`pso/stickers.rs`) reads them all in
  about 1 s. 339 vehicles, 45 lists, 343 parts (176 windscreen, 108 rear, 29 small rear, 21 sides, 9 sunstrip), 295 stickers, 14 layouts.
- All in `common_vehicle.zmt`, list `B411FA7E`: part `_0x0CAEF606` (its `61E1E572` -> placement; some rear parts name a set `_0xF5E9D7DF` of
  small ones instead: not shown) -> placement `_0x86CDF3DF` (layout `B13F2C2F`, shape `2F19C989`, sticker `22C10B34`, window `1903684E`) -> sticker
  `_0xED9CF5DF`: picture `3950A760` (8 bytes, lowest first in XML), colours `9DBBD803`/`9B5DCD73`/`B5752AE0` for the picture's red,
  green and blue (decimal u32, 0xAABBGGRR; a fourth, `9E679616`, unknown), `54EC9205` tint (false: the picture's own colours),
  `8DE4F2EC` shape (0 1:1, 1 2:1, 2 4:1, 3 8:1, 4 1:2, 5 1:4, 6 1:8), `718A6BBB` size (0 = 128 .. 4 = 2048). 268 are tinted, 27 in full colour.
- Slots: AE6293FD windscreen, 6AE72F96 sunstrip, 574AC2CD rear, 12E67559 small rear, B341236F sides. Lists are shared: BBAF185C (137
  windscreen) by 244 cars, 82D352B5 (81) by 335, EE26CC0D (48) by 336, 40EE6953 (21 sides) by 22.
- Where they go: `data.rpf/data/sticker_layout_presets.zmt`; place on the sheet = (uv31 + offset - 0.5) * scale + 0.5, on the window glass's
  (shader fa9cc069) UV set 31. The first byte of stream 24 is the pane: 93/94 windscreen, 97/98 rear, 101/105 front, 103/107 rear door,
  104/108 quarter windows (left/right), 63 no window.
- **All cars lie on that sheet the same way** (24 measured, test `glass_of_the_cars`): the windscreen around u 0.25 and the rear window around 0.75,
  v 0.016 at the upper edge to 0.25, not stretched; left side windows stand on v 0.491, right ones head down on 0.507. `parts.rs`
  `Surface::windows` lays new glass out so. (The nearest stock glass's UVs bent and cut the stickers; before that every pane was 93.)
- A layout lists panes too, but the place seems to decide: of the 22 cars with side stickers, 20 were looked at (two have no known name), and 8 (dominator, vigero3, infernus2...) have their only
  side window under 103 where others have the quarter window; by the pane number none of the 21 would fit them. In game UNVERIFIED.
- Parts are named in four other places (test `who_names`, 799,574 entries searched): per-vehicle pieces, `_common/stickers_*.zmt`, `_common/
  modshop_styling_sticker_recipes.zmt` (what street cars get at random) and the older `data.rpf/data/vehicles/common_vehicle.zmt`. No shop
  list or price list was found. That the game reads the merged `common_vehicle.zmt`, which we change, is UNVERIFIED for stickers.
- **Which lists a car's shop has** comes from its kit: `lights_and_vehicleinfo.zmt` (and each add-on's own `vehicleinfo.zmt`), list `B411FA7E`, kit
  `_0x78814510`, offers `_0x381BAF1B` (groups and collections; a collection names more groups). `stickers` writes `kits`: vehicle -> [{kit, offers}],
  339 vehicles, every one with a kit; zion2 1984931A (98 offers), penumbraff 05565162 (105). **Add to the shop** (2026-12-20,`StickerProject.Offered`)
  puts the game's list with the most stickers of a window into the kit's offers through `VehicleChanges` (an add-on's own copy, else the shared
  file): on a copy of NIS-GTR-17-on-zion2, sides -> 40EE6953 added, `stickers --with` then lists it for zion2 and not for other cars. That the
  shop reads the kit's list so: UNVERIFIED in game. Lists are only offered for a window the car's own shop has none for.
- **The shop shows a list only under its menus (2026-12-21, [game]).** A group (`_0x63368D27` in common_vehicle.zmt) has `59A59C3E`, the
  slots (shop menus) its parts show under: 82D352B5's six are exactly the six menus its parts were in on penumbraff (`vehicle.shop`). Of the 1,318
  groups 14 have none, and of the 964 sticker lists only 40EE6953 (the 21 sides): so no shop showed side stickers, not even penumbraff's, whose kit
  lists it (its one side item was its own part 158D7CB7, from the kit's single parts). With `B411FA7E[40EE6953]/59A59C3E` = [B341236F] (a list
  filled that was empty) penumbraff and zion2 (with 40EE6953 added to its kit) listed all 21; fitted with `vehicle.item`, zion2 drew them on its
  right quarter window (agents/evidence-2026-12-21/stickers). `StickerProject.Put` writes it while the mod offers 40EE6953 or has side stickers
  (`Unlisted`), and the sides are offered also where the kit has them. Penumbraff's glass: not seen clearly. Left side of zion2: nothing seen.
- **Thinning dented the owner's BMW (2026-12-21).** The owner **[game]**: the M4 GTS on the willard looked dented across the doors and round
  the handles, with dark patches on the roof, in the Euroform shop. Found **[offline]**:
  - The game likely drew willard_mid there (UNVERIFIED; futo below drew its middle model 4 m off). Its paint (Forza `body.paint`, 229,347 triangles) had 45,000 (`WHOLE / 2`), with
    24.4% of its area shaded over 20 degrees off its faces (willard_hi: 92,000, 7.2%).
  - The roof is in the trim (`body.plastic`, 201,387 triangles): an open panel of 2,336 with a bulge of about 10 cm. meshopt with a limit
    of 1.0 merges every corner it can when the target is out of reach (the trim's hard edges stop it at 75,245 of 201,387 when 44,909 are
    wanted), and flattened it to its edges: facing up within 6 cm of the top, 1.140 m2 before, 0.010 after. Seen from above, willard_mid
    showed the headliner (`fabric`) through it. Weighting the normals alone did not keep it.
  - Fixed: `lighten_shaded` (car pieces): limits in steps, plain 0.001 and 0.005, then Prune|Permissive 0.001, 0.003, 0.01, 0.03 and 1.0;
    the first within an eighth of the target stands; normals weigh 0.5. The trim at 22%: 44,909 triangles, roof whole, 20.5% off (Forza's
    own: 19.7%). Re-saved: willard_mid paint 45,304 triangles 4.0% off, trim 44,415 20.0% off; willard_hi paint 2.0%, trim 20.6%. Files:
    willard_hi 36.7 MB as before, willard_mid 27.5 MB (was 36.4). Save time about the same (39 s).
  - **[game] 2026-12-21** (own runner copy, the re-saved mod): carbon roof whole from above, no headliner; doors and paint smooth at 3.2 m and
    6.5 m and from the rear quarter. Which model the game drew at 6.5 m: UNVERIFIED.
  - Also: `thinned_normals` gives a kept corner the normal of the triangles left around it when its own is over 45 degrees off them.
  - Not taken: a cap of 240,000 (`WHOLE`): willard_hi 46.5 MB, willard_mid 41.1 MB, paint 1.2% and 1.5% off; no difference in a side render.
    The largest stock car model is about 11 MB (intruder_hi); 36.7 MB is the largest converted one that has loaded in game.
  - Wheels still thin with `lighten_mesh` (one pass, no limit).
- **Skins on a whole body swapped in for a cut (2026-12-21, sixng).** pedlook draws `hand_fr1_000_full` (one colour texture, the placeholder
  a54d9f8b51ca6034) in place of a cut such as `hand_fr1_000_croptop_a00` (two: 4d89f2311dbbb7a8 and a54d9f8b51ca6034). The item's `tex_remap`
  was made for the cut, and a cut with two colour textures gets none, so the body kept the placeholder's flat colour. Now made again for the
  whole mesh (`wardrobe::remap_on`). Lucia's upper body skin (cb95198f8a74cb70) is in no store (the game builds it), so she keeps the flat
  colour; outfit 14's stored skin 9138399ad1c3ee70 was tried and is lighter than her head (chest 175 against 161), so not used.
- **Wrong list in 0.6.2, fixed 2026-12-21.** A kit has two lists: `381BAF1B` names single parts (the upgrade options, `cars.rs`), `AB8E6E7D`
  groups of them. All 964 sticker lists of the game's 367 kits are in `AB8E6E7D`, none in `381BAF1B`. 0.6.2 put the offered list into
  `381BAF1B`, and the owner saw no side stickers in the GT-R's shop **[game]** (the owner: decals work otherwise; which windows they tried is not known). vicerpf's
  check had counted every hash list of the kit, so it said the list was there. Now `stickers` reads only `AB8E6E7D` and the sets (`AEB6536D`): the stock
  result is the same (339 cars, 45 lists, 343 parts), and with the owner's GT-R mod zion2 has no side list, as in game. The app writes `AB8E6E7D`,
  clears the old `381BAF1B` entry, and the sticker page saves a 0.6.2 mod again when it opens it. In game after the fix: UNVERIFIED.
- Other kit lists looked at: `B6BDF2C1` names shop categories (bonnet, livery, spoiler...; sides in 5 of the 20 kits with side lists, so not
  needed); `1A93D716` (~300 entries) names `small` in 356 kits and `rear` in 25, zion2 among them, while those still offer rear lists: meaning unknown.
- The owner's tip (2026-12-21): some donor cars have a variant with the upgrades unlocked; 22 cars' kits have the side list, so such a donor needs no
  offering at all.
- The app (`Services/WindowStickers.cs`): copies of sticker, placement and part under new names, the part put into its list. Own pictures are
  new textures (Texture stores can be added to, below); one was seen on a car's glass **[game]** 2026-12-22. Two mods that each add to
  the end of one list are put together (`pso/items.rs`). Sources: `vcs-sources/window-stickers.json` and `vcs-sources/stickers/`.
- A side picture is the left side's in the upper half and the right side's, turned by 180 degrees, in the lower one. 15 of the 21 have the same
  on both; 6 have others on the right (61badc38, f0c95519, 9900c195, 1a82ac62, e06ef1d6, 1a3b5fe8). An own picture goes on both.

### Ride height (0.6.1), 2026-12-20, all **[offline]**

- Feature B8A87455; slots 5DABD1FE front, D2BA6A19 rear. 60 steps each, every cm from -0.30 to +0.30 m, which 215 of the 339
  vehicles' kits offer (`pso/height.rs`; `vicerpf vehicles` lists them). A step names a handling entry of `vehiclehandling.zmt`, whose `9534DE4A` says
  which wheels: 1 front, 2 middle, 4 rear, 8 all. Lowered steps also stiffen the springs.
- The app writes the step into the vehicle's record with the wheels (`WheelMod.cs`), so a stock car's own step shows only once its wheels
  were changed. How it looks and drives in the game is UNVERIFIED.

### A converted car in every vehicle tab (0.6.1)

- The wheels of the Wheels tab show in every vehicle tool, saved or not: one `WheelMod` of the mod being edited for the whole app
  (`Services/CarWheels.cs`). A converted car has those of its own mod. `vehicle-finish --rims` gives them their colours.
- `ConvertedCars.Vehicle`/`Pick`/`Shown` hold which vehicle and which conversion is shown; `CarModelBox` is the **Model**
  box. `vehicle-finish`, `part-scene` and `livery-guide` take `--from <model file>`.
- `vcs-sources/NNNN.glb` are a converted car's own pieces. The open project names them by path, so a file keeps its number from one save to the next, and
  what only undo has stays until the mod is opened and saved again (`PartProject.Save`). Up to 0.6.8 each save counted anew: the open parts then named other pieces.
- `vcs-sources/parts-files.json` lists what the Part Editor wrote; the rest of the mod is other editors' and is kept on
  the next save. Models without the livery: `vcs-sources/livery-base/`. Engine sound: `vcs-sources/engine-sound.json`.
- An add-on car has handling and, for three at a time, an engine sound of its own since 0.6.4 (below); before, both were the donor's.
- **What picks a car's handling (2026-12-21) [game].** Two places in the vehicleinfo, each the joaat of an entry of `vehiclehandling.zmt`. They
  are the same in 314 of the 327 vehicles; the other 13 name variants in some records too.
  - The body: member `0xEC41BD9C` of record 0xE59AA857. An add-on of bogan with only this one its own had its own mass (10 times: 0.6 km/h a
    second after full gas from rest) and its donor's torque: at 60 of its own it drove as bogan at 480 did, and at 240 as bogan at 60.
  - The engine: `0xFB1F80FF` of the upgrades' records (0x51019114, 25 in bogan). Changed too, 60 of its own gave 4.6 4.0 3.9 4.2 km/h. Not
    `0x120E5836`, nor the list `0x907E59CD`: with either changed it drove as bogan. Gearbox: UNVERIFIED which of the two.
  - Peak torque works on a stock car: bogan (240: 14.9 14.1 14.6 15.8 13.3) with 60 did 4.5 4.3 4.4 4.4 4.1. At 480, 17.9 and 14.7, and the
    same as stock after 3 s: likely the tyres (UNVERIFIED). banshee, untouched in that install, drove as stock (one clean pull).
  - On mobilityscooter's body (a block 0x70317F27 that bogan's lacks) the car was under the map from the start (one run).
- **What picks a car's sound (2026-12-22) [game].** `0x120E5836` of the same record names a car's object in the sounds (GAME_OBJECTS): in 231 of
  the 327 vehicles it is one of the 260 car objects, in three of them another car's. An add-on keeps its donor's. Five of the 260 are
  named by no vehicle; three have an engine and all of bogan's 13 slots or more: 632797ff, fb7576cb (these two share an engine),
  5deaa6b8 (no `interior`). An add-on of bogan naming 632797ff, with that object's engine the spare 1183584f with three test tones and its
  other slots bogan's: the tones at the revving pitch in 51 of 146 slices of 0.68 s; bogan in the same install in none
  (`agents/evidence-2026-12-22/addon-sound`).
  - In the app: `forza-engine-plan --new-car` puts the engine on the first of the three no other mod claims (`voice` in
    `vcs-sources/engine-sound.json`, `voice:<hash>` in `--taken`), its other slots the donor's; `mod addon --sound 0x...` writes the name,
    and `--info-only` without it keeps the one there. None free: the donor's object, as before. The Sound Editor shows the car as a row of its
    own; the dyno follows (`heard_engine`).
  - [game] Forza's Integra added as `itg2` on futo by the app, both driven in one install: new car engine 44.0 dB over 40-2000 Hz while
    revving, hiss 21.0 under it; futo 42.4 and 22.4; no sample clipped (`addon-sound/integra-result.txt`, clips and frames beside it). No
    row of futo's is in the mod. That the engine heard is the Integra's was not measured here (the tones above were).
- **An add-on's own handling.** `mod addon` writes `vehiclehandling.zmt.vcsadd` (`{"handling": [{like, name, values: [{at, now}]}]}`) and both
  names above. vicerpf's `pso/handling.rs` puts a copy of the donor's entry, with all it points at but its lists of ids, at the end of the list
  (in no order). Copies of one in seven of the game's entries read as their donors, and none of the game's changed (test
  `entries_added_to_the_games`). Entries are copied from the game's data, so a donor another mod tunes stays apart. The Car Tuning Shop writes
  the add-on's `values`; the Part Editor keeps them, and moves a tune an older add-on mod had put on the donor (`Handling.KeepOwnAsync`)
  **[app]**. The mod as the app saved it **[game]**: at half torque 8.9 7.8 8.4 7.9 km/h after 1 s, bogan beside it 15.8 14.3 14.4 14.1,
  the add-on untuned 15.1 12.9 (one pull 9.1, disturbed). Evidence `agents/evidence-2026-12-21/handling-id`.

### The editors' 3D views, 2026-12-19

- **The window's thread must not take messages while it waits (2026-12-23).** Helix draws a frame with `Parallel.For` and waits for it on that thread; .NET lets messages in meanwhile, and a mouse
  message there ends the app (`0xc000027b` in Microsoft.ui.xaml.dll, `CXcpDispatcher::CheckReentrancy`, nothing in the log). `Services/StillContext.cs` waits without them, for 2 seconds at most.

- Helix's PBR writes light x colour without encoding it: give factors, vertex colours and lights in screen space. With
  `VertexColorBlendingFactor = 1` vertex colours stand in place of the picture, not on it.
- A model is up to three times in packs.rpf under one name: the finest is the largest, then the first (that is what the app shows).

### Render car and the dyno's workshop (`Services/Render`), 2026-12-30, all **[app]**

- `CarView` reads a page's Helix items every frame (they are plain objects) and draws them with its own D3D11 renderer (`CarRenderer`, `CarShaders`, room in `Workshop`): the page goes on as before,
  tools and picking included. Reading and drawing takes 0.1 to 1.7 ms of the window's thread. What a mesh is made of is kept beside its geometry (`Known`), since Helix's materials don't say it.
- `Color4Array` of a Helix picture is empty rather than null when it is a file: compare its length with the size.
- Paint mirrors the room from a cube of 1,024 with 8 levels. The level the card picks is far too coarse on curved panels (a hazy, matt car): 1.6 levels finer, as a view at rest is 48 pictures, each a little aside.
- Under a coat of lacquer the paint itself must hardly mirror (f0 x 0.15), else dark paint looks dusty.

### A model's own pictures on a converted car (`car_convert/textures.rs`), 2026-12-30

- All go onto one 2048 picture and the triangles that have them are printed once more, as a livery's are (the stickers' shader), over the plain finish. UVs that run past the picture are moved back by
  what hangs together, or triangle by triangle, up to two repeats.
- VICS had `atlas.rs` for several liveries on one picture until 0.3.8; `textures.rs` does that too. Unlike in VCS a livery isn't held to 1,000 pixels there beside other pictures, so that it stays sharp.
- Prints are written as `BLEND`: as `MASK` the default view drew their clear places over the paint, and the body was gone.
- The paint of GTA V's old cars has a second picture (`DiffuseSampler2`, second UV set) of rust, clear on most of it (`vehicle_generic_worn_rst`). A `_hi.ytd` beside its `_hi.yft` was taken for another car's.
- Seen in the game on one truck, the `bodhi2` on bandito (run tex75): rust, tan seats, dashboard with its gauges and stickers, by day and night, in the cabin as well as outside **[game]**.

### GTA V add-on cars (fivem.rs), 2026-12-19

- Read off `references/Models/5m cars/wraith19.rar` **[offline]**. `.yft` and `.ytd` are RSC7: magic, version (162 fragment,
  13 textures), system flags, graphics flags, then raw deflate. Offsets are in fivem.rs. The geometries' own index and
  vertex counts are 0 (ZModeler): the buffers' are right. `_hi.yft` and `.yft` are the same file in this pack.
- The car is one skinned model, every triangle on one bone (0 mixed): doors, bonnet and boot go by bone. The wheel is a
  physics child's own drawable (`wheel_lf` only), drawn at all four, half turned on the right.
- Not taken: hubs, brakes and suspension, plates, the glass's inner copy.
- Clothes (`fivem/clothes.rs`, 0.6.5): `.ydd` (165) and `.ytd`, by their published layout. No real file was on the PC: checked with
  `test-kit/fake_ydd.py` only, **UNVERIFIED** with real ones. The body is laid out as this game's (hips at 0, feet about 1 m below).
- Engine sounds (`gtav_sound.rs`, 0.6.5): `.awc`, IMA ADPCM and plain; checked with `test-kit/fake_awc.py` only, **UNVERIFIED** with real
  ones. Its idle's tones were in the recording of the game (8.7, 26, 35 and 52 Hz: 1, 3, 4 and 6 times the turns), and while revving
  200, 300 and 400 Hz (4, 6 and 8 times 50 turns a second), sliding down after **[game]**.
- `<car>_sign_N` textures are liveries, on the second UV set of the paint whose `DiffuseSampler2` names one. The paint stays
  under the livery: models without the stickers' shader get no livery, and would have holes.
- `carvariations.meta` is read for the colours only (`fivem/tidy.rs`): the first two numbers of `<indices>` are the first and second colour, of GTA V's palette of 160. Handling stays the donor's:
  GTA V's drive force has no checked conversion into this game's torque.
- A shader's `matDiffuseColor` of (2, n, n) stands for the car's own colour n: 1 body, 2 second, 4 rims, 5 none, 6 trim, 7 dashboard. A second skin of paint within 5 mm of another is left out.
- Badges are pictures on see-through pieces (`vehicle_badges`, `decal`, `decal2`): cut out along the picture's edge into chrome or black pieces, up to 1,500 triangles each and 24,000 a car.
- Police lights are stored at a tenth or a hundredth of their size and grown when they turn on. A cabin with the wheel on the right is mirrored, writing turned back.
- Locked cars start with `FXAP` (asset escrow): refused, on purpose.
- Windows' own tar.exe (bsdtar 3.8.9 here) unpacks .rar, .7z and .zip. **UNVERIFIED**: whether older Windows versions' do.

### Need for Speed Unbound cars (nfs.rs), 2026-12-19

- `references/Models/NFS Unbound.zip` holds **no Frostbite files**: exported binary FBX meshes (7500; 7200 in the Mustang),
  metres, y up, front +z, left +x, no materials, vertex normals **[offline]**. `CARS.zip` inside is stored, so it is read
  in place; packed inner zips up to 1 GiB are opened in memory, so MAPS.zip and TEXTURES.zip never are: no textures.
- `car_<make>_<model>_<year>[_<slot>_set<X>[_alt<Y>]]_mesh.fbx`. No slot: the shell. Set A without alt: the part it is
  sold with; other sets are the tuning shop's. 138 whole cars, 44 shells only (versions of other cars), not offered.
- Shell: each vertex on one bone `PART_n`. Every intact window's bone is followed by its smashed version (dropped: same
  box within 4 cm). Doors are in the shell or in `doorl/doorr_seta`. Traffic shells are the whole car.
- What moves on a pivot lies at the origin (pop-up lamps, some spoilers, vents): its place isn't in the files, left out.
- The wheel's place comes from the arches: the lower edge of the bodywork, a circle fitted to it; the rounder of eight
  tries wins. An arch that isn't round takes the other axle's. No arches: armoured truck and garbage truck.
- The 2017 M5's cabin is stored 1.5 m too far back: moved under its windscreen.

### Texture stores can be added to (0.6.5), 2026-12-22, **[game]** unless it says otherwise

- A texture that no store has is added by vicerpf (`<store>.ttpf/<16 hex>.new.png`, src/ttpf.rs) and drawn by the game: on a
  livery (2048² and 1024², near, at 12 m and 32 m), a plate, a window sticker, a print on clothes, and with two mods' in one store.
- **A store `<name>_i_n.ttpf` holds only keys with `key & n == i`**: all keys of the game's stores that are numbered so, and the
  game goes by it. A key in the wrong store isn't found. (`_0_3` to `_3_3` are four stores.)
- A texture's record has descriptor bits nobody has decoded; for each shape (size, DXGI format, tile mode, number of levels)
  they have one value in all 57 stores **[offline]**, so a new texture takes them from one of its shape. A shape no texture has can't be added.
- Our keys: `564353` ("VCS") in the top three bytes, then a random or a content mark (`StoreTexture.cs`), so two
  PCs don't pick the same one. The lists of "free" textures are gone, and `map-textures` with them.
- After adding, every other texture of the two stores tried (5,278 and 10,795) is byte for byte what it was **[offline]**.

### Liveries (livery.rs, Livery Editor), 2026-12-18

- **The tuning shops' liveries can be replaced one by one** (2026-12-24, issue 1) **[seen in game]**: Elegy (both slots), Burrito, Infernus Classic and Outlaw, built in
  the app; the same cars' other liveries and plain recipes stay stock.
  - A part (`0CAEF606`, vehicleinfo.zmt) in slot `805D8F10` ("picture") or `46268FEE` ("design", in colours of the buyer's choice) lists a `44CC9D8C`, whose `5EB5E655` names
    a look: `B07176AB` in the car's own vehicleinfostr.zmt (`B411FA7E[<look>]`). The part's `73B59518` is the shop's item, `5F648F4F` is not 0 when shops sell it.
  - The look's textures (name64, lowest byte first): **`5985B36D` is the picture** in full colour (BC1, sRGB); `4363C5D0` (picture slot) and `8AA8268C` (design slot) are
    **masks** (BC7, linear). Of a mask, red 128 is the zone's colour, 128 to 255 goes over to the picture; blue is the zone (8 is zone 0, steps of 16), green the tone.
    790e7ae74f998cd9 (4 x 4, 128 128 8) shows nothing of its layer, af7fe166c575ae7a (255 128 8) the picture everywhere.
  - Bits, one a zone: `3B97F9DA` the zone is the car's own paint, `0CA3D8DD` it takes the picture, `825BDF52` it blends, `75C34D79` it has three tones. The Elegy's Pixel
    Overdose took a picture only with these set.
  - **Designs without a picture stay without one**: Twin Stripe Shaded (`5985B36D` is 0) showed none with every one of these values changed, so the app doesn't list them.
  - **The colours of the zones** (2026-12-28): the look's lists `D6E7BE1F`, `984CB76A`, `877C2010` have 32 entries each, zones 0 to 15 of the mask `4363C5D0` and then
    those of `8AA8268C`; an entry's `328F860C` is a palette `F1379639` of common_vehicle.zmt, whose `5BDC13E3` is the colour (red the lowest byte, as on the screen). The
    bits above are the same: low half the first mask, high half the second. With its `75C34D79` bit a zone has three tones, picked by the mask's green (0, 128, 255), one a list;
    without it only the first list counts. Seen over 202 liveries: a tone that a list leaves at its default is one the mask's green never picks **[offline]**.
  - Masks 7b5f912e1535d135 and 4799b570ed6dc8de (96 liveries) are in no loose store; with the picture everywhere, as af7fe166c575ae7a, those liveries look whole. Five more
    textures are in none, for seven liveries: Paradisal Keys (yougaxl) isn't drawn, six are drawn from their other mask alone. What `825BDF52` and `C8972740` do, and the finishes, isn't known, nor drawn.
  - The Livery Editor draws them so (`livery-shop`, livery.rs `shop`): on 166 of the 167 vehicles with sold liveries, one each. Compared with the game: not yet.
  - Pictures lie on **UV set 30**. On 52 cars of every class no two panels share a place there (at most 0.06 of it).
  - The app adds two textures of its own (`.new.png`) and points only that look at them (`.vcsadd`), so nothing of the game's is written over. A `.new.png` is sRGB: the
    mask's 128 and 8 are written as 188 and 50.
  - 5,733 looks; 2,475 livery parts are sold, on 327 vehicles; 419 take a picture (167 vehicles; 352 on the 147 the Livery Editor lists). `vicerpf liveries <game> <vehicle> -o x.json`.
  - Shop names: catalog_sp.zmt `50B297C8` (item) -> `063FA3F2` -> `C9B8217D` of type `73186832` -> text keys in idb_vehiclemod.zldbmt and global.zldbmt.
- As meshes, the game's only stock liveries are the golf caddies' (`caddy_*_livery(_hi/_mid).zft`, vehicles_utility.rpf): kit
  elements in a part whose slot is joaat("livery") 0x805D8F10, drawn by shader 0x4D2B05E7 with params 346394ea,
  7d4f12e2, 84c69350, 58b6e707 all naming one BC7 logo sheet with alpha **[offline]**. A spawned caddy has no livery
  part (lv3), so the stock logo was never seen in game.
- **A car's colours come from its finishes (last byte of stream 24, one id a panel: 00 shell, 01 bonnet, 02/03
  bumpers, 05 boot, 3b-40 doors and wings, 4a-4d door edges), not from textures.** The body and decal shaders'
  picture slots hold packed normal maps (R and G, B 0, a mask in alpha; the shocks' 8ce7e8a7bef07ce3). A picture
  put in 0x4D2B05E7's four slots on a futo drew only dark marks / grey gloss patches, no colour (lv2, lv3) **[game]**.
- **Shader 0x412DA645 (the stickers': labels under the bonnet and in the cabin) shows a picture's colours**: its
  DiffuseTex 0xC8E8C282 is a full-colour BC7 sheet with alpha; BumpTex 0x1E77BF4C. Livery triangles copied 4 mm
  (12 mm on middle models) out from the paint into a geometry of that shader, DiffuseTex pointed at a props-store
  texture with a `VCSDEP` tag, drew the picture in its colours on both sides, the roof, bonnet and boot (lv4, lv5,
  lv6 made in the app) **[game]**. Evidence: `IMPORTANT ARTIFACTS - KEEP/evidence/2026-12-18-run-lv-livery`.
- futo: 0x412DA645 is in futo_hi (g31 chassis sticker, 2 tris, no bone numbers; g33 cabin labels, 1-byte bone
  stream) and futo_mid (also g65 at level 1), not in futo.zft: **no livery far away**. Its bones go past 255 (296), so
  vertices on such bones are numbered to the chassis and bound to their own bone through stream 33 (`bind`); that a
  door's livery then opens with the door is **UNVERIFIED** (no door was opened in a run).
- **Which model the game draws: futo_mid even for a futo 4 m from Jason (the follow camera a few metres behind
  him); futo_hi only for a car right under the camera.** A livery on futo_mid only showed on the spawned futos
  (lv9); a livery on futo_hi only did not show on futos 4 m and 12 m away, but did on a futo next to the camera
  (lv10) **[game]**. So a car mod that changes only the `_hi` model is hardly ever seen: change `_mid` too.
- livery-build run on all 143 `cars*` vehicles of `gta6ts-core vehicles` (2026-12-18): 88 take the livery on
  `_hi` and `_mid`, 50 on `_hi` only (no 0x412DA645 in `_mid`, e.g. bogan), 5 on none (bison3800, buffalo6,
  coquette, hermes, slamvan; the build now refuses them); none on the far model; no other build error **[offline]**. Only futo was seen in game; that
  a `_hi`-only car's livery shows only up close is inferred from futo's lv10, not seen on bogan.
- The chosen shader's stock triangles look at a clear patch of the picture, so the car's own labels of that shader
  are not drawn. Its BumpTex is set to ad54f974b44dd962 (the plain stickers' bump, in no store) so the livery isn't
  embossed with the dash icons' bump **[offline]**.
- The vehicle archives' chunk 4 has kind 1 (props: 2); vicerpf keeps either (VCS-CHANGES.md).
- The cube sculpture near the test spot turns plain brown after cars are spawned, with or without a livery (w1, w3,
  lv3, lv5): the game's streaming, not a mod. Cars near it can draw black or purple for a while too, the player's own
  car included, also before an add-on car was spawned (ad19, ad20, ad21; textured again later in ad21): likely the
  same streaming, **UNVERIFIED** (no run without mods compared).

### Add-on cars (vicerpf `mod addon`, item 13), 2026-12-18

- A new car beside its donor needs no pack folder or dlclist entry: every file is **added inside the stock archives**
  (vicerpf `mod addon`, `src/addon.rs`). Test: ambulance -> vcsamb (test-addon), the Forza R32 on bogan -> gtr32
  (R32-addon, made in the app) **[game]**.
- What the game needs, each found by a run: the new `<name>/vehicleinfo` in vehiclecontent.zmt's root file list
  (root struct 0x3021E8C0 +0x80; else it is never read); a copy of the donor's vehicleinfo with **both** model strings,
  the 12 model keys, **member 0x42A27F04 of record 0xE59AA857** (joaats of `<model>/vehicleinfostr`, `/hullinfo`,
  `/handlinginfo`: with the donor's, the game reads the donor's files on the spawn and draws only the floating
  interior props, no body: ad4-ad15) and **every record `name`** renamed (they are the vehicle's own: with two
  vehicles sharing them, spawning the second crashes at image+0x33058b, a lookup in a sorted list finding nothing:
  ad3, ad17); copies of vehicleinfostr, hullinfo, handlinginfo, lights with the model key changed; the fragments
  (`_hi`, `_mid`, base) under the new name; the donor's records in the class manifest vehicles_<class>.zmt copied
  (0x06B510A2 + LOD set 0x35113883; a donor's add-on part has the LOD set only) **[game]**.
- **Its name in the game** (0.6.5): record 0x78814510, member `0x120E5836` is the label shown on getting in (the game's: joaat of the model's
  name; the same member of 0xE59AA857 is the sound, see above). 0xE59AA857 has the maker's (`0x3DB8DF3E`) and the full name's (`0x27B00DC1`).
  All 327 vehicles have the three. Four new cars showed their own maker and name on getting in, two of them with no sound of
  their own; with only the sound's hash changed the name had stayed the donor's **[game]** 2026-12-23.
- `lights_and_vehicleinfo.zmt` lists every vehicle's records; since 0.6.5 a new car's are added at its end (`"records"` in its `.vcsadd`). The
  game starts and spawns the car with it **[game]**; whether garages and the phone's car app then show it is **UNVERIFIED**.
- **A new car's model that is longer than its donor's was not padded** (0.6.4 and before; fixed 2026-12-23): the material that makes lamps glow is
  added at the end of the virtual block, which moves the line between its two pieces of memory. For an entry the game has, the installer pads
  such a block to whole 64 KiB; a new entry had nothing to be held against. The GT-R on zion2 as a new car: read past a material's values at
  image+0x32532E when it spawned **[game]**. Now it is held against the entry its `VCSLIKE` tag names (`modpack.rs` `like_of`), `WRITER` 4.
- **The game stops while loading when a pool of its is full** (int3 at image+0x37730DE, 2026-12-23). What a vehicle's model carries with it is
  in five pools, sized in `data.rpf/data/gameconfig.zmt` (u32 after the hash): 0x56592A7C 100 (472 bytes each), 0x16867620 50, 0xF9E0C186 11,
  0xE160FB58 120, 0x1C652231 50. A new car on dominator9 adds 37 models: one started, two did not (either alone did, and both without
  `levels.rpf` or without `packs.rpf`); with the first pool alone made larger it still stopped. `mod addon` writes 4000 in all five
  (`{"words": ...}`). Other pools are in the same file (0x46D34109 the name, 0xB2510AA8 the size); their creators look it up by that hash
  (`0x50CEF40`), so a crash's registers lead to the pool, and that to its name.
- A donor's add-on parts can be plain models (`dominator9_intakes_filter_01.zdr`), not only fragments: until 0.6.5 they stayed on a converted
  car (the air filter lay on a Countach's bonnet) **[game]**. 2,864 `.zdr` in the vehicle archives (wheels included).
- Broke it: inserting the name into vehiclecontent's names/lights lists or renaming the donor's joaats (0x45D56ADA)
  made it explode on the spawn (ad12-ad14); joaat renames with record renames crashed (ad15).
- The model strings are written in place, so **the new name is at most as long as the donor's** (the app and vicerpf
  refuse longer). The new car keeps the donor's sounds and damage (so a new engine sound is the donor's too), and starts as a copy of its handling; traffic, garages and shops not checked.
- vehiclecontent.zmt and the class manifests get `<entry>.vcsadd` files (JSON `root_files` / `models`), applied in
  load order at install, so add-on mods merge: R32-addon + test-addon both in the deployed index, both spawned (ad22)
  **[game]**. `mod addon` reproduces the prototype that ran (ad18) byte for byte (test `the_additions_the_game_ran`).
- The Part Editor writes a converted car's hidden donor parts (`<donor>_bonnet_01`...); for an add-on they become
  `<new>_...` with their keys changed in the new vehicleinfo, so the donor's parts stay: bogan drew as itself beside
  gtr32 (ad22) **[game]**.
- Evidence: frames `D:\vcs-audit-vcs-audit-aa782941\ad16`..`ad22` (ad16 4757, ad18 4689, ad21 4724, ad22 4582).

### Wheel models and imported wheels (backend `wheel.rs`, item 14), 2026-12-18

- Rims and tyres are models of `levels.rpf/levels/americas/vehicles/vehicles_wheels.rpf`, each as base, `_mid` and `_hi`
  (569 rims, 52 tyres, counted in the archive). Rim and tyre parts are in `_common/wheels.zmt` (586 rim parts, 61 tyre
  parts; 51 tyre parts in use). Every tyre model is on some stock recipe; many rim models are on none **[offline]**.
- A rim is a unit wheel: axle along x, face (hub) at -x, radius 0.5 (rim_street_035_hi: x -0.268..0.25). One skinned
  geometry on 17 bones; joint 13 `rim_inside_edge` holds the barrel's inner edge at +x. tyre_car_001: x ±0.27,
  radius 0.787. The paint number is the last byte of vertex colour stream 24 (face 0xF1, lip 0xEF) **[offline]**.
- `wheel-build` (backend) fits a .glb wheel into such a model in place: axle = the box's shortest side, face = the side
  the hub vertices (radius < 0.3R) are on, turned to -x (`--flip` the other way); tyre = parts named
  tyre/tire/rubber/tread/sidewall, else the outer ring (reaching >= 0.97R, inner radius 0.55..0.88R); brake parts left
  out; each material's paint from the nearest stock vertex (majority). A Forza car .zip goes through `Forza.ToGlb`
  with mesh `WheelLF` **[offline]**.
- **An imported rim that was streaked, crumpled and black (2026-12-31, bl03 on the growler [game]; the causes [offline])**, three things:
  - 101 of 102 rims share the sheets 40e4aeb879b8c300 (shade and masks), 1e55853c852acacd (small bumps) and 9ef91b5062457048: bolt heads, chevrons, grooves. UV 28 picks from all three. Two fifths of the
    stock rim paint lies at about (0.0105, 0.963), which is plain (92 of 99 rims). An import had its maker's UVs there. Now all of it is at that place (`PLAIN`), unless its material is vicerpf's `drawableN_shaderN`.
  - Streams 24 to 26, 30 and 31 came from the nearest old point: another rim's wear. Plain stock paint has (0, 0, 0, id), (191, 128, 128, 63), (255, 0, 61, 61) and (0, 1) twice (`unmarked`).
  - `_mid`, which the driving camera sees, had twice the old rim's triangles (stock: median 5,041, most 9,762) and was thinned by shape alone: slabs between spokes. `LEAST`, `lighten_shaded` and `joined` (the seams of its own UVs gone).
  - Growler's first recipe has the finish Metal (6C59D549, material FC845582), 19 of 28 Metallic, and near-black paints. A paint took the first recipe's finish, so white came out as a mirror (`FinishToPaint`). That this is all of the black is inferred.
- FH6 wheels (2026-12-19): the aftermarket rims are `media/Cars/_library/scene/wheels/*.zip` (527 zips; 197 tyre zips
  in `.../scene/tires`), each holding `<name>_WheelLF.modelbin` and an AO swatch, no .carbin; a car's zip has its own
  `Scene/_library/scene/Wheels/<car>_WheelLF.modelbin`. The models are one unit wide along the axle at any size,
  radius 0.1395 (R32 and 5ZI_5ZRCopse), face at +x once turned as `car` turns axes. The library
  rims' solid meshes are bucket 25, a car wheel's 17 (both also have 28 and 56 meshes, skipped); what flag 8 means is
  UNVERIFIED. Backend `forza-wheel` writes one glTF group a material (Copse: chrome, chrome_ch1, steel_ch1, plastic,
  rubber (a valve, 160 triangles), blackframe, wheelpaint), x scaled to 0.45 of the height; the app builds it with
  `--face high` **[offline]**. Game: 5ZI_5ZRCopse on bogan (test-fh6-rims, wi13) at 12-150 m and close: red
  five-spoke with a darker centre, on every wheel **[game]**.
- vicerpf `convert --wheel-models <dir>` draws a vehicle with the wheel models of a folder in place of the archive's
  (the app's previews of a mod with imports).
- Game proof: the Forza R32 rim (in rim_donk_002) and a knobby test tyre (in tyre_drift_004) on bogan, test-wheels:
  wi2 frame 4614 close; wi10 (script camera above the road at heading 159.7 from the bogan) frames 4311 (5 m),
  4591 (25 m), 4771/4851 (50 m), 4911/4991 (90 m), 5071/5151 (150 m wide/zoomed): red R32 rims on every wheel at
  every distance, no stock rim, no wheel missing **[game]**. The Jugular shares tyre_drift_004 in only 1 of its 15
  recipes, so the stock jugular shown had stock tyres.
- Limits: every tyre model is in use, so an imported tyre always reaches other vehicles (the app asks and names them);
  other mods that write the same model aren't checked; only .glb and Forza .zip are read (not .gltf/.obj). Whether the
  game's tuning shop lists an imported rim under the replaced rim's name: **UNVERIFIED**.

### Handling and performance upgrades (Car Tuning Shop, `Services/Handling.cs`, item 16), 2026-12-19

All of this is **[offline]**: read from the files, no game run (no-launch rule from 2026-12-19).
- `data.rpf/data/vehiclehandling.zmt` is PSIN. Converted, it is 11,633,490 bytes of XML with 1097 entries (`_0xD7D2768D`
  items, type `_0x90779A14`). Each entry has a name `_0x93DB5464`: the joaat of a model name, sometimes written as text
  (`VEHICLE`, `Bus`). It also has a parent `_0x49A01A86` (0 = none) and typed blocks under `_0x41C8DEC7`. One name,
  0xA851F143, has two entries; the app takes the first.
- 309 of the 327 vehicles with a vehicleinfo have an entry under joaat(their name). The 18 without are trains, trailers
  and `_dmg`/`_frag` variants. An entry missing a block is taken to inherit it from its parent chain (per block,
  **assumed**): 277 have their own engine block, and 2 more resolve through a parent. 243 have their own gearbox, and 49
  more resolve through a parent. None of the vehicles the page lists as cars shares an engine or gearbox. Five gearbox
  entries are shared by several vehicles (planes, boats, bikes, trailers, and clarion/nepa/hemming/rhode/airgator).
- Engine `_0x88D3A1A3`:
  - Curve points `_0x175B6EEB`: rpm `_0x4AA61533`, share of peak `_0x38CF7186`.
  - `_0x81B322E1` is read as peak torque in N·m (futo 147, bogan 240, akane 230, mule 877).
  - `_0x17C18A65` and `_0x3DD36F76` are equal in all 328 engine entries but often 0. Meaning unknown; probably not a rev limit (italirsx 21800).
- Gearbox `_0x6FDD2F18`:
  - `_0x15ADD5EF` holds the ratios, reverse first (negative).
  - **Reverse against forward, [game] 2026-12-21** (own runner copy, a parked car, full gas or full brake from rest, the car put back
    between pulls; medians, time and km/h on reaching 5 / 10 / 20 m): stock willard forward 1.45 s 27 / 2.10 s 25 / 3.05 s 47, reverse
    1.70 s 24 / 2.30 s 35 / 3.20 s 48; stock zion2 forward 1.30 s 33 / 1.90 s 26 / 3.10 s 36, reverse 1.45 s 26 / 2.05 s 37 / 2.90 s 52;
    the owner's GT-R tune (zion2, torque 302 -> 604, final drive 4 -> 3.19) forward 1.30 s 34 / 1.80 s 37 / 2.60 s 63, reverse
    1.30 s 29 / 1.85 s 42 / 2.60 s 56; the converted BMW (willard, no handling of its own) as stock willard. The game's own cars reverse as
    hard as they go forward over 10-20 m, and forward speed dips between 5 and 10 m (the shift to 2nd, likely). Nothing is flipped; the tune
    made forward faster. Pulls per figure 3 to 11.
  - `_0x50FEE6C4` is read as final drive.
  - `_0xB52D7A76` reads as m/s and looks like a top speed (bogan 54.43). It is not the limiter speed in top gear
    (70 m/s on bogan's 0.324 m tyres).
- Body `_0xB4E0F8B0`: `_0x23762435` is read as mass in kg.
- **Upgrades.** The modifier block `_0xE6CE26EA` holds items `_0x53902009`. Each has a field (`name`, hex bytes, read
  little-endian), a kind `_0x98B0F52D` and a value `_0xD76D5429`.
  - Every modifier names a field the handling has. `e122b381` is 0x81B322E1, peak torque; `767a2db5` is 0xB52D7A76.
  - Kind 2 values are fractions (0.05, -0.25), so kind 2 is read as scale by 1 + value, kind 1 as add, kind 0 as set
    (**assumed**).
- **A car's upgrade list.** The game's performance upgrades are the 11 `vehicle_metadata.rpf/_common/power_mod_*.zmt`
  files (exhausts, intake_manifolds, camshafts, …). In each file:
  - A group (`_0x63368D27`) lists its levels in `_0xBF340AAB`.
  - A level is a kit item (`_0x0CAEF606`, slot `power_mod_exhaust` etc.) with an element (`_0xB8A87455`), whose `HASH`
    names a handling entry with the modifiers.
  - Names check out by joaat: `power_mod_exhaust`, `power_mod_exhaust_1..3`, `power_exhaust_1`.
- **Which car gets which upgrades.** Its groups are the vehicleinfo's own `_0xAB8E6E7D` list, plus the `_0xAB8E6E7D`
  lists of its mod-set collections. The vehicleinfo names those collections in `_0xAEB6536D`; they are in
  `_common/modsetcollections.zmt`. `_0x59A59C3E` beside each list holds slots, not groups.
  - Most cars get only the exhaust group, through collection 0x6671C8A4.
  - 14 cars name all the other kinds themselves: akane, bison, buccaneer, carbonizzare, ganado and others.
  - comet7 and tailgater2 name 2-level groups.
- **What the levels hold.** The exhaust and air filter add +15 peak torque at each level; the intake manifold adds +20.
  Camshafts, cylinder heads, pistons and valves hold peak torque ×1 (kind 2, value 0). Cooling, exhaust manifold, fuel
  and ignition have no numbers. In this data, levels 1 to 3 hold the same numbers.
- **Writing.** The app writes into the mod's `data.rpf/data/vehiclehandling.zmt.xml`: the whole file, changing only the
  car's own entry, only numbers that differ. It is saved without a BOM, with vicerpf's LF line ends.
  - `mod check`: 0 errors.
  - `mod pack`, then `convert` back: identical to stock except the edited numbers (bogan torque, final drive and first
    gear, akane final drive; tu3).
  - Whether the game drives differently with them is **UNVERIFIED**. Game proof waits for the owner's run.

- **Which wheels are driven (2026-12-27) [offline].** Block `_0xEDF48412`, in 226 of the 258 vehicles looked at (the rest are boats). `_0xBD115D49` reads as the
  front wheels' share of the power: 0 on Banshee, Dominator, Futo and 131 more, 1 on Akane, Blista, Asterope, Bogan and 12 more, between on 76
  (Elegy 0.1, Drafter 0.225, Sultan 0.24, Baller 0.5). With it go, in nearly all of them:
  - `_0x241B25DE`: 0, 1, and mostly 0.5.
  - The front, rear and middle differentials `_0xE43AEF0E`, `_0x93F0D90A` and `_0xDD53A106`. Two equal numbers (`_0x0688BAF8`, `_0x42B73DB6`) and a 0 or 1
    (`_0xE30880C6`) are 0.75 0.75 1 at the front of FWD, 0.36 0.36 1 at the rear of RWD and 0.7 0.7 1 at both ends of AWD, else 0. `_0xD430CAE1` of the middle
    one is true for AWD only.
  - The Car Tuning Shop on Linux sets these nine (`DriveNumbers`). `vcsadd` values can be true or false (1, 0) for it.
  - `_0xD1E587F0` differs by kind too (0.12 to 0.2 for FWD, about 0.35 for RWD), but AWD cars overlap with both: left alone.

### Linux app: wheels, reopened conversions, the steering wheel's side (0.7.1-linux.13), 2026-12-27, all **[offline]**

- **Wheels belong to the open car** (`CarBench.Wheels.cs`), not to the one mod being edited as on Windows. Imported rims wait in the work folder (`parts/rims/`) and go into the mod when the car is saved; a rim that is no longer on goes out of it then.
- **`vcs-sources/conversion.json`** (`Conversion.cs`) keeps the model's path, the pack it came from, the fit, the finishes and the options. `vcs-sources` is in no install or export. Without it, or without the model, the Car Converter asks for the file.
- **`--swap-side` is gone** (VICS 0.1.0). It mirrored a model's cabin island by island, and on models whose cabin isn't apart from the rest it turned over nearly all of the car. The game seats
  drivers on the left only; Vice City Studio's seating (`ahead`, driver.rs) moves them along the car, not across. `driver::side` still tells of a steering wheel on the right.
- `size` of a wheel is its radius: the wheel gets twice as much higher, and the tyre stands that much lower in the picture.

### Wipers and openings of the game's cars, 2026-12-27, **[offline]**

- Bones: `wiper_arm_{lf,rf,lr}_parent`, `_mover` and the arm, and `wiper_blade_...`. The arm turns about its parent's local Y and is parked nearly flat. 139 of the 143 cars have arms and blades weighted to them, the Akane too (`rain_of_the_cars`).
- No angle or speed of the sweep was found in the data. What a conversion does with them: "Rain" below.
- How far doors, hood and trunk open is in the car's `_hi.zft`: records of 11 values, then the bone's hash (Drafter about 72 to 75 degrees). The app's Animations tab guesses 65, 50 and 55 (`Openings`).

### Rain on converted cars (`parts/rain.rs`), 2026-12-29, all **[offline]**

- **The sweep mask** is a mesh nobody sees (shader BD71BDBF, 272 to 368 triangles on akane_hi and its mid) on the bone `windscreen`. Its UV 28 runs across and along the
  sweep, its colours change along it. Until 0.2.0 a conversion took off the game car's wipers and the piece `windscreen` with the mask on it, so nothing moved and nothing was cleared.
- **What is done now**, in all three distance models, by the plan of the nearest: the old and the new windscreen are found by their panes (facing ahead and up, the widest); the wipers' `_parent`
  bones, what is on them and the mask go from the one to the other, turned by the difference of the slopes. Each wiper is then set (height and two tilts, least squares) so that its blade, parked and
  turned 40 and 80 degrees, is as high over the new glass as it was over the old. The mask is draped, and UV sets 30 and 31 of the glass are looked up where the point was on the old glass.
  '95 Cheetah on akane: within 7 mm over the whole sweep. Wipers of each of 163 vehicles on windscreens of five others: 715 fit, 33 don't (`on_the_games_cars`); then there are none, and the save says so.
- Rear wipers of the game car go: most models have none there. The model's own front wipers go too, told by name (the converter's part `wipers`) or by their shape (`wipers_by_shape`).
- **The cabin** is three things in the game's cars, looked at on what is seen from their seats (`what_tells_a_cabin`, `on_the_games_cars`):
  - the list of meshes: nearly always the inside's or that of what is seen through (painted cabins, as sentinelclassic2's and lasso's, are in the outside's);
  - UV set 29's u below 0: on 157 of 172 vehicles (median 97 % of the area seen). 15 have it nowhere (sultan, tulip, hellion, sentinelclassic2, mule and other trucks), so it can't be the
    only thing that keeps a cabin dry;
  - stream 25's first byte: 0 on 41 to 65 % of the cabin and 0 to 2 % of what looks up under the sky (nine cars, those without the UV mark too). It is highest low down on the sides and under the
    car, so it may be how much dirt or wet a surface takes: a guess.
- A conversion took all three from the nearest surface of the game car: 641 of 800 rays up from the Cheetah's driver met a ceiling marked as outside, with 38 in that byte. Now what is seen from the seats
  and shut in (3 of 4 ways out blocked, windows count) is the cabin's in all three. Paint stays in the outside's meshes. A car without a roof keeps the old rule. **UNVERIFIED in game**: that this is
  what the rain goes by, and that the wipers move and clear the glass.
- The shape that keeps water out (`Layout::odd`) is in 6 of 143 cars only, all open ones, and in boats. If drops still *fall* through a converted roof, look at the hitbox: it is the game car's.

### A model through Blender and back (`whole.rs`, 2026-12-27)

- Blender 4.5 keeps of a glTF's vertex its place, normal, UV sets, weights and colours it knows. `extras` become custom properties and
  attributes with `_` come in, but it writes neither without being asked, nor tangents. Sets of UVs always go through, to the bit for whole
  numbers up to 2^24 (v is turned over, `1 - v`, both ways). So a vertex's number is a set of UVs: `(number, mark)`, the mark 20 bits of a hash
  of the number and the model's mesh. An edge cut in two gives a middle whose mark is wrong: taken as new.
- What it changes unasked: 1 to 8 normals of a piece (corners of slivers), the vertices' order and count (one more where a normal differs), and
  a triangle with the same corners as another goes (a sheet drawn from both sides). `settle` and `twins` put those right.
- vicerpf's glTF has a mesh a drawable and a primitive a material, so linux.14 to .17 gave the whole car as one object or two. `by_part` gives each bone's part a node of its own (akane_hi 205),
  as the preview has them; a point two parts share is in both and `gathered` makes it one again. 15 models (cars, a bike, aircraft, parts, a medium and a far one) through Blender 4.5: the same **[offline]**.
- Materials are named by what they are (`looks.rs`): the body's by its points' surface numbers (CarSurfaceTable.cs), one of the game's becoming up to 13; the others by their shader. `[drawable.shader]` behind the name
  is what `piece_named` reads. A triangle's look is what most of its corners are. On the way back one with another look's material gets that look's number (`whole::looks`). That the game shows it so is UNVERIFIED.
- Shaders of all 10,854 high vehicle models by the parts they are on (`shaders_of_the_vehicles`) **[offline]**: 03b27476 behind lamp glass, 469ebe36 seats and steering wheels, 4d2b05e7 grilles and decals, 35186d39 rust and dirt
  overlays, 4dc0ac6a turning rotors, 921b19e5 and 17f62112 signs, e0166a30 canopies. f119f925, 31212453, 416806db, fc34f08b: not told, `Other <hash>`.
- 21 of 8,332 points of one piece of a converted Tourer (lasso_hi) come back from Blender another, over `settle`'s limit: the piece is written anew, its triangles all there. The same in linux.18.
- All 327 vehicles' high models: export and put back without Blender, the same to the byte; 40 of them through Blender with nothing done, the same **[offline]**.
- `rebind` changed stream 33 on buses and aircraft that nobody had touched: the game has vertices there whose bone has them in another place. What
  has its old place and old stream 33 is left now.
- Boats and open cars have two geometries of three floats a place and nothing else (`Layout::odd`), the shape that keeps the water out. They stay the game's.

## Scripts, and the buttons of VCS mods

- Menus are `pause_menu/screens/...zmt` in `data.rpf/data/ui/ui_content.rpf`, with textures in
  `textures.rpf/textures/ui/*.rpf/*.ztd`. Text is in `data.rpf/data/lang/american_final.rpf/global.zldbmt.json`.
- Button actions: the Menu Editor of VCS writes `<mods>/vcs/<mod>/actions.txt`, and the loader does what a pressed
  button should do (`modloader/scripts.cpp`). Lua and program actions on the pause menu's buttons work in game
  (run g1, 2026-12-17) **[game]**. Larp's pad script: `MENU` opens the pause menu with Map selected, `DOWN`/`A` move
  and press, and `Y` gets out of the car.
- Lua: `<mods>/vcs/<mod>/scripts/*.lua`. The API is in `docs/09-scripts.md`. Test runs used `game.ready`, `player.teleport`,
  `player.heading`, `player.outfit`, `game.time` and `game.weather`; the outfit change was seen in frames **[game]**.
  For the others, check the script log lines before relying on them. `vehicle.spawn("bogan")` put the installed
  conversion in the road nearby **[game]**. `player.vehicle()` still gave an entity after the player got out with `Y`.
  `player.teleport` worked from the car in g1/g2, but in g0 it returned true without moving the player.
- A test spot that frames reliably: on this test Larp's save the game starts in a car at (-1003, -807), with the
  camera facing the Food & Pharmacy building to the west. In VCS's Map Editor it is the view from (-1003, -807, 3) with yaw
  270 (yaw: 0 north, 90 east). Anything placed between x -1030 and -1015, y -815 and -795 is in that frame.
- The game camera on the test host keeps its world direction (about Jason's start heading, 115.5); `player.heading` turns
  him only partly and the camera doesn't follow (wi1-wi7). For views from a set place use `camera.look(x,y,z, tx,ty,tz
  [,fov])` / `camera.off()` (gamelink `camera_look`: a scripted camera, `render_cameras`): it worked in wi8-wi10
  **[game]**. The field of view narrowed at 28.7 and 14.3 but hardly below that (7.2 and 4.0 looked about 14);
  why is not known. Behind and beside the spawn the camera runs into buildings; above the road at heading 159.7 from
  (-1011.2, -811.1) it is open to 150 m.
- `vehicle.speed(car)` (gamelink `vehicle_speed`, m/s): in run hd1 it read the bogan's speed, called with the car's
  handle **[game, hd1 2026-12-19, from the session's notes]**. The form without a car is not run in the game.
  A `vehicle.drive` (zrox `drive_to`, the player driving a car to a point) was tried in hd1. It did not move the car,
  and the police (2 stars) attacked. It was taken out of gamelink and the prelude; an in-game pull for the Car Tuning
  Shop needs another way.

## Sound (beta)

The Sound Editor (sounds.rs, bank.rs, xma.rs, opus.rs, grains.rs, `Views/SoundsPage`) is in the menu as
**Sound Editor (beta)** since 2026-12-17; its doc is `docs/07-sounds.md`. The user tests it themselves: agents don't
test it, and release notes call it a beta build and say to expect bugs. Nothing about it is proven in game.

- **A changed bank is compared with what went in** (2026-12-26, `bank.rs same_course`): length, and the level of each 2,048 samples. Samples themselves can't be compared: noise comes
  back as other noise. 1,184 codings of the game's own recordings, also at the fewest bits, all pass; silence, a cut, a reversed and a much quieter sound don't **[offline]**.

### Engines from Forza Horizon 6 (forza_sound.rs), 2026-12-19, all **[offline]**

- `media/Audio/ModularCars/<car>-Engine.xml` names the packs (`<Channel Name="Engine|Exhaust|Intake" Stock="...">`);
  a pack is `media/Audio/EngineSynth/<name>.zip`. Every one of Forza's own there is zip method 22, the publisher's
  encryption. Since 2026-12-19, on the owner's word ("its fine to keep the crypto keys inside VCS, please put them in there
  as a bin file"), `forza_lock.rs` opens them with the archive key from the owner's public ForzaCryptoTool (GPL-3):
  `backend/src/forza_keys.bin` has that key and the HKDF salt and info, none of the tool's other keys (saves, GameDB).
  In the lock is a deflate stream; the zip's CRC checks it. All 1,100 engine packs open (the `Supercharger*` ones are no engines and are left out; test `every_pack_of_the_game_opens`,
  ignored, VCS_FORZA); 687 of 705 cars have both engine and exhaust. Sound mods' plain packs in
  `mediapc/audio/enginesynth` are read first. A modified car kept elsewhere is looked up in the game's list by its zip's name, then by the car named in its
  scene (`forza-engine <zip> --stock <cars folder>`).
- The Car Tuning Shop plays these recordings (`sound-engine`, `EngineRecordings.cs`): turn by turn at the speed the car
  has. A converted car's come from its mod's bank (`sounds.json` has the swap). Until then it made the sound up.
- A pack: a text for `ThrottleLevel,Acc` and one for `Dec`, each with `Granular,<turns>.dat,<sound>.wav` (the .dat: where
  each engine turn, two shaft rounds, starts, in samples) and `Loop,<rpm>,<wav>,<turns>`; `Idle*_<rpm>*.wav`. The sounds are
  MS ADPCM or 16-bit PCM, 48 kHz mono. `Dec` goes from slow to fast, the game's own decel recordings from fast to
  slow: `in_order` turns them round, turn by turn.
- A .wav of ours can carry its turns in a chunk `VCSt` (u32 sample, f32 turns a second): `sounds.rs` then takes them as
  they are and doesn't look for them.
- Of 214 engine objects in the index, 19 have ramps that no other object plays. The new engine goes into one of those
  (`host`, fewest recordings first: the journey's) and the two cars swap their `engine` rows; parts Forza doesn't give
  are copied from the donor, starting and stopping too. `NO_HOSTS` are a tank, an electric car and two-wheelers.
- Which car sounds how is now written as `<entry>.vcsadd` (`{"words": [[offset, was, now]]}`), not as the whole 20 MB table, so
  that several mods merge. It is refused when the game's table has changed.
- UNVERIFIED: that the game plays any of it, and whether idling at another speed than the donor's sounds right.
- **Exhaust upgrades, 2026-12-21.** Every car's engine object leads to two sets of exhaust recordings (`ENGINE_GROUP` 68,
  roles 1, 3, 5): one recording each, and a group of three each whose +6 is `0x5654B6FA` where other groups have a hash of
  their own (zion2: `262dd56b`, `e5ccbe7a`, `5a6936a7`, bank `b7d23e45db3d5bdf`). The three are the same engine over the same
  speeds with different tones (zion2 accel centroids 919, 659, 1335 Hz; correlation under 0.1). Read as the shop's three
  exhaust upgrades (`power_mod_exhaust_1` to `_3`), in group order. `sounds::index` (VERSION 3) gives them `level` 1 to 3; 159
  engines have the full set. **[game]**: the owner fitted exhaust upgrades to the GT-R with Forza's Sport_1 on stock and 1-2 and
  Sport_3 on 3 (host drafter, `drafter_extra.awc`), and they worked. That the group order is level 1, 2, 3 is not checked level by
  level.
- The hosts of the fewest recordings have no upgrade set; 16 one-car engines have one with every recording their own. `host()`
  takes one of those when the exhaust differs by upgrade. Forza: of 725 cars, the exhaust changes by upgrade on 515 and the
  engine on none (`upgrades()`, LEVELS Stock/Street/Sport/Race). `look` returns `exhaust` at its most upgrade and
  `exhaustLevels` (a level left empty takes the one below); `forza-engine-plan --exhaust-levels a|b|c|d`. App: the converter's
  "This car's own (…, with its upgrades)" passes them; `engine-sound.json` keeps `exhaustLevels`. Integra (ACU_IntegraR_01 on
  futo) through the app: stock and 1 Sport_6, 2 Race_1, 3 Race_2, as Forza **[offline]**.
- **Clearer sound, 2026-12-21 [offline; measured in game (Spare engines, int1), not listened to].** The game's engine recordings: XMA2 32 kHz, frames of 4 blocks of 128,
  ~760-1010 bits a frame (55-66 kbit/s); start-up/shut-down XMA2 without grains; 689 Opus 48 kHz and 15 PCM recordings beside them.
  Forza's sources hold little above 6 kHz (-34 dB), so 32 kHz loses nothing (mod bank spectrum within 0.3 dB of the source). What hissed
  was the coder: at 1600 bits a frame and noise shaping 0.55 the Integra came out at 31 dB SNR, 7-9 dB in the 8-16 kHz bands. Now
  `bank::XMA_BITS` 2400 (150 kbit/s) and shaping 0.45 (`xma.rs`): 39-42 dB, 15-16 dB at the top; `sounds::fit` steps down 2400, 1600,
  1000 before it shortens. Banks grow ~1.55x (Integra 5a7e01c9e656ac6c 1,185,792 -> 1,847,296 bytes); the game's 146 engine banks are
  4,224 to 15,322,288 bytes. Loudness: the Integra's recordings were 1.4-4.4 dB under the game's; a gain past the room (x1.06) now goes
  through `sounds::limit` (1.5 ms look-ahead, 60 ms release, at most 8 dB, `LIMIT` 2.5) and `grains::remeasure`: all within 0.2 dB
  but 1c6d8f99 (0.7 short). Research tests (ignored): `research*` in sounds.rs.
- **The exhaust limit is the hosts**: a converted car borrows an engine object only one car uses; 19 such, 16 with exhaust upgrades,
  so at most that many converted cars with their own sound at once. Past it: clone an engine object and its sound tree under new hashes
  in core.metadata (layout in agents/GOAL-2026-12-21.md). Not built.
- **How large a bank can be [game]** (2026-12-22): `core.metadata.rpf/b421088ddbc89176` has the places in memory for sounds, as many as 20 of a kind, each as large as the largest
  game bank of its kind: 1,196,032 bytes for an engine's own, 2,586,624 for its exhaust upgrades'. Its rows: hash of `archive/bank`, size twice, 0x800, the kind, 1 (151 engine banks).
  A larger bank isn't heard: with tones in the exhaust's recordings (a pitch for each level; `rigs/exl.lua`), banks of 1,992,704 and 5,486,592 bytes gave them in 0 to 3% of the
  windows at idle, 1,128,448 and 2,273,280 in 100%, on stock and all three upgrades (92 to 100% on the converted Silvia). `sounds::build` leaves out turns
  (`grains::thin`), then bits, until a bank fits. Tones can't be told while the engine revs: the turns are too short.
- **Turbo [game]** (2026-12-23, tones in the game's sounds, recorded with the radio locked): a car's slot `turbo` is an object of type 174: four of type 90 (stock and
  three upgrades) or 218 (none). Type 90: +12 a volume in hundredths of a decibel, +16 the whistle, +20 an air rush every car shares. The whistle is a wrapper (type 6, 23 bytes):
  +5 **its own volume** in hundredths of a decibel (1,200 to 2,900 on penumbraff; not a filter in Hz, as noted before: with 16,000 there tones of 3.3 and 7 kHz were 38 and 30 dB
  louder), +11 the row of what is under it. Under it a node of type 44 names the sound heard under boost, at one pitch, and a node of type 3 two hisses that go round by turns and follow the
  engine (`damage_core.awc` b90bf025 and c76c0ce5, their volume at +5 of a type 6, -24 to -18 dB). **There is no blow-off valve.** Ends of type 12, 17 bytes: +4 the frequency
  sound is cut under, +6 the bank, +10 the recording. Six turbos of type 90 no car has; four are of the right form (`spare_turbos`), two of them with an end of their own.
  - `sounds::tune` puts Forza's whistle (`Turbo_Turbine_*_Tbo.zip`, its fastest loop) in one of eight looped recordings of damage_core.awc that no sound names. The two volumes
    together are 3,900 at most: at some 5,300 the owner's ears hurt.
  - **damage_core.awc can't grow**: one larger than the game's is not heard at all, its crashes neither. `Bank::fitting_packet` keeps each recording in the pages it had.
  - The blow-off valve of a converted car is in its engine's recording off the throttle (`forza_sound::Turning::blow`): the turns from the highest speed down to 55% of it have the valve in
    order, so lifting off plays it.
  - Measured in videos of Forza (an upgraded Supra RZ, 42 blow-offs found by their recordings): `BOV_<name>_Small|Medium|Large` by the boost, the profile's Race column, one of
    four at its own pitch, once a lift-off, 12 dB under the engine at full throttle to the ear; the turbo's whistle about 19 under. The dyno plays them so (`RecordedEngine.Turbo`).
  - **How loud and how high [game]** (2026-12-23, tones as the whistle, penumbraff with its own engine, revved on the handbrake): with both volumes 33 dB together the
    whistle is 15 dB under the engine at full throttle to the ear; 25 dB more made it 33.5 dB louder. It has **one pitch at all speeds** (0.975 of the recording, a
    little lower while driving), starts about 1 s after full throttle and is full a second later. The dyno plays it so (`RecordedEngine.GameLevel`; 14 to 16 dB under).
    It isn't heard in burnouts with the camera behind the car, not even 25 dB louder.
  - Lifting off, a hum falls from 300 to 200 Hz, as loud as the engine: the game's two hisses following the engine, not the whistle. A mod has them as loud as the best
    turbo has them, 8 dB over the quietest (the four levels of penumbraff: 19, 22, 12, 20 dB), and an unmodded car with that one fitted was as much quieter.
  - The dyno looked only into a converted car's mod until 2026-12-23: for the game's own cars it played the game's sounds whatever the open mod changed.
- **What Forza plays (2026-12-23)**: `ModularCars/<car>-Engine.xml` has the packs at each upgrade, `RPMScalar`, the turbo's `Profile`, `TurboBOV`, `Burbles`; `Cars/ModularCarConfig.xml` turns
  profiles into banks at each upgrade; `EngineSynth/<pack>.xml` has how loud a pack is by throttle and speed. A sound mod's are in `mediapc/audio` and go first, `--original` leaves them out.
- **Spare engines (2026-12-21, test `research_spare`; [game]).** 215 engine objects are named by cars; of the same type and size (540
  bytes) there are 32 that no car names, with all six roles, none of whose role recordings a car plays. Their banks are in
  `core.vehicles.engines`, unnamed (found by their recording ids). A car's slot names one with one word, the spare's row in the table of
  references (futo -> 0b8fc706: word 88985 -> 91371). **A car plays a spare's recordings:** with the game recorded
  (agents/test-kit/loop.cs), three tones at 600:900:1350 Hz (their ratio survives the engine's pitch, `engine-tones/tri2.py`) in all
  of a spare's role recordings showed together at futo's idle pitch (k 0.46) in 7 windows of 0.7 s at up to 28 dB over their
  surroundings; the same tones in futo's own recordings in 17; the stock run in none (`engine-tones/three-tones.txt`). A single 1 kHz
  tone was not enough to tell (the engine pitches it, the city has lines of its own).
  - The converter (`forza_sound::host`) takes a spare before any car's engine: `sounds::index` lists them (`spares`: object, group,
    word), leaving out those whose bank is a guess between banks of the same recordings (0b8fc706's group, 31e2fb1a's): 24 in 6
    groups that share no recording; one mod a group (the mod's `Host` is `engine:<group>`). The swap is `from: "engine:<object>"`;
    `sounds::build` writes the spare's row of the kind the car's slot names. None of the 6 has the exhaust's upgrades, so a car
    with upgrades takes a car's engine that has them first.
  - [game] futo with 1183584f toned through `sounds::build`'s `engine:` swap: the tones in 49 of 146 windows at 20 dB or more (stock
    run 3), at one pitch (k 1.10). Then Forza's Integra converted by `forza-engine-plan` (spare 1183584f): while revving as loud as
    stock futo (engine band 30.1 dB against 32.0), hiss 8-16 kHz 20.4 dB under the engine in both, no sample clipped
    (`engine-tones/three-tones.txt`). Not listened to by a person.

### The backfire (backfire.rs, fsb5.rs, Backfire Editor), 2026-12-21

- **The flame** is `veh_exhaust_backfire` (joaat 0x2EF70754) in `data.rpf/data/effects/ptfx/fxlists.rpf/veh_core.zpt`, the only
  `veh_core.zpt` in the game (8,953,776 bytes decoded, system page 6,906,368). Its events pair emitters with the particles `_top`,
  `_side` and `_side_blue` (the purple core), `_sparks_gpu` and `_linger_flame`; `veh_exhaust_backfire_tint` pairs the same
  emitters with `_tint` particles. SixNG's `ptfx::rules` reads them (`backfire-info` lists them). In play the flame shows the
  purple `_side_blue` core, so it is `veh_exhaust_backfire` **[game, u3]**. The `exhaust_vfx` items of the mod shop (12 on
  penumbraff) were not looked at further.
- A mod changes it by carrying that file with floats changed in place (same size): `ptxu_Size` whd min/max keys scaled; the two
  RGBA curves of `ptxu_Colour` (ids e7851995, c1444d14) set to the colour times each key's own strongest channel (alpha kept);
  `ptxu_Light` rgb set. The plain particles draw an orange flame texture (`c409498b4c09288b` in the slot at +0x328 of the rule,
  64-bit texture-store hashes from +0x300); the `_tint` ones a white one (`7f3fe5446125fd58`). With only the curves changed the
  flame stayed orange with a blue core (x4); with the white texture it is the colour asked (x5) **[game]**. The sparks keep their
  orange: GPU particles, not changed. vicerpf installs it as a nested `data.rpf` entry like any other.
- **Where the flame is with an exhaust upgrade [game]**: `exhaust_vfxs` names `mod_exhaust`, `mod_exhaust_1` to `_4` beside `exhaust` to `exhaust_4`. An exhaust option's model has
  those bones (365 options of 4,003 models), and with one fitted the flame comes from there: penumbraff's three at the stock pipe. `parts::vents` puts them where the car's
  exhausts were moved to. With the last option fitted, 17 bursts in 15 pulls, all at the Silvia's hood.
- **What makes a pop** (the game's code, 1.0.2.1, RVAs): 0x837590 each frame, 0x8407b0 plays the engine object's +0xA4 at most every 61 ms. Lifting off: the throttle 0,
  the revs over a limit that is 0 with an upgraded exhaust and 0.1 without, once until the throttle opens again; changing up; the rev limiter (`revlimiter`); and `backfire`
  (5F6B9093), which other code can ask for (0x4534990: vehicle, kind). An engine's flags (+4) have two bits (0xC, 1 on dominator9 and 44 others) that let it pop
  without the upgrade: setting them on penumbraff gave no more flames in one run of 15 pulls (1 burst against about 5), so it is not offered. The numbers at +0x20C to +0x218 are times
  the engine's speed is smoothed with, not limits. Not tried: asking for `backfire` from a script.
- When cars backfire **[game]**: with engine, transmission, turbo, exhaust and intakes at their top option (u3 to u7), not on every
  lift-off. Lift-offs at speed (pad `bo4.txt`, full throttle 2.5 s then off) gave three flames in u6; 32 burnout lift-offs with
  the brake held (u4, u5) gave none; u3 had two in its six. The truck behind in u6 blew blue from its stack too: every vehicle shares it.
- **The pops**: recordings of `core.resident/vehicles.extras.awc` that the engine objects lead to. Of 260 cars, 88 lead to a set of
  13 single bangs (0.29 to 0.8 s), 99 to a set of 11 runs of crackles (5 of them about 1.1 s), 73 to neither, none to both. Found by
  which engines share them and by their waveforms (`backfire.rs` `BANGS`, `CRACKLES`), not by name. Not listened to (the test game
  is muted): UNVERIFIED that they are what plays at a backfire.
- **How loud [game]** (2026-12-23): the pops of 0.6.4 and 0.6.5 are the same recordings; 0.6.5's engine (intake, valve in the coasting part, exhaust upgrades that fit) is
  louder and covers them. On the owner's Silvia the loudest after a lift-off was level with full throttle (-33.6 against -34.0 dB(A)). The recordings are at their limit, so
  `Plan.pops` raises the 15 groups (type 15, volume -2.00 dB) that play them under cars' engines, in `eea904bacae41bbe.vcsadd`: +12 dB there gave +13.6 in the game, and the
  engine's own stayed. The game plays them 4 dB quieter against the engine than the files are, 2 dB up or down by chance, two semitones lower: `PopSource` does so too.
- A car with an engine sound of Forza gets `pops` 8 when it is saved, unless the user set a volume (0 counts as set; `Backfire.cs`).
- **Forza's backfire banks**: `mediapc/audio/FMODBanks/Backfire_{F6,I3,I4,I6,Rally,Rotary,Scallop,V12,V6,V8,W16}.assets.bank`, a RIFF
  with an FSB5 bank of Vorbis sounds (9 to 14 each, 0.04 to 0.73 s, 44.1 or 48 kHz). FSB5 Vorbis leaves out the setup header; FMOD
  keeps its headers in a table in `forzahorizon6.exe` of `{u64 pointer, u32 size, u32 CRC-32}`, the CRC a plain CRC-32 of the
  header, which the sound's chunk 11 names. All 122 sounds need only 2 headers. `fsb5.rs` reads them from the owner's exe at run
  time (nothing of Forza's is in the repo) and decodes with symphonia's Vorbis decoder: ident header made up with blocks of 256 and
  2,048, then the packets (u16 size each). They came out as clean bangs. `backfire-pops` maps them onto the game's pops by length;
  a built bank held the Forza V8 pop (likeness 0.978, test `a_built_bank_has_the_forza_pop`, ignored); the game ran 130 s with it
  (u7) **[game]**, not listened to.
- **Scripts**: zrox had `ADD_VEHICLE_CUSTOM_ITEM` and `REMOVE_` swapped (VITrainer's layout, same game timestamp 0x6AF783D4, has
  ADD 0xF8D9720AB9633C40 @0x04A7E390); `vehicle.item` fits now **[game, u2]**. `vehicle.shop` (VITrainer's shop slots, options and
  equipped at 0x03816DB0, 0x03817190, 0x01244DC0) lists 384 categories on penumbraff; fitting the last option of all of them took
  the car's body away (u1), so the rigs fit only the performance ones (Transmission 03bc4fb4, Engine 1324c9da, Turbo da2aa669,
  Exhaust 80116e55, Intakes ba5dedee). zrox's `particle_effects()` lists only effects of lists scripts asked for, so veh_core's
  were "not loaded"; `fx.fire` plays them anyway (`play_any_particle_effect_on`).
- **Wheel setups and whose car they are** (2026-12-31): a setup is a copy of a recipe. In a mod that makes a new car it lies in `new-car-data.json`, vicerpf renames it with the
  car's other recipes (`joaat("<car>_<recipe>")`), and `ModActions.Install` writes `setups.txt` with those names. Before, it named the donor and the trainer made the stock car.
  A setup, and wheels saved in another mod than the car's, get the rest of the car at install (`fitted` and `copy` in vicerpf's `pso/items.rs`), which tells wheel parts by
  `wheel_parts.bin`: after a game update write it again with the Debug app's test command `wheel|parts-table|<file>`. Seen in the built data, not in the game.
- **A slow Z-ROX menu** (2026-12-31, from the code, not measured in the game): the ticks run in one of the game's scripts, the first seen, so a script that waits makes the menu wait
  (`Rates` in `script_tick.rs` picks a busier one); and a menu not opened with a key of `MENU_KEYS` started as a controller's, which disables all 858 controls every tick.
- **The trainer's overlay** (loader 11, `modloader/overlay.cpp` + `gamelink/src/ui.rs`; 2026-12-31): the loader hooks DXGI's Present (found on a WARP swap chain), paints the
  panel with Direct2D on its own thread only when it changes, and blends it from an upload buffer with one draw on the swap chain's queue. Moving, typing and going back
  run on that thread; only chosen rows wait for the game's tick. Cause of the lag in 0.3.0 and 0.3.1: Suspect reads a DualSense over HID itself, XInput doesn't list it, and
  Z-ROX's menu then read and blocked every control through the game (~860 calls a tick). `vcs_ui_on` has to come before the DLL registers (first input read), else the old menu
  is used; `VCS_OVERLAY=0` forces that. **0.3.2 hung the card** (owner: F2 crashes the game; DXGI_ERROR_DEVICE_HUNG made again on an NVIDIA card in a test window): the shader
  reads a root SRV buffer, which has no bounds, and helper pixels beside the panel read outside it. Since loader 12 the place is clamped and the picture is copied to a buffer on
  the card. An even left and top hid it, so the test goes through many sizes, on the fast card. Before the first tick the DLL has no locks or memory: its `vcs_ui_*` do nothing until then. Test: `modloader/build/Release/overlay.exe`.
  Input (loader 13, 2026-12-31): hooks can't keep a DualSense from the game (the launcher reads it), so `zrox::keep_all_controls` disables all 858 controls each tick, a frame's, while the menu is open and
  250 ms more. `PLAYER::SET_PLAYER_CONTROL` (0x04507D60) is not used: its second number picks one of 9 lists that a script's id is put into, so another script's tick may not undo it. Not enough
  (owner, 0.3.4: input still went through). Since loader 15 it is kept where the game reads it: the game has one IGameInput object at 0x09AB15E8 (made in 0x059258A0), whichever launcher answers it. `overlay.cpp` takes a reading
  of each kind from it and replaces GetKeyState, GetMouseState and GetGamepadState (0x78, 0x80, 0xB0) in the readings' tables. That still leaked now and then (owner), so the game's own calls are replaced: GetGamepadState at 0x007A4255 (each frame,
  all controllers into one), 0x006AEDA4 and 0x006AEE59 (whose controller it is), GetKeyState at 0x043A1DCD. The keyboard's loop goes on to the *count* it asked for before, or to an entry of zeros: keys taken out must be zeroed behind the
  rest. Suspect does it in its poll (`gameinput/menu.rs`): pads at rest, keys cleared, before a reading is made. The tables are the fallback, and keep the mouse. **[offline]**
- **The trainer in PengVIn** (`pengvin/trainer`; 2026-12-31): native PengVIn loads `.so` mods only, so the DLL and its D3D overlay could not be there. VISE's menu is seen on Linux only where
  PengVIn's Windows build runs through Proton (its own guide; its native bundle has no menu). `vcs_gamelink.dll` has no imports and no entry point: the `.so` carries it, maps and relocates it by hand and links it
  as `linkGame` does. What Z-ROX looked for through the PEB (`gs:[60h]`) comes from the host (`vcs_host`), and PengVIn hooks the input function and PLAYER_PED_ID (`vcs_script_tick`; only for calls from the
  game's code). All `vcs_ui_*` calls are made in PengVIn's tick, keys are queued for it. Test with the game's file: `VCS_GAME=<folder> cargo test --release` **[offline]**; the first game function it calls is
  the current script's (0x04F61F00). **0.3.5 in PengVIn (owner): F2 only said "it opens when you are in the game"**, so no tick had come through. Not proven why; likely: detour chains run the newest
  first, so with another hook on PLAYER_PED_ID the caller is a mod's code and `is_title_code` turned every call away; a refused hook gave the same text. Since trainer 0.1.3 there are no hooks: PengVIn's `tick` is on a script's
  thread, so it starts the DLL itself (its input hook, once, leading to nothing) and runs `vcs_host_tick`. PLAYER_PED_ID is hooked only if no script is found there for 3 s. It runs under `run_guarded`: a fault is logged with its place. **[offline]**
- **How sharp a picture is loaded** (0.3.5, from a patch for VCS 0.7.4): a drawable's +0xB0 leads to a table with a list of floats, four a mesh, one a set of UVs: the square metres one square of UV covers (0: no such set). Checked on 8
  vehicles against their second set: futo 33.5 / 33.6, sovereign107 11.4 / 11.4 (`what_the_numbers_are`). A converted car kept the donor's; `raise_density` raises them to the livery's own, never lowers. **[offline]**
- **Liveries held in memory** (`modloader/pins.cpp`, same patch, method from Czft's loader): 0x528F2E0 `(u32 entry, u32 kind, float in xmm2)` asks for an entry's textures; 0x2EAEB0 requests a list of names, 0x528F760 says how much is wanted
  (0 to 8; an atomic exchange, so any thread may), which fades unless repeated. **[offline]**
- **Into a spawned car** (0.3.5): `engine::seat_ped` left the owner in a car without driving it, stuck. As VISE does: unlocked and no keys needed (cars made from a recipe are street cars), `TASK_WARP_PED_INTO_VEHICLE`
  (0x04BFA240, done some ticks later), engine on, and the old car goes after 0.4 s in the new one (`Seating`). **[offline]**
- **The car trainer** (`gamelink/src/spawner.rs`, F2; 2026-12-31): Z-ROX has one menu for each mod, so the spawner's became it. A vehicle's recipes differ in
  wheels, so the menu asks which one; taking one by chance gave other wheels each time. Wheels are never fitted to a car that is there: it is made again
  from the recipe. Immune sets the damage-proof bits and the tyres' flag four times a second on the car the player is in. **[offline]**: not run in the game.
- **0.6.3's pops stopped every backfire** (owner, 2026-12-21: no flames and no bangs on any car). `vehicles.extras.awc` is
  2,948,832 bytes; Forza's V8 pops made it 30,720 bytes larger, the owner's GT-R V6 32,768. `core.metadata.rpf/85428c98e5b4a8a6`
  holds that size twice (+0x2823C, +0x43868, beside 26,624 and 2,314,368: header and the part kept in memory), so the game is
  told the layout. Fix (`Bank::write_in_place`, `sounds::fit`): a core.resident bank keeps its size and every part its offset;
  a new pop goes where the old one was. The game's pops are Opus at a varying rate (35 to 76 bytes a 20 ms packet on average,
  80 to 160 at most, one 2 KiB page each); written at the largest packet size all along, Forza's lost up to half their length,
  so the bit rate comes down first (to 24 kbit/s), then the length (never longer than the game's own pop). Then **[game]**: with
  the in-place bank the owner saw flames and heard the pops on the GT-R; our own standstill run with the game's own pops (pad
  `bo4.txt`, rig `bfu.lua` AUTO/RESET: a clear lane, the car put back before each pull) had 14 pop bursts, one at each lift-off
  (`pops.py`, `lift.py`: 2 ms peaks 10 dB over 200 ms), and the owner saw a flame live. Frames every 20th miss the flame; use
  `EVERY=3`.
- **Loudness**: matched by RMS and kept under the game pop's peak, Forza's sharp pops (centroid 500 to 1000 Hz, the game's 130
  to 580) could not be raised and the owner heard them quiet and muffled. Now `backfire::POPS_GAIN` (+6 dB) and a tanh limit
  for core.resident sounds: 3.5 to 6 dB louder than the game's own by RMS. The owner confirmed it fixed (2026-12-21).
- **The flame's pictures** (loose texture stores, `sixng_core::ttpf::global`): the backfire particles' slot +0x320 holds a grey
  mask in the red channel (alpha all 255): `_side` 7bae59190d733de4 (512x256, four tongues, base at the bottom), `_top`
  867a407a9bb1d47b (512x512, four puffs 2x2), `_linger_flame` 6006e579d6aa3347 (2048x1024, 32 frames 8x4), b22809aa76cb3066
  a round mask; the slot +0x328 is a 256x4 ramp the grey goes through (c409498b4c09288b black, red, orange, yellow, white;
  7f3fe5446125fd58 black to white). 561c38612f43cbee and 0c537fce63f70c68 are in no loose store. `backfire-flame` writes
  them for the app's dyno (nothing of the game is in the repo). It writes
  the recipe too (`recipe.json`, what `backfire-info` prints).
- **What the recipe's numbers mean** (2026-12-22, filmed with `game.slow_motion(0.1)`, every frame, rig `bfslow.lua`: six bursts each
  from the side, above and behind) **[game]**: life is in seconds (0.1); sizes are in metres, times the emitter's size scalar and
  the effect's zoom in percent, and a quad is half as large as that says (its `tblr` edges count from the middle); speeds in m/s,
  drag per second (times the emitter's scalar in percent), pushes in m/s2 with z up. `_side` and `_side_blue` turn about the pipe's
  axis to face the camera (from right behind they are thin lines), with the picture's bottom at the pipe; `_top` and
  `_linger_flame` face it at any angle, one `_top` and 1 to 3 wisps a burst. A flame doesn't grow see-through as its alpha falls: it
  burns away from its thin edges in; the blue less, so violet is seen around the root at the end. About a third of the sparks'
  number is seen. In play (penumbraff, 16 lifts at 10 to 19 frames a second) a backfire is this same effect, once a pop, sometimes twice after one lift,
  0 to 0.5 s after it. With a colour of its own the flame is white with a glow in the colour (`play-blue-78.7.jpg`).
- **The dyno's flame** (`BackfireFlame.cs`) paints that recipe on a picture that faces the camera, for each exhaust and frame.
  Medians of 40 of ours against the game's six side bursts of run bfs4, what is brighter than 150: at 50 ms 0.36 m long and 0.19 m high (game 0.37, 0.19),
  area 0.055 m2 (0.046), colour 236,190,175 (242,192,177); at 80 ms area 0.029 (0.038). Set by eye or by those numbers, not from
  the recipe: the heat, the brightnesses, the glow, the spread of sparks and wisps, orange out of the ramp's yellow. Not done: the
  game's distortion (finer wisps). Painting one takes 1.4 to 4.6 ms (release build, 10 at most). A Helix material whose picture is
  null draws its quad white: give it a clear one.
- **Where it is on the dyno**: at the bones `exhaust`, `exhaust_2`.. of `part-scene`'s `lights` (the glTF has none, the game's skeleton has), blowing
  along the +z of their place; one that is off has no size. Futo 1, drafter, comet7 and dominator9 4. Until 2026-12-22 it was guessed from the ends of the
  pieces `exhaust_pipe_*`, wrong for the owner's Silvia, whose exhaust leaves through the hood. `backfire-try` makes the 24 pops as a
  mod makes them (`sounds::try_all`, with `fit`) and says which kind a car's engine leads to (`kind_of`): futo, zion2,
  dominator9 bangs; drafter, penumbraff, sentinelclassic2 crackles. In the app's test, V6 pops peaked 5 dB over the
  loudest 50 ms of the futo's engine recordings at the same volume.
