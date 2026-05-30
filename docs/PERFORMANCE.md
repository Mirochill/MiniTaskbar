# Performance

MiniTaskbar is designed to remain quiet while idle and to avoid desktop frame
capture. This page documents the measurements collected for version `1.0.0`.

## Design Principles

- A compositor-managed DWM thumbnail displays the existing desktop host.
  MiniTaskbar does not capture or repaint wallpaper frames.
- Explorer-scoped WinEvent hooks wake centering immediately for relevant
  application-button changes.
- Accessibility state-only notifications are ignored because they do not
  change button geometry.
- Animation advances at approximately `60 fps` only while the application
  button group is moving.
- Inexpensive fallback checks recover from Explorer changes without a busy
  loop.

## Method

The reference measurements were collected on Windows 10 `22H2` (`19045`) with
a `1920x1080` desktop and a single resident MiniTaskbar process. The idle
sample observed the installed process for `60` seconds after its taskbar state
had settled.

The figures measure MiniTaskbar process behavior. They do not claim to measure
complete electrical consumption or establish a universal result for every
machine.

## Results

```text
IdleSampleSeconds      : 60
CpuPercentOfOneCore    : 0.547
WorkingSetMiB          : 24.70
PrivateMemoryMiB       : 22.53
Handles                : 218
Threads                : 5
BuiltExecutableBytes   : 24064
```

## Visual And Functional Verification

Focused probes also exercised the user-visible paths:

```text
TaskbarOverlayRect              : [0,1040,1920,1080]
WallpaperSource                 : WorkerW
CenteredApplicationGroupDeltaPx : 0
FullscreenBackingHiddenMs       : 24
FullscreenSurfaceClearMs        : 30
FullscreenExitReshowMs          : 0
AccentRecoveryMs                : 4703
IconOpenFirstMoveDeltaPx        : 23
PurpleFallbackObserved          : false
UnderlyingWindowVisible         : false
```

The fullscreen probe used a true foreground fullscreen window. The accent
recovery probe deliberately forced a colored taskbar state and measured the
resident's periodic recovery. The icon probe added and removed an application
button and observed the centered slide.

## Interpretation

Measurements depend on the machine, desktop layout, Explorer behavior, and
wallpaper host. They provide a concrete regression baseline for this project,
not a promise that every environment will report identical values.
