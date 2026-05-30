using System;

namespace MiniTaskbar.Tests
{
    internal static class TestProgram
    {
        private static int _failures;

        private static int Main(string[] args)
        {
            bool skipDesktopChecks = Array.IndexOf(args, "--skip-desktop-checks") >= 0;

            Run("Default options", TestDefaultOptions);
            Run("Check mode", TestCheckMode);
            Run("Restore mode", TestRestoreMode);
            Run("Resident mode", TestResidentMode);
            Run("Custom wait", TestCustomWait);
            Run("Unknown argument rejected", TestUnknownArgument);
            Run("Conflicting modes rejected", TestConflictingModes);
            if (skipDesktopChecks)
            {
                Console.WriteLine("SKIP Taskbar shell window exists");
            }
            else
            {
                Run("Taskbar shell window exists", TestTaskbarExists);
            }
            Run("Resident handle comparison", TestResidentHandleComparison);
            Run("Centered offset calculation", TestCenteredOffsetCalculation);
            Run("Wallpaper source crop calculation", TestWallpaperSourceCropCalculation);
            Run("Transparent accent avoids zero-color fallback", TestTransparentAccentColor);
            Run("Slide interpolation", TestSlideInterpolation);
            Run("WinEvent centering filter", TestWinEventCenteringFilter);
            Run("Transparency reassert event filter", TestTransparencyReassertEventFilter);
            Run("Fullscreen monitor coverage", TestFullscreenMonitorCoverage);
            Run("Transparent accent recovery cadence", TestTransparentAccentRecoveryCadence);

            if (_failures != 0)
            {
                Console.Error.WriteLine(_failures + " test(s) failed.");
                return 1;
            }

            Console.WriteLine("All MiniTaskbar tests passed.");
            return 0;
        }

        private static void TestDefaultOptions()
        {
            Options options = Options.Parse(new string[0]);
            AssertFalse(options.CheckOnly, "Default mode should apply transparency.");
            AssertFalse(options.Restore, "Default mode should not restore Windows defaults.");
            AssertFalse(options.Resident, "Default mode should not stay resident.");
            AssertEqual(Options.DefaultWaitMilliseconds, options.WaitMilliseconds);
        }

        private static void TestCheckMode()
        {
            Options options = Options.Parse(new[] { "--check" });
            AssertTrue(options.CheckOnly, "Expected check-only mode.");
        }

        private static void TestRestoreMode()
        {
            Options options = Options.Parse(new[] { "--restore" });
            AssertTrue(options.Restore, "Expected restore mode.");
        }

        private static void TestResidentMode()
        {
            Options options = Options.Parse(new[] { "--resident" });
            AssertTrue(options.Resident, "Expected resident mode.");
        }

        private static void TestCustomWait()
        {
            Options options = Options.Parse(new[] { "--wait-ms", "2500" });
            AssertEqual(2500, options.WaitMilliseconds);
        }

        private static void TestUnknownArgument()
        {
            AssertThrows(delegate
            {
                Options.Parse(new[] { "--unknown" });
            });
        }

        private static void TestConflictingModes()
        {
            AssertThrows(delegate
            {
                Options.Parse(new[] { "--check", "--restore" });
            });

            AssertThrows(delegate
            {
                Options.Parse(new[] { "--resident", "--restore" });
            });

        }

        private static void TestTaskbarExists()
        {
            AssertTrue(TaskbarAccent.FindTaskbars().Count > 0, "Expected the Windows taskbar shell window.");
        }

        private static void TestResidentHandleComparison()
        {
            AssertTrue(
                ResidentTaskbar.HaveSameHandles(
                    new[] { new IntPtr(1), new IntPtr(2) },
                    new[] { new IntPtr(2), new IntPtr(1) }),
                "Expected the same handle set in a different order.");
            AssertFalse(
                ResidentTaskbar.HaveSameHandles(
                    new[] { new IntPtr(1) },
                    new[] { new IntPtr(2) }),
                "Expected different handles to trigger a reapply.");
        }

        private static void TestCenteredOffsetCalculation()
        {
            AssertEqual(
                714,
                TaskbarCenter.CalculateCenteredOffset(0, 1920, 96, 96, 99, 393));
        }

