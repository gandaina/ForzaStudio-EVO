# ForzaStudio EVO user manual (beta)

ForzaStudio EVO is a modding tool for the Xbox 360 Forza games. It works directly on the game's
files: you open a game folder or one of its `.zip` archives, change what you need, and save.

> **Version 0.0.10, work in progress: not released.** The last stable version is [0.0.9](https://github.com/gandaina/ForzaStudio-EVO/releases/tag/v0.0.9), with a manual of its own in
> its zip. Some features are experimental or not fully tested in game (see
> [Known limitations](#13-known-limitations)). Always work on a copy of your game folder.

## Contents

1. [Supported games](#1-supported-games)
2. [Install](#2-install)
3. [The main window](#3-the-main-window)
4. [Saving, backups and undo](#4-saving-backups-and-undo)
5. [3D models (.carbin)](#5-3d-models-carbin)
6. [Textures (.xds)](#6-textures-xds)
7. [Adding files and new textures](#7-adding-files-and-new-textures)
8. [Text and XML files](#8-text-and-xml-files)
9. [Game database (gamedb.slt)](#9-game-database-gamedbslt)
10. [Digital dash (.fbf)](#10-digital-dash-fbf)
11. [Porting cars from Forza Horizon or Forza Motorsport 3 to FM4](#11-porting-cars-from-forza-horizon-or-forza-motorsport-3-to-fm4) (and into FM3, FM2, FH1 and FH2)
12. [Music](#12-music)
13. [Known limitations](#13-known-limitations)
14. [Other tools](#14-other-tools)
15. [Files ForzaStudio EVO writes](#15-files-forzastudio-evo-writes)
16. [Credits and license](#16-credits-and-license)

---

## 1. Supported games

| Game | What works |
|---|---|
| Forza Motorsport 4 | Everything: models, textures, XML, database, dash view, music, career savegame. Target of car ports. |
| Forza Horizon 2 | Models, textures, XML, database, music, career savegame. Source and target of car ports (no DLC packages). Rim packs. |
| Forza Horizon (1) | Textures, XML, database, music, career savegame. Source and target of car ports (no DLC packages). Rim packs. |
| Forza Motorsport 3 | Models (edited in place: parts, meshes, UVs, OBJ / FBX / glTF), textures, database, music, career savegame. Source and target of car ports, DLC packages; the DLC tools (check, install, thumbnails, car sound, mod packs). |
| Forza Motorsport 2 | Models (edited in place: parts, meshes, UVs, OBJ / FBX / glTF; one file, LODs 1 to 5), archives, textures, music, career savegame. Source and target of car ports, DLC packages; the DLC tools (check, install, thumbnails, car sound, mod packs). |

The career savegame is edited in Xenia's profile folders (see [Savegame Editor](#savegame-editor-tools--savegame-editor)).

The game is detected from its `default.xex`. You need the game **extracted** to a folder, the one
that holds `default.xex` and `Media`.

## 2. Install

**Requirements**

- Windows 10 or 11.
- A screen of at least **1280 x 720**. Since 0.0.9 every window fits the screen it opens on: a window larger than
  the screen opens inside it and scrolls, and a panel whose buttons do not fit scrolls too. Nothing is scaled
  down, so text and buttons keep their size.
- **.NET Framework 4.8**, already part of Windows 10 and 11.
- **Microsoft XNA Framework Redistributable 3.1**, used for the 3D view's calculations; the view itself is drawn with
  Direct3D 11 (part of Windows; a card of 2010 or later, else Windows draws it in software, slowly). If its installer asks for
  .NET Framework 3.5, enable it in Control Panel > Programs > *Turn Windows features on or off*.
- **Xenia Canary**, only to play ported cars as DLC packages.

**Files you bring yourself.** They belong to others and cannot be shared, so they are not in the zip.
Put them exactly here (paths from the folder of `ForzaStudioEVO.exe`):

| File | Where | Needed for |
|---|---|---|
| `xcompress.dll` (Xbox 360 SDK) | next to the exe | opening and saving the game's compressed zips: almost everything |
| `xds.dll` (Forza Studio 4.6 release) | next to the exe | textures (`.xds`): view, import, export, thumbnails |
| `xma2encode.exe` (Xbox 360 SDK, `bin\win32`) | `xma2encode\` | Add Song ([section 12](#12-music)) |
| `TireAOffroad.zip`, `TireBOffroad.zip`, `TireCOffroad.zip` | `Service\OffroadTires\` | the *Offroad* tire choice of the car port |
| `TireASmall.zip`, `TireBSmall.zip`, `TireCSmall.zip` (FM4's `TireA/B/CCIT_C1_11.zip` renamed) | `Service\SmallTires\` | the *Small* tire choice of the car port |
| `TireAOffroadBig.zip`, `TireBOffroadBig.zip`, `TireCOffroadBig.zip` (FM4's H1 tires renamed) | `Service\OffroadBigTires\` | the *Offroad Big* tire choice of the car port (bigger than the normal tires) |
| `DigitalGauge.zip` (FM4's Bertone Mantide: its `<car>_cockpit.carbin` and its `digitalgauge\` folder, in one zip) | `Service\DigitalGauge\` | the *Digital gauge (Bertone)* box of the port windows (FM4: FM2 and traffic cars; FM3, FH1, FH2: cars without a dash) |

Without one of them, the features in its row do not work.

**Steps**

1. Unzip the whole ForzaStudio EVO folder somewhere you can write to, such as the Desktop. Avoid
   *Program Files*.
2. Copy the files above to their places.
3. Run `ForzaStudioEVO.exe`.

Keep every file of the zip next to the exe:

- `texconv.exe` builds textures.
- `vgmstream\` plays the music.
- `Be.Windows.Forms.HexBox.dll` is the hex view of the classic window.

The program is 32-bit by design.

You can also start it from a command line or a shortcut:

```
ForzaStudioEVO.exe <archive.zip | folder | file> [entry to select]
```

## 3. The main window

There are no menus: the commands are buttons, where they are used.

The **top bar** holds:

- **Open ▾**: Archive... (Ctrl+O), Folder... (Ctrl+Shift+O), DLC Package..., Close.
- **Save** (Ctrl+S) and **Save As...**.
- **DLC ▾**, shown while a DLC package or a mod pack car is open: Rebuild DLC Package, Delete Car from DLC
  Package..., Base Game Database (disc 2 packs), Database of This Car.
- **Tools ▾**: a panel with the tools in groups.
  - **Cars**: Import car from another Forza, Create DLC package, Duplicate Car, Change Car Sound, Car Performance
    From Game, Copy Dash From Another Car, Mod packs, Rim pack, Body Kit Pack.
  - **Database**: Database SQL.
  - **Texture**: New Texture from Image.
  - **Checks**: Check Model Format, Check and Validate DLC, Validate DLC for Installation, Set Generated Thumbnail.
  - **Savegame**: Savegame Editor (FM2, FM3, FM4, FH1, FH2; see [section 14](#savegame-editor-tools--savegame-editor)).
  - **Settings**.

  The Cars and Checks tools take the game from the folder or package you choose (FM4, FM3 or FM2) and show it in
  their title; each lists only that game's cars and names.
- **◀ Back**, **Undo** and **Redo**.
- **?**: Commands and Help (F1), About.

The **FILES bar** under it works on the open folder or archive: Add File, New Folder, New Texture; Extract,
Replace, Revert for the selected file; Delete, Undo Delete; Extract All.

The commands of a model are in its side tabs: OBJ, FBX and glTF export and import in the **PART** tab (section
**Import / export model**), **Export UV Map to TGA...** in the **TEXTURE** tab (the UV layout of the materials you
choose, from the car's main, lod0 and cockpit files, e.g. the digital dash screen to draw the dash picture on).
Image export and import of a texture are on the texture's own page.

The left side shows the tree of the open folder or archive. The right side shows the selected file.

### Opening things

| Command | Shortcut | What it opens |
|---|---|---|
| Open ▾ > Folder... | Ctrl+Shift+O | A game folder, or any folder inside it. The tree loads as you expand it. **Double-click a `.zip`** in the tree (or Enter, or Archive > Open Selected Archive) to open it. |
| Open ▾ > Archive... | Ctrl+O | One `.zip`, a `gamedb.slt` or a single `.xds`. |
| Open ▾ > DLC Package... | | An Xbox 360 DLC package file (`CON`/`LIVE`, the file named by its content id, e.g. `ED6D95A9…4D`). Open Archive opens it too. |

Opening a `gamedb.slt` directly opens the folder it is in, so links to other game files can be
followed.

### DLC packages

**Open ▾ > DLC Package...** opens a marketplace package of any Forza game (FM4, FH1, FM3...).
Its files are extracted to a work folder (`%TEMP%\ForzaStudio\DlcEdit\<file name>`) and shown like a
game folder, with the package's name at the top of the tree:

- every file is shown with its viewer; **double-click a `.zip`** (cars, wheels, string tables,
  `<offer>_pri_N.zip`) to open it, **◀ Back** returns to the package;
- edit, replace, add or revert files as in any folder or zip;
- **Save** (Ctrl+S) writes the work folder **and packs the package file again**, in place, with
  its own header (title, names, licences, thumbnails); the hash tables and the content id are
  recomputed. The original file is copied to `bak\` the first time;
- **DLC ▾ > Rebuild DLC Package** packs it again by hand (for example after a failed save);
- **DLC ▾ > Delete Car from DLC Package...** takes one car of the pack out (rows, strings and files;
  the list shows what goes before anything is changed). Save or discard your edits first.

The package is read in place: only the files you open are unpacked, so a large pack does not fill the
temp folder.

The RSA signature is not renewed: the package works in Xenia and on a modded (RGH/JTAG) console,
not on a retail one. File names longer than 40 characters do not fit in a package: put such files
in a zip. A DLC already installed in Xenia (a folder) opens with **Open Folder**; there Save writes
the files directly.

A DLC pack zip (`Media\DLCZips\…_pri_N.zip`) or a DLC development folder (the pack's loose `Media` files
with its `*_merge.slt` database) shows the cars, wheels and pictures its database names from **its own
`media` folder** first, and from the main game for the rest.

### Game and DLC cars: mod packs (FM4)

The game's own files and the original DLC packages (FM4 disc 2 and the official car packs) are **never
written**. A change to one of their cars goes into a small package of its own, the car's **mod pack**,
that Xenia loads on top of the original. Delete the mod pack and the original car is back.

**The workflow**

1. Open the game's `Media\db\gamedb.slt`, select the car and press **Open Car Model**. For a car of the
   game (disc 1) or of an original DLC package, the editor opens a **copy** of the car (the status line says
   so). If the car already has a mod pack, the copy is the mod pack's version.
2. Edit the model as usual: parts, meshes, materials, textures, Copy Part From Another Car...
3. **DLC ▾ > Database of This Car** opens the car's database: a copy of the game's database, plus the
   original package's rows and the car's mod pack rows. Only the car is shown (no car list). Edit
   anything here: the car's rows, a new body kit row (for example `List_UpgradeCarBodyRearBumper` for a
   new rear bumper made in step 2), its upgrades, colors, cameras, engine. **Go to / Used by** reach the
   other tables.
4. **Close Xenia**, then **Save**. One save writes the car's files **and** its database rows into
   the mod pack, in Xenia's FM4 content folder. With Xenia open the copy is saved and the status line
   asks you to save again once Xenia is closed.
5. Start FM4 in Xenia: the car has the changes, model and data together.

**What the mod pack carries**

- The car's files (lower case names, as the game's own zips spell them).
- For a car of an original DLC package, its wheels, names and string tables too: the mod pack is
  **standalone**, so it works for players who do not have that DLC.
- With step 3, **every database row of the car** (`Data_Car` and every table that belongs to the car:
  upgrades, body kits, colors, physics, cameras, part positions...), plus every other row you added or
  changed (an engine, a part made for it).

**Rules of the database rows** (checked in game, 2026-11-11)

- A row the game already has (same key) is **replaced** by the mod pack's row: a changed year, price or
  upgrade value shows in game.
- A new row is **added**: a new paint, a new body kit part.
- A row of the game you **delete** cannot be removed by a mod pack: it stays in game. Save says so.
- Tables without a key (`CarPartPositions`, `CarInvalidDefaultParts`, `KinectSplitscreenCars`,
  `StripeColors`) only take new rows: a changed row there would be added beside the game's one. Save warns
  about it and lists the rows.
- The game's `gamedb.slt` is not written: never put a car's rows there by hand, use step 3.

**Managing mod packs**

- **Tools ▾ > Mod packs (list, uninstall) of: FM2 / FM3 / FM4 / FH1 / FH2** lists the installed mod packs of that game (car,
  offer, standalone, date) and uninstalls the ones you pick (Xenia closed): the original car comes back. FM3 and FM2
  cars get mod packs the same way since 0.0.9 (checked in game on a disc 1 car of each).
- **FH1 and FH2** (0.0.10, not checked in game yet) get them the same way. The car's rows come from the database of the installed
  title update, the one the game reads. The mod pack of a car of an official FH1 pack needs that pack installed.
- **FM3 paint colours**: FM3's `Combo_Colors` table has no key, so a mod pack cannot replace a game colour (the
  swatch would change but the paint would stay the game's). A colour you change is therefore **added as a new
  colour** of the car (its first free `Sequence`), and the game's colour stays. The save report says so.
- When **Save** has to write a mod pack instead of the car's own files, it tells you why, once per car: the car
  comes from an installed package (never written), its database was opened (database rows only go into a mod pack),
  or its zip is not in the game folder.
- One mod pack per car. Saving the car again replaces its mod pack and keeps its offer number. Several mod
  packs work together: each has its own offer number, so their zips never share a name.
- `ForzaStudio.ini`, section `[App]`: `ModPack.GameCars = 0` makes Open Car Model open and save a disc 1
  car's zip in place, as before mod packs.
- The mod pack is an Xbox 360 package file (LIVE, empty signature). Xenia loads it as it is; a modded
  console should too (not tested yet).

Technical details (priorities, merge database) are in [DLC_PACKAGES.md](DLC_PACKAGES.md#mod-packs).

### New parts for the shop (FM4, FM3, FM2)

**PART tab > New Part (bumper, hood, wing...)...** adds a front bumper, rear bumper, side skirts, hood or rear wing to a car,
beside the ones it has:

1. Open the car with **Open Car Model** and press the button. Pick the part, which of the car's own parts it starts from, the
   maker and the price.
2. The editor takes the first name the game has free for that part (`bumperFa` to `bumperFz`), copies the part in every model
   file that has it (bumpers, skirts and wings: the main model and `_lod0`; the hood: the main model and `_cockpit`) with
   IMPORT ME written on it, and adds it to the upgrade shop as a street part, with the weight and drag of the car's street part.
3. Select the new part and press **Import OBJ...** to put your model in it: the writing goes away with the old shape. Export
   OBJ... first gives you the stock shape as a guide. The numbers can be changed in **Database of This Car**.
4. **Save**: the mod pack has the models and the shop row.

If another installed package already replaces the car (a body kit), the editor says which: open that package's zip with File >
Open, select the car's model in it and press New Part... there; the part is added to that package. FM3, FH1 and FH2 cars
must be opened with **Open Car Model** from the game's database.

### What each file shows

| File | View |
|---|---|
| `.carbin`, `*.rmb.bin` | 3D model (cars, wheels and brakes; track models) |
| `.xds`, `.xdc`, `.tga` | Texture |
| `.xml`, `.ini`, `.cfg`, `.txt` | Text editor |
| `.html`, `.htm`, `.rdf` | Read-only text |
| `gamedb.slt` | Game database |
| `.fbf`, `.bgf`, `.bsg` | Digital dash (view and edit) |
| anything else | Name and size. Extract or Replace on the FILES bar. |

### The tree and the FILES bar

The **FILES bar** works on the file selected in the tree (the same commands are on the tree's right-click menu):

- A `.zip` selected in a game folder opens with a double-click or Enter (right-click: **Open Selected Archive**).
- **Replace** puts any file from disk in its place, and **Extract** writes the file to disk.
- **Revert** undoes the pending change. On a file you added it removes the file.
- **Add File** adds a file (see [section 7](#7-adding-files-and-new-textures)); on the right-click menu it is **Add File Here...**.
- **Delete** removes the selected file or folder (**Undo Delete** brings it back until you save).
- **New Folder** (right-click: **New Folder Here...**) makes a folder in a game folder or a DLC
  package. In a zip the folder only shows in the tree until a file is added to it: a zip stores no
  empty folder.
- **Tools ▾ > Copy Dash From Another Car...** copies another car's digital dash files into the open car zip
  (experimental, see [section 10](#10-digital-dash-fbf)).
- **Extract All** writes the whole archive to a folder.

The tree marks pending changes: an edited file is **bold** with `*`, and an added file has `+`.

**Open ▾ > Close** closes the open folder or archive.

### Going back

Many actions jump to another file:

- opening a zip from a folder;
- *Open Car Model*;
- a `GAME:\` link;
- *Go to* in the database.

**◀ Back** (Ctrl+B or Alt+Left) returns to where you were, with the same selection.

## 4. Saving, backups and undo

- **Edits are kept in memory** until **Save** (Ctrl+S). The window title shows `*` while
  there are unsaved changes. Closing or opening something else asks whether to save.
- **Revert** on the FILES bar undoes everything not yet saved on the selected file.
- **Undo** (Ctrl+Z) and **Redo** on the top bar go back and forward one step of a model edit (a part moved, attached,
  merged, duplicated or deleted). There is no Apply button for these edits: a change is kept as you make it, until
  Save.
- **A backup is not repeated.** When the `bak` folder already holds a copy of the file with the same bytes, no second
  copy is written (new in 0.0.8).
- **Every save makes a backup first.** The version being overwritten is copied to `bak\` next to
  the exe, named `yyyy-MM-dd_HH-mm-ss_bak_<file>`. To undo a save, copy the backup back.
  Backups can be switched off with `Enabled = off` in the `[Backup]` section of `ForzaStudio.ini`
  (a port otherwise copies the 436 MB `UI\Textures.zip` every time). With them off, work on a copy
  of your game folder.
- **Save As...** writes an archive under a new name. It works for zips only.
- When a saved zip is listed in `Media\zipmanifest.xml`, the manifest is updated as well, after
  its own backup. The game needs this to load an edited zip.

> Close Xenia, or the game, before saving files it uses.

## 5. 3D models (.carbin)

Select a `.carbin` to see the model.

### The model tree and the viewport

The model tree on the left lists **LOD > part > material**. Check a node to show it in the view.

The toolbar has these controls (**Export Checked Parts to OBJ...**, in the PART tab, writes the checked parts as one OBJ):

- **Wireframe**.
- **Realistic** / **Simple** (a click changes it, the choice is remembered): Realistic draws the model with the game's own materials,
  reflections and shadow in the grey studio, as the Game view does, in the car's first factory colour; Simple is the plain look,
  best to see the shape. The tools are the same in both: selection orange, frozen parts grey, wireframe, points, handles. A
  material shown red in the tree is black in Realistic, as in the game (magenta in Simple). Right click > **Brake Lights** and, on the Horizon cars,
  **Headlights** switch the lamps on. A model outside a game's folder is always Simple.
- **Camera speed**: slow, normal or fast.
- **FOV**: the field of view of one of the game's cameras: photo mode (45°, the default), bumper
  (53°), chase (54°), cockpit (62°) or hood (66°). Next to it, the current FOV. The wheel changes it
  between 0.5° and 90°, as the game's free camera does.
- **Go to Camera**: see [Cockpit camera](#cockpit-camera-camera-tab).
- **View / Game LOD**: *View: this file* shows the open file only. **Game LOD0 (lod0 + cockpit)** shows what the
  game draws up close: LOD 0 of the `_lod0` file together with the `_cockpit` file. **Game LOD1** to **LOD5** show
  that LOD of the main file. The car's other model files are drawn next to the open one but are read-only: only the
  open file's parts can be picked and edited. It goes back to *this file* when the model is loaded again.
- **Game view** (Ctrl+G, cars of FM2, FM3, FM4, Forza Horizon and Horizon 2): the whole car as the game mounts it, in its own window. It starts on the open file:
  `_lod0` = LOD 0, `_cockpit` = the cockpit, the main file = LOD 1. **LOD 0** to **LOD 5** (keys 0-5) and **Cockpit** (C)
  choose the model by hand, Esc goes back to the open file, F5 (**Reload**) reads the car again with the changes made in
  the editor, F frames the car. Rims, rim size, tire width and side wall, wheel positions, camber, ride height, tire model
  and brakes come from the database; the lists on the left try the car's body kits, bumpers, skirts, hood, wing, rims,
  sizes, compound and suspension. Nothing is written. A DLC car uses its pack's `_merge.slt` and files first, then the
  game, then the packages installed in Xenia; **Installed packs** also applies what a mod pack installed in Xenia (a file or a folder)
  changes in a car the game already has: its rows, its models and its pictures, so the body kits it adds are in the **Body kit** list.
  The line at the bottom says which databases and which rim it uses. **Interior on LOD 0** draws the cockpit file with
  `_lod0`, as the game does: on many cars the hood is only there. **Colour** lists the car's factory colours and starts on
  the first one. The cockpit's `a_pillar` (a copy of the body) is not drawn.
  The exhausts follow the rear bumper as in the game (`bumperRb` shows `exhaustLb` / `exhaustRb`, else the `a` ones). The
  rims are drawn still unless **Wheels** says otherwise. The car stands on a floor with its shadow.
  - Drawn with the game's own material values (Shared.zip `ShaderSettings`, the car's `shadersettings.xml` and
    `ColorShaderSettings<n>.xml`): metallic paint, glass, relief, repeats, caliper colour. After editing one, press F5.
  - **Steering** (slider, A / D, S = straight) turns the front wheels up to the car's `SteerMaxAngle` and the steering wheel
    up to 90 degrees round its column, as the game does.
  - **Brake lights** (B) and, on the Horizon cars, **Headlights** (H) switch the lamps on, in the colours of the car's settings; they
    also light the ground.
  - **Wheels** (W = the next one): still, or turning with the slow, medium or full blur of the rim (`wheel1`, `wheel2`, `wheel3.xds` on its
    blur meshes); the tyres of LOD 1 - 5 follow. LODs 4 and 5 have no other spokes: still, they show `wheel0.xds`.
  - A material the game's own cars do not use in that kind of model and LOD (the red names of the model tree) is drawn black, as in the game.
  - A Horizon traffic car has no close-up model: LOD 1 is shown for LOD 0 and for the cockpit.
  - FM2 cars have no LOD 0: the list starts at LOD 1 and the cockpit is the inside of the same file.
  - **Scenery** (E = the next one) puts the car in a **Grey**, **Black** or **White** photo studio, in a **Garage** or on a
    **Mountain road**. The last two are photographs taken all round with their real light, laid on a simple model of
    the place (walls, roof, road) so that they stay right when the view moves: the same picture is the
    surroundings, the light on the car and what the paint mirrors. Their files are in the folder `Sceneries` beside the
    program. A car also has the places of its own game, read from
    the game's `Media\tracks` (folder in Tools > Settings); the program carries nothing of them:
    - FM4: the home screens **TopGear Test Track**, **The Hangar**, **TopGear Studio**, **Mountain Pass**, **The Spotlight**, **The Warehouse**;
    - FM3: **Menu track** (the mountain road behind the menus), **Livery room**, **White room**, **Upgrades room**;
    - FH1 and FH2: **Autoshow**, **Paint shop**, **Workshop**;
    - FM2 has no place of this kind: its cars have the five above.

    The choice is remembered.
  - The camera stays over the floor and inside the walls.
  - Drawn with Direct3D 11. When nothing moves the picture gets cleaner for half a second (edges, soft shadows).
- The editor's 3D view, the part preview and the shader preview are drawn with Direct3D 11 too. The shaders are compiled the first
  time the program runs and kept in `Shaders.cache` beside it; the file can be deleted, it is made again.
- A car opened from the database (**Open Car Model**) shows its first factory colour; right click > **Car Colour** changes it.
- The vertex and face count (and, in a game LOD view, the faces of the other files and which files are shown).
- A red warning, **"N material(s) not in FM4"**, when the model has any. Click it (*click to fix*) to select the
  first one.

**Camera**

| Input | Action |
|---|---|
| Middle drag | Move the view |
| Alt + middle drag | Turn the model |
| Wheel | Zoom |
| Q W E R | Select, Move, Rotate, Scale tools (the keyboard no longer moves the camera) |
| 1 - 6 (or numpad) | Front, back, right, left, top, bottom view (orthographic; the tool bar switches orthographic off again) |

**Red materials.** A material that no FM4 car uses is drawn red in the tree, and it may render
black in game. Select it and press **Rename Material...** in the Part tab (or right-click it), then pick an FM4 material from the list.
Then choose where: **Only this mesh** (the default: the one selected in the tree), every mesh of that part with the
material in all LODs, or every part with the material; for the last two you can also tick the other model files of
the car (main, lod0, cockpit).

The list has three groups: the **recommended** materials first (green, or ★ in the port's Review: the port's
own table, a rule on the name, or the FM4 shaders most similar to the original), then the materials FM4 cars
commonly use, then the **unusual** ones, marked `~` (FM4 has a shader for them but few or no cars use them).
"shader N" is a similarity score out of 100 between the original's shader and that material's (higher is
closer). It compares what the shaders read, not how they look: take it as a hint.

**Fixed on every save.** Whenever an FM4 `.carbin` is written (save, port, import, DLC build), ForzaStudio EVO
also fixes two things that make parts vanish in game:

- glass and lights materials are moved to the game's see-through draw pass (or back), so they are not invisible;
- a material with a very long index list (more than 78,657 indices, the largest in FM4's own cars) is cut by
  height into horizontal bands with the same number of triangles, as FM4's own 240SX splits its paint: `body`
  keeps the top and the lower band becomes `body_2` (then `body_3`; other materials keep their name), and the
  car's `shadersettings.xml` entry for `body` is copied to `body_2`. FM4 skips the end of such a list, which shows
  as small holes in the body (seen on a Corvette C7 ported from FH2). FM4's own models are never above the
  limit and are not changed.

### Cockpit camera (CAMERA tab)

The model view's side panel has these tabs: **Part**, **Texture**, **Mesh**, **Camera**, **Collision**,
**Driver** and **Exhaust** (the last four for car models only).

Open a car model from the game folder (FM4): the Camera tab reads the car's cockpit camera from
`GAME:\Media\db\gamedb.slt`. Values are in the database's axes, where Z points forward.

- **Steering wheel position**: the `CarPartPositions` row PartId 9. The game hangs the cockpit
  camera on this point. Without it, the cockpit view sits at 0,0,0 (cars ported from FM3 lack it).
  When it is missing, the tab rebuilds it at once from the cockpit model and shows it in red as
  not saved.
- **Eye offset from the wheel**: `CameraOverrides` CamCockpitOffset X/Y/Z. 0, 0, 0 means the game's
  default (0, 0.21, -0.51, from `Media\Camera\CameraSettings.ini`).
- The view shows the wheel point (yellow cross), the eye (cyan cross) and what it sees (FOV 62°).
- **Wheel From Cockpit Model** computes the wheel point from the `steering_wheel` part of the car's
  `_cockpit.carbin` (within about 1 cm of the game's own points on FM4 cars). It also sets the eye
  offset X to 0, so the eye sits right behind the wheel (FM3 cars often carry a side offset of about
  2 cm; FM4 cars have 0).
- **View From Camera** puts the viewer at the eye, looking forward, with the cockpit FOV. It opens the
  car's `_cockpit.carbin` first if another model of the car is shown. With **Live** ticked the view
  follows every change of a number.
- **Save to Game Database Now** writes both rows into `gamedb.slt` (missing rows are added) after a
  backup in the `bak` folder. It writes at once, not with Save. Close the game first. Values you
  did not change keep their full precision.

The port tool adds the steering wheel point by itself when the source car has none.

**Exterior cameras** (same tab): the hood, bumper and chase offsets of the car's `CameraOverrides` row,
saved with the cockpit camera. They are numbers only, with no preview: the game adds them to a point
of its own that is not in the game files, so a preview would be wrong. A change does move the camera
in game (+0.30 m on the hood height was checked). 0 means the game's default.

**Thumbnail camera** (same tab, experimental): the camera the game takes a car's thumbnail with
(`Media\ThumbnailCamSettings.xml`), shown in orange with the frame it captures. Long cars can get a
camera of their own, further away; **Back To Default** removes it. **Save Thumbnail Camera Now** writes
the file at once (backup first). That the game reads this file for every thumbnail is inferred from its
values, not checked in game.

**Go to Camera** (model toolbar) moves the viewer to a game camera:

- **Cockpit**: the eye of the Camera tab, FOV 62°.
- The garage, photo mode, livery and upgrade cameras of `Media\UICarTargetCameraPresets.xml`
  (position, direction and FOV as the game stores them; a preset made for this car is used instead
  of the general one).
- The race chase, hood and bumper cameras are not offered: the game builds them from a point of its own
  plus the `CameraOverrides` offsets and the global settings in `Media\Camera\CameraSettings.ini`
  and `CameraPhysics.xml` (plain text files, editable as such).

### Mesh, collision, driver and exhaust (side panel tabs)

- **Mesh**: select faces in the view and work on them. Click picks a face, Ctrl (or Shift) adds, Alt
  removes, as in 3ds Max (going over a selected face again never deselects it); a drag selects with the region chosen in the tool bar (rectangle, circle, fence, lasso or
  brush). The sub-object levels of the tool bar (Vertex, Edge, Face, Polygon, Element) choose what a
  click picks. The tool bar also has select all / none / linked, **Delete**, **Detach** and the **UV
  mapper** (a window with the UV layout, the same selection tools, keys 1-5 for the levels). While the
  tab is open the model is drawn in wireframe and the selection in red. Delete and Detach touch only
  the LOD of the selected faces; pending until Save.
- **Collision**: the car's collision spheres and bounding box. Blue: body spheres; orange: contact
  points; grey: the box; yellow: the selected one. **Add** copies the selected sphere, **Mirror** copies it
  to the other side. **Generate Basic Collision...** rebuilds the box and the spheres from the shown
  model, as a starting point for cars whose own is wrong; the top and left views (numpad 6 and 2) help
  to edit it. Pending until Save.
- **Driver**: the points the game places the driver from, and the driver offsets of `carattribs.xml`.
  The game keeps two separate sets, each edited with its own model in the view:
  - **LOD 0** (the close-up car): open the car's `_lod0.carbin` or `_cockpit.carbin`. One set for both
    files, stored in the cockpit model: hand grips on the wheel rim, wheel pivot and axis, seat and
    shifter points.
  - **LOD 1..5** (the car from a distance): open the car's main `.carbin`. Wheel pivot and axis, left
    and right hand, seat and shifter points, stored in the main model.

  The two sets are not meant to be equal: on the game's own cars each follows the interior of its own
  model. A car made from scratch starts with the donor's points in both, so place both by hand. The
  label above the list says which set is listed and in which file it is stored. **Apply to Model**
  writes them into the car file, pending until Save.
- **Exhaust**: the points the backfire flames start from (`Media\Effects\Backfire.xml` draws them).
  Add, Mirror and **Apply to Model** as above.
  - **Custom flame direction** (0.0.9): tick it and set **Yaw** and **Pitch** in degrees. An arrow in the view shows
    the direction. Yaw 0 = to the rear, **Yaw +90 = to the car's right** (seen from behind), Pitch **positive = up**
    (both checked in game). **Apply** writes the points into the model and the direction into the car's
    `carattribs.xml` (`<General Version="3" OverrideBackireDirection="1" BackirePitch=".." BackfireYaw=".." />`, in
    radians, with the game's own spelling); pending until Save.
  - The game reads **one direction per car**: on a car with two or more pipes every flame turns the same way. The
    rotation of each point in the model is ignored by the game (tested), so a direction per pipe is not possible.
  - Unticking it on a car that had a direction (FM4's R15 TDI, B09, D-Type, Firebird 69 / 77, ARX-01b) writes
    `OverrideBackireDirection="0"` and keeps the rest of the file; a car that never had the attributes is left
    untouched.

### Editing parts (PART tab)

Part editing works on FM4 car models and on Forza Horizon 2 models. Select a part in the tree, or
one of its materials to edit only that material.

- **Move** (metres), **Rotate** (degrees), **Scale** (%). Tick **Same scale on all axes** to scale them
  together.
- **Pivot**: the part's center, the model origin, or a custom point.
- **Also in the car's other model files (main, lod0, cockpit)** keeps the three files in step.
  Leave it on unless you know why you want otherwise.
- The change is shown at once and kept until Save: there is no Apply. **Ctrl+Z** undoes it, and **Reset** goes back to
  the part as it was before this move. The part can also be dragged in the viewport by its X / Y / Z handles.
- **Focus On Part** centres the camera on the part. **Show only this part** hides the rest.
- **Merge...** joins this part into the one picked in **Merge this part into**. Materials with the same name are
  joined, and the source part is removed.
- **Attach...** (right-click a mesh in the model tree) joins one mesh into another of the same LOD, as Attach
  in 3ds Max: pick the other mesh in the list (same part or another, even with the same name, e.g. two
  `body_2`). The right-clicked mesh keeps its name and material; the picked one goes, and its part too if
  it was the last mesh there. This file only. Refused when the result would be longer than FM4 draws
  (78,657 indices: holes in game).
- **Duplicate...** copies a part under a new name. A free variant letter is
  suggested, e.g. `bumperRa` → `bumperRb`.
- **Delete...** removes the selected part or material. The **Del** key does the same.

### Parts from other cars and from 3D programs (PART tab)

- **Add Haltech / MoTeC Display...** (FM3, FM4, FH1, FH2; the last two and FM3 from the game's database, Open Car Model) puts a Haltech or MoTeC style display in the cockpit as a part of its own (`interiorhaltech`), in front of
  the dash: move, turn and scale it like any other part. The window shows the page and asks for the rev scale and its red zone.
  The game has one digital page per car: when the car has its own, choose to keep it (the display then shows that one), to
  use the Haltech page and switch the car's own screens off, or to show it on them too. Press it again to change the page: the
  display stays where it is. Oil, water and battery are made up from the rpm.
  The display always comes with weight reduction 2 and 3 in the upgrade shop: its database rows are saved with the car and go into
  the mod pack. **Skin** changes the look of the page (12 Haltech: the yellow one, carbon, white, retro LCD, light...; 6 MoTeC: rev bar across the page, gear in the middle; Race LCD: the half moon of the game's race cars, with a body of its own and **Race LCD background** to choose; TFT Orange; KFC).
  **Keep the car's own dash and add this display** puts both on the car's one page: the own dash at the left edge, the display beside it, and each
  screen shows its own. A display of the first, larger shape becomes the new one (three quarters of the size, signs on the keys) when a page is applied again. A display added before with the car's screens off gets them back from the game's files.
  On every car with a digital dash, in the four games; in game seen on the Abarth 500 of FM4 only. A wide own dash shrinks a little to make room, the display never goes below half its sharpness. The game gives each value
  to one element: gauges both have are joined, speed and gear reach the display another way (always in km/h), and what is left (often lap times and position on race cars) stays on the car's own dash alone: the window lists it.
- **Seats / Steering Wheel...** (FM3, FM4, FH1, FH2, as above) gives the car other seats and steering wheels with weight reduction 1, 2 or 3. The table has a
  row for the steering wheel, the driver's seat and the passenger's seat and a column for each weight reduction: every cell has a
  piece of its own. Click a cell, choose the piece on the left (**Another Car...**, or **Carbin / 3D File...** for a loose `.carbin`
  or a 3D model of yours: OBJ, FBX, glTF; one file = a seat or a wheel), look at it, then press **Use It**. *Show it in its cabin*
  shows where it is in the other car, in orange. On the right is your car at each level. **Same on the Other Levels** copies a cell
  to its row, *Both seats* takes the matching seat for the other side too, **Back to the Car's Own** and **Take the Seat Out**
  (passenger's only) do what they say. Changed cells are yellow; the cells you do not touch keep their pieces as they are, moved ones
  included. Nothing is written before **Apply**, one step for Ctrl+Z. Keep `interior_lod0.xds` and `nodamage.xds` next to a loose
  `.carbin`, or it comes out plain grey. For a 3D model each material takes a material of the car and a colour or picture. The new
  parts (`seatLa`, `steering_wheela`...) are in the cockpit and in the main model: move, turn and scale them here, with "Also in lod0
  and cockpit" ticked, until you save. Do not rename or delete them: the database calls them by name. All the pieces share the car's
  interior texture: it grows to 1024 x 1024 when needed, and the window says when many different pieces make the pictures smaller, or
  leave room for plain colours only.
- **Wheel Back On Its Axis (FM3, FM4, FH)** puts the selected steering wheel back on the point the game turns it around.
- **Add Boss Kit to the Wheel (FM3, FM4, FH)** puts a hub between the selected steering wheel and the steering column, for a wheel that hangs in
  the air. It is as long as the gap and becomes part of the wheel. Place the wheel first; one step for Ctrl+Z.
- **Copy Part From Another Car...** copies a part from another car, with all its LODs and damage
  data. First choose where from: *This pack* (the other cars of the zip being edited), a game, or
  *(another file...)* (a file dialog for a car zip, pack zip, DLC package or `_lod0.carbin`). For a game
  only its cars are read and listed: `Media\cars` of its folders (the open car's game, Tools > Settings >
  Folders, the FM4 folder of the port window) and its packages installed in Xenia (disc 2 and DLC). The
  source can be a car of any game (FM2, FM3, FM4, FH1, FH2) and so can the open car
  (see "FM2 and FM3 cars" below). A part goes into the same kind of file it comes from: lod0 into lod0,
  cockpit into cockpit, LODs 1 to 5 into the main model. On the right of the part list the
  source car is shown in a small viewport (materials, no textures) with the highlighted and ticked parts in
  orange; drag (or Alt + middle drag) to turn it, middle drag to move, wheel to zoom:
  - by default nothing is replaced: the part is added as a new part, under its own name when this car has
    none like it, else the next free one (`exhausta` here already: `exhaustb`; `seatL`: `seatL_2`). The
    name is in *Name in this car* and can be changed;
  - to replace one of this car's parts, choose it in *Replace in this car* (only then);
  - several parts can be picked at once (tick them): each is added as a new part the same way;
  - optionally place it at the replaced part's center;
  - optionally **Bring the donor's interior texture** (cockpit models of FM3, FM4, FH1, FH2, between games too): a seat or a wheel keeps
    its own cloth and leather, copied into free room of this car's interior texture.
- **Export OBJ...** and **Import OBJ...** (one part):
  - import an OBJ to replace a part, or to add a new part based on a template;
  - choose which car material each OBJ material becomes;
  - optionally fit the UVs into this car's material regions;
  - **Into: LOD 1 ... LOD 5** (0.0.9): the LODs that take the OBJ. The row lists the LODs the part has in the model
    files the import may edit and shows when there are two or more. All ticked (the default) works as before; an
    **unticked LOD keeps its geometry**. So a part can get a detailed OBJ for LOD 1-2 and a lighter one for LOD 3-5,
    one import each, as the game's own cars are made. A **new part** exists only at the ticked LODs. With none ticked
    the import stops. Works on FM4, Forza Horizon, FM3 and FM2 models. The OBJ work folder below does the same file
    by file (`lod1\part.obj`, `lod2\part.obj`...).

### Whole model as an OBJ work folder

**Export Model to OBJ Folder...** (PART tab, section **Import / export model**) writes the whole car to a folder:

- one folder per model file, e.g. `toy_supra_98`, `toy_supra_98_lod0`;
- inside it, `lod0`, `lod1`, …;
- one OBJ per part in each LOD folder.

Edit the OBJs in Blender or any 3D program, then **Import Model from OBJ Folder...** (PART tab, section **Import / export model**). Import
works like this:

- only the OBJs you changed are rebuilt;
- a deleted OBJ removes that LOD of the part;
- a new OBJ file name adds a new part, and you choose a template part for its materials and
  damage data;
- before anything changes, you see the plan; afterwards, a report.

This works on FM3 and FM2 cars too. An FM2 car has one model file with LODs 1 to 5, so its folder has
`lod1` to `lod5` only.

### Whole model as one FBX or glTF scene

**Export Model to FBX...** and **Export Model to glTF...** (PART tab, section **Import / export model**) write the car as one scene
with the model's own hierarchy:

```
<car>
  main | lod0 | cockpit          the model file
    LOD0 ... LOD5                the LOD
      <part>                     the part
        <part>__<material>       its triangles with that material
```

- You choose which model files and LODs go in the file (the close-up LOD 0 is ticked first): a small
  scene opens and edits faster.
- glTF can be saved as **.glb** (one file) or **.gltf** with its **.bin** next to it. FBX works with
  3ds Max and Blender. glTF works with Blender and with ZModeler 2 (with a glTF filter), among others.
- Every material carries the texture the viewer shows (the one you picked in the mesh panel, else the
  game's own), as an opaque PNG, so the UV map can be checked in the 3D program: inside the file for a
  `.glb`, in a `textures` folder next to a `.gltf` or `.fbx`.

Edit the scene, export it again in the same format, then **Import Model from FBX...** or
**Import Model from glTF...** (PART tab, section **Import / export model**):

- keep the names of the `main` / `lod0` / `cockpit` and `LODn` nodes and of the materials; copy
  suffixes such as `.001` are ignored;
- moving or rotating a group moves its parts;
- only the parts that changed are rebuilt; a LOD the file has no node for is left alone;
- a part missing from a LOD the file has is kept, unless you tick **Remove the parts the file does not
  have**; a new group or mesh under a LOD node is a new part;
- textures in the file are ignored: the game keeps its own;
- then you get the same plan and report as for an OBJ folder.

FBX and glTF work on FM3 and FM2 cars too. An FM2 scene has the `main` file with `LOD1` to `LOD5` and one
UV set.

### FM2 and FM3 cars

The model tools above work inside Forza Motorsport 2 and 3 cars as they do in FM4 cars: the file stays in
its own game's format and the parts you do not touch keep every byte.

| Tool | FM3 | FM2 |
|---|---|---|
| PART tab: move, rotate, scale, delete, duplicate, rename | yes | yes |
| Tree: drag a mesh into another part, Attach, Merge Part, Duplicate Mesh | yes | yes |
| MESH tab: pick points, edges and faces, move them, Delete Faces, Detach Faces | yes | yes |
| UV Mapper (whole meshes or picked faces) | yes | yes, one UV set, UVs within ±25 |
| Copy Part From Another Car (source of any game) | yes | yes, from main models only |
| Export OBJ / Import OBJ (one part) | yes | yes, into the LODs the part has; no "Fit UVs" |
| Export / Import Model: OBJ folder, FBX, glTF | yes | yes |
| Export UV Map | yes | no (it draws LOD 0) |
| Exhaust, Gauges and Driver tabs, Make Rim Scalable, Check Model Format | FM4 only | FM4 only |

Things to know:

- **An FM2 car has no LOD 0 and no close-up, cockpit or brake files.** Nothing of another game's LOD 0
  goes into it; its LODs 1 to 5 are the whole car.
- **Baked light.** Every vertex of a car carries light baked by the game's tools (how much sky it sees and
  the light the car sends back). When a tool makes new vertices, their light is computed on the car itself;
  vertices that did not change keep the game's values. A part or a car coming from FM2 into FM4 or FM3
  keeps the light of its own FM2 vertices, converted. The report of the operation has a line starting with
  "baked light".
- **Deleting faces** changes only the LOD of the mesh they are in. On FM3 and FM2 the vertices left keep
  every byte.
- Crash deformation of new vertices still comes from the nearest vertex the part had.

### Texture preview

Every material shows the texture the game draws it with, by itself: ForzaStudio EVO reads the
game's shaders (`Media\Shaders\Cars`) and `Media\cars\Shared.zip\textures.xml`, and takes the
file from the car's zip or from `Shared.zip`. This needs the model opened from a game folder.
The **Textures** button in the model toolbar switches all textures off (plain grey) and on.

The **Texture** tab changes the texture of the selected material. It changes only what you
see: the model file is not touched.

- **(auto)** is the game's texture; pick an `.xds` from the car's zip, or **Texture From
  File...** for one on disk, to override it. A texture you pick is drawn on any material,
  paint, chrome and glass included.
- Choose the UV set.
- The choices last until ForzaStudio EVO is closed.
- The **Part** tab shows the material's shader, the textures it reads and where the shown
  texture comes from.

## 6. Textures (.xds)

Select an `.xds` to view it.

**Viewing**

- The side panel shows the size, format, color space and mip levels.
- **Mip level** chooses which mip to show.
- **Channels**: RGB + Alpha, RGB only, or Alpha only.

Both commands below are in the side panel of the texture page.

**Export Image...** saves a PNG, or a 32-bit TGA.

**Import Image...** replaces the texture:

- Accepted files: PNG, TGA, BMP, TIF or DDS.
- The image **must be the same size** as the texture.
- It is compressed to the texture's own format, and the mips are rebuilt.
- The change is written when you save.

## 7. Adding files and new textures

**Add File** on the FILES bar (Ctrl+Shift+A), or right-click > **Add File Here...**, adds a file to the
archive. Choose:

- the folder in the archive;
- the name;
- the extension.

An image (PNG, JPG, BMP, TIF) becomes an `.xds` texture by default. Any other file is copied as it
is. For textures you also choose:

| Option | Choices |
|---|---|
| Format | **DXT1**: color, no alpha or 1-bit alpha. **DXT5**: color + alpha. **DXN**: normal maps. **DXT5A**: one channel. **A8R8G8B8**: uncompressed. |
| Gamma color | On for color maps. Off for normal maps and masks. |
| Mip levels | The full chain, or none. |

**Tools ▾ > New Texture from Image...** (or **New Texture** on the FILES bar) makes a standalone `.xds` file with the same options.

## 8. Text and XML files

Text and XML files open in an editor.

| Key or button | Action |
|---|---|
| **Apply** (Ctrl+Enter) | Keep your edits (they are saved with Save). |
| **Discard Edits** | Drop the edits not yet applied. |
| **Check XML** | Show whether the file is well formed. If not, it gives the line and column of the error. |
| Ctrl+F, F3 | Find, find next. |

- The file keeps its original encoding, BOM and line endings.
- Applying broken XML asks for confirmation first, because the game may refuse the file.

## 9. Game database (gamedb.slt)

Opening `Media\db\gamedb.slt` shows the database. Edits go into the database at once and are
written with **Save**, with a backup.

### Sections

The section buttons are **Cars | Wheels | Tracks | Events | Engines | Makes | Countries | Manufacturers | Tables**.

- **Search** filters the list on every column.
- **Text** chooses the language used for names (English the first time; your choice is remembered).

**Cars.** The header shows the thumbnail and the make logo, with two buttons:

- **Open Car Model** opens the car's zip.
- **Stock Wheel** jumps to its wheel.

The tabs:

- **Car**, **Body**, **Upgrades**, **Colors**, **Other** hold the car's rows.
- **Engine**: choose the engine, or **Add Engine Swap...**. A red line means the engine is
  *shared by N cars*: editing it changes all of them.
- **Power**:
  - every upgrade part and its level, with its torque factor;
  - a torque/power graph. Tick **Edit curve** and drag the red line to reshape it;
  - **New Level** adds an upgrade level.

**Wheels.** **Open Wheel Model**, and the **Used by** tab.

**Tracks.** Track data, and races, grid and AI.

**Events.** The event's data, races and participants. The buttons:

- **New Event (copy of this)**. The copy still uses the original's name and description texts.
- **Add Race...**
- **Add Competitor...**

**Tables.** Any table as a raw grid:

- **Duplicate Row** and **Delete Row**.
- A **Filter** that takes an SQL WHERE condition, e.g. `MediaName LIKE '%supra%'`.
- Id cells are drop-downs, color cells have a picker, and `GAME:\` paths open with a double-click.

### Tools

- **Right-click a field**, or **Go to / Used by** in a table's toolbar, for these commands:
  - **Go to** the row it points at;
  - **Used by** lists the rows pointing here;
  - **Open Linked File** (a `GAME:\` path; also in the top toolbar).
- **Check References** lists ids that point at missing rows. Double-click a line to jump to the
  rows.
- **Changes** counts your edits, and its drop-down lists the last ones.
- **Delete Row** warns when other rows still point at the row.

### Rim packs (Cars > Rim pack for: FM2, FM3, FM4, FH1, FH2)

Puts rims of cars in the upgrade shop of the game you pick, for every car, in a DLC package of their own. The rims can come
from the cars of any of the five games, whose folders are set in Settings; one pack can mix them.

1. Give the pack a name, press **Add From Cars...**, pick the game under **Cars of** and tick the cars; you can change game and go on
   ticking (disc 2 and DLC cars need their packages installed in Xenia). A rim of another game is converted: FM2 has no LOD 0,
   so from FM2 it is made from LOD 1, and to FM2 only LODs 1 to 5 go.
2. Name, maker and price can be changed in the list. The shop groups the rims by maker. **New Maker...** makes one of your
   own, with a name and a logo (an image, or the name written out), and gives it to the selected rims. **Edit Maker...** changes the name or the logo of a maker of yours.
   **Change Icon...** puts an image of yours as the shop icon of a rim, **Icon From Model** draws it from the model again.
   Your images are tidied up by themselves: a background of one colour is removed, the empty border cut off, the rest centred
   and scaled. A photo with another background keeps its whole picture.
   The selected rim is shown in 3D on the right: drag to turn it, pick a LOD, move the slider to see it on rims of 13 to
   24 inches. The window of Add From Cars... shows the rims the same way.
3. **Build DLC Package** (with the game closed) writes the pack into Xenia. Open it again from **Open** to change it: the rims
   keep their ids.

**A rim of your own.** **Empty Rim...** asks a name and a maker and adds a disc that says IMPORT YOUR RIM HERE, with its LOD
written on it: it works in the game as it is. **Import Model...** puts your 3D file (OBJ, FBX, glTF) in the selected rim, an
empty one or one from a car:

- model the rim alone, at any size and place: it is turned, centred and scaled to the game's wheel by itself. If it faces the
  wrong way, tick **Turn the rim around**. A rim without its inside gets the one of the game's rim;
- the list tells what each material of the file becomes: rim, chrome, inside, or left out (tyres are left out);
- the picture is one colour, an image on your own UVs, or the one the rim has. With **Takes the rim paint of the game** the
  player can paint it; without, it is seen as it is;
- LODs 4 and 5 and the blurred rim of a turning wheel are made from the model. For console use, import a lighter file again
  with only LODs 2 and 3 ticked.

**Export Model...** writes the selected rim with its tyre as an OBJ, to work on it or as a guide.

Every rim of a pack follows the rim size of the car, also the ones that did not in the game.

The maker of a rim is its car's make; one the game does not have is added with the name and logo of the other game.

FM3 loads all the rims of a maker when you open it in the shop: keep it under about ten rims a maker (the window warns).

**Uninstall...** removes the opened pack. Put other rims on your cars before you uninstall a pack.

### Body kits (Cars > Body kit pack for: FM3, FM4, FH1, FH2)

Adds body kits to one car, in the upgrade shop under **Conversion > Body Kit**, in a DLC package of their own. The game's files are
not changed. The game shows only one package per car: the window tells when another one already changes it.
A car with a **mod pack** is no problem: the kits are made on it, and the kit pack takes its place with its files and rows inside. **Uninstall** puts the mod pack back as it was.
To change the car after that: Uninstall the kit pack, change and Save the car, make the kits again.

1. **Choose Car...** lists the cars of the game and of the installed packages. **Open** opens a kit pack again.
2. **Empty Kit...** asks a name, a maker and the parts the kit has of its own. Each starts as a copy of the car's part, with IMPORT ME written on it.
3. Name, description, maker, price and the two tracks (distance between the outer faces of the tyres, in metres) are changed in the list on
   top. **Names** tells how much of the room the game has for the names of the parts is taken.
4. The list below says, part by part, what is seen with the kit: the car's own (**Stock**), the kit's (**Of the kit**) or nothing (**Hidden**).
   The car with the kit on is shown on the right at LOD 0.
   A kit with a wing of its own: a rear wing bought in the shop takes its place, the stock wing gives it back.
5. **Export Part...** writes a part as an OBJ at its place on the car, to work on. **Import Model...** puts your OBJ, FBX or glTF in the part:
   - each material of the file becomes a material of the car. **body** is the paint of the player;
   - **Colour / picture** gives a material a colour or a picture of yours. They are written into free places of the car's texture, so they
     are seen at every LOD. An OBJ brings those of its .mtl by itself; with FBX and glTF pick them there. The room depends on the car:
     the window tells when a picture had to be made smaller;
   - the baked light (ambient occlusion) of the new part is computed on the car with the kit on, as the game's own parts have it;
   - of a whole car exported by the editor, only this part at its best LOD is read;
   - for lighter models far away, import again with only some LODs ticked.
6. **Build DLC Package** (with the game closed) writes the pack into Xenia. **Uninstall...** removes it: take its kits off your cars first.

### Duplicating a car (Tools > Duplicate Car)

A wizard that copies any FM4 car under a name of its own, with a new Id, new names in every language, a copy of its zip,
thumbnail and database rows. Pages:

- **Where**: the game folder, Xenia's content folder as a DLC pack, or a **DLC package file (STFS)** built in a folder you
  choose (the same Xbox 360 file the port window makes).
- **Names, year, make** and the Data_Car numbers.
- **Engine**: shared with the source, or **a new engine of its own**: name (it follows layout, cylinders and aspiration until
  you type over it), sound (any FM4 engine's), layout, cylinders, aspiration (natural, single / twin / quad turbo,
  positive-displacement or centrifugal supercharger), boost, diesel or petrol, displacement, idle and redline. The torque curve
  is drawn with the mouse or made with **Generate curve** (torque range, power peak, limiter). The graph shows the curve up to
  the redline in full colour and the margin the game's table keeps after the limiter dotted and dim. Upgrade levels, turbo or
  supercharger rows and intercooler come from the generic rules (the upgrade sections of `ForzaStudio.ini`); a diesel gets no supercharger.
- **Gearbox**: the source's, or **a gearbox of its own** (1 to 8 gears, a ratio each, reverse and final drive). The copy gets a
  drivetrain of its own; the source car keeps its gearbox.
- **Summary**: the plan and the checks the database rules make before anything is written.

The Game Database tab **Transmission** lists the gearbox levels of a car, next to **Engine** and **Power**.

### Deleting a car (Delete Car...)

On the car's header, **Delete Car...** takes a car that was added to this game (ported or duplicated) out of
it: rows, strings and files. Cars of FM4 itself cannot be deleted.

### Car Performance From Game (Tools > Car Performance From Game...)

The performance index (PI) and the five bars of a car are computed by the game, and the estimate of a port can
be off (for example an off-roader that exists only in Horizon). Type the PI and the five bars the **garage**
shows for the car, and they are written into the car with its class, so the showroom shows the same numbers.
It works on the open database: the game's, or a DLC pack's.

### Change Car Sound (Tools > Change Car Sound...)

Gives a car the engine sound of another car of the same game: FM4, FM3 or FM2. The list can be filtered by engine type.
It works on the game folder and on a DLC pack, and the database is updated with it. The game is read from the folder or
the package (**Game folder...**, **DLC package...**, **DLC folder...**) and shown in the title.

- In the three games the sound is the stock engine's `Data_Engine.MediaName`: FM4 and FM3 read `<name>_ET.xml`,
  FM2 reads `DSPTuning.zip\<name>_DSPTuning.xml`.
- FM3 and FM2 list only the cars whose sound file is in the game or the pack.
- **DLC cars as donors** (FM3 and FM2, 0.0.9): the cars of the DLC installed in Xenia for that game (Tools > Settings >
  Folders, Xenia) are in the donor list too, marked **[DLC]**, with their names from the packs. They are read once
  when the window opens a game (FM3: 19 official packs, about 200 sounds). **Listen** plays them and **Change** gives
  their sound to your car. Their sound files stay in the DLC: the info line says so, and the car keeps that sound
  only **while the pack is installed** (without it the game plays its "null car" sound). DLC cars are never in the
  left list (their engines live in their package: open that package to change them).
- **Current sound** / **New sound** play a loop in the three games (FM2: the bank its DSPTuning names; a pack's loose
  `.fsb` banks are found too).
- Convert to n cylinders, the engine position and **Check sounds** write FM4 sound model files: FM4 only.
  **Sound details**: FM4 and FM3.

### Settings and thumbnails

- **Tools > Settings...** sets the folders (the games, Xenia) and the options.
- **Tools > Set Generated Thumbnail...** puts a car's Xenia thumbnail on the picture the game generated. It takes FM4
  (768 x 288), FM3 (512 x 256) and FM2 (256 x 128 DXT5) packages and test game folders: the game is read from the package
  or the folder, and the photos are taken from that game's Xenia profile (`ForzaProfile\Thumbnails\Thumbnail_N.xdc`; FM2's
  have their own header, unpacked by `XdcFile`). FM2 zips are written deflate only.
- **Tools > Database SQL...** runs one SELECT / INSERT / UPDATE / DELETE statement. A write is checked first
  (keys, references, cars) and refused when it would break the database; nothing else (DROP, ALTER...) is allowed.

## 10. Digital dash (.fbf)

> **Experimental.** Editing a value of an element in place (position, size, colour, text, font) is the part
> that has been checked in game. Duplicate, Delete, Add and **Texts from another car's dash...** change the
> structure of the dash and have **not** been tested in game (a duplicated gear text once crashed the game).
> Use them on a copy.

Select a dash file (`.fbf`, `.bgf` or `.bsg`) to see the car's digital dash:

- the element tree on the left;
- a preview in the middle;
- the properties on the right.

On the preview, the wheel zooms, a drag pans, a click selects an element and a double-click fits
the dash to the view. **Outlines** shows the element borders.

**Export Atlas...** writes the dash as a picture (TGA or PNG) on the **1280 x 720 page** that the cockpit's
`digital_gauge` screen shows through its second UV set (u = 0.5 + x / 1280, v = 0.5 - y / 720, found on FM4's own
cars), with every element's border drawn in cyan. Use it to UV-map a new dash screen in the UV mapper
(`docs/DASH_MAPPING.md`). **FM3 dashes** (0.0.9) open too: an FM3 car zip shows a node *Dash
(Media\DigitalGauges\Dash_<car>.zip)*; double-click it to open the dash, **◀ Back** returns to the car. Their
pictures come from the game's `Media\UI\Textures.zip`.

Select an element to edit it in the property list (on the right, grouped as Element, Transform,
Appearance and Graph properties): numbers for positions and sizes, drop-down lists for choices
(alignment, font, texture), check boxes-style True/False for flags, text for strings and a color
picker for colors. Each value is changed where the dash already keeps it, so nothing is added to
the files; a value the element does not have is greyed out. Edits are pending until **Save**
writes the car's zip.

On the preview: drag an element to move it, drag one of the 8 handles of the selected element to
resize it (Shift keeps the shape), and use the arrow keys to nudge it (Shift: 10). Ctrl+click adds or
removes an element, a drag on the background draws a rubber band, Ctrl+A selects all; several
selected elements move together, share the property list and can be aligned or spread with the
**Align** menu. **Duplicate** (Ctrl+D) copies the selected elements with everything under them; the copy
shares meshes and textures, is added at the end of the dash and sits 20 units off the original. Give
it a new name, or keep the original names if you want the game to animate or feed it like the
original. To pan, use
the middle or right mouse button.

## 11. Porting cars from Forza Horizon or Forza Motorsport 3 to FM4

In the **Tools ▾** panel, group **Cars**, the rows **Import car from another Forza, into:** (into the game's files)
and **Create DLC package for:** (into a package) have one button per target game: **FM4**, **FM3**, **FM2**, and for the
import also **FH1** and **FH2**. Both rows open the same window for that game. Only the target game is chosen there: the source game is the one you choose in the
window. This section is about FM4; the windows of the other games are at its end. Since 0.0.8 the three windows have the same
size and the same arrangement.

The FM4 window converts a Forza Horizon 1, Forza Horizon 2, Forza Motorsport 3 or Forza Motorsport 2 car into FM4. A
port includes:

- the model, wheels and brakes;
- textures and dash;
- the database rows;
- names in every language;
- the engine sound;
- the thumbnail.

From Forza Motorsport 3, the digital dash (kept by FM3 in `Media\DigitalGauges`) goes into the car
zip with its textures, as FM4 keeps it. The Porsches need a make FM4 lacks: the port adds it (name, logo, profile and livery
decals).

The port window knows FM4's own cars, including the 176 cars of the official DLC, from a list inside the program: those are
listed as "an FM4 car" / "an FM4 DLC car" and left out unless you tick **Also show cars already in target**. The same
box also hides the cars already ported into the FM4 folder and the cars of a DLC pack of yours installed in Xenia, so
nothing is ported twice.

### Setting up

Set the folders once in **Tools > Settings > Folders**: Forza Motorsport 4, the source games you have (FH, FH2, FM3,
FM2) and **Xenia**. The Xenia line there tells how many DLC packages it found per game. The port window reads Xenia
from there only (its **Settings...** button opens that tab).

1. Choose the **Source game** in its list (the games set in Settings) and check the **Forza Motorsport 4** folder.
   The line under the source says what was found: the game and its DLC installed in Xenia, or what is missing and
   where to set it. Press **Load Cars**.
   - The DLC of the source game come from Xenia (`content\0000000000000000\<title id>\00000002`), FM3's second disc
     included (Xenia installs it as DLC). The official packages are known to the program (`docs/DLC_CATALOG.md`):
     their cars are listed without opening the packages, and a package is read only when one of its cars is chosen.
   - FM2 DLC and FM3's second disc have no database of their own: they use the source game chosen here.
   - The source can also be **car DLC packages** of Forza Horizon, without the game itself.
     **Folder…** takes extracted packages (a folder holding `Media\<offer>.puboffer`, or a folder of them);
     **Package…** takes the Xbox 360 package files themselves (one or more, as the console stores
     them in `Content\...\4D5309C9\00000002`).
   - An FM4 package (title `4D530910`), such as one you built, is not a port source.
2. The list shows every car with its PI and class in both games.
   - By default only the cars FM4 lacks are listed; **Also show cars already in target** shows the others, dimmed.
   - The **In target** column says why a car is dimmed. FM2 cars are blue: they have no close-up models, which the
     port builds as for the Horizon traffic cars (yellow).
3. Select a car and choose its **FM4 template car** (the donor): the FM4 car used as a template for the data FM4
   needs. The ★ cars are the closest matches. Cars of DLC packs installed in Xenia can be donors too (marked
   `[DLC: pack]`). With Forza Motorsport 2 as source only the DLC cars whose rows are in FM4's own database
   can be donors: the cars of FM4's disc 2 (for example the Corvette Z06 C5), not those of the official car
   packs. Their files are read from the installed package.
4. Choose the **Tires**: *Normal* keeps the tire models the source car has (the Raptor and the Wrangler of
   Horizon have their own), else FM4's generic tires; *Offroad* gives the car the program's own deep-tread
   offroad tires (`Service\OffroadTires`, same size as the normal ones); *Small* gives it the small tires of
   FM4's C1 (`Service\SmallTires`). You bring these files yourself, see [Install](#2-install).
5. **FRONT / REAR brakes (only if the car has none)**. A normal car keeps its own calipers and discs and
   their angles, converted 1:1, and these boxes do not touch it. Forza Motorsport 2 cars and the Horizon
   traffic cars have no brake models: they get FM4's generic brakes (`Media\brakes`), built from the source's
   data:
   - **pistons**: *from the car* (the default) takes the caliper pistons of the car's stock brakes in the
     source game's database (FM2 Lingenfelter Corvette: 4 front, 2 rear), rounded to FM4's generic
     calipers (2, 4, 6 pistons; a drum brake, 0, becomes 2). Pick 2, 4 or 6 to choose yourself;
   - **caliper angle, degrees**: empty (the default) keeps the angle of the car's row, copied from the source
     game (`CaliperAngleFront/Rear`). A value typed here replaces it;
   - the disc size comes from the car's disc, else from its rim;
   - **disc**: the look of the four discs, *Standard* (the default), *Drilled*, *Slotted* or *Carbon*;
   - **calipers**: the colour of the four calipers. The square shows it, with its value beside it:
     `808080 (source)` is the source car's own colour (`CaliperRGBFront` in its database), used when you choose
     nothing. Click the square to pick another colour; **Source** goes back to the car's own. The colour is
     also written to the car's `CaliperRGBFront` / `CaliperRGBRear`. It goes back to the car's own for every
     new car you select.

   The generic brakes take their look from FM4's shared brake texture: the port puts the pieces they use (the
   chosen disc, the calipers in their colour) in a strip on the right of the car's `_lod0` textures, which
   become a quarter wider (1024 x 1024 -> 1280 x 1024). The rest of the car keeps its place on them.

   The Report shows what was used, e.g. `generic brake 13_caliper_4_LOD0 (4 piston from the car's stock brakes)`
   and `brake atlas: calipers coloured D20014 (port window)`.

6. **Colours:** the paint colours of the new car. *the source's (N)* (the default) keeps the source car's; or pick
   an FM4 car (same make first, nearest year): its colours are copied. Useful for cars whose source has few or
   placeholder colours (the FH2 Fast & Furious cars).
7. **Price**: a purchase price (`Data_Car.BaseCost`) to use instead of the source's. Empty = the source's.

Everything the port needs from the source stays the source's (names, sound, values), and the donor only
supplies what the source lacks. The window also lists the problems it found, with a choice for each, in the
**Review** tab. A double-click on a row of the Review or Materials tab opens the **Fix material** window: the part
alone with its texture and shader, a preview of the fix, and a model picker.

What the port also does by itself (0.0.9):

- **Livery masks**: a car whose source has no valid livery masks (the Forza Horizon traffic cars, the FH2 Fast &
  Furious Cuda, Road Runner, Ghibli, Charger) gets masks generated from its paint UVs: one view per side (Top, Left,
  Right, Front, Back), 1024 x 1024 tga files and `Masks.xml`, laid out as FM4's own (compared with the masks of 313
  FM4 cars). FM4 **crashes** on a car without masks, so this is needed. A car that has its own masks keeps them.
- **Brake atlas on every LOD**: the strip of brake pieces is added to the main model's textures too, and every part
  reading them is moved to match, so the livery sits in the same place near and far.
- **Backfire**: the flame direction (`carattribs.xml`, see the EXHAUST tab in [section 5](#5-3d-models-carbin)) is the
  source car's own, never the donor's (six FM4 donors force one). A source car without exhaust points (some Forza
  Horizon cars, e.g. the Z4, Delta S4, 205 T16, FR-S) gets points **estimated from its exhaust parts** (the rear end
  of each pipe; a wide centred part = two pipes). The Report says `N backfire point(s) estimated ... (EXHAUST tab to
  adjust)`. Look at them in the EXHAUST tab: a car with many exhaust parts can get several points.
- **Fast & Furious cars** (FH2): the database fields they leave at -1 (engine layout, cylinders, aspiration,
  displacement, country, region, drive type) are filled from their stock engine, drivetrain and make.
- Forza Horizon traffic cars: the placeholder LOD cubes are left out. `IsUnicorn` is always 0 in a ported car.

### Way 1: DLC package for Xenia (recommended)

The game's own files are not touched. The cars live in a package you can remove at any time.

1. Press **Add →** (or double-click the car) for every car you want in the pack.
2. Give the pack a **Name**: it is the name the game and Xenia show.
3. Press **Trial Pack**. Every car is converted into a temporary folder; nothing is installed.
4. Check the **Review** column. Select a car in the pack to see its review in the **Review** tab,
   and pick a fix for each line, or leave it as is. The usual lines are:
   - a value pointing at data FM4 lacks;
   - a material FM4 renders black (the choices start with the ★ recommended ones, then the common ones; the
     editor shows such materials in red and **Rename Material...** fixes them by hand);
   - a missing engine sound: the line says the source game has none and that another car's sound is used.
     Pick the FM4 car whose sound you want, or leave it.
   - an engine sound converted to another number of cylinders (`Data_Engine.CylinderID`): the sound used
     has a different count from the engine, and the port converts it to the engine's. Pick another count
     only if the engine's data is wrong. When the counts are the same nothing is listed (the Report says
     the sound is used as it is).

   If you change fixes, run **Trial Pack** again.
5. Set **Xenia's folder** (the one with `xenia_canary.exe`).
6. **Close Xenia**, then press **Build DLC Package**. The package goes straight into Xenia's
   content folder. Rebuilding a pack replaces it, after a confirmation.
7. Start FM4 in Xenia. The cars are listed under their makes, like any other car.

The other buttons:

- **Remove** takes a car out of the pack.
- **New Pack** starts a new empty pack.
- **Remove Pack** deletes the built package from Xenia.
- **Add To Package...** adds the cars of the trial to a DLC package that already exists, without rebuilding it.
- A car can also be taken out of a built package later: **DLC ▾ > Delete Car from DLC Package...** (section 3).
- **Tools > Check and Validate DLC...** checks a built package (installed in Xenia, a package file or a folder)
  and lists the problems it finds without writing anything: structure, database, files of each car, engine
  sounds and string tables. FM4, FM3 and FM2 packages are listed; each game has its own rules (0.0.9):
  - **FM4**: a package row whose key the game already has, with other values, is a **warning** ("the package
    replaces the game's row"), because FM4 mounts a pack's rows over the game's and replaces the row (checked in
    game). An identical row is only information. The integrity rules (keys, references, cars) are then checked on
    the game's database with the package's rows in place.
  - **FM2**: official packs repeat, row for row, the engines and upgrades they share with the game (FM2's tables
    have no unique key): an identical row is information, another value a warning ("the game gets both rows").
  - **FM3**: a row with a key the game has replaces the game's row (the official track packs replace grids and
    pits): a warning, not an error. The FM3 Pre-Order **Audi R8 Community** has no engine tuning in any package or
    in the game: in game it plays the null car's sound (VW Bora V6), so for this car it is a warning.
  - FM2 / FM3: a key twice inside the package is an error; an engine or row that only another installed pack has is
    information ("that package must stay installed"); unlock, track and strings-only packs are recognised as such;
    a harmonic loop whose minimum rpm is above its maximum is a warning.
- **Tools > Validate DLC for Installation...** makes a package fit the packs already installed in Xenia, then
  installs it. **FM2 packages** too since 0.0.9: car ids go into FM2's free range **659-1000** (a car above 1024
  stays locked in FM2), the offer number (only in FM2's file names) is changed in every file name when it is taken,
  the licence masks follow the new car ids, the FM2 string zips (`Overrides`) are rebuilt on top, the zips are
  written deflate only (FM2 hangs on LZX). A package whose database is identical to an installed one is **Already
  installed** and Install stays off.

A make or a country FM4 does not have (the Porsches, Bowler...) can be added with the pack: the **+** next to
the make asks for the name and the logo, and for the country's flag when FM4 lacks the country too.

**Important**

- Several ForzaStudio EVO packs can be installed together; the names of every pack show. Two packs that use the
  same offer number or the same string keys clash: the Review warns about it.
- Use an FM4 folder where these cars were **never installed with Install In FM4**. The game loads
  the old installed copy instead of the pack's. Build DLC Package warns you about this.
- A pack trial keeps a copy of a large game file (about 440 MB) in
  `%TEMP%\ForzaStudio\CarPort`. Starting a new pack trial deletes the earlier ones.

### Way 2: Install In FM4

**Trial Run**, then **Install In FM4...**, writes one car into the game's own files:

- the database;
- the car's zips;
- the string tables;
- the sound and texture zips;
- `zipmanifest.xml`.

Every file is backed up to `bak\` first. Use this only if you want the car in the base game.

### If a ported car looks wrong

- The **Report** tab shows the full log. It is also saved as `port_log.txt` inside the converted
  car zip.
- Black parts: run the trial again with the material fixes from the Review. Or open the car in the
  main window and rename the red materials (see [section 5](#5-3d-models-carbin)).
- A light line between tyre and rim on an **FM2 car** (close up, FM4 or FM3): if it was ported before
  2026-11-30, port it again. The port now fits FM2's wheels to the round tires of FM4 and FM3: the rim no longer shows past the
  tyre's seat, and the tyre covers the rim's edge on every LOD. A rim that goes more than 8 mm past FM2's
  tyre is left as it is (the report says so): look at it close up.
- Report bugs at https://github.com/gandaina/ForzaStudio-EVO/issues, with the car, the donor and `port_log.txt`.

### Cockpit mirrors on FM2 cars and Forza Horizon traffic cars

FM2 cars have no close-up models, and Horizon traffic cars have only placeholders. The port builds the
car's `_cockpit.carbin` from the main model. FM4, FM3 and Forza Horizon cars draw the reflection on three
materials of the cockpit model, each with a UV that covers the whole 0-1 square (table below).

**The port does this by itself**: in each of `mirrorL`, `mirrorR` and `interior` the glass is the one
`chrome` mesh; it gets the mirror material and a UV stretched to 0-1 (U from left to right, V from bottom
to top). The report has a line "mirror glass mirrorLeft = the chrome mesh of mirrorL" for each one.
The port also sets the rear-view mirror box in the `_cockpit` header from the car's own `mirrorMiddle`
glass (not the donor's box), so the reflection shows. Checked in game on 2026-12-15: FM2 Viper in FH1,
FM2 Stealth in FH2, FM2 VeilSide and Horizon Yukon in FM3.
Do the steps below by hand only when the report says "left as it is" (no chrome mesh, or more than one),
or on a car ported before this rule:

| Mirror | Part in `_cockpit.carbin` | Glass material |
|---|---|---|
| Left | `mirrorL` | `mirrorLeft` |
| Right | `mirrorR` | `mirrorRight` |
| Rear-view (inside) | `interior` | `mirrorMiddle` |

1. Open the ported car's `_cockpit.carbin` (in the DLC package or the car zip).
2. In `mirrorL` and `mirrorR`, find the glass: a small flat mesh, `chrome` on these cars. Rename its
   material to `mirrorLeft` / `mirrorRight`.
3. The inside rear-view mirror is the `chrome` mesh of `interior` (above the windscreen): rename it to
   `mirrorMiddle`. If the car has none, add a flat mesh there, for example from an OBJ, with that material.
4. Select each glass and open the **UV Mapper**. Press **A** to select all the points, then
   **Stretch to 0-1** (**Ctrl+Shift+F**) so the UV fills the square on both axes. **Fit** (Shift+F) is not
   the same: it keeps the proportions and leaves part of the square empty.
5. Check the direction: as on FM4's own cars, U grows from left to right (model X) and V from bottom to
   top (model Y). If the image in game is upside down, press **V**; if it is mirrored left to right,
   press **H**.
6. Leave the main model and `_lod0.carbin` as they are: seen from outside, the mirrors stay `chrome`.
7. Save, then check in game from the cockpit view.

Technical details of the package format are in [DLC_PACKAGES.md](DLC_PACKAGES.md).

### What the port windows share

The FM4, FM3, FM2, FH1 and FH2 windows are laid out the same way, in both modes (import and DLC package):

- **Source game** is a list of the games set in Tools > Settings > Folders; another folder can be typed or chosen with
  **Folder...**, and **Package...** adds DLC package files. The line under it says what was found (the game, its DLC in
  Xenia) and turns yellow when something is missing.
- The car list shows the source game's **PI** and its **Class** as the game's badge. Yellow rows are Forza Horizon
  traffic cars; grey rows are cars the target already has. Those are hidden until you tick **Also show cars already
  in target (N hidden)**; the number says how many. A car of the game's second disc whose files are not in the folder is
  grey too: add its package with **Package...**, or tick **Include the game's DLC**. A click on a column header sorts.
- Under the list: the **template car**, **Make** with **+** for a new make, **Engine sound**, then **Trial Run**,
  **Install In ...** and **Uninstall...**.
- The tabs at the bottom: **Report**, **Review** (what the port changed or could not do, with a **Fix** choice where
  there is one) and **Upgrades** (engine swaps, drive type).
- In DLC mode the pack is on the right: **Add →** and **← Remove** between the two lists, **Name**, **Offer id** and
  **First car id** with **Free**, then **New Pack**, the Xenia folder (changed with **Settings...**), **Trial Pack**,
  **Build DLC Package**, **Remove Pack**, **Build for Xbox 360...** and **Add To Package...**.

### Porting a car into Forza Motorsport 3

**Tools ▾ > Import car from another Forza, into: FM3** opens the FM3 port window. It takes cars of Forza Motorsport 4,
Forza Motorsport 2, Forza Horizon and Forza Horizon 2. For an FM2 car the FM4 folder must be set in Tools > Settings
too (it is read, not written); Forza Horizon cars go straight to FM3 since 0.0.10.

1. Choose the **Source game**, check the **Forza Motorsport 3** folder and press **Load Cars**. Write to the `_DEV`
   copy of the game: the window starts on it when there is one.
2. Pick a car and an **FM3 template car**. Choose the **Make** (or **+** for a make FM3 lacks), the **Engine
   sound** (the car's own or an FM3 car's), and brakes for a car that has none: pistons, caliper angle, **disc**
   and **calipers** colour work as in the FM4 window (see [Setting up](#setting-up), point 5). **Colours** gives the car
   the whole colour list of an FM3 car.
3. **Trial Run** writes the car into a temporary folder: **Open Trial Folder** shows it. Read the **Review** tab.
4. **Install In FM3...** copies the files into the FM3 folder, with a backup. **Uninstall...** takes a ported car
   out again (never one of FM3's own).

**Porting the same car again** into the FM3 folder **updates** it: the confirm box says so. The new port is
checked first (if it fails, nothing in FM3 changes), then the earlier port is uninstalled (with a backup)
and the new one takes its car id. Only a car this window ported is updated: when FM3 itself, or one of its
DLC packs, has a car of that name, the port goes beside it as `<name>_FM2` or `<name>_FH`, as before.

A template car picked automatically is always a car of the game itself, never a car you ported earlier.

A wheel ported from FM4 or Forza Horizon keeps its rim morph, so a rim size upgrade makes it larger in FM3 too (new in
0.0.8). The names of a ported car use string keys that no DLC pack installed in Xenia uses (new in 0.0.8: a pack's
name could show on the ported car).

### Porting a car into Forza Motorsport 2

**Tools ▾ > Import car from another Forza, into: FM2** opens the FM2 port window. It takes cars of
Forza Motorsport 4, Forza Motorsport 3, Forza Horizon and Forza Horizon 2 (with **Include the game's DLC**, the DLC
installed in Xenia too).

1. Choose the **Source game**, check the **Forza Motorsport 2** folder and press **Load Cars**. The list shows the cars
   FM2 does not have. Write to the `_DEV` copy of the game: the window starts on it when there is one.
2. Pick a car and an **FM2 template car**. The new car starts as a copy of the template, then the model, wheel,
   textures, livery masks, database rows and engine sound are all replaced with the source car's. Nothing of the
   template stays.
3. Press **Trial Run**. Nothing is written. The **Report** tab lists every part with its vertices.
4. **Variants** tab. FM2 holds at most 65,536 vertices in each of a car's two buffers (opaque and see-through). The
   two counters at the top turn red when a buffer is over. Every upgrade variant (body kits, race bumpers, wings)
   starts ticked: untick the ones you want to leave out until both counters are green. The stock parts always go.
5. **Materials** tab. It lists the source materials no FM2 car uses (they may draw black in game), with the parts
   that use them. For each one, choose an FM2 material in the last column, or leave it as it is. The tool chooses
   nothing for you. A see-through material (glass, window, detail_glass_...) moves its parts into the see-through
   buffer, and the counters change at once. The choices are kept for that car and used by the next trial and the
   install.
6. **Install In FM2...** is on once the trial has been run with the template chosen and both counters are green.
   It asks you to confirm, asks about Xenia if it is open, then runs four steps: the copy, the model, the database
   (FM2's own PI and ratings; written only if the integrity check passes) and the engine sound (FSB banks built from
   the source game's sounds). The report says how far each step went. The database is backed up in
   `bak\fm2port_<time>` first.

More in the FM2 window:

- **Make** and **+**: the make the car goes under, or a new make for FM2.
- **Engine sound**: "the source's" (the source car's sound, built into FM2 banks) or the whole sound of an FM2 car.
- **Also in arcade mode (FM2: always)** is always ticked: a car added to FM2 is always in its Arcade list.
- **Review** tab: what the port cannot do, does by itself or adds to FM2, from a dry run of the database step.
- **Upgrades** tab: the engine swaps to port or leave out, an FM2 engine to add, and a drive conversion.
- **Port again**: tick **Also show cars already in target**, pick a car you ported before and run the trial. It is
  ported over itself with the template, variants, materials and sound chosen the first time.
- **Uninstall...** takes a ported car out of the FM2 folder, with the make, part makers and cylinders the port added.
- **Also add it to my career garage (Xenia profile)** (0.0.9, ticked by default, remembered): after a successful
  Install the car is put straight into the FM2 career garage of your Xenia profile, so you own it without buying
  it. The first line of the report says `GARAGE: car N added ... (slot, backup)`, or that it was already there, or
  why it was not added; it never stops the install. It uses the [Savegame Editor](#savegame-editor-tools--savegame-editor)'s
  profile. It is not in **Create DLC package**: a DLC car is never put in the garage this way.
- **Digital gauge (Bertone)**: an FM2 car or a traffic car can get the Bertone Mantide's digital screen and dash
  behind the steering wheel (`Service\DigitalGauge`, not in the zip).

**A DLC package for FM2** (**Tools ▾ > Create DLC package for: FM2**) uses the same window, with the pack on the right.

1. Trial-run a car as above, then press **Add →** (or double-click the car): it goes into the pack with the choices of
   its trial. Add needs the trial, so it is off until the trial has run.
2. Set **Name**, **Offer id** and **First car id** (**Free** puts the first free one).
3. **Trial Pack** ports every pack car into a temporary copy of the FM2 files. The FM2 folder is only read.
4. **Build DLC Package** writes the pack into Xenia's FM2 content folder. **Build for Xbox 360...** writes it as a
   package file. **Add To Package...** adds the cars to a package that is already in Xenia.

Since 0.0.8 an FM2 pack keeps its engine sound banks (`.fsb`) as loose files next to the layer zip, as the official
FM2 packs do: with the banks inside the zip the pack cars had no sound. Adding a car to a pack built with 0.0.7 moves
its banks out. Every pack car is also listed in Arcade.

A car bought in a saved game before a port was installed over it can crash: sell it and buy a new one.

### Porting a car into Forza Horizon 1 or 2

**Tools ▾ > Import car from another Forza, into: FH1** or **FH2** (new in 0.0.10) takes cars of the other four games and
writes the car into the game's files. **Create DLC package for: FH1** or **FH2** puts the cars in a package instead and leaves the
game's files alone: it is the recommended way. Not seen in game yet.

1. Choose the source game's folder and the target folder and press **Load Cars** (F5). Use a copy of the game whose folder name
   ends in `_DEV`: a folder ending in `_Extracted` is taken for the clean game and is never written.
2. Pick a car and, if you want, a **template car** for what the car lacks; else the port takes the nearest one.
3. **Trial Run** (Ctrl+T) writes into a temporary folder only; **Open Trial Folder** (Ctrl+O) shows it.
4. **Install** (Ctrl+I), with Xenia closed. Every file it replaces is backed up. **Uninstall...** (Ctrl+U) takes a ported car out.

The window is the FM4 one, with the games' own rules:

- **Digital gauge** gives a dash to a car that has none; it is off for a car with its own.
- **Brakes**, disc and calipers work for the cars without brakes of their own (FM2 and traffic cars).
- **Engine sound**: only an engine with the same number of cylinders; else the car keeps its own and the report says so.
- **Upgrades**: engine swaps can be taken out or added. FH has no drivetrain conversions in its shop, so **Drive type** is off.
- A make the game lacks is created with the car.
- **Night colour** (**Night** in the package window): the light of the gauges at night. *as the interior* keeps the interior's own colours;
  *choose a colour...* opens the colour dialog; an FH car of the list gives its own colour.
- A car without a list picture (the traffic cars) gets one drawn from its model, in FM4 and FM3 too.
- A Motorsport car the game already has goes in beside it (`<name>_FM4`, `_FM3`, `_FM2`). Between FH1 and FH2 the car is copied under its
  own name, so one the target has cannot be added.
- The gauge lights (`interior_emissive_LOD0.xds`) are made by the port: without the night colour the game's own cars have.

**DLC mode**: **Add →** the cars, **Trial Pack**, then **Build DLC Package** with Xenia closed (or **Build for Xbox 360...**). A pack built
again keeps its cars' ids. Packages that Forza Studio did not make are never replaced.

The ports were checked in game without the games' title updates: a title update has a database of its own, which the program
does not change, so the new car is not in it. Review by hand the materials of the lamps and of the lit parts of the interior.

## 12. Music

When you open a game folder, ForzaStudio EVO plays that game's music in the status bar:

- the FM soundtracks and playlists;
- the Forza Horizon radio stations.

The controls:

- ⏮ ⏸ ⏭ and a volume slider;
- the **♪** menu, to choose a playlist or station, turn on **Shuffle**, choose whether music
  starts when a game folder opens, or **Stop**.

**♪ > Add song (FM4)...** puts your own song into FM4: in a race, in the menu music, or both. The audio is
converted with `xma2encode` from the Xbox 360 SDK, which is Microsoft's and **not included**: copy it to
`xma2encode\` next to the exe (the program asks for its path if it is missing). The song is written to
`Media\audio\Music` and to the game's playlist file (the original is kept once as `.orig`).

## 13. Known limitations

**Experimental: not tested in game, or known to be fragile**

- **Haltech / MoTeC displays** (0.0.10): in game OK on the Abarth 500, beside the car's own dash too. Oil, water and battery were
  empty at first; they were corrected and not confirmed yet.
- **Add Boss Kit to the Wheel** (0.0.10): checked on the files, not in game.
- **Rim packs** (0.0.10): in game OK for FM4 and FH1. **FM3** (the maker was missing) and **FM2** (rims shown twice) are corrected, to be
  tried again: open the pack and build it once more. **FH2**: the pack does not show in the shop.
- **Mod packs of FH1 and FH2** (0.0.10): checked on the files of every car, not in game.
- **DLC packages for FH1 and FH2** (0.0.10): checked on the files, not in game.
- **New Part** (0.0.10): in game OK for FM4 (bumper, hood) and FM2; FM3 not tried.
- **Savegame Editor** (0.0.10): FM4 and FM3 OK in game; FM2's level after a race not checked.
- **Digital dash editing** beyond changing a value in place: Duplicate, Delete, Add, and Texts from another
  car's dash (section 10).
- **Model editing**: OBJ import onto a **wheel** zip, a whole model rebuilt from an OBJ work folder, edited
  parts and **Merge Into**. FBX export and import was checked with 3ds Max, Blender and in game; glTF with
  ZModeler 2 (glTF filter) and in game. Textures in an FBX were not checked in 3ds Max.
- **A new country** added with a new make in a DLC pack: tested on a trial, not in game. Uninstalling a car
  does not remove the country.
- **Add song**: tested in game with stereo 44.1 kHz input; mono or 48 kHz input is not.
- **The FM3 and FM2 port windows** (layout of 0.0.8): Import was used by hand for whole ports in 0.0.9 (FM3 update of
  an earlier port, FM2 install into the garage); building a DLC pack by hand in these two windows is not yet done.
- **Import OBJ into LOD 0 only** for a new part in a file that holds LOD 0 and LODs 1 to 5 together (wheels): the new
  part keeps the template part's LODs 1 to 5.
- **Ports into FM3**: the names of a ported car against the DLC packs installed in Xenia (0.0.8) were checked on the
  files, not in game.
- **Ports into FM2**: a source car whose first sound level is empty ("NA", e.g. the Forza Horizon Audi R8 GT) takes
  the nearest level's sound (0.0.8); checked on the files, not in game.

**Known problems**

- Cars from Forza Motorsport 2 cannot use a car of a DLC pack as donor.
- **Backfire**: one flame direction per car, not per pipe (the game's own rule).
- **Change Car Sound** with a [DLC] donor: the car keeps the sound only while that DLC is installed.
- **Savegame Editor**: **Checks** looks at the databases, not at the files: a car that has its rows but not its files is not reported.
  Xenia profile folders only. A save copied from a real Xbox 360 is a signed package that would
  have to be signed again: not done. A car bought in a save before a port was installed over it can crash: sell it
  and buy it again (or remove it with the Savegame Editor and add it again).
- **Small screens**: the windows scroll on a 720p screen; text and buttons are not scaled down.
- Engine swaps whose sound is on FM4's second disc may crash the race with an I/O error: only the first
  disc's files are known.

**Not available yet**

- **FM2 port window:** the rim size upgrade of a ported wheel does not change its size yet (FM2 has no morph table).
  It has no Open Trial Folder button, because its trial writes no files.
- **Gauges, Driver and Exhaust tabs on FM2 / FM3 cars** (FM4 header data).
- **Parts from a lod0, cockpit or brake file into a main model** (LOD 0 into LODs 1 to 5).
- **Automatic LODs.**
- **Profile saves** are signed and encrypted, so they cannot be edited in the main window: use the
  [Savegame Editor](#savegame-editor-tools--savegame-editor) for Xenia profiles.

## 14. Other tools

All in the **Tools ▾** panel of the top bar.

| Command | What it does |
|---|---|
| **Import car from another Forza, into: FM4 / FM3 / FM2 / FH1 / FH2** | Port a car into that game's files. See [Porting cars](#11-porting-cars-from-forza-horizon-or-forza-motorsport-3-to-fm4). |
| **Create DLC package for: FM4 / FM3 / FM2 / FH1 / FH2** | Port cars into a DLC package for that game. Same section. |
| **Copy Dash From Another Car...** | Copy another car's digital dash into the open car zip (experimental). |
| **Mod packs (list, uninstall) of: FM2 / FM3 / FM4 / FH1 / FH2** | The installed mod packs of that game. See [section 3](#game-and-dlc-cars-mod-packs-fm4). |
| **New Texture from Image...** | A standalone `.xds` from a picture. See [section 7](#7-adding-files-and-new-textures). |
| **Check Model Format...** | Check an FM4 car model file against the format. |
| **Duplicate Car...** | See [section 9](#duplicating-a-car-tools--duplicate-car). |
| **Rim pack (rims in the shop) for: FM2 / FM3 / FM4 / FH1 / FH2** | See [section 9](#rim-packs-cars--rim-pack-for-fm2-fm3-fm4-fh1-fh2). |
| **Body Kit Pack (FM4)...** | See [section 9](#body-kits-cars--body-kit-pack-fm4). |
| **Database SQL...** | One checked SQL statement on the open database. |
| **Car Performance From Game...** | Type the PI and bars the garage shows for a car. |
| **Change Car Sound...** | Give a car another car's engine sound, in FM4, FM3 or FM2 (FM3 / FM2: DLC cars as donors). See [section 9](#change-car-sound-tools--change-car-sound). |
| **Check and Validate DLC...** | Check an FM4, FM3 or FM2 DLC package without changing it. See [section 11](#way-1-dlc-package-for-xenia-recommended). |
| **Validate DLC for Installation...** | Make an FM4 or FM2 pack fit the packs already installed in Xenia (ids, names, thumbnails, offer, strings), then install it. Use it when a pack was built against other installed packs. |
| **Set Generated Thumbnail...** | Replace a car's Xenia thumbnail with a photo you took in the game (FM4, FM3, FM2). See [section 9](#settings-and-thumbnails). |
| **Savegame Editor...** | Credits, driver level, garage, photos and checks of the FM2, FM3, FM4, FH1 and FH2 saves in a Xenia profile. See below. |
| **Settings...** | Folders and options. |
| **Pay Respects** (on the top bar, at the right) | The original Forza Studio 4.6 window, kept as a tribute. |

### Savegame Editor (Tools > Savegame Editor...)

Edits the **career savegame** of Forza Motorsport 2, 3, 4 and Forza Horizon 1, 2 as Xenia keeps it: plain files in
`content\<profile>\<title id>\00000001\ForzaProfile\` (`ForzaProfile` = the profile, `PlayerDatabase` = the garage).
Each game encrypts and signs them with its own keys mixed with the profile's id; the editor reads them, checks the
signature, and writes them back the same way.

**The window**

- **Game**: FM2, FM3, FM4, FH1 or FH2. **Xenia profile**: the profile folders found next to the Xenia folder of
  Tools > Settings > Folders (the folder name is 16 hex digits, e.g. `E0300000446B4F63`); **Folder...** picks one by
  hand.
- **Game folder**: the copy of the game Xenia starts. The list holds the folder of Settings and its neighbour with or
  without `_DEV`; the one without comes first. The program reads its cars, those of the title update and those of the
  packages installed in Xenia. All three choices are remembered.
- **The line under them** says whether the save is fine. Red = a problem, first of all a **car in use that is no longer
  installed**: the game does not start the career. **Repair...** takes out the cars the game no longer has and puts the
  player in the first installed one. To keep such a car, install its package again instead.
- **Reload** (**F5**) reads everything again: use it after installing or removing a package.

**Career**: credits (0 to 999,999,999), **driver level**, experience and the **car in use**. Level and experience go
together: a new level takes its lowest points, new points give their level (FM2 keeps no experience: its career winnings
take that place). **Mark the gift cars...** (FM4, FH1, FH2) also writes the last level whose gift cars were given.
**Save Career** (**Ctrl+S**) writes only what changed.

**Garage**

- Left, the **cars of the game** and where each comes from (Game, Title update, a package). Type in the box to filter by
  id, name or package. Cars you already own are dimmed. **Add to Garage** (**Ins**, or a double-click) adds the selected
  cars as new stock cars: stock parts, stats and colour, no tuning, no history. FM2 has no stock figures for most cars of
  its packages: those are refused.
- Right, the **career garage**: green = the car in use, red = not installed. **Drive This Car** (**Ctrl+D**, or a
  double-click) makes it the car in use. **Move Slot...** (**Ctrl+M**) moves it to an empty slot, or swaps it with the
  car in that slot; its thumbnail and livery files move with it and the car in use follows. **Remove** (**Del**) takes
  the selected cars out with their bought parts; when the car in use goes, another one takes its place. The last car stays.

**Checks**: the signature, the garage database, every car against the installed ones, the car in use, missing thumbnails
and liveries, parts of cars no longer there, level against experience, packages that could not be read.

**All fields**: every value of the profile's first block (statistics, options, assists). Pick one, type the new value,
**Set**, then **Save Fields** (**Ctrl+S**). The program checks that a value fits its type, not that it makes sense to the game.

**Photos**: the photos the game saved in the profile, read only. Thumbnails on the left, the selected photo and what its
metadata says on the right (FM2: track and date; FM4: gamertag). **Export...** / **Export All...** write them as JPEG,
exactly as the game saved them (1280 x 720), named `<game>_<date>_<folder>.jpg`; a double-click opens one
in the Windows viewer, **Open Folder** shows the file in the profile. FM2 keeps them as plain JPEG
(`SavedPhotos\<n>\photo`), FM4 encrypts them (`photo\vs<n>\image@...`, with a plain thumbnail next to it); the
program opens them only when the signature matches. FH1 is read the same way; FM3 and FH2 too, but not tested yet
(`docs/SAVE_PHOTOS.md`).

**Backups**: the copies made before each write, newest first. **Restore...** puts one back (a backup holds only the files
that write was about to change); the present files are backed up first. **Open Folder** opens the backup folder.

**Safety**

- Close the game in Xenia first: the program asks when Xenia is open.
- Every write asks first, copies the files it changes to `<profile>\Backup-Forza-Editor\<game>\<date-time>\`, writes
  a temporary file, reads it back and only then replaces the save. If the game saved in the meantime, nothing is
  written ("reload and try again").
- A slot move changes several files together. If it stops half way, the next time the editor (or any tool that
  shares its journal, `spostamento.pending`) opens the profile it puts every file back.

**From the FM2 port window**: **Also add it to my career garage** puts a car you install into FM2 straight into the
garage (see [Porting a car into Forza Motorsport 2](#porting-a-car-into-forza-motorsport-2)).

## 15. Files ForzaStudio EVO writes

ForzaStudio EVO writes only these files:

| Where | What |
|---|---|
| `ForzaStudio.ini` (next to the exe) | All the settings: folders, language, music, viewer, port rules, generic upgrades, backup switch |
| `bak\` (next to the exe) | A copy of every file before it is overwritten (can be switched off) |
| `Shaders.cache`, `errors.log`, `perf.log` (next to the exe) | The compiled shaders of the 3D views; problems; timings (`Perf.Log = 0` in `[App]` turns the last off) |
| `%TEMP%\ForzaStudio\` | Work folders of the port, of opened DLC packages and of previews; cleaned up by the program, safe to delete |
| The files you save | In the game folder you opened |
| `Xenia\content\...` | DLC packages you build |
| `Xenia\content\<profile>\<title id>\00000001\ForzaProfile\` | The career savegame, with the Savegame Editor or the FM2 port's garage box; backups in `<profile>\Backup-Forza-Editor\` |

## 16. Credits and license

- ForzaStudio EVO is maintained by **FMdangaina**.
- It is derived from **Forza Studio 4.6** by Mike Davis, with an earlier edit by **JYSB59**.
- The DLC package format was worked out with help from **Aiden-Piercee (https://github.com/Aiden-Piercee)** and
  **XTD (@xtd_ac)** on Discord.
- The engine power calculation (the torque a power needs at its rpm, as a scalar of the peak
  torque; Generate curve in the engine dialog) follows the notes of **BlackBirdOsaka** on
  Discord.
- The DLC toolchain **fm4dlc** by **Aiden-Piercee** (https://github.com/Aiden-Piercee) was the reference for the
  package contents and for checking the carbin files.
- The FM4 car and part tools by **soulbrix** were studied for ideas. No code was taken from them.
- **Be.HexEditor** (Bernhard Elbl, MIT) is the hex view of the classic window.
- Music is played with **vgmstream** (https://github.com/vgmstream/vgmstream, ISC-style license,
  see `vgmstream\COPYING`).
- `texconv.exe` is from Microsoft **DirectXTex** (MIT). `xds.dll` comes from Forza Studio 4.6.

ForzaStudio EVO is free software under the **GNU General Public License v3.0**. Forza Studio 4.6 code
is MIT-licensed; see `THIRD-PARTY-NOTICES.md`.

Forza is a trademark of Microsoft. ForzaStudio EVO is not affiliated with Microsoft, Turn 10 Studios or
Playground Games. No game data is included: use it only with games you own.
