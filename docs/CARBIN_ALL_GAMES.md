# The .carbin format in every Xbox 360 Forza (FM2, FM3, FM4, FH1, FH2)

One description for the five games, written 2026-11-10. It joins what the project had measured game by game
(`FH_vs_FM4_CARBIN.md`, `CARBIN_FROM_XEX.md`, the FM3 and FM2 notes) with a 010 Editor template for FH2 car models
that was shared with the project (by Draff): the template names every field of the FH2 file, and its version checks
turned out to read FM3 and FM4 too. The templates are in `tools/010Templates`: Draff's `FH2_CarBin.bt`, and the ones
written on it for this project, `Forza360_CarBin.bt` (FM3, FM4, FH1, FH2 in one), `FM4_CarBin.bt` and
`FM2_CarBin.bt`. Open a `.carbin` in 010 Editor and run one of them on it. Every statement below was checked on all the `.carbin` files of the extracted games (car
zips, wheel zips, loose brakes), read to the last byte:

| Game | Files read | |
|---|---|---|
| FH2 | 5283 of 5283 | |
| FH1 | 4183 of 4183 | same versions as FH2 everywhere |
| FM4 | 4045 of 4045 | |
| FM3 | 3930 of 3930 | |
| FM2 | 785 of 789 | three wheels in a later form and one junk file are not read (section 4) |

In the program: `CarbinFormat.cs` (which game and kind a file is, the version table), `CarbinModel.cs` (FM3, FM4,
FH: read, edit, write), `Fm2CarbinModel.cs` (FM2: read and write byte for byte).

## 1. One object tree, five sets of versions

A carbin is a serialized object tree. Every object starts with a `u32` version and the game's reader branches on it,
so a newer game still loads the older form. The games differ only in the versions they write and in the fields those
versions add.

```
header            body (car), wheel or brake
ModelSettings     emitters (exhaust tips), driver anchors, LOD range, gauges, lighting, bones
Model
  DrawOrder       per LOD the transparent draw lists, then per LOD the opaque ones (u16 part, u16 mesh)
  Parts           physics, glass shards, name, vertex buffer, meshes, LOD0 vertex buffer, damage morphs
  MaterialSets, ShaderFileNames, MeshNames      three lists, empty in every file (the "24-byte trailer")
```

