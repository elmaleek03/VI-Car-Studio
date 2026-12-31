# VICS - VI Car Studio for Linux

## 0.4.0-linux.1 (2027-01-01)

- **Converted cars keep their textures**, such as rust, seats, dashboards and stickers. **Keep its textures**, in the **Materials** step, turns it off. **Convert the car again** to get them.
- **See the game's own liveries on a car**: **Show on the car** in the Livery Editor.
- Fixed: after you looked at a car you converted, a livery for the game's own car was saved into the converted car's mod.
- **Fixes for converted cars** from Vice City Studio 0.7.4 and 0.7.5: struts of the game car that stayed, modded Forza cars without their engine, lamps that swung out with a door, "a vertex without a place", and parts of cars on the Thrax that were lost from a distance. **Convert the car again** for them.
- **Render car** and the new dyno workshop are in the Windows app only.
- Not tried in the running game yet.

## 0.3.8-linux.1 (2026-12-31)

- **Imported rims look in the game as they do in VICS**, also a converted car's own: spokes are no longer crumpled from the driving camera, the dark streaks are gone, and a colour goes on gloss where the car's own rims are bare metal (a white rim on the Growler was a dark mirror).
- A rim you import by hand takes the colours of its model, silver where it has none.
- **Strips glow evenly**: points of light every 1.2 cm along a strip or ring as on the game's cars, not 6 cm, and up to 99 a lamp.
- **Circles and blocks of LEDs, and bulbs, are found too** under **Put it on**; each LED has a light of its own. Headlights are offered projectors and bulbs first, the others strips, rings and LEDs.
- **Import the rim again** (or convert the car again), save and install to get the new rims. For the lights, saving and installing is enough.
- Not tried in the running game yet.

## 0.3.7-linux.1 (2026-12-31)

- **Lamps snap to the car's own lamp shapes**: the Lights tab finds the strips, projectors, bulbs and rows of LEDs in a converted car's lamps, draws them and lists them under **Put it on**. Click one, or drag the lamp near it (Ctrl: freely).
- **Thin strips light up as a whole** with the daytime light, indicator, tail, brake or reversing light that is put on them, on both sides.
- **A converted car's hitbox follows its new body**: it kept the game car's until now. Save a car you converted before once more to get it.
- **Hitbox**, a new button in the Part Editor, draws it as lines over the car and says how far it typically is from the body.
- Not tried in the running game yet.

## 0.3.6-linux.1 (2026-12-31)

- **F2 in PengVIn**: the car trainer said it opens when you are in the game, although you were. It now runs in the turn PengVIn gives every mod, so other mods can't cut it off. If it still can't open, it says why. Press **Install mod loader** in Game Setup and restart the game to get it.
- Not tried in the running game yet.

## 0.3.5-linux.1 (2026-12-31)

- **A spawned car is one you drive**: the car trainer unlocks it, has the game itself put you behind the wheel, and starts the engine. The car you had goes only once you sit in the new one. Press **Install mod loader** in Game Setup to get it.
- **Sharp liveries on converted cars**, and a car whose livery is several materials keeps all their pictures. Build the car again to get it.
- Not tried in the running game yet.

## 0.3.4-linux.1 (2026-12-31)

- **The game gets no input while the car trainer is open**: no walking, driving, camera or phone, from the keyboard, the mouse or a controller. Press **Install mod loader** in Game Setup to get it.
- **No more scattered dots in the lamps of converted cars**: only bulbs, projectors, rings and rows of LEDs have a point of light now. Convert the car again and install it for that.
- Not tried in the running game yet.

## 0.3.3-linux.1 (2026-12-31)

- **The car trainer works in PengVIn**: F2, or R1 with left on the D-pad, opens the menu of the Windows version. It spawns your wheel setups, new cars and every vehicle, repairs, resets and makes the car immune.
- It is a mod of its own, **VICS - Car trainer**, on PengVIn's Mods page, where it can be switched off. Its key can be changed under PengVIn's Hotkeys. Press **Install mod loader** in Game Setup to get it.
- Not tried in the running game yet. If it doesn't start, a message in the game says why; more is in PengVIn's log of the mod.

