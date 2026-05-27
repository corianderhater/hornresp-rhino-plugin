# Hornresp GUI automation map (v60.10)

Captured empirically with the `AutomationSpike` probes against the installed Hornresp
(`C:\hornresps\Hornresp\Hornresp.exe`). These are the facts the automation driver depends on
(`src/HornrespBridge.Core/Automation/HornrespWindowMap.cs`).

## The decisive fact: Hornresp is UIA-blind

Hornresp is a **VB6** application. UI Automation (FlaUI/`#32770`) sees the top window as a single
empty pane — menus, buttons and dialogs have **no UIA peers**. Everything is therefore driven through
the **Win32 API**:

| Action | Mechanism |
| --- | --- |
| Invoke a menu item | `PostMessage(WM_COMMAND, commandId)` to the form (`Win32Menu.PostCommand`) |
| Click a button | find child HWND by caption → `PostMessage(BM_CLICK)` (`Win32Controls`) |
| Set a text field | `SendMessage(WM_SETTEXT, text)` (`Win32Controls.SetText`) |
| Find a dialog | enumerate top-level windows of the process by title (`Win32Controls.TopLevelWindowsOfProcess`) |

(FlaUI was prototyped and then **removed** — it added dependencies but zero capability here.)

## Windows

`MainWindowHandle` / UIA return the **wrong** window (the `ThunderRT6Main` shell). The real UI is a
separate top-level window:

| Title | Class | Notes |
| --- | --- | --- |
| `Hornresp - Input Parameters` | `ThunderRT6FormDC` | **The form to drive.** Visible, owns the Win32 menu, 55 child controls. |
| `Hornresp` | `ThunderRT6Main` | Hidden VB6 shell — ignore. |
| `Export Hornresp Record` | `ThunderRT6FormDC` | Custom export form (NOT a `#32770` dialog). |
| `About Hornresp` | `ThunderRT6FormDC` | — |

**Resolve the form** = first top-level window of the process that is visible **and** owns a Win32 menu
(`Win32Menu.HasMenu`). This reliably picks the Input Parameters form.

## Menu command ids (File + Tools)

```
File
  New...                       2
  Open...                      3
  Editor...                    4
  Copy Driver           Ctrl+C 9
  Paste Driver          Ctrl+V 10
  Find...               Ctrl+F 14
  Sort                  Ctrl+S 15
  Import ▸ Hornresp Record...  17   ← used to load parameters
         ▸ Room Gain Profile...18
  Export ▸ Hornresp Record...  20   ← exports the RECORD (design), not result curves
         ▸ AkAbak Script...    21
  Exit                         29
Tools
  Radiation Angle...           31
  Horn Segment Wizard   Ctrl+W 32
  Loudspeaker Wizard... Ctrl+E 50
  Frequency Range ▸ 1 - 2000 Hz   105
                  ▸ 10 - 20000 Hz 106
  Options...                   111
```

`Win32Menu.FindCommandId(form, "File","Import","Hornresp Record")` resolves these by text (ampersands
and trailing `…` are ignored), so the ids above are a reference, not hard-coded.

## Input Parameters form — child controls

- **`&Calculate`** — `ThunderRT6CommandButton` → click to run the simulation.
- Navigation buttons: `&Previous`, `&Next`, `&Add`, `&Edit`, `&Delete`.
- ~40 **caption-less** `ThunderRT6TextBox` controls = the parameter fields, laid out in a grid.
  Because they have no captions, **setting parameters by importing a record file is far more robust
  than typing into them** — which is the approach the driver takes.

## Export Hornresp Record form — child controls

A custom VB6 form (not a file dialog). It saves **by name into the Export folder**:

- `ThunderRT6TextBox` (visible) — the export name. Set with `WM_SETTEXT`.
- `ThunderRT6ListBox` — existing records.
- Buttons `&Save`, `Cancel`, `&Delete`.

⚠️ **Filename validation**: typing certain characters yields a *"File name cannot contain …"* error,
and dismissing it can raise a VB6 *Run-time error '5'*. Use plain alphanumeric export names.

## Result export (resolved)

The web research was **wrong** that SPL/impedance/phase are exported from the Input form's
`File > Export` (that only does the record, id 20, or an AkAbak script, id 21). Result curves are
exported from the **chart windows that appear after Calculate**:

1. Click `&Calculate` on the Input Parameters form.
2. The result is shown in a **separate chart window** titled `Hornresp - <chart>` (e.g.
   `Hornresp - Acoustical Power`). The **Window** menu (present on every Hornresp window) lists the
   charts: `1 Input Parameters`, `2 Schematic Diagram`, `3 Acoustical Impedance`,
   `4 Acoustical Power`, `5 Electrical Impedance`, `6 Diaphragm Displacement`, `7 Phase Response`,
   `8 Group Delay`. (This menu is dynamic — populated only after Calculate.)
3. On a chart window, **`File > Export > All Chart Data…`** writes **every** curve to one file. (There
   is also `File > Export > SPL + Phase…` for a simpler 3-column file.)
4. The **`Export All Chart Data`** custom form (same shape as the record form) has a File Name text
   box, a list, `Save`/`Cancel`/`Delete`, and a **txt/csv** format combo (defaults to txt). It saves
   into the Export folder by name.

The driver therefore: finds the chart window (visible, has a menu containing `File > Export > All
Chart Data`, title ≠ "Input Parameters"), posts that command, drives the form (set name → Save), and
parses the file. Implemented in `HornrespAutomationDriver.ExportAllChartData` +
`Io/ChartDataParser`. The export format is documented in `record-format.md`.

> Window-menu items carry a leading number ("4 Acoustical Power"); `Win32Menu` strips it when matching.

## Still to confirm

- **Import form controls** — the `Export` form is verified; the `Import Hornresp Record` form is
  assumed analogous (name text box + accept button) but not yet inspected. Verify with
  `AutomationSpike` once an import is triggered, and confirm a generated record round-trips.
- **Calculate completion timing** — the driver currently uses a fixed settle delay; characterise the
  real post-Calculate timing and replace with explicit detection.
