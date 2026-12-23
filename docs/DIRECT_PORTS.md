# Direct ports (no FM4 in between)

User rule 2026-12-10: no port goes through FM4 any more. First the routes that exist become direct, then FH1 / FH2 as
targets. Design: one READER per game puts the car in a neutral form, one WRITER per game writes its own layout from it
(5 readers + 5 writers instead of a converter per pair).

## Where FM4 is the pivot today (inventory 2026-12-10)

| Route | Through FM4 |
|---|---|
| FH1 / FH2 / FM2 -> FM3 | everything: `CarPortViaFm4` runs a full FM4 port into a stage folder, then `CarPortToFm3` reads it as an FM4 game |
| any -> FM2 | the models: `PartSource.ForMotorsport2` -> `CarbinModel` in FM4 form -> `Fm2CarbinModelEdit.FromMotorsport4`; FM4 / FH textures via `Fm3Textures.FromMotorsport4`. Database (`CarDataToFm2`) and sound (`Fm2SoundPort`) already read the source |
| FM2 -> FM4 | `Fm2Source.Stage` lays the FM2 model on an FM4 donor |
| Copy Part | `PartSource` FM4 pivot for every game |

## Phases

1. Models: neutral vertex, readers, writers (FM3, FM2), then headers / sections, wheels, brakes.
2. Textures (PWL gamma per game) and dash.
3. FM3 port without `CarPortViaFm4`: source database read directly, FM3 donor.
4. FM2 -> FM4 and Copy Part on reader -> writer.
5. FH writer (FH1 first).

## Phase 1 state

`ForzaStudio/CarbinNeutral.cs`:

- `NeutralVertex`: position (car space, m), UV sets (absolute), normal and frame Z axis, the 4 baked light values,
  damage move (m) plus the stored word and its family, FM3 / FM2 normal change.
- `CarbinModel.ReadNeutral(section, lod0)`: FM4 (32 bytes), FH as read (28 bytes, S8 light, FH words), FM3 own layout
  (40 bytes). Car parts only so far.
- `CarbinModel.WriteMotorsport3Vertices(section, vertices)`: FM3 40-byte car part vertices. Damage: FM2 / FM3 / FM4
  word copied, FH word converted from its move (`DamageWords.MotorsportWord`), none = 000003FF.

