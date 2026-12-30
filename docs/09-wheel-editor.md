# Wheel Editor

Gives any vehicle other rims and tyres, rim colours, sizes, camber and stance. It is the **Wheels** tab of the
[Part Editor](06-parts.md): with a vehicle open there, it shows that vehicle's wheels; with none, it lists the vehicles
to pick from.

1. Open a vehicle, or a car you converted, in the Part Editor and choose **Wheels** at the top, or pick a vehicle from the
   list. The picture shows the car as you have it in the Part Editor, with its new wheels on.
2. Pick a rim or a tyre below the picture. The list at the right of it narrows the rims down to a style.
3. Set the colours and sizes on the right. **Front** and **Rear** change one axle alone.
4. **Save**, then **Install in game**.

The other vehicle tools show the car with the wheels you gave it. A car you [converted](07-cars.md) keeps its wheels in its
own mod.

## Settings

- **Colour**: the paint of the rim, and its finish, such as gloss, matte or chrome. Rims made of several pieces use the second and third colour too. The model shows which piece takes which.
- **Wheel size**: makes the whole wheel taller or smaller.
- **Rim**: how much of the wheel is rim. More rim leaves a thinner tyre.
- **Width**: makes the wheels wider or narrower.
- **Further out**: moves the wheels out from the body, or in.
- **Camber**: tilts the wheels. Below 0 they lean in at the top.
- **Rim position**: moves the rim in or out inside the tyre.

The arrow beside a setting puts the game's own value back. **Reset** does that for the whole vehicle.

## Ride height

**Ride height** raises or lowers the car by up to 30 cm, in steps of 1 cm. **Front** and **Rear** change one end alone. The
picture shows the car at its new height.

- It uses the suspension steps of the game's own tuning shops. A car they offer none for has no such setting.
- Lower steps also make the springs stiffer, as in the game.
- A car that sits very low can have its wheels go into the arches. The picture shows how close they are when it stands still.
- How a raised or lowered car drives has not been tested in the game yet.

## Your own rims and tyres

**Import a rim** (on **Tyres**: **Import a tyre**) puts a wheel of your own on the vehicle.

- **From a file** takes a `.glb` file with one wheel, or a Forza rim's or car's `.zip`.
- **From Forza Horizon 6** lists Forza's aftermarket rims, then its cars: pick a rim, or a car for its own wheel.
  The Studio finds the game where Steam or the Xbox app put it; otherwise pick its folder in the list. Forza's rims
  keep their pieces (spokes, lip, centre cap, nuts). Forza's tyres can't be taken.
- **Colour**, **Second colour** and **Third colour** go by the rim's materials: the largest one takes the first, the next the second, the rest the third.
- In a file with rim and tyre together, the parts named tyre, tire, rubber or tread are the tyre; without such names, the
  outer ring is. Brakes, calipers and discs are left out.
- The model is turned so that its face points out and fitted to the game's wheel size.
- Your wheel takes the place of one of the game's rims or tyres, which goes into the mod. The Studio picks one that no
  vehicle has, or as few as it can. When other vehicles have it too, it asks first and names them: they get your wheel as well.
- Your wheels come first in the list, as **Yours**. Right-click one for **Turn it round** (when the face came out
  on the inside) or **Take it out of the mod**.

## Setups, and the car trainer in the game

A **setup** is the wheels as you see them, under a name: rim, tyre, colours, sizes, width, camber and ride height. A car can have as many as you like, and the game's own versions of it stay as they are.

1. Make the wheels, then choose **Setups**, type a name and **Save setup**.
2. Make the next one, or press **Reset** if the car should otherwise keep the game's wheels: what is on it when you install goes on all its versions.
3. **Install in game** and start the game.
4. Press **F2** and go to the tab **Setups**. The car is made with those wheels: nothing of the game's tuning shops is used.

The other tabs, at the top of the menu:

- **Vehicles** and **New cars**: every vehicle of the game, and your [new cars](18-add-on-vehicles.md). Type to search the vehicles. When there is a choice you are asked which wheels: your setups of that car first, then the game's versions by number, which differ in wheels, paint and trim. **Any game version** leaves it to chance.
- **This car**: **Wheels of this car** makes the car you are in again with the wheels you choose, and takes the old one away. **Immune car**: no damage and no burst tyres, on every car you get into, until you switch it off. **Repair**, and **Reset**, which also stops the car and puts it on its wheels.
- **Options**: **Get in** seats you in a new car, **Replace the last one** takes the car before away, and **Remove the last one** does so at once.

- Up and down move, left and right (or Tab) change the tab, Enter chooses, Esc goes back, Page Up and Page Down turn the page. Hold a key to keep moving.
- On a controller, RB (R1) with left on the D-pad opens and closes it. Up and down on the D-pad move, left and right change the tab, LB and RB (L1 and R1) turn the page, A (✕) chooses, B (○) goes back. PlayStation controllers are read directly.
- While it is open the game gets no input: you don't walk, drive, look around or open the phone. A car you are driving rolls on without gas.
- It is drawn over the game's picture. If it looks like the game's own menus and is slow, the overlay didn't start: `vicerpf_mods.log` in your mods folder says why, in the lines with `overlay`.
- The menu is there once any mod is installed with VICS. After installing, start the game again.
- Another key: write its name, such as `F7` or `Ctrl+F2`, or `none` for no key, into `menu-key.txt` in the folder `vcs` of your mods folder.
- A setup is only the wheels. The rest of the car is as your installed mods have it, also when it was converted in another mod.
- For a setup of a [new car](18-add-on-vehicles.md), open that car in the Part Editor and save the setup on its **Wheels** tab. One saved for the game car it is built on makes the game car.
- If you take an imported rim out of the mod, setups with it get the game's own rim in its place.
- In PengVIn on Linux the menu is a mod of its own, **VICS - Car trainer** on the Mods page. *Install mod loader* in Game Setup brings it. Its key is changed under PengVIn's Hotkeys, not with `menu-key.txt`. It lists the setups of mods installed with the VICS app.
- A mod exported as one file doesn't bring the menu.
- The menu and its cars have **not been tried in the running game yet**.

## What to know

- Most vehicles come in several versions in the game, with different paint and parts. Your wheels go on all of them.
- You can choose what the game has: its rims, its paints and finishes and its steps of size. A number goes to the nearest step.
- Bikes take the rims of bikes, quads those of quads.
- Very large wheels can stick through the body.
- A wheel of your own changes one of the game's models. Two mods that put something into the same model can't be used together.
- Every tyre of the game is on some vehicle, so an imported tyre always goes on others too.
- Two mods can each change the wheels of cars. When both change the same car, the one installed last wins. A wheel mod saved before version 0.6.1 can't share: open it here and save it again.
