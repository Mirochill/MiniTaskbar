# Changelog

All notable changes to MiniTaskbar will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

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

[Unreleased]: https://github.com/Mirochill/MiniTaskbar/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/Mirochill/MiniTaskbar/releases/tag/v1.0.0