Checks (harnesses in `E:\DEV\fm4dev\DirectPorts\neutral`, Supra RZ '98 of each game):

| Check | Result |
|---|---|
| `neutralchk` FM3 file vs the same after `ConvertMotorsport3ToMotorsport4` | identical meaning (positions, UV, normals, light, moves) |
| `neutralchk` FH1 file vs the same after `ConvertHorizonToMotorsport4` | identical except moves: 2-7 % of vertices up to 12.6 mm = the FM word's limit on near-horizontal moves (y from the square root); an FH -> FH route will not have it |
| `neutralchk` FM4 file vs the same after `ConvertMotorsport4ToMotorsport3` | identical except UVs on tiled maps (141.10 vs 141.13) = FM3's half floats |
| `fm3write` FM4 Supra: neutral -> FM3 vs `ConvertMotorsport4ToMotorsport3` | 230 / 230 buffers, 0 / 351 181 vertices differ: same bytes |
| `fm3write` FH1 Supra: FH read neutral -> FM3 vs the chain FH -> FM4 -> FM3 | 230 / 230 buffers, 0 / 349 456 vertices differ: same bytes |

`ForzaStudio/CarbinModelHorizonToMotorsport3.cs`: `CarbinModel.ConvertHorizonToMotorsport3()` = an FH car file (main / lod0 /
cockpit) in FM3 layout straight from the FH file: header via `Motorsport3Head` (shared with the FM4 -> FM3 converter,
which now calls it with FM4's offsets), sections, subsections, vertices via the neutral form.

| Check (`fm3file`, MD5 of the whole written file) | Result |
|---|---|
| FM4 Supra, old FM4 -> FM3 converter before vs after the `Motorsport3Head` change | 11 / 11 files identical |
| FH1 Supra: direct vs chain FH -> FM4 -> FM3 | main, lod0, cockpit identical |
| FH2 Supra: direct vs chain | main, lod0, cockpit identical |

Wheels and brakes (same day): `WriteMotorsport3Vertices(section, vertices, stride, positions, morphMove)` writes all three FM3
vertex kinds (40 / 16 / 44 bytes); the old FM4-only `Motorsport3Buffer` is gone, so `ConvertMotorsport4ToMotorsport3` and
`ConvertHorizonToMotorsport3` share `WriteMotorsport3` + `ConvertSectionToMotorsport3` (FH only adds
`HorizonSectionToMotorsport3`, its own words in FM3 values).

| Check (`fm3file`) | Result |
|---|---|
| FM4 Supra (11 files incl. brakes) + 6 random FM4 wheels, before vs after | all identical |
| FH1 / FH2 Supra direct vs old chain, 11 files each | all identical |
| 6 random FH1 + 6 random FH2 wheels direct vs old chain | all identical |
| 10 random FH1 + 10 random FH2 cars (user: "10 auto a caso"), every .carbin | 213 / 213 identical |

Not yet: FM2 as source, the FM2
writer, wiring into the ports (nothing in the app uses the neutral form yet).

## Phase 3 design: FH -> FM3 without CarPortViaFm4 (Plan agent, 2026-12-11, code reading only)

The chain puts FM4 data into the FM3 car in more places than the models, so the direct port cannot be byte-identical to
the chain: the target is "identical except a known list of fields".

FM4 data reaching the FM3 car today (step 1 = `CarPort` into the stage):
- carattribs.xml skeleton = FM4 donor's (`ConvertCarAttributes(source, CarAttribsTemplate(donor))`, CarPort.Zips.cs);
- `MoveSectionsToLod0` follows the FM4 donor's `_lod0` section list; traffic close-up header from the FM4 donor;
- `GenericBrake` + `rotor0.xds` from FM4 data when FH brakes fail; collision fallback = FM4 donor spheres;
- every stage carbin goes through `ForzaZip` -> `CarbinModel.ForGame` (`SplitLongSubSections`, `FixTransparentPartFlags`,
  `FixDrawListPasses`: FM4 rules) BEFORE the FM3 conversion (verified CarbinModel.Names.cs ForGame: it skips FH / FM3
  models, so only the chain's FM4-form stage gets them);
- database: engines / drivetrains / aero / wheel rows FM4 already has keep FM4's values (CarPort.Database.cs
  "FM4's own, kept", `CopyReferences`); `StockTires` = FM4 Enzo rows; `ComputePerformance` (Fm4Perf, FM4 PI.xml)
  gives the ClassID that `CarPortToFm3.TuneForMotorsport3` uses for the FM4 class ratios;
- sound: FM4 donor engine tuning / `_CMT` when FH's is incomplete; harmonic tunings FM4 already has are not imported.

Design: `Fm3Source` abstraction in `CarPortToFm3` (`Fm4Fm3Source` = today's code moved unchanged, `HorizonFm3Source` new):
database, media lookup, strings, audio zips, model / texture / dash / carattribs to FM3, suspension class. Every donor role
moves to the FM3 donor. Steps (each with a check):

| # | Step | Check |
|---|---|---|
| S0 | diff harness chain vs direct (rows per column, MD5 per zip entry, .str, _ET/_CMT) + FM4 regression set | - |
| S1 | refactor to `Fm3Source`, FM4 only | FM4 -> FM3 byte-identical |
| S2 | FH database read directly | row diff, expected differences listed |
| S3 | strings, make, thumbnail | identical |
| S4 | car zip (models direct, carattribs from FM3 donor, lod0 list, collision, masks, driver points) | per-entry MD5 |
| S5 | dash | identical to chain |
| S6 | sound (fallbacks to FM3 donor) | identical where FH is complete |
| S7 | wheels / brakes (direct converter done), generic brakes from FM3 Media\Brakes | MD5 |
| S8 | switch FH in the FM3 window and pack builder; FM2 stays on the chain for now | in game |

Open decisions (user): ClassID for the FM3 handling ratios without FM4's PI; `SplitLongSubSections` etc. on FM3 models
(FM3's own index limit unknown); `MoveSectionsToLod0` reference (FM3 donor's list or a fixed list).

User decisions 2026-12-11:
- FM3 handling class = FM3's own (Fm3Perf PI class), ratio tables refitted per FM3 class on the cars FM3 and FM4 share
  (one-off fit; no Fm4Perf / FM4 PI.xml at port time).
- FM4's three model fixes (`SplitLongSubSections`, `FixTransparentPartFlags`, `FixDrawListPasses`) stay applied to the FM3
  models as today ("come oggi").
- Cockpit sections moved to `_lod0`: the FM3 donor's `_lod0` list.

## Phase 3 state (2026-12-11)

S0 done: `E:\DEV\fm4dev\DirectPorts\fm3port` `fm3run` (modes fm4, fh1/fh2 = old chain, fh1d/fh2d = direct) + `fm3diff`
(per zip entry MD5, database rows per table, other files; zip header times ignored). Same car twice = IDENTICAL.

S1 step: `CarPortToFm3` takes an FH folder as source (`sourceGame`), models via `ToMotorsport3` (FM4 or FH converter),
`_FH` rename as the chain, FH-only zip entries left out. FM4 -> FM3 regression: 10 random FM4 cars IDENTICAL (base_fm4 vs
new_fm4). The app still sends FH cars through `CarPortViaFm4`.

First direct run, 11 FH1 cars (Supra + 10 random), all port; differences vs the chain (diff_fh1_all.txt):

| Kind | Cars | Cause |
|---|---|---|
| carattribs.xml | 11 | chain = FM4 donor skeleton + FH values; direct = FH file as it is |
| cockpit / lod0 split | 10 | chain `MoveSectionsToLod0` with the FM4 donor's list; direct: none yet |
| sound (_CMT, _ET, banks) | 10 | chain's FM4 step (FM4 donor ET when FH's is incomplete, FM4 banks) |
| dash .fbf / .bgf | 5 | chain `ConvertAnarkLayout` + `FixDashFonts` before `Fm3Dash` |
| textures, brakes, masks, close-ups | 4 (traffic Beetle, Taurus; Corrado, Sagaris) | brake atlas, generic brakes, close-up rebuild |
| main model | 3 | `ForGame` fixes / dummy LOD removal |
| database | 4 | handling class (FH ClassID vs Fm4Perf), traffic `FillCarInfo` / `SteeringWheelPosition`, tire widths |
| collision maxdata | 1 (M6) | `ReplacePlaceholderCollision` |
| last_*.xml name | 1 | `RenamedCopy` |

Database and strings otherwise identical (Supra: database, strings, thumbnail, main model all identical).

Step 1 (models) done 2026-12-11, uncommitted. `CarPortToFm3.PrepareHorizonModels` works on the FH models before their FM3
conversion (the editing code reads FH, not FM3): FH LOD dummies out (`CarPort.RemoveHorizonLodDummies`), long-mesh split
(`SplitLongSubSections(out renamed, horizonToo: true)`), cockpit -> `_lod0` move with the FM3 donor's `_lod0` list
(`CarPort.Lod0Moves`, headlights always). `HorizonCarSteps` after the zip is filled: livery masks from the FH main model
(`CarPort.LiveryMasks` static) and placeholder collision (`CarPort.ReplacePlaceholderCollision` static, FM3 donor
maxdata.xml as the fallback, sizes from the FM3 rows). CarPort keeps the same behaviour through thin wrappers.
FM3 survey (fm3port\fm3lights): headlights in `_lod0` on 275 of 311 FM3 cars, in the cockpit on none (31 have no
headlight part): the "headlights always" rule holds for FM3 too.

Checks (fm3port): chain re-run vs base_fh1 = only report.txt (temp folder names, timings): the refactor changes nothing
on FH -> FM4. FM4 -> FM3 10 cars: only report.txt timings. Direct vs chain, 11 FH1 cars: cockpit / `_lod0` now IDENTICAL on
the 9 normal cars, M6 maxdata.xml IDENTICAL (32 spheres from physicsdefinition.bin). Model differences left: traffic
Beetle and Taurus (step 6) and the Miura wheel: the chain took FM4's OWN Miura wheel ("an FM4 wheel, kept"), the direct
port converts FH's (expected: FM4 data no longer leaks in).

Step 2 (carattribs.xml) 2026-12-11: `CarPortToFm3.HorizonCarAttributes` = `CarPort.ConvertCarAttributes` on the FM3 donor's
file (FM3's standard damage is exactly FM4's constants: 131 of 300 FM3 cars, survey E:\DEV\fm4dev\DirectPorts\fm3attribs),
then `Motorsport3AttributeShape`: gauges Speed / Tach / Fuel / Boost only (FH's other 11 kinds out), no `Version` on
DamageScrape, `<General OpenCockpit="x"/>` only (the car's own value; no backfire attributes, FM3 has no flames). A donor
file that is not FM3's full layout (root Version 15 with `<Gauges>` and `<DriverHandsOffset>`, no `<UseDamageValues/>`;
226 of 311) is replaced as the base by the first full FM3 file by name (Sagaris v4, Lancer v12-14 in the 11-car set).
Open (in game): FH1 SteeringWheelAngleOverride is mostly 0.1-0.3, FM3's 0 on 245/300 cars. Not done: the FM4 -> FM3 path
still copies FM4's file as is (11 extra gauges).

Step 3 (dash) 2026-12-11: `PortDash` for an FH source runs `CarPort.ConvertAnarkLayout` and `DashFonts.Fix` (FH names ->
family) before `Fm3Dash`. .bgf = chain on all; 3 .fbf differ and are BETTER than the chain: the chain kept FH image paths
(`GAME:\MEDIA\CARS\<car>\DIGITALGAUGE\...`) that FM3 cannot load, the direct port converts them into UI textures.

Step 4 (sound) 2026-12-11 (survey E:\DEV\fm4dev\DirectPorts\fm3sound): the direct port took FM3's own files for an FH car
FM3 also has (same MediaName = "in FM3"): FM3's CMT instead of FH's, no ET for FH swap engines (silent). Now an FH source
always converts (`convert = !inFm3 || IsHorizonSource`): its own CMT, an ET for every engine FM3 lacks, the FM3 donor's
stock engine ET when FH has none (`DonorEngineTuning`, never FM4's), no car-named ET for FH, NA.fsb skipped in
`EnsureBank` (NA.xml is native in FM3: 129 of 490 ETs), logs name the source game. Check: sound = chain on 10 of 11 cars;
Taurus now FH's own ET + NA / Traffic HTs where the chain had FM4's ET and 3 FM4 HTs (expected).

Step 5 (handling class) 2026-12-11 (fit E:\DEV\fm4dev\DirectPorts\fm3class): FH springs / dampers / bars equal FM4's on 100 %
of shared cars, so the FM4 -> FM3 ratios apply; for an FH source the class is FM3's own (Fm3Perf stores it first; its PI
reads no spring, damper or bar) and the ratios are refitted per FM3 class (`Fm3SpringRatio` ... in CarPortToFm3;
the same fit by FM4 class gives today's constants exactly). R2 = 0.842 (median; 12 race cars 0.842, 11 others 0.973):
user to confirm. FM4 -> FM3 keeps the FM4-class tables. Checks: 11 FH1 cars class F..S; FM4 -> FM3 10 cars unchanged.

## GOAL: direct porting matrix (user, 2026-12-11)

| Source \ Target | FM2 | FM3 | FM4 | FH1 | FH2 |
|---|---|---|---|---|---|
| FM2 | - | TODO | TODO | TODO | TODO |
| FM3 | TODO | - | TODO | TODO | TODO |
| FM4 | TODO | TODO | - | TODO | TODO |
| FH1 | TODO | TODO | TODO | - | COPY |
| FH2 | TODO | TODO | TODO | COPY | - |

TODO = direct conversion to implement; COPY = transfer the original data as is and install; DONE = direct port implemented
AND validated. 20 routes: 18 direct conversions + 2 copy & install (FH1 <-> FH2). A route counts DONE only when it is
direct (no other game's form or data in between) and validated (offline checks + in game).

Step 6 (FH traffic cars) 2026-12-11, in progress. 6a: `CarPort.HorizonTrafficModels` on an in-memory copy of the FH zip
(BuildCarZip `stage`): number plate out, SplitLights, RebuildCloseUpModels (header = the car's own close-up file), then
6c CockpitRig (rig points of the FM3 donor) + DriverHandsFromSteeringWheel; `CarPort.RigShift` reads each header where its
game keeps the rig block (FH +4 + 0x20 per light record, FM3 -0x50, FM4 0); FH wheels: `CarPort.HorizonWheelLod0`
(one-triangle traffic LOD 0 rebuilt). `HorizonTrafficCameras`: CameraOverrides 0 but hood and cockpit eye, CarPartPositions
0-4 and 9 from the rebuilt models (chain's rule). Checks Beetle / Taurus vs chain: main and _lod0 identical (Beetle), rig
pivot / axis / hands = chain values, DB camera rows = chain; cockpit rig points differ only by donor (FM3 vs FM4); the
chain's Taurus wheel was FM4's own (expected difference). Left: 6b generic brakes from FM3 Media\Brakes (same 120 names
as FM4, type 1 FM3 layout; MirrorSection must learn FM3's 16-byte vertex) and BrakeAtlas with FM3's loose
Media\Cars\Shared\rotor0.xds (survey E:\DEV\fm4dev\DirectPorts\fm3brakes).

Step 7 (app switch) 2026-12-11: CarPortFm3Form.RunCar sends FH1 / FH2 cars to CarPortToFm3 (generic brake choice passed
as CarPortToFm3.Brakes); CarPortViaFm4 only for FM2; the window no longer asks for an FM4 folder for FH sources.
Full regression after step 6: 11 FH1 cars direct vs chain, model differences only where expected (Taurus and Miura
wheels = FM4's own wheels in the chain; Beetle cockpit rig points = FM3 donor's); FM4 -> FM3 10 cars unchanged.

## STATUS of the matrix (2026-12-11; ALL 20 routes DONE in game 2026-12-12; traffic routes apart, see TRAFFIC routes)

Legend: DONE = direct + validated in game; DIRECT = direct code, offline checks passed, in-game test pending;
PROTO = prototype outside the app; PARTIAL = route works but some part still goes through FM4 form/data;
CHAIN = still through FM4; TODO = nothing yet; COPY = copy & install.

| Source \ Target | FM2 | FM3 | FM4 | FH1 | FH2 |
|---|---|---|---|---|---|
| FM2 | - | **DONE** (in game 2026-12-12, toFM3 T1) | **DONE** (in game 2026-12-12, toFM4 T1) | **DONE** (in game 2026-12-12, T2) | **DONE** (in game 2026-12-12, FH2 T1) |
| FM3 | **DONE** (in game 2026-12-12, toFM2 T1) | - | **DONE** (in game 2026-12-12, toFM4 T1) | **DONE** (in game 2026-12-12, T2) | **DONE** (in game 2026-12-12, FH2 T1) |
| FM4 | **DONE** (in game 2026-12-12 on NIS_FairLadyZ_03; first template NIS_FairLadyZPOE_03 = unlock car without StockGarage) | **DONE** (in game 2026-12-12, toFM3 T1) | - | **DONE** (in game 2026-12-12, T2) | **DONE** (in game 2026-12-12, FH2 T1) |
| FH1 | **DONE** (in game 2026-12-12, toFM2 T1) | **DONE** (in game 2026-12-12, toFM3 T1) | **DONE** (in game 2026-12-12, toFM4 T1) | - | **COPY DONE** (in game 2026-12-12, FH2 T1) |
| FH2 | **DONE** (in game 2026-12-12, toFM2 T1) | **DONE** (in game 2026-12-12, toFM3 T1) | **DONE** (in game 2026-12-12, toFM4 T1) | **COPY DONE** (in game 2026-12-12, T2) | - |

FM2 neutral writer in the app 2026-12-11 (prototype E:\DEV\fm4dev\DirectPorts\fm2neutral): CarbinNeutralFm2.cs (FM2 reader /
writer of the neutral vertex, NeutralVertex.Lighting16 = FM2's 16 baked values) and Fm2CarbinModelFromNeutral.cs;
Fm2CarbinModel.FromMotorsport4 now calls FromMotorsport4Neutral (byte-identical on FM4 sources: 50 cars + 11 wheels; FM2 round
trip 785 models exact but -0 halves). Next for the FM2 column: open FM3 / FH sources in their own layout and call the
neutral writer instead of PartSource.ForMotorsport2 (needs FH material map + placeholder rule, header / physics from source).

FM2 column direct 2026-12-11 (E:\DEV\fm4dev\DirectPorts\toFM2): CarPortToFm2.Model / PlanOf read the source model in its own
layout (PartSource.NativeForMotorsport2: FM4 as is; FM3 native incl. 44-byte wheels, ReadNeutral extended, fm3wheelneutral;
FH native, stripped meshes out, CarPort.PortMaterialNames = ConvertModel's name step on its own). Fm2CarbinModel header for
FH / FM3 sources read where each game keeps it (HeaderFromNativeSource, RigShift; hdrchk 75 cars equal to the FM4 form's);
FM3 damage rule = the FM3 -> FM4 conversion's (Motorsport3Deforms). Checks (fm2cmp / fm3fields / fm3wheels, old route vs
direct, same template): FM4 7 cars byte-identical; FH1 5 + FH2 5 cars byte-identical; FM3 6 cars + 5 wheels: structure,
materials, indices, physics, glass, damage, +24 word identical, positions <= 1.9 mm / UV 1 step closer to FM3's own values (the
chain's FM4 re-quantisation gone), baked light recomputed on them. Textures, maxdata, masks, shader settings, database
(CarDataToFm2) and sound (Fm2SoundPort) already read the source. Left: Copy Part into FM2 (PartImport.Motorsport2) still
moves parts in FM4 form (an editor tool, not a port route).

FH1 writer in the app 2026-12-11 (W1-W3 of E:\DEV\fm4dev\DirectPorts\toFH1): ForzaStudio\CarbinModelToHorizon.cs (FM4-form ->
FH1 model, stripped_* generator, buffer IDs); CarbinModel.MarkHorizonLayout (no reflection); CarbinModel.BufferExtra gives a
rebuilt FH buffer FH1's own ID (CRC-32 rule) instead of the old owner-name hash. Checks with the app code
(toFH1\app\fh1write): T1 Supra set 22 / 22 files byte-identical to the prototype's; FM4 -> FH -> FM4 110 / 110 files identical
but tails + damage words (lossy by format); stripped_* all FH1 files identical; buffer IDs 23 764 / 23 764. Running: W4 light
records + W5 physicsdefinition.bin (toFH1\w4w5), W6 database / strings / files for a new car in FH1 / FH2 (toFH1\w6).
Agents running for FM2 as a source: FM2 -> FM4 (fm2tofm4), FM2 -> FM3 (fm2tofm3).

FM4 -> FM3 carattribs 2026-12-11: CarPortToFm3.Motorsport4CarAttributes = the car's own file in FM3's shape (FM3 elements are a
strict subset of FM4's: 11 extra gauges, General extras, DamageScrape@Version out, root Version 16/17 -> 15, Animations by
WithoutAnimations). Regression 10 FM4 cars vs base_fm4: only carattribs.xml (9 cars), zipmanifest sizes and report differ.

W4 + W5 in the app 2026-12-12 (E:\DEV\fm4dev\DirectPorts\toFH1\w4w5, README = measurements): HorizonLightRecords.cs
(LightBlockFrom main model of any game / Fm2CarbinModel: FH light records from the car's own lamp clusters; from FM4 on 77
shared cars 621 / 1016 FH1 records within 5 cm, 870 within 15 cm; type / side / direction always right; no indicators; U2
open) and FhPhysicsDefinitionWriter.cs (physicsdefinition.bin from the source maxdata + model: hull blob rules 176 / 176,
inertia 4.8 % median error on 129 FH1 cars, 5.4 % from FM4, 6.4 % from FM3; U4 f22-f25 regressions). Not wired into a port
yet (CarPortToFh waits for W6).

W6 2026-12-12 (E:\DEV\fm4dev\DirectPorts\toFH1\w6, README + planner fhnewcar): new-car plan for FH1 and FH2 (tables, columns
by source / FhPerf / FH constants, engines by the CarPortToFm3 rule, strings 22 / 14 languages, wheels, sound, thumbnails
768x288, zipmanifest, FH1 DLC ids read from 21 packages: 17 FM4 cars FH1 lacks are FH1 DLC cars). 12 sample plans (3 FM4,
2 FM3, 1 FM2 into FH1 and FH2) insert into an in-memory copy with 0 conflicts, DbIds.CheckCar clean, FhPerf.Store OK.
Open (in game): car id above 1686 in FH1, FH2 DLC ids, FH2 Data_Car_Buckets / ToggleActive need, sound shape, FM2 FSB3.
Next: CarPortToFh class (agent, toFH1\port): FM4 -> FH1, then FM4 -> FH2.

FM2 -> FM4 model direct 2026-12-12 (E:\DEV\fm4dev\DirectPorts\fm2tofm4, README): CarbinModelFromMotorsport2.cs (FM2 car + its
stock wheel -> FM4 main model from the neutral vertices, no donor model: frames from face UVs (FM3 wheel rule), light = FM2's
first 4 values x 1.457 (LightingFromMotorsport2's mapping), FM2 damage words as stored, FM2 emitters / anchors / glass);
Fm2Source.cs model step and PartSource Copy Part from FM2 use it. Checks: 310 / 310 FM2 cars, 0 validator errors, positions
<= 93 um, damage words 8.9 M equal; whole FM4 port runs on 2 cars. Open: undercarriage (FM2 has none), Port.ini [Damage]
Words = donor would replace FM2's words, wheel zip / brakes / carattribs / physics files still from the donor stage.
FM2 column re-check after the patch: unchanged.

CarPortToFh 2026-12-12 (E:\DEV\fm4dev\DirectPorts\toFH1\port, README): CarPortToFh.cs / .Database.cs / .Files.cs + HorizonDlc.cs:
FM4 -> FH1 and FM4 -> FH2 into an output tree (car zip with FH models, stripped_*, light records, physicsdefinition.bin, dash
in FH format; wheel zip converted when FH has none; database rows by the W6 plan, FhPerf, DbIds.CheckCar; FH2 buckets +
ToggleActive; strings in all languages; thumbnail; sound; zipmanifest). Agent runs: Supra + 3 cars x 2 games, 0 check failures;
app build re-run (toFH1\port\appcheck): MER_C63AMG_10 FH1 + FH2 0 failures. FM3 / FM2 sources stop with the list of what is
missing. Not yet: a port window / menu entry, in-game test (ids above the game's highest, night lights, physics).

FM2 -> FM4 round 2 2026-12-12 (fm2tofm4 README "ROUND 2"): CarbinModelWheelFromMotorsport2.cs (FM2 wheel -> FM4 type 3, no donor
wheel; 407 / 411 FM2 wheels, 4 left on the donor's with a log line), FM2's own maxdata (+ FM4 median contact spheres), carattribs
= FM4 standard (FM2 has none per car), FM2 ShaderSettings, FM4 generic brakes (no donor brake models), FM2 damage words kept
whatever Port.ini [Damage] Words says, no donor undercarriage. 6 FM2 cars through the whole FM4 port, warnings as today's.
Left from the donor: renamed Data_Car row base, engine sound / ET / CMT, cockpit rig points, close-up header bytes.

FM2 -> FM3 direct 2026-12-12 (fm2tofm3 README): CarPortToFm3.Motorsport2.cs + CarbinModelFm2ToMotorsport3.cs, CarPortToFm3 /
Fm2CarData / CarPortFm3Form patched: FM2 game-folder cars go to CarPortToFm3 (FM2 DLC package cars and pack trials still
CarPortViaFm4). 10 / 10 cars, positions <= 1.06 mm, damage words equal, class = FM3's own on 7 / 8 (chain 6 / 8). App build
re-run (fm2tofm3\appcheck, 3 cars): identical to the prototype's output. Regressions after both patches: FM4 -> FM3 10 cars and
FH1 -> FM3 3 cars unchanged. Open: FM2 sound conversion, brake models = FM3 donor's (window brake choice ignored), donor
undercarriage, carbon-fibre V sign, handling fits (in game).

FH1 <-> FH2 COPY 2026-12-12 (E:\DEV\fm4dev\DirectPorts\fh1fh2\copy, README): CarPortToFh.Copy.cs (RunCopy): zips byte for byte,
rows as they are (source id kept when free), ClassID by CarPort.ClassFor on the kept PI, serial keys renumbered, strings in all
target languages, FH2-only tables from leftovers / nearest car, thumbnails: the target's own kept when present; big-endian .gr2
into FH1 copied with a WARNING (user: later). 5 + 5 cars 0 failures. Stops: target DLC cars, missing make. Decision pending:
PI kept (USER 2026-12-12: keep the source PI for now; recompute only if it does not work in game). Found: PortMake matches makes by ManufacturerCode only (FH1 LAN = Lancia and Land Rover).

FH port window + FM2 -> FM3 brakes 2026-12-12 (E:\DEV\fm4dev\DirectPorts\uiwork): CarPortFhForm.cs (FM3 window layout; trial in
%TEMP%\ForzaStudio\CarPortFH1, install with backup + Xenia check, never *_Extracted; uninstall via CarUninstall; PortPairs FH1 <-
FM4, FH2 and FH2 <- FM4, FH1). FM2 -> FM3: FM3's own generic brakes in FM3 layout (CarPort.Motorsport3Brakes; MirrorSection,
GenericBrake, BrakeAtlas / AtlasWiden FM3-aware, Fm3Textures.PlainHeader) and the window's brake choice. Regressions after
applying: FM4 -> FM3 10 cars, FH1 -> FM3 3 cars unchanged (report only); FM2 -> FM3 Integra OK. Open: uninstall on FH folders
(CarUninstall FM4 branch) never run for real.

FM3 / FM2 -> FH1 / FH2 2026-12-12 (E:\DEV\fm4dev\DirectPorts\toFH1\srcfm3fm2, README): CarbinModelMotorsport3ToHorizon.cs (FM3 native
-> FH; 311 FM3 cars + wheels, positions <= 0.104 mm of FM3), FM2 -> FH writers (HorizonFromMotorsport2 / HorizonWheelFromMotorsport2),
CarPortToFh.Sources.cs (FM3 rows by CarPort's FM3 rules, FM2 rows by Fm2CarData / Upgrades / Powertrain; thumbnails rescaled).
FH window and PortPairs list FM2 / FM3 for FH1 / FH2. App build checks: FM4 C63 -> FH1, FM3 M5 -> FH1, FM2 Stealth -> FH2: 0
failures. Open: FM2 LOD 0 / cockpit (DONE 2026-12-12, see below), FM2 sound (wiring
running), FM3 dashes stay FM3 layout, in-game tests.

FM2 sound 2026-12-12 (E:\DEV\fm4dev\DirectPorts\fm2sound, README): Fm2SoundBanks.cs / Fm2SoundFit.cs / Fm2SoundToNewer.cs (351 / 351
FM2 engines; banks never re-encoded: FSB3 XMA1 as is for FM3, FSB4 XMA2 by packet-header rewrite for FM4 / FH, vgmstream PCM
identical; values FM2 lacks = target game's median), wired: Fm2Source.StageSound (FM2 -> FM4), CarPortToFm3.Motorsport2Tuning,
CarPortToFh.PortSoundMotorsport2. Target's own same-name ET kept. Listen tests needed in game.
Final regression 2026-12-12 after everything: FM4 -> FM3 10 cars and FH1 -> FM3 3 cars unchanged (report only), FM2 -> FM3 2 cars
OK, FH1 -> FM2 identical, FM4 / FM3 / FM2 -> FH1 / FH2 0 check failures.

FM2 -> FH1 / FH2 close-up models 2026-12-12 (USER: "se manca lod0 ricostruiamo da lod1 come abbiamo sempre fatto su tutti i
giochi"): CarPort.Motorsport2HorizonCloseUps (CarPort.Zips.cs), called by CarPortToFh.BuildCarZipMotorsport2 after textures and
files: _lod0 / _cockpit = the FH main model's LOD 1 by RebuildCloseUpModels (cockpit parts + body as a_pillar -> _cockpit, the rest
-> _lod0, empty parts out, interior -> leather, *_lod0.xds = copies, interior_lod0.xds = nodamage.xds), headers = the FH donor's own
close-up files; headlight* _lod0 -> _cockpit (FH's place); CockpitRig with the FM2 rule (donor header rig rebuilt on the FM2
wheel); DriverHandsOffset at the wheel; CarPartPositions part 9 + cameras as the FM2 stage into FM4 (SteeringWheelPosition +
TrafficCameras); stripped_ for both files. App build checks (toFH1\port\appcheck, lod_*.txt): FM2 Viper Hennessey -> FH1 (lod0 16
parts 24481 v, cockpit 12 parts 12261 v), FM2 Stealth Turbo -> FH2 (39 parts 43358 v, 12 parts 9222 v): 0 failures; rest of the
report = the earlier runs. Still no brakes on FM2 -> FH (FM2 has none). In-game check: close-up look, cockpit view, materials of
the _lod0 / cockpit meshes against FM2's own shadersettings.xml (no entries added for the new LOD 0 names).

FH1 column VALIDATED IN GAME 2026-12-12 (T2, E:\DEV\fm4dev\DirectPorts\toFH1\T2\README.md; user verdicts on the test page):
FM4 MER_C63AMG_10 (1689), FM3 BMW_M5_09 (1690), FM2 DOD_ViperHennessey_00 (1691), FH2 -> FH1 copy JAG_XJ220_93 (489) = DONE.
BLOCKER found and solved first: FH1's title update (TU4, update:\media.zip) has its own db/gamedb.slt that overrides the game
folder's. USER: keep the TU (save with maxed money) and patch it: the 4 cars were installed on the TU's DB and that DB put back into
TU4 (T2\tupatch.exe, StfsPackage.Rewrite; original in T2\backup_tu). TODO app: CarPortToFh must read the TU's DB and write it into
the TU (FH2 has a TU too). Open points from the user's checks (not blocking the verdict):
- lights KO on FM4 / FM3 / FM2 sources: headlight / taillight materials ("2s" and the like) to review; FM4 interior emissives KO.
- dash KO on FM4 C63 and FM3 M5 (FH Anark dash; text width written 0 is a suspect).
- FM2 Viper: rims missing in LOD 0, corrupted blur texture in LOD 1, lights = same material topic.
- FH2 -> FH1 XJ220: front indicators light up with the brake lights; the big-endian .gr2 animations look OK.

FH2 column VALIDATED IN GAME 2026-12-12 (E:\DEV\fm4dev\DirectPorts\toFH2\T1\README.md): FM4 MER_C63AMG_10 (51559), FM3 BMW_M5_09
(51560), FM2 DOD_StealthTurbo_96 (51561), FH1 -> FH2 copy FER_458Spider_12 (1556) = DONE, user: "same results as FH1" (same open
points: light materials, dash, FM2 LOD 0 rims + LOD 1 blur texture). FH2's TU overrides gamedb.slt AND stringtables/<lang>/*.str
(data_car.str = names): toFH2\T1\tusync.exe syncs TU -> DEV before the port and DEV -> TU after. First run showed the null car
only because FH2_Extracted (not _DEV) was started: the TU is shared by both folders.

## REVIEW LIST (user 2026-12-12: fix after ALL games are checked, then count what to review; every KO and N/A counts)
Source: the test page (artifact routes db). FH1 and FH2 gave the same results.

| # | Routes | Check | Result | User's note |
|---|---|---|---|---|
| R1 | fm4-fh1, fm4-fh2, fm3-fh1, fm3-fh2, fm2-fh1, fm2-fh2 | lights | KO | headlight / taillight materials ("2s" and the like) to review |
| R2 | fm4-fh1, fm4-fh2 | (lights) | KO | interior emissives KO |
| R3 | fm4-fh1, fm4-fh2, fm3-fh1, fm3-fh2 | dash | RECHECK 2026-12-13: OK in game on fh2-c63, fh1-m5, fh2-m5 (FM3 dash); KO on fh1-c63 ("something wrong with the cockpit lod0 texture") | FH Anark dash (suspect: text width written 0, empty sample text) |
| R4 | fm2-fh1, fm2-fh2 | wheels | OK in game 2026-12-13 (Viper FH1, Stealth FH2) | rims missing in LOD 0 (close-up rebuilt from LOD 1) |
| R5 | fm2-fh1, fm2-fh2 | (wheels) | RECHECK 2026-12-13: OK on Stealth FH2; KO on Viper FH1 (user: "maybe wrong DXT"). Probable cause: FM2 wheel textures have no mips (59 / 60 FM2 wheels; every native FH / FM3 / FM4 wheel has the full chain); the Viper's rim / blur_lip / blur_rim read wheel.xds + wheel0-3, the Stealth's chrome materials read only the dirt mask. DXT1 ruled out (42 native FH1 blur_lip wheels use DXT1). FIXED offline: CarPortToFh.Files WheelMips (end of the FM2 block of BuildWheelZip), headers byte-identical to native FH1; harness DirectPorts\fh1tex. Same lack of mips on FM2 -> FM3 / FM4 wheels (not fixed) | blur texture corrupted in LOD 1 |
| R6 | fm2-fh1, fm2-fh2 | dash | N/A | FM2 source has no digital dash: decide what FH shows |
| R7 | fm4-fh1 | uninst | N/A | FH uninstall (CarUninstall) never run for real |
| R8 | fh2-fh1 (copy) | (lights) | CLOSED 2026-12-13 (user: the original FH2 XJ220 does the same = source behaviour) | front indicators light up with the brake lights (XJ220) |
| R9 | all FH routes | install | app TODO | TU step (TU's DB / data_car.str as base, written back into the TU) only in harnesses, not in CarPortToFh |

### REVIEW LIST, FM3 / FM4 / FM2 columns (user's checks 2026-12-12 evening; same rule: fix after the count)
| # | Routes | Check | Result | User's note |
|---|---|---|---|---|
| R1b | fh1-fm3, fh2-fm3, fh1-fm4, fh2-fm4, fh1-fm2, fh2-fm2 | lights | KO | same as R1: headlight / taillight "2S" materials (FH sources) |
| R2b | same 6 routes | (lights) | KO | interior emissives KO (same as R2) |
| R10 | fm4-fm2 (NIS_370Z_10, 687) | all | REDO | template NIS_FairLadyZPOE_03 = unlock / special car: no StockGarage row, car not found in game. My template choice; app: warn (or refuse) a template without StockGarage / dealer rows |
| R11 | fh1-fm4 (LAN_DeltaS4_86) | dash | KO; screenshot 2026-12-13 C:\Users\Dan\Pictures\Screenshots\Screenshot 2026-12-13 014245.png (car still: every needle rests far clockwise of 0) | needles shifted to the right (material z_gauge_emissive_alpha, no FM4 equivalent) |
| R12 | fh1-fm3 (GMC_YukonXL_01 traffic) | list | KO | GMC appears at the start of the list (probably strings / sort; user: acceptable) |
| R13 | fh1-fm3 (GMC_YukonXL_01) | livery | KO | livery mask KO |
| R14 | fh1-fm3 (GMC_YukonXL_01) | cams | KO | hood camera KO |
| R15 | fh1-fm3 (GMC_YukonXL_01) | damage | not tested | GMC damage not checked |
| R16 | fh2-fm3 (FOR_Fiesta_09_FH traffic) | atlas, rig, traffic | N/A | traffic checks of the Fiesta not done |
| R17 | fm2-fm3 (TOY_SupraVeilside99_98) | cockpit | OK in game 2026-12-13 (interior + hands) | black interior, hands at random places on the steering wheel |
| R18 | fm2-fm3 (TOY_SupraVeilside99_98) | wheels | OK in game 2026-12-13 (size); new: rim badge wrong | no note (compare with R4 / R5: FM2 wheel source) |
| R19 | fm2-fm3 | dash | N/A | FM2 source has no digital dash (as R6) |
| R20 | fm3-fm4 (FER_30_333SP_98) | paint | OK in game 2026-12-13 | HasLivery / racing livery topic, never fixed |
| R21 | fm3-fm2 (AUD_8_R10_06) | paint | KO in game 2026-12-13 after R29 (loads; body still washed out white, TDI red pale pink; texture itself OK: opaque, silver / red, mean RGB 137 125 127). CAUSE: FM3 ShaderSettings body SpecularAmount2 = 3.0 copied as is; no FM2 car sets it on a body. FIXED offline: CarPortToFm2.Fm2BodyLeavesOut (fm2crash\shscan.exe scan); user confirmed in game 2026-12-13 (body SpecularAmount2 removed by hand in Forza Studio: car fine, damage + livery OK) | white far too bright (livery in DB or texture alpha?); damage shows the template's Audi TDI texture underneath |
| R22 | fh1-fm2, fh2-fm2, fm3-fm2 | cockpit, dash, near | N/A | FM2 targets: not checked / not applicable |

Clean routes: fm4-fm3 (240SX), fm2-fm4 (RX-7 RE Amemiya), fh2-fh1 apart from R8, fh1-fh2.

Update 2026-12-12 night (user): traffic cars are tested ON THEIR OWN, not inside the car routes. R10: 370Z reinstalled (id 687)
on NIS_FairLadyZ_03 (StockGarage +1, dealer 3 rows), in-game pending. R12-R16 move to the traffic routes below.

### TRAFFIC routes (user 2026-12-12: 3 + copy; source FH1 or FH2, FH1 <-> FH2 = copy as for the cars)
| Route | Car | Id | Status |
|---|---|---|---|
| FH -> FM2 | FOR_TaurusSHO_10 (FH1) | 688, template FOR_FocusSVT_03 | installed, pending; sound step FAILED (FH traffic bank NA.fsb missing): template's sound |
| FH -> FM3 | GMC_YukonXL_01 (FH1) 1725 + FOR_Fiesta_09_FH (FH2) 1727 | | Yukon tested: R12-R15 (list first, livery mask, hood cam, damage untested); Fiesta pending |
| FH -> FM4 | TOY_Camry_07 (FH1) | 1658, donor TOY_Prius_11 | installed, pending (lod0 + cockpit from LOD 1, plate removed, integrity held) |
| FH1 -> FH2 COPY | TOY_RAV4Sport_04 | 1530 (FH1 id kept) | installed + TU repacked, pending; no thumbnail (FH1 has none for traffic), NA.fsb missing in both |
New review item R23: FH traffic sound bank NA.fsb: FM2 chain fails (template sound kept); decide the rule for every target (D17 NA rule exists for FH).

### TRAFFIC results (user's checks 2026-12-12 night): all 4 DONE, open points below
| # | Route | Check | Result | User's note |
|---|---|---|---|---|
| R24 | tr-fm3 Fiesta (FOR_Fiesta_09_FH, FH2) | near / body | FIXED (OK in game 2026-12-12) | screenshot FIESTA_LOL: the body panels are missing (only roof, seats, glass, chassis, wheels; all black). Worst traffic defect |
| R25 | tr-fm2 Taurus, tr-fm3 Yukon | driver | RECHECK 2026-12-13: OK on Yukon FM3 + Camry FM4; Taurus FM2 crashes the game when selected | traffic driver still sitting in the car |
| R26 | tr-fm3 Yukon, tr-fm4 Camry | livery | CLOSED 2026-12-13 (user: Yukon + Camry now fine; Corolla / XC70 fixed by a re-port) | livery mask OK on lod0, wrong on LOD 1-5 |
| R27 | tr-fm3 Yukon | damage | PARTLY FIXED (break yes); bend: user 2026-12-13 "can we not compute them ourselves?" (no donor words) | almost OK: headlights neither bend with the body nor break |
| R28 | tr-fm3 Yukon | cams | OK in game 2026-12-13 (hood + eye) | hood camera KO, cockpit camera a bit low |
| R12 | tr-fm3 Yukon | list | KO | appears first in the list (strings?), user: acceptable |
| R1c | tr-fm2, tr-fm3, tr-fm4 | lights | KO | FH light materials (same as R1) |
| R23 | tr-fm2 Taurus | sound | note | template's sound (NA.fsb missing) |
| - | tr-fh RAV4 copy | - | DONE | user: "leave this one" (no checks) |
| - | tr-fm2 Taurus | traffic, near, cockpit, dash | N/A | FM2 has no lod0 / cockpit |

DECISION (user 2026-12-12, lights): "lasciamo manuale tutto, i port sono ok". R1 / R1b / R1c / R2 / R2b are CLOSED as manual work:
no automatic lamp rename and no preselection in any direction. FH -> FM4/FM3/FM2: the user picks the lamp materials in the
Review / Rename Material. FM -> FH: tail_light stays (FH: brake only); taillight2S (combined) / taillightst (position) by hand.
Study: E:\DEV\fm4dev\DirectPorts\lights\README.md.

R24 FIXED 2026-12-12, OK IN GAME 2026-12-12 (user: "la fiesta è ok"): CarPort.Zips.cs RebuildCloseUpModels: a _lod0 whose body is the FH dummy (< 64
vertices) is a placeholder whatever the total (FH2 Fiesta: dummies + a real 1025-vertex undercarriagea = 1195 > 2% of 23132, kept
before). Scan of all FH1/FH2 zips (fm4dev\DirectPorts\traffic\parts.exe scan): only traffic cars match; 14 more traffic had the same
miss (FH2 Brera, S4, Punto Evo, A200, C32, Legacy, Yaris, Bora, Fiesta; FH1 PT Cruiser, Taurus SHO, Prius). Fiesta re-ported into
FM3_Extracted_DEV as id 1729 (1727 uninstalled with CarUninstall: fm3install uninstall).

MIRRORS automatic 2026-12-12 (user: "sì, ottima idea"; the 918 rule, replaces the manual step of 2026-11-30): CarPort.Zips.cs
MirrorGlass, called by RebuildCloseUpModels on every cockpit rebuilt from LOD 1 (FH1 / FH2 traffic -> FM4 / FM3, FM2 -> FM4 / FH):
the one `chrome` mesh of mirrorL / mirrorR / interior becomes mirrorLeft / mirrorRight / mirrorMiddle with UV1 0..1 (U with x, V with
y), as FM4 / FH cars (FH1 458 Spider, FH2 LaFerrari checked). Survey: all FH1 / FH2 traffic and the FM2 ports have exactly one
unshared chrome per part (fm4dev\DirectPorts\traffic\chrome.exe). Main model and _lod0 stay chrome. Checked offline on the
Fiesta re-port into FM3 (id 1729): uvfit change across x 0.88 / y 0.99 on the side mirrors, 1.00 / 1.00 on the middle one. OK IN GAME 2026-12-12 on the Fiesta (id 1729).
docs/MANUAL.md mirrors section to update (now automatic, manual only when the report says "left as it is").

FIX PASS BATCH 1 2026-12-12 (offline, uncommitted, in-game pending; nothing written to game folders):
- R4 (FM2 -> FH rims missing up close): the FH wheel had LOD 1-5 only. New CarPort.Motorsport2WheelLod0 (the FM2 -> FM4 LOD 0
  rebuild: 15" reference + morph table, tire -> outer_rim, wheel_lod0.xds), called by CarPortToFh.Files BuildWheelZip for FM2
  sources, then WithContentIds. Viper 4480 / Stealth 3408 LOD 0 vertices; morph tables + Post9 like native FH VIP_Viper_13.
- R5 (FM2 -> FH LOD 1 blur corrupted): CarbinModelToHorizon.EncodeVertex24 used a raw fallback axis not orthogonal to the normal
  (Viper wheel 355 / 6912 vertices wrong). Now orthogonalised as FM4 WriteFrame (+ NaN). FM2 -> FH bodies benefit too (Viper car
  0 / 32665 off). FM3 -> FH M5 / 8C / Supra RZ byte-identical.
- R18 (FM2 -> FM3 VeilSide wheels): written at FM2 size (rim 0.943 x nominal; FM3 stock 1.085 x). CarPortToFm3.Motorsport2
  Motorsport2WheelZip now applies the FM4 / FH rim + tire rules (Motorsport2WheelPart / FittedMotorsport2WheelPart extracted in
  CarbinModelWheelFromMotorsport2; Fm2PartSource Meshes / Vertices). VeilSide rim 0.2479 (1.084 x), tire 0.3267 vs 0.3266.
  Not verified: rebuilt FM2 -> FM4 RX-7 wheel differs from the installed one (26422 bytes; installed one older code).
- R17 (VeilSide FM3 cockpit black + hands): the direct FM2 -> FM3 _cockpit kept FM2 `interior` (FM3 cockpits use `leather`,
  234 cars). CarPortToFm3.Motorsport2 BuildMotorsport2CarZip now renames interior -> leather in _cockpit and calls new CarPort.Motorsport3GripsOnRim (grips
  6-11 rebuilt on the measured rim with the FM4 GripRadii / GripAngle rule; 12 native FM3 cockpits follow it; RimGrips extracted
  from CockpitRig). VeilSide grips 0.995 / 0.849 / 0.920 of rim (were 0.764 / 0.635 / 0.698). Regression: only _cockpit changes;
  Fiesta FH2 -> FM3 and 8C FH1 -> FM3 0 differences. Note: this route does not run MirrorGlass (mirrors stay chrome).
- R3 (FH dash): FM4 -> FH text records had empty sample text and width 0 (FH: bgf textstring 861 / 862 + width float). New
  CarPortToFh.Dash.cs (DashToHorizon, DashTextWidth / HorizonFont fitted on FH1 + FH2 records, mean error 3.4-4.3 px).
  FM3 -> FH: the M5 had no dash at all (FM3 keeps it in Media\DigitalGauges + UI\Textures.zip); new AddMotorsport3Dash.
  C63 FH1 / FH2 and M5 FH1 / FH2 offline 0 check failures. Study: E:\DEV\fm4dev\DirectPorts\dash\README.md.
- R11 (Delta S4 FM4 needles): not found offline (gauge header, needle poses, ticks all match). Left: needle material
  gauge_emissive (FM4 cars use gauge_needle) = manual material review. Needs a cockpit screenshot.
Harnesses: E:\DEV\fm4dev\DirectPorts\wheels, cockpit, dash.

FIX PASS BATCH 2 2026-12-13 (offline, uncommitted, in-game pending; nothing written to game folders):
- R20 (333 SP FM3 -> FM4 no race livery): FM4 sets HasLivery = HasRaceLivery always (392 production 0 / 0, 101 race / tuner
  1 / 1; shared FM3 / FM4 cars: FM3 HasLivery 1 -> 1 / 1 on all 56 CarTypeID 2-3, 0 / 0 on all 19 CarTypeID 1). FM3 has no
  HasRaceLivery column, FillMotorsport4Columns filled the FM4 mode 0 -> 1 / 0. CarPort.Database.cs FillMotorsport4Columns: CarTypeID 1
  -> HasLivery 0; HasRaceLivery = HasLivery. Offline 333 SP 1 / 1; 997 GT3 0 / 0; Veyron 0 / 0 (as FM4's own).
  Side effect: FOR_FusionStockCar_07 (FM3 CarTypeID 1 with livery) now 0 / 0 (FM4 has no such car to compare).
- R21 (Audi R10 FM3 -> FM2 white + TDI under damage): FM2 reads body texture alpha as the paint mask (0 = stock colour,
  255 = texture); FM3 / FM4 keep alpha 0 and decide the livery by DB. FM2 race cars: livery textures opaque (309 / 310 cars
  HasLivery != 0 <=> opaque body). CarPortToFm2.cs LiveryBody / OpaqueAlpha: nodamage / damage (+ paint variants) alpha 255
  on a livery car; CarDataToFm2.cs SourceHasLivery / LiveryFlag: FM2 HasLivery follows the source (template's 1 / 2 kept).
  SourceHasLivery vs FM2's own HasLivery: FM3 241 / 1, FM4 186 / 2, FH1 41 / 0, FH2 58 / 0 agree / differ. Other FM2 routes
  byte-identical (370Z, Venom, LaFerrari).
- R26 (traffic livery masks LOD 1-5): no cause found offline. UVs, widened textures and squeezed masks of LOD 1-5 match LOD 0
  (Camry mask IoU vs generated 0.84-0.93, natives 0.80-0.92). Only traffic with the brake atlas widening is concerned.
  Needed from the user: what "wrong" looks like and from what distance; FM4 Corolla 1652 / XC70 1653 from far with a livery
  (same fault = widening; no fault = FH source masks -> regenerate masks for traffic). Seen: installed Camry texture RGB far
  from the FH1 source (mean |dRGB| 202, alpha equal), not investigated.
Harnesses: E:\DEV\fm4dev\DirectPorts\paint, masks.
- R25 (traffic driver still in the car): FH traffic models carry the driver merged into the driver's seat (CarPort.DriverSeat:
  > 3x the twin's LOD 1 indices). The existing seat-mirror rule (user 2026-10-17) ran only inside RebuildCloseUpModels
  (_lod0 / _cockpit); main LOD 1-5 kept the driver (Yukon FM3 seatL 855 / 627 / 156), and the FM2 route (no close-ups, LOD 1
  drawn near) never called it (Taurus seatL 862 / 626 / 172). CarPort.Zips.cs new ReplaceTrafficDriverSeat (logic moved out,
  close-ups byte-identical) also applied to the main carbin LOD 1-5 of traffic; CarbinModel.MoveSection keeps the part index;
  CarPortToFm2.cs calls it after the plate drop (TrafficPlates gate). After: Taurus 109 / 88 / 88 / 26, Yukon 102 / 80 / 62,
  Camry 186 / 112 / 95. Scan: 21 FH1 + 15 FH2 traffic have a driver seat. Regression 11 cars into FM4 + FM3: only the main
  carbin of the 8 driver-seat traffic changes; 8C, LaFerrari, Bus, Beetle unchanged. Unchanged by the existing rule: buses
  (other seat empty), VW_Beetle_04 (ratio < 3x, seat at x = 0). Harnesses: E:\DEV\fm4dev\DirectPorts\driver.

FIX PASS BATCH 3 2026-12-13:
- R8 (XJ220 FH2 -> FH1 front indicators with the brakes): not a converter bug. The FH1 zip is byte-identical to FH2's (MD5
  f527804857a4d3c6439e3c3b7ad7bb71). FH2's own front lamps use lindtailside / rindtailside (LOD 1-5; _lod0 rindtailside +
  rinred), the combined US rear-lamp technique (BrakeColor + TailLightColor + IndicatorRedLightColor), same in FH1 and FH2
  shaders_v16. FH2 uses it at the front on 6 cars (also 33 Stradale, Regal GNX, 250 GT Lusso, NSX-R, Tipo 61). No code change
  (lamp materials manual). User check: original XJ220 in FH2, brake, do the front markers light? Harnesses:
  E:\DEV\fm4dev\DirectPorts\indicators.
- LaFerrari FH2 -> FM3 FamilyBodyID 27 / FamilyModelID 47 warning: PortCarRow copied the family ids raw. Body ids are numbered
  differently in FM3 (FM3 8 Super Car, 10 Executive, 11 SuperGT GT500; FM4 / FH 10 Sports Car, 11 Supercar ...): shared cars with
  the same body id FM4 5 / 315, FH1 0 / 64, FH2 0 / 89, so EVERY FM4 / FH -> FM3 port wrote a wrong body type silently. Model
  ids 1-29 mostly agree (not 11, 24, 27); FM3 lacks 30-38. FH2 writes ids its own tables lack (27, 47). New FamilyIds.cs Map:
  FM3 own car > English name match > majority of shared cars > donor body / model 1 None. CarPortToFm3.PortCarRow uses it for
  FM4 / FH sources (FM2 keeps the Fm2CarData rule). Offline: LaFerrari 5 / 1, 8C 5, Yukon 7, 240SX 3, C63 4 / 1; all other
  entries byte-identical. Installed FM3 ports 1719-1729 keep the old ids until re-ported. Open, not done: FM3 -> FM4 / FH copy
  the ids raw too; FM2 -> FM3 VeilSide body 11 (GT500) questionable. Harnesses: E:\DEV\fm4dev\DirectPorts\family.
- R28 (Yukon FM3 hood cam KO, cockpit cam low): no CameraOverrides row (FH1 9 traffic + FH2 3 have none; FM3 has one for all
  311 cars); HorizonTrafficCameras only ran UPDATEs. CarPortToFm3.cs now INSERTs the row when missing (hood 0.822 / 0.802, eye
  wheel + (0, 0.21, -0.51); FM3 311-car mean: wheel + (0.004, 0.200, -0.484)).
- R27 (Yukon FM3 headlights neither bend nor break): break = glass particles wrong (glassRHL / LTL / RTL each a copy of the
  whole 7082-vertex set, glassLHL the 6-vertex cube; same on Camry FM4, Leaf, tour bus, Beetle, Taurus). CarPort.Zips.cs
  SplitLights rebuilds the particles of every touched light glass from its own LOD 1 (CarbinModel.BuildGlassParticles): Yukon
  166 / 166 / 344 / 346. Bend: the FH1 Yukon has NO damage data on real parts (only the 17-vertex placeholder cubes; body 0
  moving vertices in the source), and MergeSection gave the 558 lamp vertices the cube's single corner word (lamps slid 15 cm).
  On FH models (direct FH -> FM3) placeholder light damage is now "no move" (IsCentralPlaceholder, NoDamageMove); FM4 route keeps
  donor words. Real bending would need donor damage words = USER DECISION (against keep source data). Regression: Fiesta FH2 ->
  FM3 and 8C FH1 -> FM3 identical; Camry FM4 only the 4 particle sets. Harnesses: E:\DEV\fm4dev\DirectPorts\yukon.

RE-INSTALL 2026-12-13 (all fix-pass cars, Xenia closed; recheck page https://claude.ai/artifact/5xWetqJLSSUAjhoP9dSoCs,
slug 2824bc8b-e288-4eb7-a6fd-92b4124c54d0, collection checks): FM3 VeilSide 1730, Yukon 1731, LaFerrari 1732 (old 1728 / 1725
/ 1726 uninstalled; Yukon family body 6 this run); FM2 Audi 684, Taurus 688; FM4 333 SP 1651, Camry 1658 (same ids, uninstalled
with CarUninstall); FH1 C63 1689, M5 1690, Viper 1691, XJ220 489; FH2 C63 51559, M5 51560, Stealth 51561, 458 1556, RAV4 1530
(FH: reset from the harness backups + TU DB, all cars re-ported in the original order; TUs byte-identical to the installed ones:
FH1 4f96cb2745717892450659f1198208b6, FH2 ba215638292f72fa445830aff240280d).
R7 confirmed: CarUninstall on FH leaves Data_CarBody, CarTrackOffsets, Data_Drivetrain, List_AeroPhysics and drivetrain upgrade
rows behind; a re-port then got id 1692 and its engine id 1692 overwrote FH1's own engine 1692 upgrade rows (rolled back).
Second bug: FM2 -> FH sets engine id = car id without checking that the id is free. Harnesses: E:\DEV\fm4dev\DirectPorts\fhreport.

RECHECK 2026-12-13 (user's in-game answers on the recheck page, collection checks):
- done: fh1-m5, fh2-m5, fh2-c63, fh2-stealth, fh1-viper (blur KO), fh1-c63 (dash KO), fm3-veilside, fm3-yukon, fm3-laferrari,
  fm4-333, fm4-camry. redo: fm2-audi (all N/A), fm2-taurus ("it is selected and crashes the game").
- New points:
  | R29 | fm2 Audi 684 + Taurus 688 | load | FIXED in DEV 2026-12-13, in-game pending | FM2 crashes when the car is selected. CAUSE (not the fix pass): the career garage (save E0300000446B4F63, slot 1 Audi, slot 28 Taurus) holds engine part ids 2186000 / 2191000; the harness re-install ran CarUninstall (deletes the own engine) + a fresh install, which took new engines 2192 / 2193, so CarDataToFm2.DropOldOwnEngine / RenumberFm2Engine (the 2026-11-23 458 rule) never ran. Fix: RenumberFm2Engine 2192 -> 2186, 2193 -> 2191 + StockGarage engine cell (fm2crash\engfix.exe, backup fm2crash\bak_gamedb_20261213_before_engfix.slt); fm2crash\gcheck.exe: every saved garage car finds all its part rows. APP TODO: CarUninstall + install of an owned FM2 car still breaks the save |
  | R30 | fm2-fh1 Viper, fm2-fh2 Stealth, fm2-fm3 VeilSide, tr-fm3 Yukon | mirrors | FIXED offline 2026-12-13 (VeilSide sure, Viper / Stealth probable, Yukon open) | VeilSide: CarPortToFm3.Motorsport2 cockpit never ran MirrorGlass (now MirrorGlassMeshes). Viper / Stealth: glass named, but the _cockpit header RearViewMirrorBox was the donor's (rule from 163 native cockpits: box = mirrorMiddle glass x/y, z edge..0); new CarPort.RearViewMirrorBox. Yukon: cockpit like the Fiesta's; suspects FH1 glass / black_glass on cockpit windows (FM3 uses window on 217 / 230) and FH1 GlassColor tint: screenshot needed. Harness DirectPorts\mirrors. MANUAL mirror section to update |
  | R31 | fm2-fm3 VeilSide | wheels | KO, cause probable 2026-12-14 (FM2 check pending) | rim badge wrong. FM2 has two wheel zips: car-named toy_supraveilside99_98 (no wheel_emblem, "VeilSide" script) and List_Wheels 310 VEI_AndrewRacing5Evolution ("sV" centre cap + wheel_emblem sticker); the port reads the List_Wheels name, so FM3 got VEI's. All 30 FM2 cars whose stock row is named differently ship their own car-named zip (different bytes); FM3 / FM4 do not: FM2 most likely draws wheels\<car>.zip. Same read in FM2 -> FH / FM4. Proposed: FM2 source stock wheel = wheels\<car>.zip when present. Harness DirectPorts\wheels\r31 |
  | R32 | tr-fm3 Yukon (+ tr-fm2 Taurus; user: check all traffic) | upgrades | FIXED offline 2026-12-13 for FM3 (re-install pending) | FH1 traffic sources have only the stock row in every upgrade table; the direct FH -> FM3 route copied that and never ran CarUpgrades (the FM4 route does: Camry OK). New CarPortToFm3.Upgrades.cs GenericUpgrades (traffic = FH source with placeholder close-ups), called last in PortDatabase; non-traffic FH1 / FH2 / FM4 -> FM3 DBs byte-identical; Fiesta FH2 has its own. Re-install: uninstall Yukon 1731 first. Harness DirectPorts\upgrades. FM2 Taurus 688: the DEV DB has levels 0-3 in every upgrade table; user 2026-12-13: their mistake, FM2 Taurus OK |
  | R33 | fm3-fh1, fm3-fh2 M5 | sound / anim | note | FM3 sound a bit quiet; manual gear-lever animation although the car has paddles |
  | R34 | fm4-fh1 C63 | dash | KO, screenshot needed | (R3) something wrong with the cockpit lod0 texture; FH2 C63 is fine. Offline: installed zip byte-identical FH1 vs FH2, TU4 car shaders = FH2 MD5, textures.xml identical, TU has no cars/ files (DirectPorts\fh1tex) |

SECOND RE-INSTALL 2026-12-13 (build 02:24 with R30 mirrors, R32 FM3 traffic upgrades, R5 FH wheel mips, R21 FM2 body
SpecularAmount2): FM3 Yukon 1733 (was 1731; 24 parts with generated upgrades), VeilSide 1734 (was 1730; cockpit mirror glass);
FH1 C63 1689, M5 1690, Viper 1691, XJ220 489 and FH2 C63 51559, M5 51560, Stealth 51561, 458 1556, RAV4 1530 re-ported from the
harness backups (RearViewMirrorBox per the new rule, wheel textures with 9 mips); FH DBs byte-identical to before, TUs unchanged
(FH1 4f96cb2745717892450659f1198208b6, FH2 ba215638292f72fa445830aff240280d). Snapshots fhreport\pre_20261213_second. FM2 / FM4
untouched (Audi fixed by the user by hand). Recheck page docs updated (blur / load keys cleared). In-game pending.

RECHECK 3 2026-12-15 (user, step-by-step page https://claude.ai/artifact/7JUxCN91qRT4eipnMDsqk1, slug
3307b3ad-ace9-4227-acac-62382e84974e, collection checks): ALL OK.
- R5 CLOSED: Viper FH1 1691 + Stealth FH2 51561 wheel blur OK (WheelMips).
- R30 CLOSED: mirrors OK on Viper, Stealth, VeilSide FM3 1734 and Yukon FM3 1733 (Yukon too, with no extra change).
- R32 CLOSED: Yukon FM3 1733 has upgrades (GenericUpgrades); VeilSide and Yukon load OK.
- R34 CLOSED: C63 FH1 1689 cockpit "OK, no longer needed".
- R31 CLOSED: the ORIGINAL FM2 VeilSide shows the "sV" centre cap (= List_Wheels VEI zip), so the port matches the source.
  User: FM2's own wheel is a game bug, fixed by hand if wanted. No code change (car-named zip rule NOT applied).
- USER 2026-12-15: R11 CLOSED (source-game behaviour, needles moved by hand; source-game bugs are not ours to fix).
  R27 CLOSED (every port took damage in crashes; computed damage words NOT needed). R33 OPEN: raise the M5 sound volume
  (FM3 source -> FH1 / FH2), the last point to test.
- R33 cause (DirectPorts\fm3sound\gvol.exe, GlobalCarVolume ThreePointCurve y0/y1/y2): no game-wide scale, FM3 vs FH1 486 shared
  ETs ratio median 1.000 (FH2 482 shared, FM4 vs FH1 501 shared: also 1.000). FM3's own BMW_M5_09 is tuned low (0.27/0.28/0.30,
  FM3 median y1 0.50); FH1 / FH2 ship their own BMW_M5_09_ET.xml re-tuned to 0.44/0.49/0.50. The port writes the FM3 file
  (completed) over FH's same-named ET (FH1 15262 -> 15139 bytes, FH2 15103 -> 15122); in DEV only the ported car uses that
  engine (FH1 engine 1149 -> car 1690 only), so no other car changed. Fix options: (a) target already has the same-named ET ->
  keep the target's file; (b) leave FM3's values (keep-source rule) and raise this car by hand.
- USER 2026-12-15: R33 rule = "a sound the target has is not touched; a missing one is ported" (CarPortToFh.Files Tunings:
  same-name ET / HT / CMT always kept). DEV: FH1 + FH2 BMW_M5_09_ET.xml + _CMT.xml put back to FH's originals
  (DirectPorts\appwork\r33, backups there). In-game pending. USER: FH TUs are never touched by the app; FH installs are
  for TEST only, without the TU (R9 TU step DROPPED).

APP WORK 2026-12-15 (3 agents, offline only, uncommitted, bin\Debug built 01:40; rules + READMEs E:\DEV\fm4dev\DirectPorts\appwork):
- R29 (appwork\fm2): FM2 Uninstall records car id + own engine ids in bak\fm2_uninstalled_ids.txt (CarUninstall.Copy
  Fm2RememberIds); a fresh install of the same car takes them back when free (CarPortFm2Chain IdRecordFolder,
  CarDataToFm2.TakeRememberedEngines). Audi repro: engine 2186 back, gcheck 0 missing. Other cars byte-identical DB.
- R23 (appwork\fm2): Fm2SoundPort treats an HT whose bank is NA.fsb like NA.xml (D17: nearest real level, else group
  left out; exhaust all NA = clear error). Taurus FH1 -> FM2 sound now converts (exhaust bank only: in-game check).
- R7 (appwork\fh): new CarUninstall.Horizon.cs SweepHorizon (car columns + relations above GameIdLimits, only rows nothing
  else points at); FH car zips now carry port_log.txt (wheel zip line). Port + uninstall on copies = disc DB row for row
  (FM4 / FM2 / FM3 routes, FH1 + FH2). Also: FM2 route drops the donor's orphan drivetrain / aero rows; FM4 -> FH2 drops
  the orphan CarClasses 7. Cars installed before today: rows go, converted wheel zip stays.
- FM2 -> FH engine / drivetrain id (appwork\fh): FreeOwnId = car id when free, else NextKey (Fm2CarPowertrain.Apply overload).
- Family ids (appwork\fh): FM3 -> FM4 and FM3 -> FH PortCarRow use FamilyIds.Map (LaFerrari body 5 -> 10; M5 -> FM4 7 / 37).
  Agent note: FM2 -> FM3 VeilSide body 11 (GT500) likely wrong (FM3 road Supras = 5 Coupe; the vote was won by JGTC Supras);
  Fm2CarData left unchanged, user decision.
- Wheel mips (appwork\mips): CarPort.WheelTextureMips / WheelZipMips shared; FM2 -> FM3 (Motorsport2WheelZip) and FM2 -> FM4
  (Fm2Source.StageWheel) now 1 -> 9 levels like the natives; FH output byte-identical.
- MANUAL.md mirror section: rear-view box + in-game confirmation added.
In-game pending: M5 FH sound, Taurus FM2 sound, FM2 uninstall + reinstall of an owned car, FH uninstall, FM2 -> FM3 / FM4 wheel blur.

2026-12-18 (uncommitted, bin\Debug built 22:42; work folder E:\DEV\fm4dev\DirectPorts\appwork\veilside):
- FM2 -> FM3 body type: `Fm2CarData.Apply` votes first among the shared cars with the same CarTypeID + FamilyModelID + FamilyBodyID, for an FM3
  target only (FM3 has body types of its own for racing cars). 242 shared cars, leave one out: 159 right before, 201 after (bodyrule.exe).
  VeilSide 11 -> 5 (user decision 2026-12-16), AUD_1_RS6_03 4 -> 21, Integra unchanged; one cell per car, every other file identical.
- Put into DEV for the in-game tests, ids unchanged: FM3 VeilSide 1734 (wheel zip with 9 mips, its manifest row, FamilyBodyID 5), FM4 RX-7
  ReAmemiya 1656 (wheel zip with 9 mips + manifest row; its car zip is the older one), FM2 Taurus 688 re-ported in place (engine 2191 kept,
  exhaust bank only). FM2 save garage checked: 0 cars with missing parts. Backups: backup_20261218_223656 and fm2_gamedb_before_taurus.slt
  (database only; the port's own backup is in bin\Debug\bak).
