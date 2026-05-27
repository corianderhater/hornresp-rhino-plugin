# Hornresp record format (v60.10)

The import/export record format, captured verbatim by driving `File > Export > Hornresp Record`
(see `samples/import/default_record.txt`). This is the exact text Hornresp reads on
`File > Import > Hornresp Record`. Encoded by `HornrespImportSerializer`.

## Shape

- Plain text, lines of `Key = Value` (spaces around `=`).
- Sections are introduced by a `|HEADER:` line, with blank lines between groups.
- Numbers are 2-decimal (`350.00`), with `E`-notation for small/large magnitudes (`4.00E-04`).
- Section order (v60.10): ID/Comment → Radiation → Horn → Traditional Driver → Semi-Inductance →
  Damping → Passive Radiator → Chamber → Max SPL → Filling → Active Filter → Passive Filter →
  Equaliser → Status Flags → Other Settings.

## Two non-obvious rules

### 1. Horn segment length uses the flare-shape token as its key

Each of the 4 horn segments is four lines: `S{a}`, `S{a+1}`, `<length>`, `F{a}{a+1}`. The **length
line's key is the flare-shape token** (`Con`, `Exp`, `Par`, `Hyp`, …). An **unused** segment slot
uses the plain `L34`/`L45` key instead.

```
S1 = 80.00          ┐ segment 1: throat 80 cm²,
S2 = 350.00         │   mouth 350 cm²,
Con = 60.00         │   conical, length 60 cm,
F12 = 0.00          ┘   flare F12 = 0
S2 = 350.00         ┐ segment 2: 350 → 2400 cm²,
S3 = 2400.00        │   exponential, length 75 cm,
Exp = 75.00         │
F23 = 70.27         ┘   flare F23 = 70.27
S3 = 0.00           ┐ segment 3: unused →
S4 = 0.00           │   plain "L34" key
L34 = 0.00          │
F34 = 0.00          ┘
S4 = 0.00 … S5 = 0.00, L45 = 0.00, F45 = 0.00   (segment 4 unused)
```

The S-areas form a ladder shared between adjacent segments (segment 1's `S2` == segment 2's `S2`).

### 2. Radiation angle is written as a multiple of Pi

```
Ang = 0.5 x Pi      (0.5 = eighth-space; 2.0 = half-space, the usual default)
```

## Annotated default record (key fields)

```
ID = 55.30                              record id (Hornresp reassigns on import)
Comment = Default horn loudspeaker parameters

|RADIATION, SOURCE AND MOUTH PARAMETER VALUES:
Ang = 0.5 x Pi      Eg = 2.83      Rg = 0.00      Cir = 1.00

|HORN PARAMETER VALUES:                 (4 segment blocks, see above)

|TRADITIONAL DRIVER PARAMETER VALUES:
Sd Bl Cms Rms Mmd Le Re Nd              (Cms in E-notation, Nd integer)

|ADVANCED DRIVER … SEMI-INDUCTANCE:     Re' Leb Le Ke Rss        (0 = disabled)
|ADVANCED DRIVER … DAMPING:             Rms Ams                  (0 = disabled)
|PASSIVE RADIATOR:                      Added Mass
|CHAMBER PARAMETER VALUES:              Vrc Lrc Fr Tal Vtc Atc
Acoustic Path Length = 0.0
|MAXIMUM SPL …, |FILLING …, |ACTIVE FILTER …, |PASSIVE FILTER …,
|EQUALISER …, |STATUS FLAGS:, |OTHER SETTINGS:   (defaults; not modelled)
```

## What the serializer models vs defaults

`HornrespImportSerializer` drives these from the Grasshopper record: radiation (Ang/Eg/Rg), all
horn segments, traditional driver params + Nd, the semi-inductance advanced fields, and chamber
Vrc/Lrc/Vtc/Atc. Everything else (filling Fr/Tal, max-SPL, filters, EQ, status flags, other
settings) is emitted at Hornresp's captured defaults so the file is a complete, valid record.

> Note: the **import direction has not yet been round-trip-verified** in Hornresp (it needs the
> Import form's controls confirmed — see `window-map.md`). The serializer reproduces the captured
> export format, which is the same format Import consumes.

## Result export — "All Chart Data" format

Produced by a chart window's `File > Export > All Chart Data` (see
`samples/export/all_chart_data.txt` / `.csv`). One file holds every result curve as a named column.

- A **header row**, a blank line, then numeric rows.
- **TXT is tab-delimited, CSV is comma-delimited**; the decimal separator is always `.`. Column names
  contain spaces/parentheses, so rows are split on the delimiter only (never on spaces).
- Frequencies are log-spaced ~10 Hz → 20 kHz (~370 rows at the default resolution).

Columns (v60.10):

```
Freq (hertz)  Ra (norm)  Xa (norm)  Za (norm)  SPL (dB)  Ze (ohms)  Xd (mm)
WPhase (deg)  UPhase (deg)  CPhase (deg)  Delay (msec)  Efficiency (%)
Ein (volts)  Pin (watts)  Iin (amps)  ZePhase (deg)
```

`ChartDataParser` maps these to `ResultSet` curves by header name:

| ExportType | Magnitude column | Phase column |
| --- | --- | --- |
| `Spl` | `SPL (dB)` | `CPhase (deg)` |
| `Impedance` | `Ze (ohms)` | `ZePhase (deg)` |
| `Phase` | `CPhase (deg)` | — |
| `Displacement` | `Xd (mm)` | — |

(Acoustical impedance `Ra/Xa/Za`, group delay `Delay (msec)`, efficiency and drive `Ein/Pin/Iin` are
present in the file and can be exposed later.)

## Driver files (`Drivers\*.txt`) — a different, simpler format

Line 1 = driver name, then ordered `Key=Value` (or `Key = Value`). Keys repeat (`Le`, `Rms` appear
twice — the second belongs to the advanced lossy-inductance block, 0 when disabled), so the parser
reads positionally and takes the **first** occurrence of each core T/S key. Handled by
`DriverFileParser`.
