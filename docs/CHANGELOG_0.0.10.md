# 0.0.10 in detail (work in progress)

What the commits of 28 and 29 December 2026 brought: what each thing does, how it works, where it is in the code, what was
seen in game and what was not. The last stable version is **0.0.9**; 0.0.10 has no release yet. How to use each function is in
[MANUAL.md](MANUAL.md); the points still to check are in [UNTESTED.md](../UNTESTED.md) (the E numbers).

| Function | Games | Commit | In game |
|---|---|---|---|
| Savegame Editor, complete (E81) | all five | `39eb2dc` | OK in FM4 and FM3. To check: FM2's level after a race |
| Body Kit Pack (E82) | FM4 | `32a2aff` | OK |
| The donor's interior texture (E83) | FM4 | `c5bc4f0` | OK |
| Displays in the cockpit (E84, E86 - E88) | FM4 | `c5bc4f0` | OK on the Abarth 500. To check: oil, water, battery |
| Seats and steering wheels (E85) | FM4 | `c5bc4f0` | OK |
| Boss kit for the steering wheel (E89) | FM4 | `a0d2d9d` | To check |
| Rim packs corrected (E74) | FM3, FM2 | `ebc38d5` | To check. FH2: the pack does not show, cause unknown |
| Mod packs (E90) | FH1, FH2 | `37e1029` | To check |
| Boss kit, seats, steering wheels, displays (E91, E92) | FM3, FH1, FH2 | `4b811c7` | To check |
| New Part (E93) | FH1, FH2 | `4b811c7` | To check |
| Body Kit Pack (E94) | FM3, FH1, FH2 | `4b811c7` | To check |
| Save of an FM2 car with its database open | FM2 | `0ccc17f` | Checked on the files |

## Savegame Editor (`39eb2dc`)

- **Tabs**: Career (credits, driver level, experience, car in use, gift cars), Garage, Checks, All fields, Photos, Backups.
- **Garage**: adds cars of the game, of the title update and of the packages installed in Xenia; moves, removes, chooses the car
  in use.
- **Repair** takes out the cars that are no longer installed and gives the player an installed one. An FM3 career whose car in
  use came from a removed package did not start; it starts after Repair.
- **Photos** of the profile, shown and exported as JPEG ([SAVE_PHOTOS.md](SAVE_PHOTOS.md)): checked on real photos of FM2 and FM4.
- **Fixed**: Forza Horizon 1 profiles did not open, the signature key was wrong.
- **Files**: `SaveCareer.cs` (fields), `SaveCatalog.cs` (which cars exist), `SavePhotos.cs`, `SaveGameForm.cs` (window),
  `SaveGame.cs` (encryption and signature).
- **Limit**: Checks reads the databases, not the files. A car with its rows but without its files is not reported.

## Body Kit Pack, FM4 (`32a2aff`)

- **What it does**: body kits of your own in Conversion > Body Kit. An empty kit starts from the car's own parts; a part can come
  from an OBJ, FBX or glTF file.
- **The package**: one car, one or more kits, with the car's files, its database rows and its own offer, at priority 999. The game's
  files are not written. The installed title update's database is the one used.
- **Colours and pictures** go into free places of the car's own textures (`KitAtlas.cs`), so they are seen near and far; the blocks
  that are not used stay the game's.
- **Light**: the baked light of the new parts is computed on the car with the kit on (`LightSeen`, `KeepOnly` in
  `CarbinModelLighting.cs`).
- **Rear wing**: a wing bought in the shop takes the place of the kit's (`WingRows`).
- **Opening a pack again** keeps the parts that no kit names (`Project.Loose`).
- **Files**: `BodyKitPack.cs` (engine), `BodyKitPackForm.cs`, `KitModelForm.cs`, `KitAtlas.cs`, `ArchiveEditorForm.BodyKitPack.cs`;
  `PartPreviewControl.cs` shows two models together.
- **Limit**: the game shows one package per car. Saving a mod pack for a car with a kit pack gives a warning.

## Interiors of FM4 cars (`c5bc4f0`)

### Displays

- **What it does**: PART > Add Haltech / MoTeC Display. 21 pages, all drawn by us: 12 Haltech, 6 MoTeC, Race LCD, TFT Orange, KFC.
- **The part**: `interiorhaltech` in the cockpit, placed from the steering wheel. It moves, turns and scales like any part, and
  stays where it was put when the page is changed.
- **The page** is the car's digital dash. The game has one page per car, so the window asks what to do with the car's own: keep
  it, switch it off, or, on the Abarth 500 only, show both side by side (`HaltechDash.Own.cs`).
- **The rows**: the display comes with weight reduction 2 and 3. `HaltechRows.cs` writes a parts text and has those two levels
  call it; Save puts the rows in the car's mod pack.
- **Fixed on the way**: values that do not come from the game (oil, water, battery) and the stepped gear were empty in game. They
  now carry the text tag `NLOC`. The gear is confirmed, the others are to check.
- **Files**: `HaltechScreen.cs` (shapes), `HaltechDash*.cs` (pages), `HaltechSkin.cs` (colours), `HaltechDashForm.cs` (window),
  `tools/HaltechDash` (the tool the first page comes from).

### Seats and steering wheels

