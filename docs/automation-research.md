# Automating Hornresp's UI — a survey of approaches

Deep-research write-up of every realistic path to drive Hornresp v60.10 from outside.
Scope: alternatives to the current Win32-message driver (and why we landed there).
Companion to [window-map.md](window-map.md), which is the as-built map of what the driver actually
does today.

> **TL;DR.** Hornresp is a VB6 (Thunder) app with no API, no command line, no COM, and (the
> non-obvious one) **no accessibility surface** — UIA / FlaUI / WinAppDriver / Inspect.exe see the
> whole window as a single empty pane. Its controls are nonetheless real Win32 HWNDs, so the only
> robust automation tier is **raw Win32 messages**: `PostMessage(WM_COMMAND, id)` for menus,
> `BM_CLICK` for buttons, `WM_SETTEXT` for text boxes, top-level-window enumeration for its custom
> VB6 forms. Everything below is essentially a sanity check that no easier tier exists.

---

## 1. What we are automating

Hornresp v60.10 is a single-instance, GUI-only loudspeaker simulator written in **Visual Basic 6**.
The `Hornresp.exe` binary depends on `MSVBVM60.dll`. Relevant facts established empirically
(see [HornrespWindowMap.cs](../src/HornrespBridge.Core/Automation/HornrespWindowMap.cs) and the
results captured in [window-map.md](window-map.md)):

- **No public API.** No COM/ActiveX server registration, no `--something` command-line, no
  inter-process pipe, no scripting host. The author (David McBean) has declined community
  requests for one for years.
- **No accessibility tree.** The main window is `ThunderRT6FormDC`; its children are
  `ThunderRT6CommandButton`, `ThunderRT6TextBox`, `ThunderRT6Label`, `ThunderRT6ListBox`. UIA
  reports the form as a single `Pane` with zero children — see §2 for why.
- **Real Win32 controls.** `EnumChildWindows` returns ~55 child HWNDs on the input form. They
  respond to standard window messages (`BM_CLICK`, `WM_SETTEXT`, `WM_LBUTTONDOWN`+`WM_LBUTTONUP`,
  `LB_GETCOUNT`, etc.) and to `WM_COMMAND` posted to the parent form via a menu id resolved with
  `GetMenu`/`GetSubMenu`/`GetMenuItemID`.
- **Two output channels.** The only durable way to extract data is through Hornresp's own
  file-based exports: `File > Export > Hornresp Record` (the input model) and a chart window's
  `File > Export > All Chart Data` (the result curves). Pixel-reading is unnecessary because both
  exist.
- **Quirks that shape any driver.** The `ID` field is a format-version stamp (must be `55.30`,
  not `1.00`, or Calculate crashes the process). Import's `Open` button is disabled until a list
  item is *clicked* (selection by `LB_SETCURSEL` alone is not enough — VB6 needs the synthetic
  `WM_LBUTTONDOWN/UP` so it fires its list `Click` handler). Calculate raises an info `#32770`
  ("Air Chamber Resonances") that blocks the chart from appearing. Calculate opens the *Schematic*
  chart, which has no exportable data — the driver switches it to *Acoustical Power* via the
  Window menu before exporting. The system-type field is cycled by *double-clicking* a label, not
  a combo box.

These quirks already kill several theoretical approaches before we evaluate them.

---

## 2. Why UI Automation is a dead end (the root cause)

