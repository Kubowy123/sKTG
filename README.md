# sKTG — SimpleKeyboardToGamepad

Turn your keyboard and mouse into a real Xbox 360 controller. sKTG creates a virtual gamepad with
the ViGEmBus driver, so every game sees a normal controller — no game-specific support, no mods, no
injection.

[Polska wersja →](README.pl.md)

![sKTG — pad view](docs/screenshots/pad.png)

## Why sKTG?

- **Simple by design.** Click a button on the pad drawing and press a key. That is the whole flow.
- **Light on resources.** The UI only redraws while something changes, the emulation loop sleeps when
  the gamepad is off, and profiles are written once, after a short debounce.
- **Made for real use.** Multiple inputs per control, hold/toggle modes, per-axis dead zones,
  mouse-look, profiles that save themselves, and a global shortcut to turn the pad off instantly.

## Features

- **Visual binding** — click any button, bumper, trigger, stick or D-pad direction and assign keys,
  mouse buttons or the mouse wheel. Stick click (L3/R3) is part of the stick: open the stick's panel
  to bind it, choose hold or toggle. One input can drive several controls (sKTG warns you instead of
  blocking it).
- **Mouse-look on sticks** — bind whole-stick mouse movement by moving the mouse for a moment, or bind
  mouse movement per direction (↑ ↓ ← →) on either stick.
- **Hold or toggle** — each button can act as a hold button or a latching toggle.
- **Two dead zones per axis** — a centre dead zone that ignores small deflections and an end dead zone
  that cuts the last part of the range, for sticks *and* for triggers, plus sensitivity and smoothing.
- **Live feedback** — the pad drawing lights up as inputs arrive, so you always see what the game sees.
- **Profiles** — create, rename, duplicate, reset and delete. Every change is saved automatically and
  you can switch profiles from the sidebar at any time.
- **On/off without closing** — a header switch and a configurable global shortcut (default
  `Ctrl + Alt + G`) disable the virtual pad instantly.
- **English, Polish, System** — switch language from the header (globe/EN/PL pills) or follow the Windows
  display language in Settings.
- **Input Lock** — routes keyboard and mouse presses to the virtual pad even when another app is in
  focus, while the sKTG window stays usable and `Alt + Tab` keeps working. A 3-second safety
  countdown warns about the emergency shortcut (default `Ctrl + Alt + Q`, configurable in Settings).
  You can add keys and mouse buttons (plus wheel directions) to **Input Lock exceptions** in Settings
  so they keep working normally instead of being captured.
- **Quiet about Windows popups** — optionally stop Windows from opening the “ms-gamingoverlay”
  (“Get an app to open this link”) popup when the Guide button is pressed.
- **Update notifications** - sKTG always checks GitHub for a newer release at startup and shows a
  corner card with an **Update** button; the installer is downloaded, verified against `SHA256SUMS`
  and launched for you. Automatic background update checks are off by default and can be turned on
  in Settings.
- **Clean uninstall** — the installer removes the driver fallback, the autostart entry and the app.

## Screenshots

| Binding panel | Profiles | Settings | Input Lock |
| --- | --- | --- | --- |
| ![Binding](docs/screenshots/tuning.png) | ![Profiles](docs/screenshots/profiles.png) | ![Settings](docs/screenshots/settings.png) | ![Input Lock](docs/screenshots/input-lock.png) |

## Download & install

1. Download **`sKTG-Setup-26.4.0.exe`** from the [latest release](https://github.com/Kubowy123/sKTG/releases/latest).
2. Run it. The installer is self-contained: the .NET runtime and the official ViGEmBus 1.22.0 driver
   are bundled, so no additional downloads are needed.
3. Windows may show a SmartScreen warning because the build is not code-signed — choose
   *More info → Run anyway*.

The driver installation needs administrator rights; the installer asks for elevation once.
If ViGEmBus is already installed, the bundled setup is skipped.

**Requirements:** Windows 10 or Windows 11, 64-bit. No account, no telemetry, no background services.

## Quick start

1. Launch sKTG. A starter profile (WASD + mouse-look, triggers on mouse buttons) is created on the
   first run.
2. Click a control on the pad drawing — for example **A** — then click **Add input** and press the key
   you want. Press **Esc** to cancel.
3. Repeat for sticks. For a whole stick, use **Bind mouse movement** and move the mouse until the
   progress ring fills.
4. Turn the pad on with the header switch (or press `Ctrl + Alt + G` from any application).
5. Start your game — it will see a standard Xbox 360 controller.

## How the sticks work

- **Directional inputs** — keys, mouse buttons, wheel notches or a directional mouse pulse per
  direction. Directions are combined into a vector, then shaped with the axis settings.
- **Stick click (L3/R3)** — each stick is also a button. Assign its click inputs and hold/toggle
  behaviour in the **Stick click** section of the stick's panel; the stick lights up while clicked.
- **Mouse movement** — the whole stick follows the mouse. Speed maps to deflection
  (1000 px/s ≈ full deflection at 100 % sensitivity).
- **Centre dead zone** — deflection below this value is ignored, so the stick stays still when you
  rest your hand near the centre.
- **End dead zone** — the last part of the range is compressed away: with 30 % the stick reaches only
  70 % of the maximum, which is useful for engines that treat the extreme values badly.
- **Sensitivity and smoothing** — scale the response and add inertia; smoothing above 0 % makes the
  stick glide instead of jumping.

The same two dead zones work for the analog triggers, together with sensitivity and smoothing.

## Tips

- **Binding failure?** The capture card explains what it expects (key, mouse button, wheel or mouse
  movement) and stays open until you press **Done** or **Esc**.
- **Right Alt** is detected as right Alt, even when Windows turns it into AltGr.
- **Several controls, one key** — that is allowed. sKTG shows a warning listing the other controls
  using the same input.
- **Where is my data?** `%APPDATA%\sKTG` (profiles, settings, error log). The Settings page has a
  button that opens the folder.
- **Stuck in Input Lock?** Press the emergency shortcut (default `Ctrl + Alt + Q`), switch back to
  sKTG with `Alt + Tab` and click the banner button, or turn the gamepad off.
- **Xbox Game Bar popup** — Settings → *Xbox Game Bar window* controls the `ms-gamingoverlay`
  fallback. It only changes your own user settings in the registry.

## Build from source

```powershell
dotnet build sKTG.slnx -c Debug
dotnet test  sKTG.slnx -c Debug
dotnet publish src/sKTG/sKTG.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish
```

Installer (Inno Setup 6):

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\sKTG.iss
```

Project layout:

```
src/sKTG.Core     engine, input model, profiles, storage (net10.0)
src/sKTG          WPF application (net10.0-windows)
tests/sKTG.Tests  xUnit tests for the core
installer         Inno Setup script + bundled ViGEmBus setup
docs              screenshots
```

## Troubleshooting

| Problem | Fix |
| --- | --- |
| “ViGEmBus driver not found” | Re-run the installer, or install ViGEmBus 1.22.0 from the official releases page and reboot. |
| The game does not react | Check that the header switch is on and that the profile has inputs assigned; some games ignore controllers connected after start — alt-tab or restart the game. |
| Hotkey does nothing | Another application may own the same shortcut. Pick a different one in Settings — sKTG restores the previous shortcut if registration fails. |
| Antivirus complains | The binary is unsigned. Add an exclusion or build it yourself. |

Third-party components (ViGEmBus, Nefarius.ViGEm.Client, .NET) are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