## 0.3.2-linux.1 (2026-12-31)

- The same version as on Windows, whose car trainer is now drawn over the game's picture and works with PlayStation controllers. PengVIn can't show it.

## 0.3.1-linux.1 (2026-12-31)

- The skins of an Assetto Corsa `.zip` were missed when its folder `skins` wasn't inside another.
- Wheels saved in one mod no longer bring stock parts back on a car converted in another: the car keeps its body and gets the wheels. Install either mod again for it. Not tried in the running game yet.

## 0.3.0-linux.1 (2026-12-31)

- The same version as on Windows, whose new car trainer (F2 in the game) is for the Windows launchers only: PengVIn can't show it.

## 0.2.2-linux.1 (2026-12-29)

- **Check for updates**, at the bottom left and in Game Setup: it downloads the new version, checks it, puts it in this one's folder and opens VICS again. If the new one doesn't open, the old one comes back. Files you put into the app's folder yourself stay there. This version still has to be unpacked by hand.
- On an account without `~/.local/share`, settings went into the folder the app was started from.

## 0.2.1-linux.1 (2026-12-29)

- **Export for Windows**: the `.dll` also works when another mod has turned off the game's check of archive signatures before it, as can happen on Suspect. Before, the car mods did nothing then. Export your mods again. Not tried in the running game yet.

## 0.2.0-linux.1 (2026-12-29)

- **Wipers on converted cars**: the game car's wipers now go on the new windscreen, set to its slope, and clear the rain there. The model's own, which can't move, come off. Save the car again to get them. Not tried in the running game yet.
- **A dry cabin in converted cars**: the ceiling, doors and dashboard are told as the cabin by what the seats see, not by the shape of the game car's. Not tried in the running game yet.
- **Combine parts into one** in the Part Editor: select two or more and choose **Combine into one part**, or press Ctrl+J. They move, turn, scale, copy and save as one part. **Take apart again** undoes it later.
- **Attach to…** is now called **Moves with…**: it only lets a new part open and come off with a door, the hood or another part.

## 0.1.0-linux.1 (2026-12-29)

- **VICS - VI Car Studio**: a fork of VCS - Vice City Studio for Linux 0.7.1-linux.20, for cars only. The program is called `vi-car-studio` and has a data folder of its own.
- The mod loader and the installed mods are shared with Vice City Studio.
- **Export for Windows** was *Export for VODKA*: the same `.dll`, now also made for Tequila, Vodka Continued, Suspect, Darner, Coroq and VCRR and their Native engines. In Coroq, only the mods switched on there are loaded. Not tried in the running game yet.

The entries below are the history of Vice City Studio for Linux.

## 0.7.1-linux.20 (2026-12-28)

- **A converted car's hitbox stays with the car after a crash.** The game dents the hitbox at every hit, and a converted body doesn't dent: the two drifted apart, a bit more with each crash. Such a car's hitbox keeps its shape now.
  - Cars converted earlier have to be built again: open the car in the converter, save it, and install or export it.

Known limits:

- Checked with the game's files and a simulated hit, not yet in the running game.
- The hitbox still has the shape of the game's car the model is on: a body longer or shorter than that one doesn't fit it, crash or not. The converter says so when it is over 25 cm.

## 0.7.1-linux.19 (2026-12-27)

- **Export for Blender…**: materials are called what they are: `Body paint`, `Black plastic`, `Chrome`, `Leather`, `Window glass`, `Lamp glass`, `Tyre`. They were `drawable0_shader0` and so on. Each has a colour near its own.
  - The numbers behind a name, as in `Black plastic [0.3]`, are how the studio finds the game's material: leave them.
- **Put back from Blender…**: give a piece of the body another of these materials in Blender, and the car has it: a hood of black plastic, chrome trim.
- Files exported with earlier versions can still be put back.

Known limits:

- Checked with the game's files and Blender 4.5, not yet in the running game.
- Only the body's materials can be exchanged for one another this way (paint, plastics, metals, rubber, leather, fabric, carpet).
- On some converted cars a piece counts as edited though nothing was: a few of its points come back from Blender with a slightly other shading.

