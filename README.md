# MiniTaskbar

<p align="center">
  <img src="docs/assets/minitaskbar-hero.png" alt="MiniTaskbar transparent taskbar concept art" width="100%">
</p>

<p align="center">
  A lightweight Windows 10 resident that keeps the wallpaper visible through the taskbar and centers application buttons.
</p>

<p align="center">
  <a href="https://github.com/Mirochill/MiniTaskbar/actions/workflows/ci.yml"><img src="https://github.com/Mirochill/MiniTaskbar/actions/workflows/ci.yml/badge.svg" alt="CI Windows"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010-0078D4.svg" alt="Windows 10">
  <img src="https://img.shields.io/badge/runtime-.NET%20Framework%204.x-512BD4.svg" alt=".NET Framework 4.x">
</p>

MiniTaskbar is deliberately narrow in scope. It clears the Windows taskbar
background, preserves a live wallpaper beneath it, and slides the application
button group into the center as icons appear or disappear. Start, Search,
Task View, and the notification area remain regular Explorer controls.

There is no tray icon, account, telemetry, network access, updater, service,
or third-party dependency.

## Download

The latest release publishes an unsigned `64-bit` executable:

[Download the latest MiniTaskbar release](https://github.com/Mirochill/MiniTaskbar/releases/latest)

For a manual session, download `mini_taskbar.exe` and run:

```powershell
.\mini_taskbar.exe --resident
```

The source installer below is the recommended path when MiniTaskbar should
start automatically with the current Windows user.

## Highlights

| Feature | Behavior |
| --- | --- |
| Clear taskbar | Uses a transparent accent while keeping native Explorer controls intact. |
| Live wallpaper backing | Shows MiniWallpaper's animated desktop host through the taskbar when available. |
| Centered application buttons | Repositions only Explorer's application-button group with a short native-feeling slide. |
| Fullscreen aware | Hides the wallpaper backing as soon as the foreground window covers its monitor. |
| Small resident | Sleeps on native events and performs inexpensive fallback checks instead of running a rendering loop. |
| Reversible install | Installs for the current user and restores the standard taskbar appearance on removal. |

## Quick Start

MiniTaskbar builds with the .NET Framework compiler already present on
Windows. Clone the repository, inspect the installation preview, then install:

```powershell
git clone https://github.com/Mirochill/MiniTaskbar.git
cd MiniTaskbar
.\install.ps1 -WhatIf
.\install.ps1
```

The installer copies `mini_taskbar.exe` to
`%LOCALAPPDATA%\Programs\MiniTaskbar\`, registers
`mini_taskbar.exe --resident` for the current user, and starts it immediately.

Remove MiniTaskbar and restore Explorer's regular taskbar style with:

```powershell
.\uninstall.ps1 -WhatIf
.\uninstall.ps1
```

## How It Works

`mini_taskbar.exe --resident` applies three small native operations:

1. A transparent-gradient accent on primary and secondary taskbars.
2. A compositor-managed DWM thumbnail behind each taskbar.
3. A centered position for Explorer's `MSTaskListWClass` application-button
   group.

When [Mini Wallpaper](https://github.com/Mirochill/mini-wallpaper) is running,
the thumbnail source is its live `WorkerW` desktop host. Animated wallpaper
therefore remains animated under the taskbar without image capture, frame
copying, or a MiniTaskbar rendering loop. If no Mini Wallpaper host exists,
MiniTaskbar falls back to Explorer's `Progman` desktop host.

An out-of-context WinEvent hook watches the Explorer process that owns the
taskbar. It wakes the resident when application buttons are created, removed,
or moved and automatically rearms itself after an Explorer restart. When the
button geometry changes, the group slides to its new center with a
`180 ms` cubic ease-out transition.

Relevant Explorer and foreground-window changes also reassert the transparent
accent and wallpaper-backing Z-order immediately, then once more after a short
settling interval. This keeps the wallpaper-only background intact when an
application opens without doing extra style work for ordinary window
movements.

When the active window covers its complete monitor, the wallpaper backing is
hidden immediately so games and videos receive an unobstructed fullscreen
surface. Pressing the Windows key makes the backing available again while the
shell UI is visible, and returning to the fullscreen application hides it
again immediately.

## Build And Test

```powershell
.\build.ps1
.\test.ps1
```

The suite validates option parsing, centering arithmetic, wallpaper cropping,
taskbar discovery, fullscreen coverage, transparent-accent recovery,
temporary installation and removal, preview behavior, and safety guards. It
never changes the real startup value.

GitHub Actions uses the same suite with:

```powershell
.\test.ps1 -SkipDesktopChecks
```

That CI mode skips only checks that require an interactive Explorer desktop.
The build, unit tests, isolated install tests, and script guard tests still
run.

## Requirements

- Windows 10 with the standard Explorer taskbar
- .NET Framework 4.x
- PowerShell 5.1 or later
- A `64-bit` Windows installation

The current implementation is developed and verified on Windows 10
`22H2` (`19045`). Windows 11 has a different taskbar implementation and is
not currently supported.

## Compatibility Scope

MiniTaskbar intentionally does not reproduce TranslucentTB's dynamic Search,
Task View, maximized-window, battery-saver, Aero Peek, or Windows 11 line
rules. Its purpose is to provide a small, predictable Windows 10 setup with a
wallpaper-only taskbar background and centered application buttons.

The transparent-gradient accent uses the undocumented
`SetWindowCompositionAttribute` API. Windows updates may change that behavior,
which is why the uninstall path always restores Explorer's standard style.

## Performance

MiniTaskbar does not capture the desktop or paint wallpaper frames. The DWM
compositor displays the existing desktop host, while native events wake the
resident only when relevant shell state changes. Reference measurements and
the verification method are documented in
[docs/PERFORMANCE.md](docs/PERFORMANCE.md).

## Project Layout

```text
MiniTaskbar/
|- .github/            GitHub Actions and contribution templates
|- docs/               Performance notes and README assets
|- src/Program.cs      Native resident implementation
|- tests/              Focused regression suite
|- build.ps1           Optimized executable build
|- install.ps1         Current-user installation and startup registration
|- test.ps1            Build, unit, and isolated install verification
`- uninstall.ps1       Removal and Explorer-style restoration
```

## Contributing

Issues and focused pull requests are welcome. Read
[CONTRIBUTING.md](CONTRIBUTING.md), use private reporting for vulnerabilities
as described in [SECURITY.md](SECURITY.md), and keep changes aligned with the
project's narrow runtime surface.

## License

MiniTaskbar is available under the [MIT License](LICENSE).
