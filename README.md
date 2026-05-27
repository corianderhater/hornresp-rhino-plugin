# Hornresp Bridge — Grasshopper ↔ Hornresp

A Grasshopper (Rhino 8) plugin that drives the [Hornresp](https://www.hornresp.net/) loudspeaker
simulator from a Grasshopper graph: push design values in, run the simulation, and read results back —
so horn/loudspeaker designs can be swept and optimised parametrically.

> **Status: full pipeline implemented; needs one live end-to-end validation pass.**
> The plugin builds and loads in Grasshopper; the Core logic is unit-tested (12 tests, incl. parsing
> the real exported result file); and every step of the Win32 automation has been verified against a
> live Hornresp v60.10 — find form, post menu commands, click Calculate, and drive Hornresp's custom
> VB6 export form (proven by exporting a record). The result-curve export path is now known and coded:
> chart window → `File > Export > All Chart Data` → one file with all curves. **Remaining:** a single
> end-to-end run in the live app to confirm timing + that the generated record imports cleanly (the
> Import form is assumed analogous to the verified Export form). See [docs/window-map.md](docs/window-map.md).

## Why it works the way it does

Hornresp has **no API, COM, or command line**, and it's a **VB6 app that exposes nothing to UI
Automation**. But its windows, menus, buttons and text boxes are real Win32 objects, so the bridge
drives it entirely through the **Win32 API**:

- menus via `PostMessage(WM_COMMAND, id)`,
- buttons via `BM_CLICK`, text fields via `WM_SETTEXT`,
- dialogs are Hornresp's own VB6 forms (not common dialogs), found by enumerating the process windows.

Parameters are set by **importing a generated record file** (the form's parameter boxes are
caption-less). See [docs/window-map.md](docs/window-map.md) and [docs/record-format.md](docs/record-format.md)
for the full reverse-engineered map and file format.

## Architecture

Two projects: a Rhino-free Core library (testable, also runnable from a console spike) and a thin
Grasshopper shell.

```
src/HornrespBridge.Core/      net8.0-windows, no Rhino refs — models, IO, Win32 automation, session
  Model/      HornrespRecord, DriverParameters, HornSegment, ChamberParameters, RadiationSettings, ResultSet, ExportType
  Io/         HornrespImportSerializer, DriverFileParser, ExportResultParser
  Automation/ HornrespAutomationDriver, Win32Menu, Win32Controls, NativeMethods, HornrespWindowMap
  Config/     HornrespConfig
  HornrespSession.cs          orchestrates import → calculate → export → parse
src/HornrespBridge.GH/        net8.0-windows → .gha — components + Goo wrappers
spikes/AutomationSpike/       console harness to probe/drive Hornresp without Rhino
tests/HornrespBridge.Core.Tests/   xUnit (parsers, serializer, config)
samples/                      real captured Hornresp files (drivers, record, .dat)
docs/                         window-map.md, record-format.md
```

## Grasshopper components (tab "Hornresp")

- **Assemble Hornresp Record** — numeric inputs (driver T/S, horn segments S1–S5 / L12–L45 / F12–F45,
  chamber, radiation/amp) → a typed `Record`.
- **Driver From File** — parse a Hornresp `Drivers\*.txt` into T/S numbers.
- **Simulate (Hornresp)** — `Record` + `Config` + `Run` toggle → drives Hornresp and outputs `Result`.
  Run-gated and result-cached (only launches Hornresp when `Run` is true and inputs changed). v1 runs
  synchronously; `HornrespSession.RunAsync` exists for a later async-component upgrade.
- **Deconstruct Result** — `Result` → parallel Frequency / SPL / Impedance / Phase / Displacement lists.
- **Hornresp Config** — locate `Hornresp.exe` + Import/Export folders (auto-detects; persisted).

## Build

Requires the .NET 8 SDK (Rhino 8 runs plugins on .NET, and supports .NET 8).

```powershell
dotnet build HornrespBridge.sln -c Debug      # Debug also copies the .gha into %APPDATA%\Grasshopper\Libraries\HornrespBridge
dotnet test                                    # Core unit tests
```

In a Release/packaging build, use Yak (`yak spec` / `yak build`) to produce a `.yak` package.

## Probing / driving Hornresp without Rhino

The spike is the regression harness for the automation layer (and how the GUI was reverse-engineered):

```powershell
dotnet run --project spikes/AutomationSpike -- windows       # top-level windows (find the form)
dotnet run --project spikes/AutomationSpike -- menu          # Win32 menu tree + command ids
dotnet run --project spikes/AutomationSpike -- children      # form's child controls
dotnet run --project spikes/AutomationSpike -- form Export   # a child form's controls
dotnet run --project spikes/AutomationSpike -- exportrecord  # drive File>Export>Record, print it
dotnet run --project spikes/AutomationSpike -- run           # full bridge: import → calculate → export → parse
```

## Next steps

1. **One live end-to-end pass**: run the `run` spike (or the Grasshopper Simulate component) against a
   real Hornresp, confirm Calculate timing and that the generated record imports cleanly.
2. Confirm the **Import form** controls (assumed analogous to the verified Export form).
3. Optional: expose acoustical power / group delay (already in the export file); async Simulate
   component; derive horn segment areas/lengths from Rhino 3D geometry.
