using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Accessibility;

namespace MiniTaskbar
{
    internal sealed class Options
    {
        internal const int DefaultWaitMilliseconds = 15000;

        internal bool CheckOnly { get; private set; }
        internal bool Resident { get; private set; }
        internal bool Restore { get; private set; }
        internal int WaitMilliseconds { get; private set; }

        private Options()
        {
            WaitMilliseconds = DefaultWaitMilliseconds;
        }

        internal static Options Parse(string[] args)
        {
            var options = new Options();

            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];
                if (String.Equals(argument, "--check", StringComparison.OrdinalIgnoreCase))
                {
                    options.CheckOnly = true;
                }
                else if (String.Equals(argument, "--resident", StringComparison.OrdinalIgnoreCase))
                {
                    options.Resident = true;
                }
                else if (String.Equals(argument, "--restore", StringComparison.OrdinalIgnoreCase))
                {
                    options.Restore = true;
                }
                else if (String.Equals(argument, "--wait-ms", StringComparison.OrdinalIgnoreCase))
                {
                    if (++index >= args.Length)
                    {
                        throw new ArgumentException("--wait-ms requires a value.");
                    }

                    int waitMilliseconds;
                    if (!Int32.TryParse(args[index], out waitMilliseconds) || waitMilliseconds < 0)
                    {
                        throw new ArgumentException("--wait-ms requires a non-negative integer.");
                    }

                    options.WaitMilliseconds = waitMilliseconds;
                }
                else
                {
                    throw new ArgumentException("Unknown argument: " + argument);
                }
            }

            int exclusiveModes = (options.CheckOnly ? 1 : 0)
                + (options.Resident ? 1 : 0)
                + (options.Restore ? 1 : 0);
            if (exclusiveModes > 1)
            {
                throw new ArgumentException("--check, --resident and --restore cannot be used together.");
            }

