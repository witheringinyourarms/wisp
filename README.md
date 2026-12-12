# Wisp — cursor trails for Windows

A native Windows app that draws GPU-rendered trail effects behind your mouse cursor on the real desktop.
It has 20 effect families, 69 built-in presets, a layer system for combining effects, and a full editor.

```
dist\Wisp\Wisp.exe        ← the built app (needs the .NET 10 Desktop Runtime, x64)
```

## Features

- **20 effect families**, each with its own renderer: Neon, Particles, Liquid (metaballs with
  lighting), Light Streaks, Magic, Digital, Fire, Ice, Cosmic, Smoke, Electricity, Holographic,
  Geometry, Shapes, Motion Blur (afterimages of the real cursor), Ink (bleeding brush ink),
  Matrix, Bubbles (merging and popping), Silk (verlet ribbons) and Spectrum.
- **69 presets**, including 8 multi-layer combinations. You can save, rename, duplicate,
  delete, favourite, import and export (`.wisp` JSON) your own.
- **Layering**: up to 5 layers per composition, each with its own opacity, blend mode
  (Luminous or Solid), palette and settings. Layers share a particle budget.
- **Customize editor**: controls are generated per family, so only relevant ones appear.
  It has a gradient editor with draggable stops, an HSV colour picker, palette presets,
  precise numeric entry, per-setting reset, undo/redo (Ctrl+Z / Ctrl+Y), Save (Ctrl+S) and a
  live preview you can draw in.
- **Interactions**: left-click bursts, right-click, double-click and wheel reactions,
  speed and acceleration response, a bounded idle animation, and optional accents on sharp turns.
- **Desktop integration**: tray icon and menu (toggle, presets, performance mode, quit),
  a global shortcut (default **Ctrl+Alt+W**, re-recordable), launch at sign-in, single
  instance, and close-to-tray.
- **Performance modes**: Quality, Balanced and Performance, plus an optional frame cap.

## How it works

| Piece | Where | Notes |
|---|---|---|
| Overlay | `Wisp.Engine/Overlay` | One window per monitor: `WS_EX_TRANSPARENT/LAYERED/NOACTIVATE/TOOLWINDOW/NOREDIRECTIONBITMAP`, so it is click-through and never steals focus. It presents a premultiplied flip swap chain through DirectComposition. |
| Frame pacing | `TrailEngine` | Waits on the swap chain's frame-latency waitable (it runs at the display rate, e.g. 165 Hz) and sleeps completely when there is nothing to draw. |
| Input | `Input/CursorTracker` | Raw Input sink plus an out-of-context `EVENT_OBJECT_LOCATIONCHANGE` hook on its own thread. Cursor samples come at the mouse's report rate. Input is never intercepted or delayed. |
| Rendering | `Rendering/` | Direct2D on D3D11. Sprite batches use procedural, mip-mapped textures. Layers that need it go through a scratch surface, then a colour matrix applies luminous compositing, followed by bloom and a contrast shadow. Only the region actually touched is composited. |
| Simulation | `Effects/` | Frame-rate independent, with pooled particles and Catmull-Rom trails resampled by age. Interpolated cursor paths keep fast flicks continuous at any FPS. |
| App | `Wisp/` | WPF (.NET 10) with MVVM (CommunityToolkit). Previews run the same engine offscreen with double-buffered GPU readback. |

Settings and your presets are stored in `%APPDATA%\Wisp` (`settings.json`, `presets.json`,
`wisp.log`). Writes are atomic.

## Build

The SDK is kept inside this folder (`.tools\dotnet`), so nothing needs to be installed globally.

```powershell
.tools\dotnet\dotnet.exe build Wisp.slnx
.tools\dotnet\dotnet.exe publish src\Wisp -c Release -r win-x64 --self-contained false -p:DebugType=none -o dist\Wisp
```

## Verification tools

`tools\Wisp.RenderTest` drives the real engine without the UI:

```powershell
# contact sheet of every family (dark or light surface); P_<param>=value overrides a setting
Wisp.RenderTest.exe out dark 2.0 [Family ...]
# live desktop test: moves the cursor, screenshots, checks click-through, measures idle CPU
Wisp.RenderTest.exe out overlay Neon
# long-run stability: cycles every family, logs memory/handles/FPS (SOAK_FAMILIES, SOAK_REST, SOAK_NOIDLE)
Wisp.RenderTest.exe x soak 120
```

App developer flags: `--page explore|customize|presets|settings`, `--render-presets out.png`
(renders every preset onto one sheet), `--minimized`. Setting `WISP_STATSLOG=1` logs engine stats once a second.

## Measured on this machine (RTX 4070, 3 monitors incl. 4K, 165 Hz)

- 164 FPS average while moving (display-locked), about 0.7–1.7 ms CPU per frame.
- Idle in the tray: 0.01% CPU. The engine sleeps until the mouse moves.
- Memory flat over 2-minute soaks cycling all 20 families. A COM reference leak was found
  and fixed during testing (effect outputs are now cached once).
- Click-through confirmed: the window under the cursor is the app beneath, never the overlay.

## Known limitations

- **Exclusive-fullscreen games** bypass the desktop compositor, so no overlay can draw over
  them. Wisp pauses there, and also when any app fills a monitor (configurable).
- **Light backgrounds**: luminous glows add light, which cannot brighten white. A faint
  contact shadow keeps them readable (on by default). The *Solid* blend gives maximum contrast.
- **DPI**: the app is per-monitor-v2 aware and previews render at device pixels. Only 100%
  scaling could be tested here, because every monitor on the test machine runs at 100%.
- **Updates**: there is no update server. Install a newer build over the old one; settings are kept.
- Touch, pen and pointer warps are treated as teleports (the trail breaks instead of streaking
  across the screen).