- **What it does**: PART > Seats / Steering Wheel. A table of piece by weight reduction 1, 2 and 3; every cell can have another
  car's piece or a model of yours. One Apply, one step for Ctrl+Z.
- **How it works**: the pieces are new parts (`seatLa`, `seatRa`, `steering_wheela`...) in the cockpit and in the main model. The
  weight rows call them and hide the car's own at those levels.
- **Textures**: the pieces share the car's interior texture, which grows to 1024 x 1024 when needed.
- **Wheel Back On Its Axis** puts a wheel on the point the game turns it around.
- **Files**: `CabinParts.cs` (engine), `CabinPartsForm.cs` (window), `ArchiveEditorForm.CabinParts.cs`.

### The donor's interior texture

- Copy Part From Another Car > **Bring the donor's interior texture**: a copied seat or wheel used to show this car's cloth. Its
  piece of the donor's texture is now copied into free room of this car's, and its UVs follow (`InteriorAtlas.cs`).

## Boss kit, FM4 (`a0d2d9d`)

- **What it does**: PART > Add Boss Kit to the Wheel. An aftermarket wheel is flat and can hang in front of the steering column;
  this fills the gap with a hub.
- **How it works** (`BossKit.cs`): the gap is measured along the steering axis, from the deepest place where the wheel goes all
  around it to the nearest interior face behind. A turned hub of that length, our own shape, is merged into the wheel, so it is
  meant to turn with it. Its colour is a dark grey the texture already has.
- **Checked**: 313 of 313 FM4 cars, no other part changed; undo, redo and save in the editor.

## Rim packs (`ebc38d5`)

- **FM3, maker missing** (probable cause): the pack's string table had the same priority, 999, as the names pack the editor builds,
  which does not have the new maker. The rim pack now goes above it (`DlcPackage.InstalledNamesPriority`).
- **FM2, rims twice**: the ids were free in the game folder but used by ported cars in its `_DEV` copy, and FM2 only adds rows.
  Both copies are looked at now (`RimPack.TwinIds`).
- **What to do**: open the pack and build it again. Some rims get a new number, so mount them again on the cars that had them.

## Mod packs for FH1 and FH2 (`37e1029`)

- **What it does**: Save of a Horizon car can write a package of its own in Xenia. The game's files and the official packs are not
  written. Tools > Mod packs lists and uninstalls them.
- **The package**: `<offer>.puboffer`, `DLCZips\<offer>_pri_999.zip`, `media/db/patch/<offer>000_merge.slt`, as the official FH1
  packs. Offers from 9001, shared with the rim packs.
- **The database**: the title updates of FH1 and FH2 have a `gamedb.slt` of their own, which the game reads instead of the
  folder's. The car's rows start from that one (`TitleUpdate.cs`).
- **The rows**: career, event and reward rows go in only when they were changed, because no official FH1 pack has those tables
  (`ModCarDb.OnlyChanged`).
- **Limits**: the mod pack of a car of an official pack needs that pack installed.
- **Checked**: the rows of every car of both games, 48 whole packages read back the same; FM3, FM4 and Body Kit Pack give the same
  bytes as before.

## Interiors, New Part and body kits for FM3, FH1 and FH2 (`4b811c7`)

- **How**: the FM4 tools work on the model in FM4's form; `GameForm.cs` puts only the changed parts back into the car's own file. FM4 cars
  give the same files as before. The car must be opened with Open Car Model from the game's database: its rows travel in the mod pack.
- **Displays**: Horizon keeps the dash in the car as FM4 does. FM3 gets a dash of its own (`List_DigitalGauges`, `Data_Car.GaugeID`), its files
  loose in the mod pack as in FM3's official packs.
- **Horizon's `stripped_*` models** follow every change of a model, also Move Part, Copy Part and Import OBJ.
- **Body kits**: a button per game in Tools. The rows are the same in the four games. FM3 gets no cockpit camera row.
- **Fixed**: the editor did not read its own FM3 packs (`<4 hex>_pri_999.zip`) when it looked for free Ids.
- **Limits**: 15 FH1 and 14 FH2 cars have no `steering_wheel` in the cockpit, so no display. "Keep the car's own dash and add this display" is FM4 only.
- **Checks**: offline, see [INTERIORS_OTHER_GAMES.md](INTERIORS_OTHER_GAMES.md). Nothing seen in game yet.

## Save of an FM2 car (`0ccc17f`)

- With the car's database open, Save stopped with "Cannot serialize the database" when no change could go into an FM2 merge
  (FM2 only adds rows, so a new price stays out). The car's files are now saved, and the report says which rows stay out.

## Version and documents

- `900bd5a`: version 0.0.10, "NEW IN 0.0.10" in INSTRUCTIONS, manual, README, ROADMAP.
- `9ef0bbc`, `d3e7864`: 0.0.10 marked as work in progress; goal 22, the FM4 novelties for the other games.
- `ad37027`: the user's in-game answers.
- `15ce7c2`: documents of the Horizon mod packs.

## Next

- In game checks of E91 - E94 (FM3, FH1, FH2).
- New parts and body kits are to be looked at in every game; FM2 is on hold until there is more information.
- The release comes when FM3 and the two Horizons have the novelties too.
