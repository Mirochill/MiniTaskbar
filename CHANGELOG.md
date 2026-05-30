# Changelog

All notable changes to MiniTaskbar will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.1] - 2026-05-30

### Fixed

- Reassert the transparent accent and wallpaper-backing Z-order immediately
  when Explorer application buttons or the foreground window change, then
  once more after a short settling interval.
- Keep the wallpaper-only taskbar background available when the Windows key
  opens shell UI from a foreground fullscreen application.

### Changed

- Distinguish foreground-location notifications from real foreground changes
  so ordinary window movements still update fullscreen state without
  repeatedly reapplying the taskbar style.

## [1.0.0] - 2026-05-30

### Added

- Transparent Windows 10 taskbar accent with regular Explorer controls intact.
- Live wallpaper backing through the DWM compositor, including Mini Wallpaper
  `WorkerW` integration and an Explorer desktop fallback.
- Automatic centering of Explorer application buttons with a `180 ms`
  ease-out slide when geometry changes.
- Fullscreen detection that hides and restores the wallpaper backing.
- Explorer restart handling and transparent-accent recovery safeguards.
- Current-user installation, startup registration, removal, and style
  restoration scripts.
- Regression tests, Windows CI, public documentation, and community files.

[Unreleased]: https://github.com/Mirochill/MiniTaskbar/compare/v1.0.1...HEAD
[1.0.1]: https://github.com/Mirochill/MiniTaskbar/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/Mirochill/MiniTaskbar/releases/tag/v1.0.0
