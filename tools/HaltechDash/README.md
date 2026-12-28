# HaltechDash

Makes a Haltech iC-7 style page (1280x720) as the digital dash of a Forza Motorsport 4 car. It starts from the dash of the game's own
FLM09 (`CHE_55_FLM09_10.zip`, read from your copy of the game: no game file is in this folder) and uses the `Anark*` classes of the editor.

```
powershell -ExecutionPolicy Bypass -File build.ps1 -Game <FM4 folder> -Car TOY_SupraRZ_98 -Out <folder>
```

Needs a Debug build of Forza Studio EVO, XNA 3.1 and `texconv.exe` in `bin\Debug`. The tool is built in `obj\HaltechDash`.
The output (`dash_<car>.fbf/.bgf/.bsg` and 15 textures) goes in the car's `digitalgauge` folder. The game loads it when it is there; the
cockpit also needs a part whose name contains `interior` with a `digital_gauge` material to show it.

| File | |
|---|---|
| `build.cs` | the dash: gauges, bars, texts, lights, SHIFT strip |
| `check.cs` | the rules every dash of the game follows, channels, pictures |
| `render.cs` | preview of a dash; not built by `build.ps1` |
| `png\` | our pictures, ready to use |
| `draw.py` | draws `png\` again: `python -I draw.py png` (Pillow, Windows fonts Bahnschrift and Segoe UI) |

- Live: rpm, gear, speed, boost, fuel, lap times, position, lap, ABS / TCS / STM, shift lights.
- **Made up from the rpm**, as the game gives no figure: oil pressure, oil temperature, water temperature, battery.
- The rev scale is fixed: 9000 rpm, red from 7000 (drawn for the Supra RZ). For another car change `red` in `draw.py`, and
  `LONG_MAX_TACH` and `TMax` in `build.cs`. The SHIFT strip follows each car's own redline.
- Text is drawn by the game 4/3 of `size` high and colours come out darker (about v^1.75): both files make up for it.

Haltech is a trademark of its owner; this is a fan-made drawing, not affiliated with or endorsed by them.