            return options;
        }
    }

    internal static class Program
    {
        private const int ExitNoTaskbar = 2;
        private const int ExitApplyFailed = 3;
        private const int ExitInvalidArguments = 64;

        [STAThread]
        private static int Main(string[] args)
        {
            Options options;
            try
            {
                options = Options.Parse(args);
            }
            catch (ArgumentException)
            {
                return ExitInvalidArguments;
            }

            if (options.CheckOnly)
            {
                IList<IntPtr> taskbars = TaskbarAccent.FindTaskbars();
                if (taskbars.Count == 0)
                {
                    return ExitNoTaskbar;
                }

                return WallpaperSource.Find() != IntPtr.Zero && TaskbarCenter.CanCenter(taskbars)
                    ? 0
                    : ExitApplyFailed;
            }

            if (options.Resident)
            {
                return ResidentTaskbar.Run(options.WaitMilliseconds);
            }

            if (options.Restore)
            {
                TaskbarCenter.RestoreAll();
            }

            AccentState accent = options.Restore
                ? AccentState.Disabled
                : AccentState.EnableTransparentGradient;

            return TaskbarAccent.ApplyWhenAvailable(accent, options.WaitMilliseconds)
                ? 0
                : ExitApplyFailed;
        }
    }

    internal static class ResidentTaskbar
    {
        internal const int PollMilliseconds = 750;
        internal const int AnimationFrameMilliseconds = 15;
        internal const int EventSettleMilliseconds = 240;
        internal const int CenterFallbackMilliseconds = 5000;
        internal const int PeriodicReapplyMilliseconds = 5000;
        internal const int SourceRefreshMilliseconds = 5000;

        internal static int Run(int waitMilliseconds)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\MiniTaskbar.Resident", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                if (!TaskbarAccent.ApplyWhenAvailable(
                    AccentState.EnableTransparentGradient,
                    waitMilliseconds))
                {
                    return 3;
                }

                IList<IntPtr> previous = TaskbarAccent.FindTaskbars();
                var lastApplied = Stopwatch.StartNew();
                var lastSourceRefresh = Stopwatch.StartNew();
                var lastShellPoll = Stopwatch.StartNew();
                var lastCenterFallback = Stopwatch.StartNew();
                var eventSettle = new Stopwatch();
                var transparencySettle = new Stopwatch();

                using (var backdrops = new WallpaperBackdropManager())
                using (var events = new TaskbarEventWatcher(previous))
                {
                    bool fullscreen = FullscreenState.IsForegroundFullscreen();
                    backdrops.SetVisible(!fullscreen);
                    if (!backdrops.Refresh(previous, true, true)
                        || !TaskbarCenter.CenterImmediately(previous))
                    {
                        return 3;
                    }

                    IList<IntPtr> current = previous;
                    try
                    {
                        while (true)
                        {
                            bool settling = eventSettle.IsRunning
                                && eventSettle.ElapsedMilliseconds < EventSettleMilliseconds;
                            bool transparencySettling = transparencySettle.IsRunning
                                && transparencySettle.ElapsedMilliseconds < EventSettleMilliseconds;
                            int loopWaitMilliseconds = TaskbarCenter.HasActiveAnimation
                                || settling
                                || transparencySettling
                                ? AnimationFrameMilliseconds
                                : PollMilliseconds;
                            TaskbarEventKind eventKind = events.Wait(loopWaitMilliseconds);
                            bool centeringEvent = eventKind == TaskbarEventKind.Centering;
                            if (centeringEvent)
                            {
                                eventSettle.Restart();
                            }

                            bool transparencyEvent = IsTransparencyReassertEvent(eventKind);
                            if (transparencyEvent)
                            {
                                transparencySettle.Restart();
                            }

                            bool currentFullscreen = FullscreenState.IsForegroundFullscreen();
                            bool fullscreenChanged = fullscreen != currentFullscreen;
                            if (fullscreenChanged)
                            {
                                fullscreen = currentFullscreen;
                                backdrops.SetVisible(!fullscreen);
                            }

                            bool transparencySettleDue = transparencySettle.IsRunning
                                && transparencySettle.ElapsedMilliseconds >= EventSettleMilliseconds;
                            if (fullscreenChanged || transparencyEvent || transparencySettleDue)
                            {
                                TaskbarAccent.Apply(current, AccentState.EnableTransparentGradient);
                                backdrops.Refresh(current, false, true);
                                lastApplied.Restart();
                                if (transparencySettleDue)
                                {
                                    transparencySettle.Reset();
                                }
                            }

                            bool taskbarsChanged = false;
                            if (lastShellPoll.ElapsedMilliseconds >= PollMilliseconds)
                            {
                                current = TaskbarAccent.FindTaskbars();
                                lastShellPoll.Restart();
                                if (current.Count == 0)
                                {
                                    continue;
                                }

                                taskbarsChanged = !HaveSameHandles(previous, current);
                                if (taskbarsChanged
                                    || lastApplied.ElapsedMilliseconds >= PeriodicReapplyMilliseconds)
                                {
                                    TaskbarAccent.Apply(current, AccentState.EnableTransparentGradient);
                                    previous = new List<IntPtr>(current);
                                    lastApplied.Restart();
                                }

                                bool refreshSource =
                                    lastSourceRefresh.ElapsedMilliseconds >= SourceRefreshMilliseconds;
                                backdrops.Refresh(
                                    current,
                                    refreshSource,
                                    taskbarsChanged || refreshSource);
                                if (refreshSource)
                                {
                                    lastSourceRefresh.Restart();
                                }

                                events.Refresh(current);
                            }

                            settling = eventSettle.IsRunning
                                && eventSettle.ElapsedMilliseconds < EventSettleMilliseconds;
                            bool fallbackCenter =
                                lastCenterFallback.ElapsedMilliseconds >= CenterFallbackMilliseconds;
                            if (centeringEvent
                                || settling
                                || taskbarsChanged
                                || fallbackCenter
                                || TaskbarCenter.HasActiveAnimation)
                            {
                                TaskbarCenter.Update(
                                    current,
                                    centeringEvent || settling || taskbarsChanged);
                                if (centeringEvent || taskbarsChanged || fallbackCenter)
                                {
                                    lastCenterFallback.Restart();
                                }
                            }

                            if (!settling && eventSettle.IsRunning)
                            {
                                eventSettle.Reset();
                            }
                        }
                    }
                    finally
                    {
                        TaskbarCenter.RestoreAll();
                    }
                }
            }
        }

        internal static bool HaveSameHandles(IList<IntPtr> left, IList<IntPtr> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            var handles = new HashSet<IntPtr>(left);
            for (int index = 0; index < right.Count; index++)
            {
                if (!handles.Contains(right[index]))
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool IsTransparencyReassertEvent(TaskbarEventKind eventKind)
        {
            return eventKind == TaskbarEventKind.Centering
                || eventKind == TaskbarEventKind.Foreground;
        }
    }

    internal enum TaskbarEventKind
    {
        None,
        Centering,
        Foreground,
        ForegroundLocation
    }

    internal sealed class TaskbarEventWatcher : IDisposable
    {
        private readonly AutoResetEvent _centeringChanged = new AutoResetEvent(false);
        private readonly AutoResetEvent _foregroundChanged = new AutoResetEvent(false);
        private readonly AutoResetEvent _foregroundLocationChanged = new AutoResetEvent(false);
        private readonly WaitHandle[] _waitHandles;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private readonly NativeMethods.WinEventProc _callback;
        private readonly Thread _thread;
        private volatile HashSet<IntPtr> _windows = new HashSet<IntPtr>();
        private IntPtr _taskbarHook;
        private IntPtr _foregroundHook;
        private IntPtr _foregroundLocationHook;
        private IntPtr _foregroundWindow;
        private uint _threadId;
        private volatile uint _processId;
        private bool _disposed;

        internal TaskbarEventWatcher(IList<IntPtr> taskbars)
        {
            _callback = OnWinEvent;
            _waitHandles = new WaitHandle[]
            {
                _centeringChanged,
                _foregroundChanged,
                _foregroundLocationChanged
            };
            Refresh(taskbars);
            _thread = new Thread(RunMessageLoop)
            {
                IsBackground = true,
                Name = "MiniTaskbar.WinEvent"
            };
            _thread.Start();
            _ready.WaitOne(5000);
        }

        internal TaskbarEventKind Wait(int milliseconds)
        {
            int result = WaitHandle.WaitAny(_waitHandles, milliseconds);
            if (result == 0)
            {
                return TaskbarEventKind.Centering;
            }

            if (result == 1)
            {
                return TaskbarEventKind.Foreground;
            }

            return result == 2
                ? TaskbarEventKind.ForegroundLocation
                : TaskbarEventKind.None;
        }

        internal void Refresh(IList<IntPtr> taskbars)
        {
            _windows = TaskbarCenter.FindEventWindows(taskbars);
            uint processId = FindTaskbarProcessId(taskbars);
            if (_processId != processId)
            {
                _processId = processId;
                if (_threadId != 0)
                {
                    NativeMethods.PostThreadMessage(
                        _threadId,
                        NativeMethods.WmReconfigureWatcher,
                        UIntPtr.Zero,
                        IntPtr.Zero);
                }
            }
        }

        internal static bool IsCenteringEvent(uint eventType)
        {
            return (eventType >= NativeMethods.EventObjectCreate
                    && eventType <= NativeMethods.EventObjectReorder)
                || eventType == NativeMethods.EventObjectLocationChange;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_threadId != 0)
            {
                NativeMethods.PostThreadMessage(
                    _threadId,
                    NativeMethods.WmQuit,
                    UIntPtr.Zero,
                    IntPtr.Zero);
            }

            _thread.Join(5000);
            _centeringChanged.Dispose();
            _foregroundChanged.Dispose();
            _foregroundLocationChanged.Dispose();
            _ready.Dispose();
        }

        private void RunMessageLoop()
        {
            NativeMessage message;
            NativeMethods.PeekMessage(
                out message,
                IntPtr.Zero,
                0,
                0,
                NativeMethods.PmNoRemove);
            _threadId = NativeMethods.GetCurrentThreadId();
            _foregroundWindow = NativeMethods.GetForegroundWindow();
            ReconfigureHook();
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EventSystemForeground,
                NativeMethods.EventSystemForeground,
                IntPtr.Zero,
                _callback,
                0,
                0,
                NativeMethods.WinEventOutOfContext | NativeMethods.WinEventSkipOwnProcess);
            _foregroundLocationHook = NativeMethods.SetWinEventHook(
                NativeMethods.EventObjectLocationChange,
                NativeMethods.EventObjectLocationChange,
                IntPtr.Zero,
                _callback,
                0,
                0,
                NativeMethods.WinEventOutOfContext | NativeMethods.WinEventSkipOwnProcess);
            _ready.Set();

            try
            {
                while (NativeMethods.GetMessage(out message, IntPtr.Zero, 0, 0) > 0)
                {
                    if (message.Message == NativeMethods.WmReconfigureWatcher)
                    {
                        ReconfigureHook();
                        continue;
                    }

                    NativeMethods.TranslateMessage(ref message);
                    NativeMethods.DispatchMessage(ref message);
                }
            }
            finally
            {
                Unhook(ref _taskbarHook);
                Unhook(ref _foregroundHook);
                Unhook(ref _foregroundLocationHook);
            }
        }

        private static uint FindTaskbarProcessId(IList<IntPtr> taskbars)
        {
            for (int index = 0; index < taskbars.Count; index++)
            {
                uint processId;
                NativeMethods.GetWindowThreadProcessId(taskbars[index], out processId);
                if (processId != 0)
                {
                    return processId;
                }
            }

            return 0;
        }

        private void ReconfigureHook()
        {
            Unhook(ref _taskbarHook);

            if (_processId != 0)
            {
                _taskbarHook = NativeMethods.SetWinEventHook(
                    NativeMethods.EventObjectCreate,
                    NativeMethods.EventObjectLocationChange,
                    IntPtr.Zero,
                    _callback,
                    _processId,
                    0,
                    NativeMethods.WinEventOutOfContext | NativeMethods.WinEventSkipOwnProcess);
            }
        }

        private void OnWinEvent(
            IntPtr hook,
            uint eventType,
            IntPtr window,
            int objectId,
            int childId,
            uint eventThread,
            uint eventTime)
        {
            if (eventType == NativeMethods.EventSystemForeground)
            {
                _foregroundWindow = window;
                _foregroundChanged.Set();
                return;
            }

            if (eventType == NativeMethods.EventObjectLocationChange
                && window == _foregroundWindow)
            {
                _foregroundLocationChanged.Set();
            }

            if (IsCenteringEvent(eventType) && _windows.Contains(window))
            {
                _centeringChanged.Set();
            }
        }

        private static void Unhook(ref IntPtr hook)
        {
            if (hook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(hook);
                hook = IntPtr.Zero;
            }
        }
    }

    internal static class TaskbarAccent
    {
        private const string MainTaskbarClass = "Shell_TrayWnd";
        private const string SecondaryTaskbarClass = "Shell_SecondaryTrayWnd";
        private const int RetryDelayMilliseconds = 250;

        internal static IList<IntPtr> FindTaskbars()
        {
            var taskbars = new List<IntPtr>();
            IntPtr mainTaskbar = NativeMethods.FindWindow(MainTaskbarClass, null);
            if (mainTaskbar != IntPtr.Zero)
            {
                taskbars.Add(mainTaskbar);
            }

            IntPtr previous = IntPtr.Zero;
            while (true)
            {
                IntPtr secondary = NativeMethods.FindWindowEx(
                    IntPtr.Zero,
                    previous,
                    SecondaryTaskbarClass,
                    null);

                if (secondary == IntPtr.Zero)
                {
                    break;
                }

                taskbars.Add(secondary);
                previous = secondary;
            }

            return taskbars;
        }

        internal static bool ApplyWhenAvailable(AccentState accent, int waitMilliseconds)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();

            while (true)
            {
                IList<IntPtr> taskbars = FindTaskbars();
                if (taskbars.Count > 0)
                {
                    return Apply(taskbars, accent);
                }

                if (stopwatch.ElapsedMilliseconds >= waitMilliseconds)
                {
                    return false;
                }

                Thread.Sleep(RetryDelayMilliseconds);
            }
        }

        internal static bool Apply(IList<IntPtr> taskbars, AccentState accent)
        {
            bool success = true;
            for (int index = 0; index < taskbars.Count; index++)
            {
                success = NativeMethods.TrySetAccent(taskbars[index], accent) && success;
            }

            return success;
        }
    }

    internal sealed class WallpaperBackdropManager : IDisposable
    {
        private readonly Dictionary<IntPtr, WallpaperBackdrop> _backdrops =
            new Dictionary<IntPtr, WallpaperBackdrop>();
        private IntPtr _source;
        private bool _visible = true;

        internal bool Refresh(IList<IntPtr> taskbars, bool refreshSource, bool reassert)
        {
            var activeTaskbars = new HashSet<IntPtr>(taskbars);
            var removed = new List<IntPtr>();
            foreach (KeyValuePair<IntPtr, WallpaperBackdrop> pair in _backdrops)
            {
                if (!activeTaskbars.Contains(pair.Key))
                {
                    pair.Value.Dispose();
                    removed.Add(pair.Key);
                }
            }

            for (int index = 0; index < removed.Count; index++)
            {
                _backdrops.Remove(removed[index]);
            }

            if (refreshSource || _source == IntPtr.Zero || !NativeMethods.IsWindow(_source))
            {
                _source = WallpaperSource.Find();
            }

            if (_source == IntPtr.Zero)
            {
                return false;
            }

            bool success = true;
            for (int index = 0; index < taskbars.Count; index++)
            {
                IntPtr taskbar = taskbars[index];
                WallpaperBackdrop backdrop;
                if (!_backdrops.TryGetValue(taskbar, out backdrop))
                {
                    backdrop = new WallpaperBackdrop(taskbar);
                    _backdrops.Add(taskbar, backdrop);
                }

                success = backdrop.Refresh(_source, reassert, _visible) && success;
            }

            return success;
        }

        internal void SetVisible(bool visible)
        {
            _visible = visible;
            foreach (WallpaperBackdrop backdrop in _backdrops.Values)
            {
                backdrop.SetVisible(visible);
            }
        }

        public void Dispose()
        {
            foreach (WallpaperBackdrop backdrop in _backdrops.Values)
            {
                backdrop.Dispose();
            }

            _backdrops.Clear();
        }
    }

    internal sealed class WallpaperBackdrop : IDisposable
    {
        internal const string WindowTitlePrefix = "MiniTaskbar.WallpaperBacking.";

        private readonly IntPtr _taskbar;
        private IntPtr _window;
        private IntPtr _thumbnail;
        private IntPtr _source;
        private bool _hasLayout;
        private NativeRect _lastTaskbarRect;
        private NativeRect _lastSourceRect;

        internal WallpaperBackdrop(IntPtr taskbar)
        {
            _taskbar = taskbar;
        }

        internal bool Refresh(IntPtr source, bool reassert, bool visible)
        {
            NativeRect taskbarRect;
            NativeRect sourceRect;
            if (!NativeMethods.GetWindowRect(_taskbar, out taskbarRect)
                || !NativeMethods.GetWindowRect(source, out sourceRect))
            {
                return false;
            }

            NativeRect sourceCrop;
            if (!TryGetSourceCrop(taskbarRect, sourceRect, out sourceCrop))
            {
                return false;
            }

            bool layoutChanged = !_hasLayout
                || !NativeRect.Equals(taskbarRect, _lastTaskbarRect)
                || !NativeRect.Equals(sourceRect, _lastSourceRect);

            if (_window == IntPtr.Zero)
            {
                string title = WindowTitlePrefix + _taskbar.ToInt64();
                _window = NativeMethods.CreateWindowEx(
                    NativeMethods.WsExToolWindow
                        | NativeMethods.WsExNoActivate
                        | NativeMethods.WsExTransparent,
                    "STATIC",
                    title,
                    NativeMethods.WsPopup,
                    taskbarRect.Left,
                    taskbarRect.Top,
                    taskbarRect.Width,
                    taskbarRect.Height,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero);

                if (_window == IntPtr.Zero)
                {
                    return false;
                }
            }

            bool thumbnailChanged = _source != source || _thumbnail == IntPtr.Zero;
            if (thumbnailChanged)
            {
                UnregisterThumbnail();
                if (NativeMethods.DwmRegisterThumbnail(_window, source, out _thumbnail) != 0)
                {
                    _thumbnail = IntPtr.Zero;
                    return false;
                }

                _source = source;
            }

            if (!thumbnailChanged && !layoutChanged && !reassert)
            {
                return true;
            }

            NativeMethods.SetWindowPos(
                _window,
                _taskbar,
                taskbarRect.Left,
                taskbarRect.Top,
                taskbarRect.Width,
                taskbarRect.Height,
                NativeMethods.SwpNoActivate | (visible ? NativeMethods.SwpShowWindow : 0));

            var properties = new DwmThumbnailProperties
            {
                Flags = NativeMethods.DwmTnpRectDestination
                    | NativeMethods.DwmTnpRectSource
                    | NativeMethods.DwmTnpOpacity
                    | NativeMethods.DwmTnpVisible
                    | NativeMethods.DwmTnpSourceClientAreaOnly,
                Destination = new NativeRect(0, 0, taskbarRect.Width, taskbarRect.Height),
                Source = sourceCrop,
                Opacity = 255,
                Visible = true,
                SourceClientAreaOnly = false
            };

            bool updated = NativeMethods.DwmUpdateThumbnailProperties(_thumbnail, ref properties) == 0;
            if (updated)
            {
                _lastTaskbarRect = taskbarRect;
                _lastSourceRect = sourceRect;
                _hasLayout = true;
            }

            SetVisible(visible);
            return updated;
        }

        internal static bool TryGetSourceCrop(
            NativeRect taskbarRect,
            NativeRect sourceRect,
            out NativeRect sourceCrop)
        {
            if (taskbarRect.Left < sourceRect.Left
                || taskbarRect.Top < sourceRect.Top
                || taskbarRect.Right > sourceRect.Right
                || taskbarRect.Bottom > sourceRect.Bottom)
            {
                sourceCrop = new NativeRect();
                return false;
            }

            sourceCrop = new NativeRect(
                taskbarRect.Left - sourceRect.Left,
                taskbarRect.Top - sourceRect.Top,
                taskbarRect.Right - sourceRect.Left,
                taskbarRect.Bottom - sourceRect.Top);
            return true;
        }

        public void Dispose()
        {
            UnregisterThumbnail();
            if (_window != IntPtr.Zero)
            {
                NativeMethods.DestroyWindow(_window);
                _window = IntPtr.Zero;
            }
        }

        internal void SetVisible(bool visible)
        {
            if (_window != IntPtr.Zero)
            {
                if (visible)
                {
                    NativeRect taskbarRect;
                    if (NativeMethods.GetWindowRect(_taskbar, out taskbarRect))
                    {
                        NativeMethods.SetWindowPos(
                            _window,
                            _taskbar,
                            taskbarRect.Left,
                            taskbarRect.Top,
                            taskbarRect.Width,
                            taskbarRect.Height,
                            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
                    }
                }
                else
                {
                    NativeMethods.ShowWindow(_window, NativeMethods.SwHide);
                }
            }
        }

        private void UnregisterThumbnail()
        {
            if (_thumbnail != IntPtr.Zero)
            {
                NativeMethods.DwmUnregisterThumbnail(_thumbnail);
                _thumbnail = IntPtr.Zero;
            }

            _source = IntPtr.Zero;
        }
    }

    internal static class FullscreenState
    {
        internal static bool IsForegroundFullscreen()
        {
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero || !NativeMethods.IsWindowVisible(foreground))
            {
                return false;
            }

            string className = NativeMethods.GetClassName(foreground);
            if (String.Equals(className, "Shell_TrayWnd", StringComparison.Ordinal)
                || String.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.Ordinal)
                || String.Equals(className, "Progman", StringComparison.Ordinal)
                || String.Equals(className, "WorkerW", StringComparison.Ordinal))
            {
                return false;
            }

            NativeRect windowRect;
            MonitorInfo monitorInfo = new MonitorInfo
            {
                Size = Marshal.SizeOf(typeof(MonitorInfo))
            };
            IntPtr monitor = NativeMethods.MonitorFromWindow(
                foreground,
                NativeMethods.MonitorDefaultToNearest);
            return monitor != IntPtr.Zero
                && NativeMethods.GetWindowRect(foreground, out windowRect)
                && NativeMethods.GetMonitorInfo(monitor, ref monitorInfo)
                && CoversMonitor(windowRect, monitorInfo.Monitor);
        }

        internal static bool CoversMonitor(NativeRect windowRect, NativeRect monitorRect)
        {
            return windowRect.Left <= monitorRect.Left
                && windowRect.Top <= monitorRect.Top
                && windowRect.Right >= monitorRect.Right
                && windowRect.Bottom >= monitorRect.Bottom;
        }
    }

    internal static class WallpaperSource
    {
        internal static IntPtr Find()
        {
            IntPtr animatedWorker = FindAnimatedWorker();
            return animatedWorker != IntPtr.Zero
                ? animatedWorker
                : NativeMethods.FindWindow("Progman", null);
        }

        private static IntPtr FindAnimatedWorker()
        {
            IntPtr animatedWorker = IntPtr.Zero;
            NativeMethods.EnumWindows(
                delegate(IntPtr window, IntPtr parameter)
                {
                    if (!String.Equals(
                        NativeMethods.GetClassName(window),
                        "WorkerW",
                        StringComparison.Ordinal))
                    {
                        return true;
                    }

                    NativeMethods.EnumChildWindows(
                        window,
                        delegate(IntPtr child, IntPtr childParameter)
                        {
                            uint processId;
                            NativeMethods.GetWindowThreadProcessId(child, out processId);
                            try
                            {
                                using (Process process = Process.GetProcessById((int)processId))
                                {
                                    if (String.Equals(
                                        process.ProcessName,
                                        "mini_wallpaper",
                                        StringComparison.OrdinalIgnoreCase))
                                    {
                                        animatedWorker = window;
                                        return false;
                                    }
                                }
                            }
                            catch (ArgumentException)
                            {
                            }
                            catch (InvalidOperationException)
                            {
                            }

                            return true;
                        },
                        IntPtr.Zero);

                    return animatedWorker == IntPtr.Zero;
                },
                IntPtr.Zero);

            return animatedWorker;
        }
    }

    internal static class TaskbarCenter
    {
        private const int PeriodicFullScanMilliseconds = 30000;
        internal const int SlideDurationMilliseconds = 180;
        private static readonly Guid AccessibleInterfaceId =
            new Guid("618736e0-3c3d-11cf-810c-00aa00389b71");
        private static readonly Dictionary<IntPtr, TaskbarCenterState> States =
            new Dictionary<IntPtr, TaskbarCenterState>();

        internal static bool CanCenter(IList<IntPtr> taskbars)
        {
            return Center(taskbars, false, true, false);
        }

        internal static bool CenterImmediately(IList<IntPtr> taskbars)
        {
            return Center(taskbars, true, true, false);
        }

        internal static bool Update(IList<IntPtr> taskbars, bool forceScan)
        {
            return Center(taskbars, true, forceScan, true);
        }

        internal static bool HasActiveAnimation
        {
            get
            {
                foreach (TaskbarCenterState state in States.Values)
                {
                    if (state.Animating)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        internal static void RestoreAll()
        {
            States.Clear();
            IList<IntPtr> taskbars = TaskbarAccent.FindTaskbars();
            for (int index = 0; index < taskbars.Count; index++)
            {
                TaskbarLayout layout;
                if (TryFindLayout(taskbars[index], out layout))
                {
                    NativeMethods.SetWindowPos(
                        layout.TaskList,
                        IntPtr.Zero,
                        0,
                        0,
                        0,
                        0,
                        NativeMethods.CenterPositionFlags);
                }
            }
        }

        internal static int CalculateCenteredOffset(
            int taskbarStart,
            int taskbarSize,
            int parentStart,
            int taskListStart,
            int groupStart,
            int groupEnd)
        {
            int groupSize = groupEnd - groupStart;
            int inset = groupStart - taskListStart;
            int targetListStart = taskbarStart + ((taskbarSize - groupSize) / 2) - inset;
            return targetListStart - parentStart;
        }

        internal static int CalculateSlidePosition(int start, int target, int elapsedMilliseconds)
        {
            if (elapsedMilliseconds <= 0)
            {
                return start;
            }

            if (elapsedMilliseconds >= SlideDurationMilliseconds)
            {
                return target;
            }

            double remaining = 1.0 - (elapsedMilliseconds / (double)SlideDurationMilliseconds);
            double progress = 1.0 - (remaining * remaining * remaining);
            return start + (int)Math.Round(
                (target - start) * progress,
                MidpointRounding.AwayFromZero);
        }

        internal static HashSet<IntPtr> FindEventWindows(IList<IntPtr> taskbars)
        {
            var windows = new HashSet<IntPtr>();
            for (int index = 0; index < taskbars.Count; index++)
            {
                TaskbarLayout layout;
                if (TryFindLayout(taskbars[index], out layout))
                {
                    windows.Add(taskbars[index]);
                    windows.Add(layout.Parent);
                    windows.Add(layout.TaskList);
                }
            }

            return windows;
        }

        private static bool Center(
            IList<IntPtr> taskbars,
            bool apply,
            bool forceScan,
            bool animate)
        {
            bool success = true;
            for (int index = 0; index < taskbars.Count; index++)
            {
                success = TryCenter(taskbars[index], apply, forceScan, animate) && success;
            }

            return success;
        }

        private static bool TryCenter(IntPtr taskbar, bool apply, bool forceScan, bool animate)
        {
            TaskbarLayout layout;
            NativeRect taskbarRect;
            NativeRect parentRect;
            NativeRect taskListRect;
            if (!TryFindLayout(taskbar, out layout)
                || !NativeMethods.GetWindowRect(taskbar, out taskbarRect)
                || !NativeMethods.GetWindowRect(layout.Parent, out parentRect)
                || !NativeMethods.GetWindowRect(layout.TaskList, out taskListRect))
            {
                return false;
            }

            object rawAccessible;
            Guid interfaceId = AccessibleInterfaceId;
            int result = NativeMethods.AccessibleObjectFromWindow(
                layout.TaskList,
                NativeMethods.ObjIdClient,
                ref interfaceId,
                out rawAccessible);
            if (result != 0)
            {
                return false;
            }

            try
            {
                var accessible = rawAccessible as IAccessible;
                int childCount;
                try
                {
                    childCount = accessible == null ? 0 : accessible.accChildCount;
                }
                catch (COMException)
                {
                    return false;
                }

                int taskbarStart = layout.Horizontal ? taskbarRect.Left : taskbarRect.Top;
                int taskbarSize = layout.Horizontal ? taskbarRect.Width : taskbarRect.Height;
                int parentStart = layout.Horizontal ? parentRect.Left : parentRect.Top;
                int taskListStart = layout.Horizontal ? taskListRect.Left : taskListRect.Top;
                TaskbarCenterState state;
                bool hasState = States.TryGetValue(layout.TaskList, out state);
                if (!forceScan
                    && States.TryGetValue(layout.TaskList, out state)
                    && state.ChildCount == childCount
                    && state.Horizontal == layout.Horizontal
                    && state.TaskbarStart == taskbarStart
                    && state.TaskbarSize == taskbarSize
                    && state.ParentStart == parentStart
                    && state.LastFullScan.ElapsedMilliseconds < PeriodicFullScanMilliseconds)
                {
                    return ApplyTarget(layout, parentStart, taskListStart, state, apply, animate);
                }

                int groupStart;
                int groupEnd;
                if (accessible == null
                    || !TryGetVisibleGroupBounds(
                        accessible,
                        childCount,
                        layout.Horizontal,
                        out groupStart,
                        out groupEnd))
                {
                    return false;
                }

                int relativeOffset = CalculateCenteredOffset(
                    taskbarStart,
                    taskbarSize,
                    parentStart,
                    taskListStart,
                    groupStart,
                    groupEnd);
                int expectedScreenStart = parentStart + relativeOffset;
                if (!hasState)
                {
                    state = new TaskbarCenterState();
                }

                state.ChildCount = childCount;
                state.Horizontal = layout.Horizontal;
                state.TaskbarStart = taskbarStart;
                state.TaskbarSize = taskbarSize;
                state.ParentStart = parentStart;
                state.ExpectedScreenStart = expectedScreenStart;
                state.RelativeOffset = relativeOffset;
                if (state.LastFullScan == null)
                {
                    state.LastFullScan = Stopwatch.StartNew();
                }
                else
                {
                    state.LastFullScan.Restart();
                }

                States[layout.TaskList] = state;
                return ApplyTarget(layout, parentStart, taskListStart, state, apply, animate);
            }
            finally
            {
                if (rawAccessible != null && Marshal.IsComObject(rawAccessible))
                {
                    Marshal.ReleaseComObject(rawAccessible);
                }
            }
        }

        private static bool ApplyTarget(
            TaskbarLayout layout,
            int parentStart,
            int taskListStart,
            TaskbarCenterState state,
            bool apply,
            bool animate)
        {
            if (!apply)
            {
                return true;
            }

            if (taskListStart == state.ExpectedScreenStart)
            {
                state.Animating = false;
                return true;
            }

            if (!animate)
            {
                state.Animating = false;
                return Move(layout, state.RelativeOffset);
            }

            long now = Stopwatch.GetTimestamp();
            if (!state.Animating
                || state.AnimationTargetScreenStart != state.ExpectedScreenStart)
            {
                state.Animating = true;
                state.AnimationStartScreenStart = taskListStart;
                state.AnimationTargetScreenStart = state.ExpectedScreenStart;
                state.AnimationStartedTimestamp = now;
            }

            int elapsedMilliseconds = (int)(
                ((now - state.AnimationStartedTimestamp) * 1000L) / Stopwatch.Frequency);
            int screenStart = CalculateSlidePosition(
                state.AnimationStartScreenStart,
                state.AnimationTargetScreenStart,
                elapsedMilliseconds);
            if (screenStart == state.AnimationTargetScreenStart)
            {
                state.Animating = false;
            }

            return screenStart == taskListStart
                || Move(layout, screenStart - parentStart);
        }

        private static bool Move(TaskbarLayout layout, int relativeOffset)
        {
            return NativeMethods.SetWindowPos(
                layout.TaskList,
                IntPtr.Zero,
                layout.Horizontal ? relativeOffset : 0,
                layout.Horizontal ? 0 : relativeOffset,
                0,
                0,
                NativeMethods.CenterPositionFlags);
        }

        private static bool TryGetVisibleGroupBounds(
            IAccessible accessible,
            int childCount,
            bool horizontal,
            out int groupStart,
            out int groupEnd)
        {
            groupStart = Int32.MaxValue;
            groupEnd = Int32.MinValue;

            for (int childIndex = 1; childIndex <= childCount; childIndex++)
            {
                int left;
                int top;
                int width;
                int height;
                try
                {
                    accessible.accLocation(out left, out top, out width, out height, childIndex);
                }
                catch (COMException)
                {
                    continue;
                }

                if (width <= 0 || height <= 0)
                {
                    continue;
                }

                int start = horizontal ? left : top;
                int end = start + (horizontal ? width : height);
                groupStart = Math.Min(groupStart, start);
                groupEnd = Math.Max(groupEnd, end);
            }

            return groupStart != Int32.MaxValue && groupEnd > groupStart;
        }

        internal static bool TryFindLayout(IntPtr taskbar, out TaskbarLayout layout)
        {
            IntPtr rebar = NativeMethods.FindWindowEx(
                taskbar,
                IntPtr.Zero,
                "ReBarWindow32",
                null);
            IntPtr parent = NativeMethods.FindWindowEx(
                rebar,
                IntPtr.Zero,
                "MSTaskSwWClass",
                null);
            IntPtr taskList = NativeMethods.FindWindowEx(
                parent,
                IntPtr.Zero,
                "MSTaskListWClass",
                null);

            if (taskList == IntPtr.Zero)
            {
                parent = NativeMethods.FindWindowEx(
                    taskbar,
                    IntPtr.Zero,
                    "WorkerW",
                    null);
                taskList = NativeMethods.FindWindowEx(
                    parent,
                    IntPtr.Zero,
                    "MSTaskListWClass",
                    null);
            }

            if (parent == IntPtr.Zero || taskList == IntPtr.Zero)
            {
                layout = new TaskbarLayout();
                return false;
            }

            NativeRect taskbarRect;
            if (!NativeMethods.GetWindowRect(taskbar, out taskbarRect))
            {
                layout = new TaskbarLayout();
                return false;
            }

            layout = new TaskbarLayout
            {
                Parent = parent,
                TaskList = taskList,
                Horizontal = taskbarRect.Width >= taskbarRect.Height
            };
            return true;
        }
    }

    internal sealed class TaskbarCenterState
    {
        internal int ChildCount;
        internal bool Horizontal;
        internal int TaskbarStart;
        internal int TaskbarSize;
        internal int ParentStart;
        internal int ExpectedScreenStart;
        internal int RelativeOffset;
        internal Stopwatch LastFullScan;
        internal bool Animating;
        internal int AnimationStartScreenStart;
        internal int AnimationTargetScreenStart;
        internal long AnimationStartedTimestamp;
    }

    internal struct TaskbarLayout
    {
        internal IntPtr Parent;
        internal IntPtr TaskList;
        internal bool Horizontal;
    }

    internal enum AccentState
    {
        Disabled = 0,
        EnableTransparentGradient = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;

        internal NativeRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        internal int Width { get { return Right - Left; } }
        internal int Height { get { return Bottom - Top; } }

        internal static bool Equals(NativeRect left, NativeRect right)
        {
            return left.Left == right.Left
                && left.Top == right.Top
                && left.Right == right.Right
                && left.Bottom == right.Bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DwmThumbnailProperties
    {
        internal uint Flags;
        internal NativeRect Destination;
        internal NativeRect Source;
        internal byte Opacity;

        [MarshalAs(UnmanagedType.Bool)]
        internal bool Visible;

        [MarshalAs(UnmanagedType.Bool)]
        internal bool SourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeMessage
    {
        internal IntPtr Window;
        internal uint Message;
        internal UIntPtr WParam;
        internal IntPtr LParam;
        internal uint Time;
        internal NativePoint Point;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Monitor;
        internal NativeRect WorkArea;
        internal uint Flags;
    }

    internal static class NativeMethods
    {
        internal delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
        internal delegate void WinEventProc(
            IntPtr hook,
            uint eventType,
            IntPtr window,
            int objectId,
            int childId,
            uint eventThread,
            uint eventTime);

        internal const int ObjIdClient = unchecked((int)0xFFFFFFFC);
        internal const uint EventSystemForeground = 0x0003;
        internal const uint EventObjectCreate = 0x8000;
        internal const uint EventObjectDestroy = 0x8001;
        internal const uint EventObjectShow = 0x8002;
        internal const uint EventObjectHide = 0x8003;
        internal const uint EventObjectReorder = 0x8004;
        internal const uint EventObjectStateChange = 0x800A;
        internal const uint EventObjectLocationChange = 0x800B;
        internal const uint WinEventOutOfContext = 0x0000;
        internal const uint WinEventSkipOwnProcess = 0x0002;
        internal const uint WmQuit = 0x0012;
        internal const uint WmReconfigureWatcher = 0x8001;
        internal const uint MonitorDefaultToNearest = 0x00000002;
        internal const int SwHide = 0;
        internal const int SwShowNoActivate = 4;
        internal const uint PmNoRemove = 0x0000;
        internal const uint WsPopup = 0x80000000;
        internal const uint WsVisible = 0x10000000;
        internal const uint WsExTransparent = 0x00000020;
        internal const uint WsExToolWindow = 0x00000080;
        internal const uint WsExNoActivate = 0x08000000;
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpNoZOrder = 0x0004;
        internal const uint SwpNoActivate = 0x0010;
        internal const uint SwpShowWindow = 0x0040;
        internal const uint SwpNoSendChanging = 0x0400;
        internal const uint SwpAsyncWindowPos = 0x4000;
        internal const uint CenterPositionFlags =
            SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpNoSendChanging | SwpAsyncWindowPos;
        internal const uint DwmTnpRectDestination = 0x00000001;
        internal const uint DwmTnpRectSource = 0x00000002;
        internal const uint DwmTnpOpacity = 0x00000004;
        internal const uint DwmTnpVisible = 0x00000008;
        internal const uint DwmTnpSourceClientAreaOnly = 0x00000010;
        internal const int TransparentGradientColor = 0x00000001;

        private const int WindowCompositionAttributeAccentPolicy = 19;

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            internal AccentState AccentState;
            internal int AccentFlags;
            internal int GradientColor;
            internal int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            internal int Attribute;
            internal IntPtr Data;
            internal int SizeOfData;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(
            IntPtr parent,
            IntPtr childAfter,
            string className,
            string windowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumChildWindows(
            IntPtr parent,
            EnumWindowsProc callback,
            IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int maximum);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr CreateWindowEx(
            uint extendedStyle,
            string className,
            string windowName,
            uint style,
            int x,
            int y,
            int width,
            int height,
            IntPtr parent,
            IntPtr menu,
            IntPtr instance,
            IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(
            IntPtr window,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetWinEventHook(
            uint eventMinimum,
            uint eventMaximum,
            IntPtr module,
            WinEventProc callback,
            uint processId,
            uint threadId,
            uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        internal static extern int GetMessage(
            out NativeMessage message,
            IntPtr window,
            uint minimum,
            uint maximum);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool PeekMessage(
            out NativeMessage message,
            IntPtr window,
            uint minimum,
            uint maximum,
            uint remove);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TranslateMessage(ref NativeMessage message);

        [DllImport("user32.dll")]
        internal static extern IntPtr DispatchMessage(ref NativeMessage message);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool PostThreadMessage(
            uint threadId,
            uint message,
            UIntPtr wParam,
            IntPtr lParam);

        [DllImport("kernel32.dll")]
        internal static extern uint GetCurrentThreadId();

        [DllImport("dwmapi.dll")]
        internal static extern int DwmRegisterThumbnail(
            IntPtr destination,
            IntPtr source,
            out IntPtr thumbnail);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmUpdateThumbnailProperties(
            IntPtr thumbnail,
            ref DwmThumbnailProperties properties);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmUnregisterThumbnail(IntPtr thumbnail);

        [DllImport("oleacc.dll")]
        internal static extern int AccessibleObjectFromWindow(
            IntPtr window,
            int objectId,
            ref Guid interfaceId,
            [MarshalAs(UnmanagedType.Interface)] out object accessible);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(
            IntPtr window,
            ref WindowCompositionAttributeData data);

        internal static string GetClassName(IntPtr window)
        {
            var className = new StringBuilder(128);
            GetClassName(window, className, className.Capacity);
            return className.ToString();
        }

        internal static bool TrySetAccent(IntPtr window, AccentState accent)
        {
            var policy = new AccentPolicy
            {
                AccentState = accent,
                AccentFlags = 0,
                // Windows 10 replaces an all-zero transparent payload with the system accent color.
                GradientColor = accent == AccentState.EnableTransparentGradient
                    ? TransparentGradientColor
                    : 0,
                AnimationId = 0
            };

            int size = Marshal.SizeOf(typeof(AccentPolicy));
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, memory, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WindowCompositionAttributeAccentPolicy,
                    Data = memory,
                    SizeOfData = size
                };

                return SetWindowCompositionAttribute(window, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(memory);
            }
        }
    }
}
