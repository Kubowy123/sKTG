# Changelog

## 26.4.1

### Fixed

- Right Alt (`AltGr`) is no longer detected as left Ctrl when adding an Input Lock exception. Key
  capture in Settings now uses the low-level keyboard hook, which ignores the fake left Ctrl that
  Windows synthesizes for AltGr and stores the exception as right Alt.

## 26.4.0

### Added

- **Input Lock exceptions** in Settings: you can now add individual keys, mouse buttons and scroll
  wheel directions that Input Lock ignores. They keep working normally in the active application and
  are not sent to the virtual gamepad. Changes apply immediately, even while Input Lock is on, and
  the list is saved with your settings. Added exceptions can be removed with one click.

## 26.3.3

### Fixed

- The language globe pill in the header now switches the interface to the system language. The
  selected pill reflects the chosen mode (globe for system, EN or PL), instead of always
  highlighting the resolved language.
- Taking a screenshot with `Win + Shift + S` now temporarily suspends the virtual gamepad
  (its output goes neutral while the controller stays connected; Input Lock is paused too) while the
  Windows Snipping Tool overlay is open, then automatically resumes it once the screenshot is
  finished. The screenshot shortcut also works while Input Lock is on instead of being swallowed.

## 26.3.2

### Changed

- Automatic updates are off by default; existing settings are migrated off. When enabled, sKTG also
  checks for updates periodically in the background.
- New versions are always announced at startup, even when automatic updates are disabled.

### Fixed

- Startup update checks are retried with a short backoff when an attempt fails (for example when the
  network or proxy is not ready yet right after login), so an available update is discovered and
  shown without clicking **Check again** first.
- Update checks bypass cached GitHub API responses.

## 26.3.1

### Changed

- Redesigned the controller drawing to be slimmer and better balanced: compact rounded triggers,
  slimmer shoulder bumpers hugging the top of the body, tighter evenly spaced face buttons, clean
  D-pad and centered Guide/View/Menu buttons, and sticks aligned with the overall shape.
- L3/R3 are no longer separate buttons on the drawing. Stick clicks are now configured directly on
  each stick: selecting a stick shows a **Stick click (L3/R3)** section with its own inputs, Hold/Toggle
  behavior and live click highlight on the stick. Bound dots on sticks light up for both directional
  inputs and the click binding.

### Localization

- Added English and Polish text for the stick-click section of the stick panel.

## 26.3.0

### Added

- **Input Lock** (PL: **Blokada wejścia**): captures keyboard and mouse input as the virtual gamepad
  in other applications, so keyboard-and-mouse controls reach games and apps that only read a
  controller. Input inside the sKTG window stays normal and `Alt + Tab` keeps working.
- Pre-activation warning dialog showing the emergency shortcut with a 3-second safety countdown
  before the lock can be confirmed, plus an active banner on the Pad page with the shortcut and a
  **Turn off Input Lock** button.
- Configurable **Input Lock emergency shortcut** in Settings (default `Ctrl + Alt + Q`), validated
  against the global toggle shortcut so the two shortcuts cannot collide.
- Turning the gamepad off, closing sKTG or a driver failure also ends Input Lock.

### Fixed

- Releasing a key or mouse button while Input Lock is active now releases the mapped virtual
  control instead of leaving buttons or triggers stuck.
- Emergency unlock now immediately clears highlighted controls on the pad drawing.

## 26.2.0

### Added

- Automatic update checks: sKTG quietly looks for a newer GitHub release on startup and every few
  hours. Automatic checking can be turned off in Settings, while manual checks stay available.
- Corner update card (with an **Update** button and a **Later** button) that downloads the new
  installer, shows progress with cancel support, verifies its SHA-256 checksum from `SHA256SUMS`,
  and launches the installer; sKTG restarts automatically once the update is installed.
- **Settings → Updates** card with the current update status, a **Check now** button, an **Update**
  button when a release is available, and a toggle for automatic checks.
- The installer supports `/RELAUNCH=1` for silent in-app updates so the updated app starts again
  after the swap.

## 26.1.2

### Fixed

- Selection outlines now hug the actual shape of every button, bumper, trigger, face button,
  Guide/View/Menu and each individual D-pad direction — they no longer draw oversized rings over
  neighbouring controls.
- D-pad is larger, properly centred and drawn as one clean cross; every direction lights up on its
  own and has its own selection outline instead of one square around the whole D-pad.
- Face buttons (A/B/X/Y) are packed into a tighter diamond, removing the excessive gaps between them.
- Bound-input dots are aligned with the rims of the repositioned face buttons, the larger D-pad and
  the bumpers — the right bumper dot no longer sits inside the RT area.

## 26.1.1

### Fixed

- Controller view: bound-input dots are now aligned consistently on the top-right rim of each
  control instead of floating or overlapping nearby elements.
- Stick-click badges (L3/R3) no longer overlap the stick wells or selection rings — they sit
  cleanly below each stick.
- D-pad binding dots are evenly spaced, and trigger/bumper dots follow the rounded outlines of
  their controls.

## 26.1.0 — first public release

### Added

- Vector Xbox 360 controller view: click any button, D-pad direction, trigger or stick to bind it.
- Real-time visual feedback — buttons, bumpers, triggers, D-pad and sticks light up as they are pressed.
- Several inputs per control, with Hold or Toggle behaviour for buttons.
- Mouse-look on sticks: mouse movement is bound by moving the mouse for a moment (clear progress
  indicator, timeout and “Try again” flow).
- Directional keys for both sticks plus mouse movement.
- Stick clicks (L3/R3) are full controls: bind them like any other button and see them light up on the pad.
- Per-stick and per-trigger tuning: centre dead zone, end dead zone, sensitivity and smoothing.
- Configurable global shortcut that turns the virtual gamepad on and off from anywhere.
- Profiles with automatic saving: switch from the sidebar at any time, create, rename, duplicate,
  reset and delete them. A starter profile (WASD + mouse-look, triggers on mouse buttons) is created
  on first launch.
- Turn the virtual gamepad off and on at any time — from the header toggle or globally with
  Ctrl + Alt + G — without closing the application.
- English, Polish and an experimental “System” language mode that follows the Windows display language.
- Settings: launch with Windows, global shortcut, ViGEmBus driver detection, data folder shortcut and an
  optional switch that stops Windows from opening the “ms-gamingoverlay” (Xbox Game Bar) popup for the
  controller shortcut.
- Self-contained installer with the .NET runtime and the official ViGEmBus driver bundled. It removes
  leftovers of the old KeyboardToGamepad installation if present.
- Resource-friendly architecture: on-demand UI rendering (animations run only while values change),
  a sleeping emulation loop while the gamepad is off, no per-frame work in hot paths and debounced
  profile writes.

### Fixed

- N/A — initial release.
