using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;

namespace TriQuotaWidget
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = @"Local\TriQuotaWidget_SingleInstance";
        private const string WakeEventName = @"Local\TriQuotaWidget_WakeEvent";

        [STAThread]
        public static int Main(string[] args)
        {
            bool selfTest = false;
            bool dumpJson = false;
            bool forceAll = false;
            bool tray = false;
            bool previewMode = false;
            bool mockNotRunning = false;
            bool previewCompact = false;
            bool pluginMode = false;
            bool diagnostics = false;
            bool? setAutoStartArg = null;
            bool queryAutoStartStatus = false;
            string previewPath = null;
            int previewWidth = 0;
            int previewHeight = 0;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.Equals(arg, "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        selfTest = true;
                    }
                    else if (string.Equals(arg, "--dump-json", StringComparison.OrdinalIgnoreCase))
                    {
                        dumpJson = true;
                    }
                    else if (string.Equals(arg, "--force-all", StringComparison.OrdinalIgnoreCase))
                    {
                        forceAll = true;
                    }
                    else if (string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase))
                    {
                        tray = true;
                    }
                    else if (string.Equals(arg, "--plugin-mode", StringComparison.OrdinalIgnoreCase))
                    {
                        pluginMode = true;
                    }
                    else if (string.Equals(arg, "--mock-not-running", StringComparison.OrdinalIgnoreCase))
                    {
                        mockNotRunning = true;
                    }
                    else if (string.Equals(arg, "--diagnostics", StringComparison.OrdinalIgnoreCase))
                    {
                        diagnostics = true;
                    }
                    else if (string.Equals(arg, "--autostart-on", StringComparison.OrdinalIgnoreCase))
                    {
                        setAutoStartArg = true;
                    }
                    else if (string.Equals(arg, "--autostart-off", StringComparison.OrdinalIgnoreCase))
                    {
                        setAutoStartArg = false;
                    }
                    else if (string.Equals(arg, "--autostart-status", StringComparison.OrdinalIgnoreCase))
                    {
                        queryAutoStartStatus = true;
                    }
                    else if (string.Equals(arg, "--preview-shot", StringComparison.OrdinalIgnoreCase))
                    {
                        previewMode = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        {
                            i++;
                            previewPath = args[i];
                        }
                        int parsedNumber;
                        if (i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedNumber))
                        {
                            i++;
                            previewWidth = parsedNumber;
                            if (i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedNumber))
                            {
                                i++;
                                previewHeight = parsedNumber;
                            }
                        }
                        if (i + 1 < args.Length && string.Equals(args[i + 1], "compact", StringComparison.OrdinalIgnoreCase))
                        {
                            i++;
                            previewCompact = true;
                        }
                    }
                }
            }

            if (setAutoStartArg.HasValue)
            {
                Win32Helper.EnsureConsoleOutput();
                string exePath = ResolveCurrentExecutablePath();
                bool ok = SettingsStore.SetAutoStart(setAutoStartArg.Value, exePath);
                string regCmd = SettingsStore.GetAutoStartCommand();
                Console.WriteLine("AutoStartSet=" + (ok ? "true" : "false")
                    + "; Enabled=" + (SettingsStore.IsAutoStartEnabled() ? "true" : "false")
                    + "; Command=" + (regCmd ?? ""));
                return ok ? 0 : 1;
            }

            if (queryAutoStartStatus)
            {
                Win32Helper.EnsureConsoleOutput();
                bool enabled = SettingsStore.IsAutoStartEnabled();
                string regCmd = SettingsStore.GetAutoStartCommand();
                Console.WriteLine("AutoStartEnabled=" + (enabled ? "true" : "false")
                    + "; Command=" + (regCmd ?? ""));
                return 0;
            }

            if (diagnostics)
            {
                Win32Helper.EnsureConsoleOutput();
                AppSettings diagSettings = SettingsStore.Load();
                bool antigravityOpen = false;
                try { antigravityOpen = QuotaCollector.IsAntigravityWindowOpen(); } catch (Exception) { }
                Console.WriteLine("DataDirectory=" + SettingsStore.DataDirectory);
                Console.WriteLine("SettingsPath=" + SettingsStore.SettingsPath);
                Console.WriteLine("LastSaveError=" + (SettingsStore.LastSaveError ?? "none"));
                Console.WriteLine("Topmost=" + diagSettings.Topmost + "; CompactMode=" + diagSettings.CompactMode
                    + "; AutoFollowAntigravity=" + diagSettings.AutoFollowAntigravity
                    + "; QueryOnlyWhenRunning=" + diagSettings.QueryOnlyWhenRunning);
                Console.WriteLine("Bounds=(" + diagSettings.Left.ToString(CultureInfo.InvariantCulture) + ","
                    + diagSettings.Top.ToString(CultureInfo.InvariantCulture) + ","
                    + diagSettings.Width.ToString(CultureInfo.InvariantCulture) + ","
                    + diagSettings.Height.ToString(CultureInfo.InvariantCulture) + ")");
                Console.WriteLine("AutoStartEnabled=" + SettingsStore.IsAutoStartEnabled()
                    + "; AutoStartCommand=" + (SettingsStore.GetAutoStartCommand() ?? ""));
                Console.WriteLine("AntigravityWindowOpen=" + antigravityOpen);
                return 0;
            }

            if (selfTest)
            {
                Win32Helper.EnsureConsoleOutput();
                return SelfTests.RunAll();
            }

            if (dumpJson)
            {
                Win32Helper.EnsureConsoleOutput();
                return RunDumpJson(forceAll);
            }

            if (previewMode)
            {
                return RunPreviewShot(previewPath, previewWidth, previewHeight, previewCompact, mockNotRunning);
            }

            return RunGui(tray, pluginMode);
        }

        internal static string ResolveCurrentExecutablePath()
        {
            try
            {
                Process process = Process.GetCurrentProcess();
                if (process != null && process.MainModule != null && !string.IsNullOrEmpty(process.MainModule.FileName))
                {
                    return process.MainModule.FileName;
                }
            }
            catch (Exception)
            {
            }
            try
            {
                string location = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(location))
                {
                    return location;
                }
            }
            catch (Exception)
            {
            }
            return "";
        }

        private static int RunDumpJson(bool forceAll)
        {
            try
            {
                AppSettings settings = SettingsStore.Load();
                TriQuotaSnapshot snapshot;
                using (QuotaCollector collector = new QuotaCollector())
                {
                    snapshot = collector.CollectAsync(settings, forceAll, forceAll).GetAwaiter().GetResult();
                }
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4 * 1024 * 1024;
                string json = serializer.Serialize(snapshot);
                Console.WriteLine(json);
                return 0;
            }
            catch (Exception)
            {
                try
                {
                    Console.Error.WriteLine("TriQuotaWidget --dump-json failed");
                }
                catch (Exception)
                {
                    // Error output is best effort.
                }
                return 1;
            }
        }

        private static int RunPreviewShot(string path, int width, int height, bool compact, bool mockNotRunning)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    Win32Helper.EnsureConsoleOutput();
                    try
                    {
                        Console.Error.WriteLine("--preview-shot requires an output PNG path");
                    }
                    catch (Exception)
                    {
                        // Error output is best effort.
                    }
                    return 1;
                }

                AppSettings settings = SettingsStore.Load();
                TriQuotaSnapshot snapshot = null;
                try
                {
                    if (settings.AutoRefreshEnabled)
                    {
                        using (QuotaCollector collector = new QuotaCollector())
                        {
                            snapshot = collector.CollectAsync(settings, false, false).GetAwaiter().GetResult();
                        }
                    }
                }
                catch (Exception)
                {
                    snapshot = new TriQuotaSnapshot();
                }
                if (snapshot == null)
                {
                    snapshot = new TriQuotaSnapshot();
                }
                if (string.IsNullOrEmpty(snapshot.FetchedAt))
                {
                    snapshot.FetchedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                }
                if (mockNotRunning)
                {
                    snapshot.Codex = MakeCodexNotRunning();
                    snapshot.DeepSeek = MakeDeepSeekNotRunning();
                }

                int renderWidth = width > 0 ? width : 720;
                int renderHeight = height > 0 ? height : 520;
                if (renderWidth < 620)
                {
                    renderWidth = 620;
                }
                if (renderHeight < 125)
                {
                    renderHeight = 125;
                }

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                WidgetWindow window = new WidgetWindow(settings, snapshot, null, true);
                window.RenderPreviewToPng(path, renderWidth, renderHeight, false);
                string compactPath = BuildCompactPreviewPath(path);
                window.RenderPreviewToPng(
                    compactPath,
                    (int)Math.Round(WidgetWindow.ResolveCompactWidth(settings)),
                    (int)Math.Round(WidgetWindow.CompactDefaultHeight),
                    true);
                try
                {
                    window.AllowCloseAndClose();
                }
                catch (Exception)
                {
                    // Window cleanup is best effort.
                }
                try
                {
                    app.Shutdown();
                }
                catch (Exception)
                {
                    // Application shutdown is best effort.
                }
                return 0;
            }
            catch (Exception ex)
            {
                Win32Helper.EnsureConsoleOutput();
                try
                {
                    Console.Error.WriteLine("TriQuotaWidget --preview-shot failed: " + ex.Message);
                }
                catch (Exception)
                {
                    // Error output is best effort.
                }
                return 1;
            }
        }

        private static string BuildCompactPreviewPath(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath);
            string name = Path.GetFileNameWithoutExtension(fullPath);
            string compactName = name + "-compact.png";
            if (string.IsNullOrEmpty(directory))
            {
                return compactName;
            }
            return Path.Combine(directory, compactName);
        }

        private static CodexQuota MakeCodexNotRunning()
        {
            CodexQuota quota = new CodexQuota();
            quota.Ok = false;
            quota.State = "not_running";
            quota.Source = "none";
            quota.ProcessRunning = false;
            quota.Error = null;
            quota.ErrorCode = null;
            return quota;
        }

        private static DeepSeekQuota MakeDeepSeekNotRunning()
        {
            DeepSeekQuota quota = new DeepSeekQuota();
            quota.Ok = false;
            quota.State = "not_running";
            quota.Source = "none";
            quota.ProcessRunning = false;
            quota.Error = null;
            quota.ErrorCode = null;
            return quota;
        }

        private static int RunGui(bool startInTray, bool pluginMode)
        {
            bool createdNew = false;
            Mutex mutex = null;
            try
            {
                mutex = new Mutex(true, SingleInstanceMutexName, out createdNew);
            }
            catch (Exception)
            {
                mutex = null;
                createdNew = true;
            }

            if (mutex != null && !createdNew)
            {
                try
                {
                    using (EventWaitHandle existing = EventWaitHandle.OpenExisting(WakeEventName))
                    {
                        existing.Set();
                    }
                }
                catch (Exception)
                {
                    // The first instance may still be starting.
                }
                try
                {
                    mutex.Dispose();
                }
                catch (Exception)
                {
                    // Mutex cleanup is best effort.
                }
                return 0;
            }

            EventWaitHandle wakeEvent = null;
            try
            {
                bool eventCreated;
                wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName, out eventCreated);
            }
            catch (Exception)
            {
                wakeEvent = null;
            }

            AppSettings settings = SettingsStore.Load();
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            AppController controller = new AppController(settings, app, startInTray, pluginMode, mutex, wakeEvent);
            app.Startup += delegate
            {
                controller.Start();
            };
            app.Exit += delegate { controller.DisposeCollector(); };
            try
            {
                app.Run();
            }
            finally
            {
                if (mutex != null)
                {
                    try
                    {
                        mutex.ReleaseMutex();
                    }
                    catch (Exception)
                    {
                        // The controller may already have released the mutex.
                    }
                    try
                    {
                        mutex.Dispose();
                    }
                    catch (Exception)
                    {
                        // Mutex cleanup is best effort.
                    }
                }
            }
            return 0;
        }
    }

    internal sealed class AppController
    {
        private readonly AppSettings _settings;
        private readonly Application _app;
        private readonly bool _startInTray;
        private readonly bool _pluginMode;
        private Mutex _mutex;
        private EventWaitHandle _wakeEvent;
        private QuotaCollector _collector;
        private WidgetWindow _window;
        private TrayManager _tray;
        private DispatcherTimer _refreshTimer;
        private Thread _wakeThread;
        private Thread _followThread;
        private volatile bool _exiting;
        private volatile bool _antigravityOpen;
        private int _pluginWindowReappeared;
        private volatile bool _suppressAutoShow;
        private DateTime _lastRefreshUtc = DateTime.MinValue;

        public AppController(AppSettings settings, Application app, bool startInTray, bool pluginMode, Mutex mutex, EventWaitHandle wakeEvent)
        {
            _settings = settings;
            _app = app;
            _startInTray = startInTray;
            _pluginMode = pluginMode;
            _mutex = mutex;
            _wakeEvent = wakeEvent;
        }

        public AppSettings Settings
        {
            get { return _settings; }
        }

        public bool IsWindowVisible
        {
            get { return _window != null && _window.IsVisible; }
        }

        public bool IsCompactEffective
        {
            get { return _window != null && _window.IsCompactEffective; }
        }

        public void Start()
        {
            if (_exiting)
            {
                return;
            }
            _collector = new QuotaCollector();
            _window = new WidgetWindow(_settings, null, _collector, false);
            _window.HiddenToTray += OnWindowHiddenByUser;
            _window.IsVisibleChanged += OnWindowVisibilityChanged;
            _window.AutoRefreshChanged += OnAutoRefreshChanged;
            EnsureTrayVisible(false);
            try
            {
                _antigravityOpen = QuotaCollector.IsAntigravityWindowOpen();
            }
            catch (Exception)
            {
                _antigravityOpen = false;
            }
            StartFollowThread();
            StartWakeThread();
            StartRefreshTimer();
            bool showInitially = !_startInTray;
            if (showInitially)
            {
                ShowWindowAndRefresh();
            }
            else
            {
                EnsureTrayVisible(true);
            }
        }

        private void EnsureTrayVisible(bool reRegister)
        {
            if (_exiting)
            {
                return;
            }
            if (_tray == null)
            {
                try
                {
                    _tray = new TrayManager(this);
                }
                catch (Exception)
                {
                    // Retry on the next application wake.
                }
            }
            else
            {
                _tray.EnsureVisible(reRegister);
            }
        }

        private void StartRefreshTimer()
        {
            _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, _app.Dispatcher);
            int interval = _settings.RefreshIntervalSeconds;
            if (interval < 5)
            {
                interval = 60;
            }
            _refreshTimer.Interval = TimeSpan.FromSeconds(interval);
            _refreshTimer.Tick += delegate
            {
                if (_exiting || _window == null)
                {
                    return;
                }
                if (_window.IsVisible && !_window.IsRefreshing)
                {
                    TriggerWindowRefresh();
                }
                else if (!_window.IsVisible && _refreshTimer != null)
                {
                    _refreshTimer.Stop();
                }
            };
            RestartRefreshTimer();
        }

        private void RestartRefreshTimer()
        {
            if (_refreshTimer == null)
            {
                return;
            }
            try
            {
                _refreshTimer.Stop();
                if (_settings.AutoRefreshEnabled && !_exiting && _window != null && _window.IsVisible)
                {
                    _refreshTimer.Start();
                }
            }
            catch (Exception)
            {
                // Timer restart is best effort.
            }
        }

        private void OnAutoRefreshChanged(object sender, EventArgs e)
        {
            RestartRefreshTimer();
            if (_window != null && _window.IsVisible)
            {
                TriggerWindowRefresh();
            }
        }

        private void OnWindowVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_exiting || _window == null)
            {
                return;
            }
            if (_window.IsVisible)
            {
                RestartRefreshTimer();
                if (!_window.IsRefreshing
                    && (_lastRefreshUtc == DateTime.MinValue
                        || (DateTime.UtcNow - _lastRefreshUtc).TotalSeconds > 15.0))
                {
                    TriggerWindowRefresh();
                }
            }
            else
            {
                try
                {
                    if (_refreshTimer != null)
                    {
                        _refreshTimer.Stop();
                    }
                }
                catch (Exception)
                {
                    // Timer stop is best effort.
                }
            }
        }

        private void TriggerWindowRefresh()
        {
            if (_exiting || _window == null || !_settings.AutoRefreshEnabled || _window.IsRefreshing)
            {
                return;
            }
            _lastRefreshUtc = DateTime.UtcNow;
            IgnoreTask(_window.RefreshAllAsync(false, true));
        }

        private void StartFollowThread()
        {
            _followThread = new Thread(FollowLoop);
            _followThread.IsBackground = true;
            _followThread.Name = "TriQuotaFollow";
            _followThread.Start();
        }

        private void StartWakeThread()
        {
            if (_wakeEvent == null)
            {
                return;
            }
            _wakeThread = new Thread(delegate()
            {
                while (!_exiting)
                {
                    bool signaled = false;
                    try
                    {
                        signaled = _wakeEvent.WaitOne(500);
                    }
                    catch (Exception)
                    {
                        if (_exiting)
                        {
                            break;
                        }
                        try
                        {
                            Thread.Sleep(200);
                        }
                        catch (Exception)
                        {
                            break;
                        }
                    }
                    if (signaled && !_exiting)
                    {
                        try
                        {
                            _app.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                EnsureTrayVisible(true);
                                ShowWindowAndRefresh();
                            }));
                        }
                        catch (Exception)
                        {
                            // Dispatcher may already be shutting down.
                        }
                    }
                }
            });
            _wakeThread.IsBackground = true;
            _wakeThread.Name = "TriQuotaWake";
            _wakeThread.Start();
        }

        private void FollowLoop()
        {
            int missingPolls = 0;
            Stopwatch missingWindow = new Stopwatch();
            while (!_exiting)
            {
                bool isOpen = false;
                try
                {
                    isOpen = QuotaCollector.IsAntigravityWindowOpen();
                }
                catch (Exception)
                {
                    isOpen = false;
                }
                if (_pluginMode && Interlocked.Exchange(ref _pluginWindowReappeared, 0) != 0)
                {
                    // The dispatcher's recheck observed a window between two polls.
                    _antigravityOpen = true;
                    isOpen = true;
                }
                if (isOpen)
                {
                    missingPolls = 0;
                    missingWindow.Reset();
                }
                else if (_pluginMode && _antigravityOpen)
                {
                    missingWindow.Start();
                    missingPolls++;
                    if (missingPolls < 3 || missingWindow.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        isOpen = true;
                    }
                }
                if (isOpen != _antigravityOpen)
                {
                    bool wasOpen = _antigravityOpen;
                    _antigravityOpen = isOpen;
                    if (!isOpen)
                    {
                        try
                        {
                            _app.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                HandleAntigravityClosed();
                            }));
                        }
                        catch (Exception)
                        {
                            // Dispatcher may already be shutting down.
                        }
                    }
                    else if (!wasOpen)
                    {
                        try
                        {
                            _app.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                HandleAntigravityOpened();
                            }));
                        }
                        catch (Exception)
                        {
                            // Dispatcher may already be shutting down.
                        }
                    }
                }
                for (int i = 0; i < 20 && !_exiting; i++)
                {
                    try
                    {
                        Thread.Sleep(100);
                    }
                    catch (Exception)
                    {
                        break;
                    }
                }
            }
        }

        private void HandleAntigravityOpened()
        {
            if (_exiting || _window == null)
            {
                return;
            }
            if (!_antigravityOpen || !_settings.AutoFollowAntigravity || _suppressAutoShow)
            {
                return;
            }
            _window.ShowWindow();
            TriggerWindowRefresh();
        }

        private void HandleAntigravityClosed()
        {
            if (_exiting || _window == null || _antigravityOpen)
            {
                return;
            }
            _suppressAutoShow = false;
        }

        private void OnWindowHiddenByUser(object sender, EventArgs e)
        {
            _suppressAutoShow = true;
        }

        private void ShowWindowAndRefresh()
        {
            if (_exiting || _window == null)
            {
                return;
            }
            _suppressAutoShow = false;
            _window.ShowWindow();
            TriggerWindowRefresh();
        }

        public void ToggleWindowFromTray()
        {
            if (_window == null)
            {
                return;
            }
            if (_window.IsVisible)
            {
                _window.HideToTray();
            }
            else
            {
                ShowWindowAndRefresh();
            }
        }

        public void RefreshNow()
        {
            if (_window != null)
            {
                IgnoreTask(_window.RefreshAllAsync(false));
            }
        }

        public void ToggleCompactFromTray()
        {
            if (_window != null)
            {
                _window.ToggleCompact();
            }
        }

        public void SetTopmost(bool value)
        {
            if (_window != null)
            {
                _window.SetTopmost(value);
            }
            else
            {
                _settings.Topmost = value;
                SettingsStore.Save(_settings);
            }
        }

        public void ToggleAutoFollowAntigravity()
        {
            _settings.AutoFollowAntigravity = !_settings.AutoFollowAntigravity;
            if (_settings.AutoFollowAntigravity)
            {
                _suppressAutoShow = false;
            }
            SettingsStore.Save(_settings);
        }

        public void ToggleQueryOnlyWhenRunning()
        {
            _settings.QueryOnlyWhenRunning = !_settings.QueryOnlyWhenRunning;
            SettingsStore.Save(_settings);
        }

        public void ToggleMonitoring(MonitoringOption option)
        {
            if (_window != null)
            {
                _window.ToggleMonitoring(option);
            }
        }

        public void ToggleAutoStart()
        {
            string exePath = Program.ResolveCurrentExecutablePath();
            bool exactCurrentEnabled = SettingsStore.IsAutoStartConfiguredForExe(exePath);
            SettingsStore.SetAutoStart(!exactCurrentEnabled, exePath);
        }

        public void SetLanguage(string language)
        {
            if (_window != null)
            {
                _window.SetLanguage(language);
            }
            else
            {
                _settings.Language = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
                SettingsStore.Save(_settings);
            }
        }

        public void ResetWindowBounds()
        {
            if (_window != null)
            {
                _window.ResetBounds();
            }
        }

        private static void IgnoreTask(Task task)
        {
            if (task == null)
            {
                return;
            }
            task.ContinueWith(delegate(Task completed)
            {
                if (completed.IsFaulted)
                {
                    GC.KeepAlive(completed.Exception);
                }
            }, TaskContinuationOptions.OnlyOnFaulted);
        }

        public void DisposeCollector()
        {
            if (_collector != null)
            {
                _collector.Dispose();
                _collector = null;
            }
        }

        public void ExitApplication()
        {
            if (_exiting)
            {
                return;
            }
            _exiting = true;
            _suppressAutoShow = true;
            DisposeCollector();
            try
            {
                if (_refreshTimer != null)
                {
                    _refreshTimer.Stop();
                }
            }
            catch (Exception)
            {
                // Timer cleanup is best effort.
            }
            try
            {
                if (_wakeEvent != null)
                {
                    _wakeEvent.Set();
                }
            }
            catch (Exception)
            {
                // Wake signal is best effort.
            }
            try
            {
                if (_followThread != null && _followThread.IsAlive)
                {
                    _followThread.Join(800);
                }
            }
            catch (Exception)
            {
                // Thread join is best effort.
            }
            try
            {
                if (_wakeThread != null && _wakeThread.IsAlive)
                {
                    _wakeThread.Join(800);
                }
            }
            catch (Exception)
            {
                // Thread join is best effort.
            }
            try
            {
                if (_tray != null)
                {
                    _tray.Dispose();
                    _tray = null;
                }
            }
            catch (Exception)
            {
                // Tray cleanup is best effort.
            }
            try
            {
                if (_window != null)
                {
                    _window.AllowCloseAndClose();
                    _window = null;
                }
            }
            catch (Exception)
            {
                // Window cleanup is best effort.
            }
            try
            {
                if (_wakeEvent != null)
                {
                    _wakeEvent.Dispose();
                    _wakeEvent = null;
                }
            }
            catch (Exception)
            {
                // Event handle cleanup is best effort.
            }
            try
            {
                if (_mutex != null)
                {
                    _mutex.ReleaseMutex();
                    _mutex = null;
                }
            }
            catch (Exception)
            {
                // Mutex release is best effort.
            }
            try
            {
                _app.Shutdown();
            }
            catch (Exception)
            {
                // Application shutdown is best effort.
            }
        }
    }
}