| Object | FM2 | FM3 | FM4 | FH1 / FH2 | What the version adds |
|---|---|---|---|---|---|
| Body header (first word of the file) | 2 | 1 | 2 | 5 | wheel lighting (4 x 16 floats) always; 2: rear-view mirror box; 3+: light flares. FM2's "2" is wheel lighting only |
| Wheel header | 1 | 2 | 3 | 3 | 2: brake pivot; 3: tyre extents (12 floats) |
| Brake header | 1 | 1 | 1 | 1 | nothing but the version |
| ModelSettings | 713 / 714 | 13 | 16 | 17 | 13: 4 gauges; 14: bone count; 15: bone names; 16: 15 gauges |
| Shader version (in ModelSettings) | - | 11 | 16 | 16 | |
| Part physics | 713 | 2 | 5 | 5 | 2: LOD0 vertex buffer; 4: bone weight count; 5: damage morphs |
| Mesh material settings | 1 | 2 | 3 | 3 | 2: RemoveFromShadow; 3: four UV transforms |
| Mesh | 3 | 2 | 2 | 2 | 2: mesh flags (FM2's 3 is from its own older numbering) |
| Vertex buffer | 2 | 2 | 2 | 3 | 3: buffer flags + sharing key |
| Index buffer | 3 | 3 | 3 | 4 | 4: buffer flags + sharing key |
| Bytes per vertex (car parts) | 60 | 40 (wheels 44, brakes 16) | 32 | 28 | |
| Model, DrawOrder, glass shards, part, emitter | 4, 4, 1, 1, 2 | same | same | same | |

Telling the games apart (`CarbinFormat.Identify`, 100 % on the files above): the ModelSettings version found after the
header. 713 / 714 = FM2, 13 = FM3, 16 = FM4, 17 = FH. The header is a wheel when the first word is 3 (72 bytes) or 2
(24 bytes) and a ModelSettings version follows it, a brake when the first word is 1 and the version is at offset 4,
otherwise a body.

## 2. Names: ours and the format's

`CarbinModel` grew from byte measurements, so its fields have working names. What they are:

| CarbinModel | In the format |
|---|---|
| `Type` (1, 2, 3, 5) | the header version: not a file type. The same number means different things per game (table above) |
| Head | header + ModelSettings |
| draw lists | DrawOrder: transparent pass first, then opaque |
| Section / SubSection | Part / Mesh |
| `Marker` | part physics version |
| `Unk1c` | mass, centre of mass (3 floats), detach damage, then two glass shard versions |
| arrays A / B | glass shards: vertices (vec4) and indices (u16) |
| `Pre[0]` | HasTransparentMeshes |
| `Lod` / `Lod0` | Vertices / VerticesLOD0 |
| `Post9` | damage morphs version, HasDamageMorphs (the "deformable" byte), first table version |
| `DamageLod` / `DamageLod0` | DamageMorph / DamageMorphLOD0 (4 bytes per vertex; wheels 16 bytes) |
| FH flag + ID before a buffer | BufferFlags (bit 0 KeyValid, bit 1 DataStripped) + SharingKey |
| FH `IndexWord` 2 ("stripped") | DataStripped: count and stride are there, the data is not |
| `Fixed56` | MaterialIndex + Unpacking (position offset, position scale, UV offset / scale) |
| 12 floats in the FM4 / FH wheel header | TireExtents: lip min x, lip max x, tyre min x, tyre max x, rim max radius, tyre max radius, two values each |
| 24-byte trailer | the three empty lists |

Light flare (FH body header, 27 to 32 bytes): position, direction (3 x int16), index, bulb type, location bits
(left, right, front, rear), function bits (headlight, taillight, brake, indicator, reverse), colour, size, texture
index; from version 4 a damage position, from 5 two fade angles.

## 3. Vertices

| Game | Stride | Layout |
|---|---|---|
| FH1 / FH2 | 28 | as FM4 with a 4-byte lighting tail (SNORM8) |
| FM4 | 32 | position 4 x int16 (unit direction, radius / S), UV0, UV1 (u16), tangent frame quaternion (4 x int16), lighting SH0 (4 x SNORM16) |
| FM3 | 40 | position 4 halves (unit direction, radius), UV0, UV1 (halves), normal 11:11:10, lighting (8 bytes), **damage word (+28)**, normal change of the deformed vertex (+32, 11:11:10 with range +-2: normal + value is unit on 99 % of 39.8 M words, but no FM3 car vertex shader reads it), bitangent 11:11:10. Wheels (44 bytes): after the lighting, rim morph word (+24; LOD 0 buffer of 139 of 389 wheels; 3FF = none): move in metres = 2 * y * (x, +sqrt(1 - x^2 - z^2), z), i.e. the middle value is the signed length, not a direction component; it rebuilds the FM4 / FH 16-byte table within 2 mm on 96 % of 849 118 vertices), its normal change (+28), float 1.0, a second direction + normal change pair (3FF / 0 on 99.9 %) |
| FM3 | 44 / 16 | wheels / brakes: position, UV0, normal (+ lighting and 20 bytes on wheels) |
| FM2 | 60 | position 4 halves, UV0 (sign bit + signed 15-bit magnitude / 1310.72, `ForzaVertex.Fm2Uv`), UV1 (always 0), normal 11:11:10, **damage word (+20)**, normal change of the deformed vertex (+24, as FM3 +32; 97 % unit on 8.2 M words; the FM2 shader uses it: normal + 2k x word), lighting 16 x SNORM16 |

FM2's lighting is 16 values whose mean size falls in steps of 1, 3, 5, 7 values (0.44 / 0.21-0.27 / 0.08-0.13 / 0.03):
baked spherical harmonics, bands 0 to 3. FM4 keeps only the first four (its SH0: a level and a direction).

## 4. FM2

The same tree in its oldest form (`Fm2CarbinModel`):

- ModelSettings ends after the driver anchors (version 1: 6 vec4). No LOD range, gauges, lighting values or bones.
- **No part has vertices of its own.** Every part's vertex buffer is empty; the vertices of all parts are in two
  buffers after the part list. A part with HasTransparentMeshes = 1 uses the first, the others the second.
