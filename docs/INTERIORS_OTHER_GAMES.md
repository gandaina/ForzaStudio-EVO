# Shop parts, displays, seats and wheels: FM3, FH1 and FH2 against FM4 (2026-12-29, goal 22)

Read in the games' databases, model files and decrypted executables (static; nothing here was seen in game).
Sources: `ST02\perf\fm3\xex\fm3_base.exe`, `ST02\perf\fh\xex\fh1_base.exe`, `fh2_base.exe`; FM4's rules: `InteriorKit\RICERCA_XEX.md`.

| Rule | FM4 | FH1 / FH2 | FM3 |
|---|---|---|---|
| `List_UpgradeCarBodyWeight.PartsStringID` -> `List_PartsStrings` | yes | same table, same columns, same 136 texts | same; only 132 / 133 differ (`Hoody`, `Hoodz` instead of `hoodPSrace`, `hoodCIrace`) |
| Shop tables whose parts are read | Weight and ChassisStiffness included | same flags | same flags |
| `name,-name` (comma, minus = hide) | yes | yes; the show / hide function has FM4's very instructions | comma and minus read in the same way; the show / hide function was not identified |
| What turns with the steering | part name CONTAINS `steering_wheel` | same (strstr, passes 21 / 22) | same (strstr, passes 10 / 11) |
| Seats in the pass table | `seatL`, `seatR` 18 / 61 | same | not in the table: pass 0, as the car's own seats. A `seatLa` is treated as `seatL` is |
| Dash files | `<car>\digitalgauge\Dash_<car>.bgf` | same path | `Media\DigitalGauges\Dash_<x>.zip` through `Data_Car.GaugeID` -> `List_DigitalGauges` |
| Dash texture | 512 x 288 | same | same |
| `.fbf` version | 0x3EF | 0x3F0 (`DashToHorizon`) | 0x3EE (`Fm3Dash`) |
| Cars with a dash | 210 of 313 | FH1 94 of 173, FH2 103 of 216 | 186 rows of 415 |
| Gauges in the header | 15 | 15 | 4 (speed, tach, fuel, boost) |
| Beside each model file | - | `stripped_<name>.carbin`, to be rewritten with it | - |

- Steering axis: the 16 driver vectors are the same in all games, at another offset (`CabinParts.OtherDriverVectors`). Main file: every
  car has it. Cockpit: FM3 311 of 311, FH1 162 of 173, FH2 213 of 216. The cockpit wheel sits on it: median 0.3-0.4 mm.
- `steering_wheel` missing in the cockpit: FH1 15 cars, FH2 14 (they have it in the main file).
- What follows: FH1 / FH2 can take FM4's seats, wheels and displays with the same rows. FM3 can take seats and wheels the same way; a
  display there also needs a `GaugeID`, a `List_DigitalGauges` row and a zip in `Media\DigitalGauges`.

## Done with it

- E91: Add Boss Kit and Wheel Back On Its Axis for FM3, FH1 and FH2 (`UNTESTED.md`).
- E92: seats, steering wheel and displays (`GameForm.cs`). E93: New Part for FH1 / FH2. E94: Body Kit Pack.
- **Own dash and display together** (2026-12-31): on every car with a digital dash in the four games, both on the car's one page; seen in game on
  FM4's Abarth 500 only.
- **Gauge lights** (2027-01-01): FH's `cockpit_gauge_emissive` shaders read `interior_emissive_LOD0.xds` (512 x 512 DXT1), which FM2, FM3 and FM4 do
  not have. Every port into FH now makes it from the interior atlas; the night tint is not in any source file, so the window asks for it (**Night colour**).

Offline only: every car file of the three games (311 FM3, 179 FH1, 219 FH2) went through the display, the seats and steering wheel and New Part.
9 files have no cockpit, 29 cars have no `steering_wheel` for the display; no other failure. The pieces not touched stay as they were, except the
second steering wheel in the main model of the Abarth 500, removed on purpose as in FM4. Body kits: 140 cars (one in five) written, read back and
written again; the 2 traffic cars that failed had no `CameraOverrides` row (12 cars in all), fixed and tried again on 4 of the 12.
FM4: 9 cars, same files as before.

## Open

- FH: what the game uses `stripped_*` for is not known. Since E93 every model edit rewrites them.
- 15 FH1 and 14 FH2 cars have no `steering_wheel` in the cockpit: no display there (the editor says so and changes nothing).
- FM3: the show / hide function. Its official packs carry dashes as loose files in `media/DigitalGauges/<dash>/` and pictures in
  `media/UI/Textures/UI4/Dashboards/<car>/`; the mod pack does the same (not seen in game yet).
- FM3: the cockpit camera with more than one body.