This is worth nailing down because every modern automation library (WinAppDriver, Appium, FlaUI,
PowerShell `System.Windows.Automation`, Power Automate's "UI elements") sits on top of UI
Automation. If UIA is blind to Hornresp, all of them are.

**Two interlocking reasons VB6 is UIA-blind:**

1. **The Thunder runtime never implemented `IAccessible`.** VB6 shipped in 1998; MSAA 1.0 shipped
   late 1997. Microsoft never retrofitted accessibility into `MSVBVM60.dll`, so a `ThunderRT6*`
   window's `WndProc` returns 0 from `WM_GETOBJECT(OBJID_CLIENT)`. There is no `IAccessible`
   vtable to bridge.
2. **OLEACC's default proxies are a class-name whitelist.** When a window returns 0 from
   `WM_GETOBJECT`, Windows falls back to `oleacc.dll`'s "Default Proxies for Standard Controls",
   which match by exact class name: `Button`, `Edit`, `Static`, `ListBox`, `ComboBox`,
   `SysListView32`, `RichEdit*`, `#32770` (dialog), etc. The table does *not* sniff behaviour —
   `ThunderRT6CommandButton` is not `Button`, so it gets the generic HWND proxy: role
   `ROLE_SYSTEM_CLIENT`, no name, no value, no children. There is no supported way to register a
   custom class against an existing proxy.

UIA's MSAA bridge (`UIAutomationCore.dll` wrapping `IAccessible` as `IRawElementProviderSimple`)
needs a non-trivial `IAccessible` to bridge from. With Thunder returning the generic proxy, the
bridge surfaces a bare `Pane` and walks no children — exactly what Inspect.exe shows. There is no
fix at the consumer side; the missing piece is an `IAccessible` server inside the target process.

**Practical consequences for the survey:**

- Anything UIA-based: ruled out (§4.3, §4.11).
- `AccessibleObjectFromWindow` returns `accRole = CLIENT`, no usable children. `accDoDefaultAction`
  on a Thunder button does nothing useful. MSAA gives no win over raw Win32 here (§4.4).
- Raw HWND enumeration + window messages is the floor we have to build on.

*Sources: Microsoft Learn — "UI Automation and Microsoft Active Accessibility", "MSAA to UI
Automation Proxy", "Default Proxies for Standard Controls", "WM_GETOBJECT message",
"AccessibleObjectFromWindow function".*

---

## 3. The five usable automation tiers

Every approach below sits in one of five tiers. The current driver lives in tier 2; tier 1 is a
fantasy for Hornresp; tiers 3–5 are real but worse.

| Tier | Mechanism | Works on Hornresp? | Used today? |
|---|---|---|---|
| 1 | Documented API / COM / CLI | **No** — Hornresp exposes none | n/a |
| 2 | Win32 window messages (HWND + `PostMessage`) | **Yes** | **Yes** ([HornrespAutomationDriver.cs](../src/HornrespBridge.Core/Automation/HornrespAutomationDriver.cs)) |
| 3 | Accessibility frameworks (UIA / MSAA) | **No** — see §2 | No |
| 4 | Synthetic input (SendInput / coordinate clicks) | Yes, fragile | Only as last-resort, not yet wired up |
| 5 | In-process invasion (Detours / Frida / memory) | Yes, expensive | No |

Image recognition and OCR are read-side variants of tier 4 (they choose coordinates from pixels
instead of HWND geometry). They are evaluated together in §4.5–4.6.

---

## 4. Approaches surveyed

### 4.1 Scripted Win32 wrappers — AutoHotkey, AutoIt

`ControlClick`, `ControlSend`, `ControlSetText`, `WinMenuSelectItem` — both AutoHotkey and AutoIt
wrap exactly the same Win32 primitives the current driver uses. Internally `ControlClick` sends
`WM_LBUTTONDOWN`/`UP` via `PostMessage`; `ControlSetText` is `WM_SETTEXT`; `WinMenuSelectItem`
walks `GetMenu`/`GetSubMenu`.

- **For VB6/Hornresp:** Works (this is the de facto automation route for legacy Win32 apps in
  the AutoIt community), but offers no capability beyond the current driver.
- **Use case:** rapid scratchpad for *discovering* class names and message responses on a new
  Hornresp build, via AutoIt's Window Info / AHK's Window Spy. Both tools are stronger
  *inspectors* than they are *runtimes* — Spy++ + the existing `AutomationSpike` console
  effectively cover the same ground.
- **Why not adopt as the driver:** scripting-language lock-in, no in-process call from a
  Grasshopper component, sub-process round-trip per call, and we'd be reinventing a strongly-typed
  thin C# layer over P/Invoke that already exists.
- **Verdict:** keep AHK / AutoIt as a one-off RE tool; do not rewrite the driver in either.

*Sources: AutoHotkey v2 docs (ControlClick remarks); AutoIt3 helpfile; longstanding "VB6 ThunderRT6"
threads in the AutoIt forums.*

### 4.2 .NET P/Invoke (the current approach)

Raw `user32`/`kernel32` from C# 8 with `LibraryImport` or `DllImport`. The driver enumerates
top-level windows via `EnumWindows`, descends with `EnumChildWindows`, identifies the input form
as "the visible top-level whose menu contains File > Import > Hornresp Record"
(see [HornrespAutomationDriver.FindInputForm](../src/HornrespBridge.Core/Automation/HornrespAutomationDriver.cs#L226-L236)),
posts menu commands via `WM_COMMAND`, and drives buttons / text boxes / list boxes with
`BM_CLICK` / `WM_SETTEXT` / `LB_*`.

- **Strengths shown in practice:**
  - In-process, synchronous, strongly typed, testable without Rhino (the `AutomationSpike`
    console is the regression harness).
  - HWND identification is **text-based, not numeric** — `Win32Menu.FindCommandId` resolves
    menus by text path (and the menu-id table in [window-map.md](window-map.md) is a reference,
    not a contract). This survives id reshuffles in future Hornresp builds.
  - The form is identified by *behaviour* (does its menu contain `File > Import > Hornresp Record`),
    not by HWND or position, which survives the VB6 `ThunderRT6Main` vs `ThunderRT6FormDC`
    distinction that defeats `Process.MainWindowHandle`.
- **Weaknesses:**
  - Race conditions absorbed with `Thread.Sleep`. The post-Calculate delay is a fixed
    `Thread.Sleep(700)` plus an MB-dismissal loop — there is no explicit "calculation finished"
    signal. The polish note in window-map.md flags this.
  - Foreground required for the synthetic mouse messages used on the system-type label. Multiple
    Hornresp processes cannot share the same desktop session without arbitration.
  - VB6 sometimes ignores `BM_CLICK` and needs the full down-up-dblclk-up sequence (handled in
    [Win32Controls.DoubleClick](../src/HornrespBridge.Core/Automation/Win32Controls.cs#L119-L127)).
- **Verdict:** correct floor for this app.

### 4.3 UIA stack — WinAppDriver, Appium, FlaUI, PowerShell UIA, Power Automate Desktop

All of these are UIA clients. WinAppDriver is a Selenium-style HTTP wrapper over UIA (and has been
near-dormant since 2022 — see github microsoft/WinAppDriver issues); Appium 2's
`appium-windows-driver` is the actively-maintained fork. FlaUI is a managed UIA wrapper. PowerShell
`System.Windows.Automation` is .NET's UIA assemblies. Power Automate Desktop's "UI elements" use
UIA selectors.

- **For VB6/Hornresp:** all see one empty `Pane`. Selectors degrade to coordinate clicks via
  `mouse moveto`, which is strictly worse than tier 4.
- The earlier spike confirmed this: FlaUI was prototyped and removed because it added
  dependencies and zero capability ([window-map.md](window-map.md) §"The decisive fact").
- **Verdict:** not viable for any Hornresp surface — including the chart windows, whose drawing
  area is a single client rectangle with no UIA children either.

### 4.4 MSAA / `IAccessible`

The older COM accessibility API. `AccessibleObjectFromWindow(hwnd, OBJID_CLIENT, ...)` returns an
`IAccessible` that — for standard window classes — exposes `accName`, `accValue`, child
enumeration, `accDoDefaultAction`.

- **For VB6/Hornresp:** per §2, ThunderRT6 controls return the generic OLEACC proxy:
  `accRole = CLIENT`, no children, no `accDoDefaultAction` semantics. `accName` is usually empty;
  `accValue` typically falls back to `WM_GETTEXT` — which we already have.
- A 30-minute probe with **AccEvent.exe** against `ThunderRT6FormDC` is the cheapest way to
  rule it out conclusively per Hornresp version. (We have not run that probe yet — if it ever
  shows useful events streaming from individual buttons, MSAA becomes a candidate for reading
  state without `WM_GETTEXT` round-trips. Not expected.)
- **Verdict:** no upside over raw Win32; do not depend on it.

### 4.5 Image-recognition automation — SikuliX, PyAutoGUI + OpenCV, Microsoft Power Automate image actions

Screenshot the screen, template-match a reference PNG of the button, click at the match centre.
SikuliX wraps OpenCV+Tesseract; PyAutoGUI uses `pyscreeze`+OpenCV.

- **For VB6/Hornresp:** completely UI-agnostic — works on canvas-drawn controls including the
  chart windows. But it's only relevant where the HWND approach **doesn't** work, and on
  Hornresp the HWND approach works for every interactive surface.
- **Real use case:** post-export sanity check — *did a chart actually render?* — but the export
  file's existence + parseability already proves that.
- **Cost:** brittle to DPI, theming, font smoothing; needs foreground + on-screen; ~50–200 ms
  per match; curated reference images per Hornresp version.
- **Verdict:** worth keeping in the back pocket if a future Hornresp build replaces ThunderRT6
  controls with owner-drawn ones. Otherwise no.

### 4.6 OCR — Tesseract, Windows.Media.Ocr, PaddleOCR

The only way to read values that exist as drawn pixels (chart axis labels, cursor SPL readout).

- **For VB6/Hornresp:** *never necessary* because `File > Export > All Chart Data` writes every
  per-frequency point as exact text. OCR's error rate would be a regression.
- **Verdict:** not applicable.

### 4.7 Synthetic global input — `SendInput`, `keybd_event`, `mouse_event`, InputSimulator

Inject events into the system input queue. Indistinguishable from a real user; bypasses every
custom-drawn control that ignores window messages.

- **For VB6/Hornresp:** the current driver is one message away from needing this in two places:
  - The system-type cycle, where `BM_CLICK` is silently ignored and we synthesise
    `WM_LBUTTONDOWN/UP/DBLCLK/UP` directly to the label HWND. That works today; if it ever
    stops working (e.g. VB6 ignores synthetic messages from a hidden cursor), `SendInput` is the
    next step.
  - The import-list selection, where `LB_SETCURSEL` doesn't fire the VB6 `Click` handler.
- **Cost:** steals the user's keyboard/mouse, breaks when the screen locks or RDP disconnects,
  blocked by UIPI across integrity levels.
- **Verdict:** fallback only, foreground-guarded, used surgically per stubborn control. Not the
  primary driver.

### 4.8 DLL injection / detours / Frida

Inject a payload into `Hornresp.exe`; intercept Win32 calls, patch the VB6 P-code interpreter
(`msvbvm60!EbExecute*`), call internal compute functions directly, or expose an in-process RPC
(named pipe / TCP) callable from outside. Tools: Microsoft Detours, MinHook, EasyHook, Frida
(`frida-trace`, `Interceptor.attach`), API Monitor (rohitab) for recon.

- **Strengths if pursued:**
  - Direct invocation of the calculation engine — no UI driving, no foreground requirement, no
    schematic→data-chart dance.
  - Subscribe to a "calculation finished" event instead of polling.
  - Run multiple instances headless (one Hornresp process per parameter sweep).
- **Costs:**
  - Heavy up-front RE; brittle across Hornresp versions; AV/EDR flags injection.
  - 32-bit Hornresp + 64-bit Rhino host = need an x86 helper process to do the injection.
  - Licence: Hornresp is freeware-donationware. Redistributing instrumented or patched binaries
    needs the author's consent; in-process hooking of an unmodified install for personal use is
    legally ambiguous in many jurisdictions.
- **Verdict:** strategic option only if/when truly headless parallel sweeps become a hard
  requirement that the UI cannot meet. Not justified today.

### 4.9 P-code decompilation — VB Decompiler, IDA + `vb.idc`, Ghidra

VB6 forms compile either to **P-code** (interpreted by the runtime) or to native code, but in
either case the form metadata, event handler names, and string constants survive. *VB Decompiler*
(GPcH Soft) reconstructs `.frm` forms and event handlers from VB6 binaries. The TMM calculation
could in theory be re-implemented natively from the decompiled source.

- **Verdict:** redistribution licence is the blocker, not the technology. Keep as a side path —
  *understanding* the calculation in private to verify a third-party implementation is one thing;
  shipping a derived work is another. Not an operational option for this plugin.

### 4.10 Process memory reading — `ReadProcessMemory` over VB6 form state

Locate the VB6 form object in the target process, walk its variable map, read `Double`
parameter fields without `WM_GETTEXT` round-trips. Tools: Cheat Engine for offset discovery,
`SystemInformer`/`ProcessHacker`.

- **For VB6/Hornresp:** lower-cost cousin of §4.8 with the same legal/maintenance caveats. Offsets
  are version-specific.
- **Verdict:** not warranted — File > Export > Hornresp Record already gives authoritative
  parameter state.

### 4.11 Inspection tools (passive — for RE, not runtime)

Pure observation tools. None are a runtime, all are needed at some point in development.

| Tool | What it sees on Hornresp | Useful for |
|---|---|---|
| **Spy++** (ships with VS) | Every ThunderRT6 HWND + the live message stream | The source of truth for the current driver; first stop when behaviour changes |
| **Winspector / WinLister** | HWND tree (freeware) | Lightweight Spy++ substitutes |
| **AccEvent.exe** (Win SDK) | MSAA event stream | One-off probe to confirm §4.4 |
| **Inspect.exe** (Win SDK) | UIA tree — single empty `Pane` | Confirms §2 |
| **FlaUInspect** | UIA tree in WPF | Same blindness as Inspect.exe |
| **API Monitor** (rohitab) | Every Win32 call made by Hornresp | When a control silently ignores a message — see whether VB6 is subclassed |

The existing [AutomationSpike console](../spikes/AutomationSpike/Program.cs) is functionally the
project's own Spy++ — `windows`, `menu`, `children`, `form <title>`, `probe <id>` cover the same
ground. Keep it; extend it instead of adopting a new inspector.

### 4.12 Hornresp community ecosystem

- **No public scripting / COM / API.** Author has declined the request repeatedly on the
  diyaudio.com Hornresp mega-thread.
- **No published third-party automation library.** What surfaces in the diyaudio thread is
  one-off AutoHotkey macros for batch parameter sweeps — same tier as §4.1.
- **AkAbak Script export** (File > Export > AkAbak Script): writes a portable text netlist for
  the AkAbak BEM/lumped-element simulator (driver, horn segments, ducts, radiators). One-way:
  Hornresp does not import AkAbak back. AkAbak itself is a separate paid app. But the script is
  a **lossless text snapshot of a Hornresp model** that diffs cleanly in Git — potentially a
  better regression fixture than the `.txt` Record format. Worth a small spike: capture an AkAbak
  script for each canonical record and add it to `samples/`.
- **Other built-in exports we are not using:** Save Diagram (image of a chart), Print, the
  Loudspeaker Wizard's CSV output. None unlock new data — the chart export already includes
  every curve.

---

## 5. The current driver — what's working, what's exposed

Mapping each section above onto the codebase:

- **Tier-2 floor:** all of [HornrespAutomationDriver.cs](../src/HornrespBridge.Core/Automation/HornrespAutomationDriver.cs),
  [Win32Menu.cs](../src/HornrespBridge.Core/Automation/Win32Menu.cs),
  [Win32Controls.cs](../src/HornrespBridge.Core/Automation/Win32Controls.cs),
  [NativeMethods.cs](../src/HornrespBridge.Core/Automation/NativeMethods.cs).
- **Tier-4 fallback embedded inside tier 2:** the synthetic
  `WM_LBUTTONDOWN`/`UP`/`DBLCLK` sequence on a label HWND in
  [Win32Controls.DoubleClick](../src/HornrespBridge.Core/Automation/Win32Controls.cs#L119-L127)
  and on a list item in
  [Win32Controls.ClickListItem](../src/HornrespBridge.Core/Automation/Win32Controls.cs#L83-L112).
  Both are surgical: they target a single HWND with `PostMessage`, *not* the screen with
  `SendInput`, so they don't steal the cursor — but they share `SendInput`'s rationale (some VB6
  controls ignore semantic messages, you have to forge the raw input sequence).
- **Tier-4 proper:** not yet wired up. If `BM_CLICK` ever stops working on a tougher button —
  e.g. a chart's Print button — `SendInput` with a foreground guard is the next thing to try.
- **Tier-3 (UIA):** absent by design.
- **Tier-5 (injection / memory):** absent.

Known gaps in the current driver, ranked by likely return:

1. **Explicit Calculate-completion detection** to replace `Thread.Sleep(700)` + dismissal loop.
   Most promising: poll for the first chart window's appearance (we already locate it), or watch
   for the Window menu gaining `Acoustical Power` as a child item.
2. **Multi-instance arbitration.** Hornresp is single-instance per `Hornresp.exe` launch; the
   driver assumes one. A parameter sweep that wanted 4-way parallelism would need either §4.8
   (Frida + headless) or 4 separate desktops / sessions. Out of scope today.
3. **Version drift.** The menu-id table in window-map.md is documentation, not a contract — the
   driver resolves by text path. But the list of **system-type label tokens** (`Nd`, `Cir`,
   `OD`, `BP`, `ML`, `TL`, `TH`) is hard-coded; if a future Hornresp adds a topology, the cycle
   will overshoot. Cheap fix: snapshot the *set* of tokens we cycle through, not just the target.

---

## 6. ThunderRT6 specifics worth knowing

Distilled from the RE work in this repo plus public references:

- **"Thunder"** was Microsoft's internal codename for the VB project; "RT6" = run-time 6. Classes
  registered by `msvbvm60.dll`: `ThunderRT6Main` (the hidden VB shell that owns the message
  pump), `ThunderRT6FormDC` (a form with a private DC — the actual UI), `ThunderRT6CommandButton`,
  `ThunderRT6TextBox`, `ThunderRT6Label`, `ThunderRT6ListBox`, `ThunderRT6ComboBox`.
- **`Process.MainWindowHandle` returns the wrong window** — `ThunderRT6Main` is the shell, not
  the UI. Hence the current driver's "first visible top-level whose menu contains a known item"
  heuristic.
- **HWND stability:** ThunderRT6 child HWNDs are created at form-load and persist until the
  form unloads. Safe to cache **within** an Import; *not* safe across an Import that rebuilds
  the form. Today's driver re-enumerates on every call — correct.
- **Subclassing:** some Thunder controls subclass standard controls and accept their messages
  (`BM_CLICK`, `EM_SETSEL`, `LB_*`); others (labels, custom-drawn buttons) need raw mouse
  message pairs. Empirical, no published table.
- **DPI:** VB6 apps are not per-monitor DPI-aware. If we ever take pixel coordinates from
  `GetWindowRect` and feed them into `SendInput` (tier 4), the host process needs
  `SetProcessDpiAwareness(PROCESS_DPI_UNAWARE)` or coordinates get virtualised and miss.

---

## 7. Recommendation

Stay on tier 2 — the current Win32-message driver is correctly chosen for this app and there is
no easier tier hiding behind UIA, MSAA, AutoHotkey, or WinAppDriver. Invest the next round of
effort here, in roughly this order:

1. **Replace `Thread.Sleep(700)` after Calculate** with explicit chart-window detection — the
   single biggest robustness win and the only item that touches user-perceived latency.
2. **Snapshot the system-type token cycle dynamically** rather than hard-coding
   `{ Nd, Cir, OD, BP, ML, TL, TH }` — future-proofs across Hornresp updates.
3. **Capture AkAbak Script exports** for the canonical records in `samples/` as additional
   regression fixtures (text, diffable). Cheap, no new automation needed.
4. **Run AccEvent.exe once** against the input form to formally confirm §4.4 and put the question
   to bed — a 30-minute check that retires a whole tier from the option table.

Do **not** invest in:
- WinAppDriver / FlaUI / Appium / PowerShell UIA — all UIA, all blind here.
- Image recognition / OCR — no Hornresp surface needs it (every output is exportable text).
- AutoHotkey / AutoIt as the driver runtime — keep them as RE scratchpads if convenient, but no
  rewrite is justified.

Reserve for the "if/when truly headless parallel runs are required" backlog:
- **Detours/Frida + IPC** (§4.8) — the only path that escapes "one driver per desktop, one
  Hornresp per machine", with the upfront RE cost and licensing review that implies.