- Each part stores `FirstVertex` and `LastVertex` (u16) of its range in that buffer. Mesh indices count from
  FirstVertex: the highest index is LastVertex - FirstVertex on all 11057 parts, and the ranges follow each other in
  part order.
- A mesh is: material settings version 1, mesh version 3, material name, primitive (6 strip, 0xFFFF restart), LOD
  (1 to 5), index buffer. No material index, unpacking data or mesh flags.
- No LOD0 buffer and no damage morph tables: the damage word is inside the vertex.
- A filled vertex buffer has the marker `000DECAF` before and after its data.
- The file ends after the second buffer: no material / shader / mesh name lists.
- LOD count: 5 on cars and wheels, 1 on brakes. Brakes and wheels have the same header (first word 1).

Not read: `5zigen_hyper_5zr_02`, `enkei_rs5`, `mht_crossover_wheel` (wheels with ModelSettings 3 or 4 and part
physics 3: a later form, between FM2 and FM3), `brakes\Circle01` (junk), and the decal carbins of `Livery.zip`
(another kind of file). One wheel (`por_550_56`) has ModelSettings 713 and reads the same.

## 5. The damage word

Four bytes per vertex of a deformable part. Every game packs three signed fields the same way: **X in bits 0-10, Y in
bits 11-21, Z in bits 22-31** (Xenos format 10_11_11, signed normalised: x, y = field / 1023, z = field / 511).

**What the game does with it (read from the car vertex shaders, 2026-12-10).** The word is the **move of the vertex
when its place is fully crushed**, in metres, car space. The shader adds `k x move` to the position, k = the crush at
that place (0 to 1). Two encodings of the same move:

| Game | Where | Move | k | Extra word |
|---|---|---|---|---|
| FM2 | vertex +20 | `2y (x, +sqrt(1 - x^2 - z^2), z)` | one value per part (`damageAmount`), no grid | +24: deformed normal = normal + 2k x word (normal only) |
| FM3 | vertex +28 | `2y (x, +sqrt(1 - x^2 - z^2), z)` | trilinear grid in a cage around the car (`c_CageWidth/Height/Length`), clamped by `damageClamps.x/.y` | +32: read by no car vertex shader |
| FM4 | DamageLod / DamageLod0 (vf90) | `2y (x, +sqrt(1 - x^2 - z^2), z)` | trilinear grid, clamped, x `damageClamps.w` | none |
| FH1 / FH2 | DamageLod / DamageLod0 (vf90) | `2 (x, y, z)` | as FM4 | none |

So FM2 / FM3 / FM4 store a unit direction turned to Y >= 0 with the **signed half length in y**; FH (the effects'
`vsNewDamageFormat`) stores the move itself. "Does not move": FM `000003FF` (x 1, y 0), FH `00000000`.
FM2 keeps its shaders inside `default.xex` (no .fxobj). Tools and outputs: `E:\DEV\fm4dev\DirectPorts\damage`
(README.md; `xenos2wgsl.exe` as disassembler).

**On the same car the games hold the same move** (same position vertices, both moving):

| Pair | Same direction (cos > 0.9) | Length ratio (median) |
|---|---|---|
| FM4 / FH1 (8 cars), FM4 / FH2 (8 cars) | 94-99 % | 1.00-1.02 |
| FM3 / FM4 (12 cars) | 98.5-99.9 % (86-97 % bit-identical) | 1.00 |
| FM2 / FM3, FM2 / FM4 | 93-98.6 % | 1.00 |
| FH1 / FH2 (6 cars) | 95-97 % bit-identical | - |

The outliers are cars whose damage was re-made in one game (FOR_TaurusSHO_10 in FH, FER_Enzo_02 in FM4, F50 / E46 M3 /
F40 between FM2 and the later games), not another formula.

**Conversion (`ForzaStudio\DamageWords.cs`):** FM2, FM3 and FM4 words copy as they are. FH -> FM: L = |move|,
s = sign(move.Y): x = s move.x / L, z = s move.z / L, y = s L / 2 (L = 0 -> `000003FF`); FM -> FH: (x, y, z) = move / 2.
Round trip error 0.2-1.5 mm on average. Ports from FH convert the words (`ConvertHorizonToMotorsport4`, `[Damage]
Words = convert`, default since 2026-12-10); `donor` / `donorcar` (`CarbinModel.BorrowDamageWords`) are still there.