## 0.7.1-linux.18 (2026-12-27)

- Fixed: **Export for Blender…** gave the whole car as a few objects split only by material (`drawable0_shader3`). Each part is an object of its own again, with its name: `bodyshell`, `bonnet_mesh`, `door_dside_f`. Version linux.14 brought this in.
  - Everything linux.14 added is still in the file, and **Put back from Blender…** takes it as before. Files exported with linux.14 to linux.17 can still be put back.
- Materials keep the names `drawable0_shader0` and so on: the studio finds the game's material by them. Don't rename them.

## 0.7.1-linux.17 (2026-12-27)

- Fixed: once a converted car was hit, the driver sat too high, with the head through the roof. Version linux.16 brought this in.
  - Cars converted with linux.16 have the fault: convert them again, then install or export them again.
- Plates and lamps still stay in place after a hit, now also the high brake lamp on cars that have it on the cabin.

Known limits:

- The driver's place was checked with the game's files, not yet in the running game.

## 0.7.1-linux.16 (2026-12-27)

- Fixed: after a small hit, the plates, the red lamp glass and other lamps of a converted car went out of place. They now stay with the body.
  - Cars made with an earlier version keep the fault: convert them again, then install or export them again.

Known limits:

- Checked with the game's files and a simulated knock, not yet in the running game.
- The body of a converted car still doesn't dent. The hood, trunk and doors can still be pushed out of line by a hit.

## 0.7.1-linux.15 (2026-12-27)

- **Car Tuning Shop, Drive**: make a car FWD, RWD or AWD. AWD has a slider for how much power goes to the front and the rear.
  - The first choice shows what the game's car has. The Akane is FWD, so cars converted onto it are too until you change it.
  - Saved, installed and exported with the mod like the rest of the tune. A car added as a new car has its own.

Known limits:

- Checked with the game's files, not yet in the running game.
- Weight and grip stay as they were, and the dyno shows no difference between them.

## 0.7.1-linux.14 (2026-12-27)

- **Vehicle Browser, Export for Blender…**: a `.glb` with the model's whole mesh, all its UV maps, vertex colours, bones and shader values, and the textures it finds as `.png` beside it (a few may be missing). It was only what the preview shows.
- **Vehicle Browser, Put back from Blender…**: puts the edited `.glb` into a new mod or one you have.
  - What wasn't edited stays exactly as the game has it. What was keeps its shader, textures, bones and colours.
  - Works for the game's vehicles, their add-on parts, and your own mods and converted cars.
- Fixed: on boats and open cars, the shape that keeps water out was put onto the body when an edited model came back.

Known limits:

- Checked with the game's files and Blender 4.5, not yet in the running game.
- Textures, material settings and bone weights changed in Blender aren't taken.
- Each distance (high, medium, low detail) is a model of its own: edit and put back each one.
- Saving the car in the Part Editor afterwards takes the Blender edits out (it asks first): do the parts first.

## 0.7.1-linux.13 (2026-12-27)

- **Part Editor, Wheels**: other rims and tyres, their colours and sizes, and rims of your own from a `.glb` or from Forza Horizon 6.
- **Part Editor, Rename…** (F2): give a part a name of your own.
- **Part Editor, Attach to…**: hang one or several added parts on a door, the hood, the trunk or another part, so they open with it.
- **Car Converter**: a saved conversion opens with its *Configure* and *Materials* steps, to change them and convert again.
  - Converting again makes the car anew: changes made in the Part Editor are lost. Paint, plates, livery, tuning and sound stay.
  - Cars saved with an earlier version ask for their model first.
- **Car Converter, Steering wheel to the other side** (in *Configure*, *How it fits*): for models with their steering wheel on the right. The cabin is mirrored; drivers in the game always sit on the left.

Known limits:

- Checked with the game's files, not yet in the running game.
- The game car's own parts stay on their bones: duplicate one, then attach the copy.
- The steering wheel only changes sides when the model's cabin is apart from its body.
- The Vehicle Browser shows a saved car with the game car's wheels.