        private static void TestWallpaperSourceCropCalculation()
        {
            NativeRect crop;
            AssertTrue(
                WallpaperBackdrop.TryGetSourceCrop(
                    new NativeRect(0, 1040, 1920, 1080),
                    new NativeRect(0, 0, 1920, 1080),
                    out crop),
                "Expected a taskbar inside its wallpaper source.");
            AssertEqual(0, crop.Left);
            AssertEqual(1040, crop.Top);
            AssertEqual(1920, crop.Right);
            AssertEqual(1080, crop.Bottom);

            AssertFalse(
                WallpaperBackdrop.TryGetSourceCrop(
                    new NativeRect(-1, 1040, 1920, 1080),
                    new NativeRect(0, 0, 1920, 1080),
                    out crop),
                "Expected a taskbar outside its wallpaper source to be rejected.");
        }

        private static void TestTransparentAccentColor()
        {
            AssertEqual(1, NativeMethods.TransparentGradientColor);
        }

        private static void TestSlideInterpolation()
        {
            AssertEqual(100, TaskbarCenter.CalculateSlidePosition(100, 200, 0));
            AssertEqual(188, TaskbarCenter.CalculateSlidePosition(100, 200, 90));
            AssertEqual(200, TaskbarCenter.CalculateSlidePosition(100, 200, 180));
            AssertEqual(112, TaskbarCenter.CalculateSlidePosition(200, 100, 90));
        }

        private static void TestWinEventCenteringFilter()
        {
            AssertTrue(
                TaskbarEventWatcher.IsCenteringEvent(NativeMethods.EventObjectCreate),
                "Expected button creation to wake centering.");
            AssertTrue(
                TaskbarEventWatcher.IsCenteringEvent(NativeMethods.EventObjectDestroy),
                "Expected button destruction to wake centering.");
            AssertTrue(
                TaskbarEventWatcher.IsCenteringEvent(NativeMethods.EventObjectLocationChange),
                "Expected geometry changes to wake centering.");
            AssertFalse(
                TaskbarEventWatcher.IsCenteringEvent(NativeMethods.EventObjectStateChange),
                "State-only changes should not wake centering.");
        }

        private static void TestFullscreenMonitorCoverage()
        {
            NativeRect monitor = new NativeRect(0, 0, 1920, 1080);
            AssertTrue(
                FullscreenState.CoversMonitor(new NativeRect(0, 0, 1920, 1080), monitor),
                "Expected an exact monitor-sized window to be fullscreen.");
            AssertTrue(
                FullscreenState.CoversMonitor(new NativeRect(-1, -1, 1921, 1081), monitor),
                "Expected an oversized borderless window to be fullscreen.");
            AssertFalse(
                FullscreenState.CoversMonitor(new NativeRect(0, 0, 1920, 1040), monitor),
                "A regular maximized window should not be treated as fullscreen.");
        }

        private static void TestTransparencyReassertEventFilter()
        {
            AssertTrue(
                ResidentTaskbar.IsTransparencyReassertEvent(TaskbarEventKind.Centering),
                "Application-button changes should reassert transparency.");
            AssertTrue(
                ResidentTaskbar.IsTransparencyReassertEvent(TaskbarEventKind.Foreground),
                "Foreground changes should reassert transparency.");
            AssertFalse(
                ResidentTaskbar.IsTransparencyReassertEvent(TaskbarEventKind.ForegroundLocation),
                "Window movement should not repeatedly reassert transparency.");
            AssertFalse(
                ResidentTaskbar.IsTransparencyReassertEvent(TaskbarEventKind.None),
                "A timeout should not reassert transparency.");
        }

        private static void TestTransparentAccentRecoveryCadence()
        {
            AssertEqual(5000, ResidentTaskbar.PeriodicReapplyMilliseconds);
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                Console.WriteLine("PASS " + name);
            }
            catch (Exception exception)
            {
                _failures++;
                Console.Error.WriteLine("FAIL " + name + ": " + exception.Message);
            }
        }

        private static void AssertThrows(Action action)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                return;
            }

            throw new InvalidOperationException("Expected ArgumentException.");
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertFalse(bool condition, string message)
        {
            AssertTrue(!condition, message);
        }

        private static void AssertEqual<T>(T expected, T actual)
        {
            if (!Object.Equals(expected, actual))
            {
                throw new InvalidOperationException("Expected " + expected + ", got " + actual + ".");
            }
        }
    }
}