What k is in game (the grid values, the cage size, `damageClamps`) is set by the CPU: the same stored move gives the
same shape, but the strength may differ between the games (FM3 has no `.w` scale, FM2 no grid).

History, now explained: until 2026-12-10 these notes read the FM word as "a direction with a weight" and the FH word as
"a crushed offset". The "sign with no rule" (same line, opposite way on 42 %) was the FM sign carried by y. The
conversion tried on 2026-11-10 (FH1 DLC Ford GTX1) wrote FH offsets as plain unit vectors: every vertex got a move of
1-2 m and the car exploded on a crash. Until 2026-11-10 the FH word was also read one bit off.

Wheels use the same slot with 16 bytes per vertex: two positions as halves (y / L, x / L, L, z / L), the rim at its
largest size and the vertex itself (see the wheel notes in `FH_vs_FM4_CARBIN.md` and `TODO.md` topic 10).

**Shape of the LOD 0 rim morph (FM4, 273 wheels, tyre models `tire*` left out; 2026-11-27):** the move is radial only
(no X move, no sideways move): target radius = r x (1 + w (k - 1)), with k = (Rmax + 0.1301) / Rmax = 1.67 and Rmax
the largest YZ radius of the LOD 0 buffer (0.194). Two styles, not tied to the material or to car / aftermarket wheels:

| Style | Wheels | w | Error of the uniform rule (`MakeWheelMorph`) |
|---|---|---|---|
| uniform | 125 | 1 everywhere | radius error per wheel median 0.2 mm |
| hub at half | 148 | 0.47 up to r_a (median 0.063 m, 10-90 % 0.052-0.096), linear to 1 at r_b (median 0.099 m, 0.058-0.156) | median 4.8 mm, worst 29 mm: the hub is drawn up to ~2 cm too large at the largest rim size |

The hub rule with r_a and r_b measured per wheel fits within 0.7 mm (median); one fixed hub rule (0.47 / 0.065 /
0.120 m) gives 2.4 mm on the hub wheels but 5.6 mm on the uniform ones, so no single rule fits both. Not explained:
`kia_ceed_11` (61 mm) and `nis_skyline2000gtr_71` (74 mm). FM3 car wheels: 27 of 276 carry the morph word, FM3
aftermarket wheels 112 of 113; FM2 none. Harness: `fm4dev\CarbinBT\supra3\tool\wm.exe <Games> list | shape | mats`.

**FM3 -> FM4 port (2026-11-27, `CarbinModel.Motorsport3WheelMorph`):** an FM3 wheel with the morph word gets its LOD 0
target from the word, and the uniform scale where the two are within 3 mm (the uniform one is exact on the uniform
wheels, the word is 2 mm-stepped). Such a wheel always has a morph, also when `Lod0MorphScale` would call it true size
(5 small rims: inner rim less than 2 cm above 0.194; before, they got no morph at all). Offline on all 389 FM3 wheels
(`supra3\tool\wm3\wm3.exe`, app code, nothing written): 139 / 139 with the word converted from it; against the FM4
wheel of the same name (128 wheels, 849 387 vertices) mean 0.64 mm, 97.2 % within 2 mm, where the uniform scale gives
4.02 mm, 72.4 %. Not done: the other way (FM4 -> FM3 wheels could write the word).

## 6. Towards "every game to every game" (goal 18)

One reader and one writer per game. What this document gives each of them:

| Game | Reader | Writer | Still missing for a writer |
|---|---|---|---|
| FM4 | `CarbinModel` | `CarbinModel` | - |
| FH1 / FH2 | `CarbinModel` | bytes round trip; no FM4 -> FH conversion | versions and stride from the table, buffer flags + sharing keys, light flares in the header, damage words written in FH form (`DamageWords.MotorsportToHorizon`, exact; section 5) |
| FM3 | `CarbinModel` (opt-in) | `CarbinModelToMotorsport3` | - |
| FM2 | `Fm2CarbinModel` (bytes and structure; positions and damage decoded) | bytes round trip; no conversion | building the two shared buffers from parts (ranges, relative indices), the 60-byte vertex (UV0 rule, 16 lighting values; the +24 normal-change word is written 0 by `FromMotorsport4` since 2026-11-27), FM4's LOD 0 has no place |