## 0.7.1-linux.12 (2026-12-27)

- Fixed: bumpers, hoods, doors and other panels of converted cars that vanished while driving. linux.11 fixed only a small part of this.
  - Convert the cars again, then install or export them again: cars made before keep the fault.
- With Vice City Studio 0.7.1:
  - No black or yellow shade around converted cars and imported rims.
  - From far away a converted car is one closed shape, without gaps.
  - Cars of FiveM keep their cabin and rim colours and their design.
  - A livery on a converted car is in its paint, at every distance.

Known limits:

- The fix is checked with the game's files, not yet in the running game.
- Not in the Linux app yet: a car's own tyres, long license plates, a FiveM car's extras as upgrades, and the look from farther away in the Car Tuning Shop.

## 0.7.0-linux.11 (2026-12-27)

- Fixed: holes in converted cars that came and went while driving, as in the grille, the openings of the bumpers, around the rear plate, the wheel arches and the exhaust.
  - Cars made with an earlier version keep the holes: convert them again, then install or export them again.

Known limits:

- Checked on the model of a car that had the holes, not yet in the running game.

## 0.7.0-linux.10 (2026-12-26)

- **Export for VODKA**, beside *Export for PengVIn*: makes one `.dll` file of a mod for Windows players. They copy it into the `mods` folder of VODKA and start the game. No Vice City Studio needed.
  - The first start combines the car with the game, which takes some seconds. A file in `vcs-shared` then looks like 71 GB, but takes only some MB (see *Size on disk*).
  - Several cars work together. Switch one off on VODKA's Mods page, or delete its `.dll`, and it is gone.
- Both export buttons are in the **Part Editor** too, where they were missing.
- Exported files no longer hold folder names of the computer the tools were built on.

Known limits:

- A replaced car was seen in the running game on Windows with Coroq, a relative of VODKA. VODKA itself wasn't tried yet.
- The players need the same game version as yours, and the `mods` folder on an NTFS drive.
- Windows may warn about the `.dll`, as it isn't signed.

## 0.7.0-linux.9 (2026-12-26)

- **Export for PengVIn** now makes one `.so` file with the whole mod inside, instead of a `.zip`. In PengVIn's Mods tab press *Add a mod*, choose the file, switch it on, start the game.
- Fixed: adding only the `.so` from a linux.8 export did nothing and said nothing. A `.so` without a mod in it now says so. Export such mods again, or copy their whole folder.

Known limits:

- As in linux.8. The new file is checked with PengVIn's own code and the game's files, not yet in the running game.

## 0.7.0-linux.8 (2026-12-26)

- **Export for PengVIn**, beside *Install* in every vehicle tool: packs a mod as a `.zip` to share. Whoever gets it needs no Vice City Studio and no commands.
  - Unpack it into PengVIn's mods folder, switch it on in the Mods tab, start the game.
  - Every exported mod has its own switch. Several work together, also with mods installed by Vice City Studio.
  - A damaged mod, or one for another game version, is left out, and the others still load.

Known limits:

- Exported mods are checked with PengVIn's own code and the game's files, not yet in the running game.
- They need the same game version as yours, and PengVIn's mods folder on ext4, Btrfs, XFS or F2FS.

## 0.7.0-linux.7 (2026-12-26)

- **Livery Editor**, under Vehicle Tools: puts your pictures on a car's paint and shows them on the car from five sides and in 3D.
  - Both sides, one side, top, front or back, moved and sized with sliders. Or save the template and paint the whole car in another program.
  - Works on the game's cars and on cars from the Car Converter.
  - A livery can take the place of one the tuning shops sell, so only cars with that livery wear yours.
  - Window stickers: change the colours or pictures of the game's, or add your own.
- After adding pictures, press *Build into mod*, then *Install*.

Known limits:

- Liveries and stickers are checked in the mod's files, not yet in the running game under PengVIn.

## 0.7.0-linux.6 (2026-12-26)

- **Car Tuning Shop**, under Vehicle Tools: runs a car on a dyno, seen in 3D and heard, with its power and torque drawn as it pulls.
  - Torque, final drive and each gear can be changed, and kept runs compared. The game's upgrades can be tried.
  - Turbo sound, and the backfire's colour, size and sound.
  - Engine sounds from your own copy of Forza Horizon 6.
- A car made with the Car Converter was seen working in the game under PengVIn.

Known limits:

- Changed tuning, sounds and backfire are checked in the mod's files, not yet in the running game. Engine sounds from Forza weren't tried on Linux.

## 0.7.0-linux.5 (2026-12-26)

- Fixed: the packages of linux.3 and linux.4 held older tools than the app. Assetto Corsa cars stopped with *unknown command kn5-cars*, and mods were still installed as whole copies (81 GB for a car).
- After updating: press *Install mod loader* in Game Setup, then *Rebuild all* in the Mod Manager. That gives the room back.

## 0.7.0-linux.4 (2026-12-26)

- **Assetto Corsa cars** in the Car Converter: a `.kn5`, or the mod as downloaded (`.zip`, `.rar`, `.7z`). Doors, hood, trunk, steering wheel, wheels, lamps and glass are found by the names the game wants. One of the car's skins can be printed on it.

Known limits:

- Tried with a car written in that format, not yet with a downloaded mod. Paint and trim are told by names, so check the Materials step.
- Cars locked by their maker can't be read.
- Brake discs and suspension stay the game car's. Sounds aren't taken over.

## 0.7.0-linux.3 (2026-12-26)

- **Installed mods are small.** Only what a mod changes is stored, and the mod loader reads the rest from the game's own archives. The test car takes 21 MB, where it took 81 GB.
- Mods installed before: the Mod Manager offers to rebuild them, which gives the room back.
- Game Setup can switch back to whole copies.
- `vcs-pengvin` installs small too; `--whole` doesn't.

Known limits:

- Tested with PengVIn's own file code, not yet in the running game.
- The mods folder has to be on ext4, Btrfs, XFS or a similar drive. On exFAT it still takes whole copies, and the app asks first.
- After a game update no mod loads until *Rebuild all* is pressed.

## 0.7.0-linux.2 (2026-12-26)

- **Part Editor**, under Vehicle Tools: moves, turns, resizes, takes off, copies and mirrors the parts of a car, with handles in the 3D view or by numbers, and undoes all of it.
  - Parts of other vehicles or your own models (`.glb`, `.gltf`, `.obj`) can be added or take a part's place, with a finish of your choice.
  - Pieces: single things can be picked off your own models, removed, or made parts of their own.
  - Upgrades: the parts of the tuning shops are seen on the car and can be changed.
  - Lights and places: lamps, exhausts and plates move, and lamps get other colours, brightness, reach and width. *Generate lights* shows the car at night.
  - License plates: other designs, texts and pictures. Animations: doors, hood and trunk open.
  - Paint colour, shine and finish for every one of that car in the game.
- The Vehicle Browser and the Car Converter open their car in the Part Editor.
- Fixed: lamp glass was flat and olive in the Car Converter's preview.
- Fixed: the data of the license plates was missing from the package.

Known limits:

- Still no mod has been confirmed in the running game.
- A lamp's new colour also changes on the other vehicles that have the same light; the editor says how many.
- The Wheels tab comes with the Wheel Editor.
- Which upgrades you fitted to look at isn't kept, and the other tools don't show it.

## 0.7.0-linux.1 (2026-12-26)

The first numbered version, made from Vice City Studio 0.7.0.

- Loads mods under PengVIn with a mod loader of its own, and the command line tool `vcs-pengvin`.
- Archive Browser, File Editor, Mod Manager and Game Setup.
- 3D Viewer and Vehicle Browser.
- Car Converter: a car model becomes a mod for one of the game's cars, or a new car.
- Installing asks first when a mod needs 5 GB or more. The first car needs 81 GB.

Known limits:

- No mod has been confirmed in the running game yet.
- The Car Converter's preview shows the game car's wheels, not the model's own rims.
- A new car can be made, but nothing can spawn it under PengVIn yet.
- FiveM, Need for Speed and Forza cars are untested here.
