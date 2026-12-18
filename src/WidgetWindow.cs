using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using IOPath = System.IO.Path;
using WpfPath = System.Windows.Shapes.Path;

namespace TriQuotaWidget
{
    internal enum MonitoringOption { AutoRefresh, Antigravity, Codex, DeepSeek, CommandCode }

    public class WidgetWindow : Window
    {
        public const double CompactDefaultWidth = 600.0;
        public const double CompactDefaultHeight = 66.0;
        private const double CompactWideDefaultWidth = 700.0;
        private const double CompactMinWidth = 560.0;
        private const double CompactWideMinWidth = 660.0;
        private const double ExpandedMinWidth = 280.0;
        private const double DefaultExpandedWidth = 720.0;
        private const double DefaultExpandedHeight = 520.0;
        private const double WidthBreakpoint = 620.0;
        private const double HeightBreakpoint = 125.0;

        private static readonly SolidColorBrush BrightTextBrush = FrozenBrush(0xFF, 0xF8, 0xFA, 0xFC);
        private static readonly SolidColorBrush WarningPercentBrush = FrozenBrush(0xFF, 0xFB, 0xBF, 0x24);
        private static readonly SolidColorBrush DangerPercentBrush = FrozenBrush(0xFF, 0xFB, 0x71, 0x85);
        private static readonly SolidColorBrush ChipTextBrush = FrozenBrush(0xFF, 0xE2, 0xE8, 0xF0);
        private static readonly SolidColorBrush SoftLabelBrush = FrozenBrush(0xFF, 0x94, 0xA3, 0xB8);
        private static readonly SolidColorBrush MutedTextBrush = FrozenBrush(0xFF, 0x7C, 0x8A, 0xA3);
        private static readonly SolidColorBrush CardBackgroundBrush = FrozenBrush(0x12, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush CardBorderBrush = FrozenBrush(0x1C, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush SlotBackgroundBrush = FrozenBrush(0x0C, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush SlotBorderBrush = FrozenBrush(0x18, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush ErrorTextBrush = FrozenBrush(0xFF, 0xFD, 0xA4, 0xAF);
        private static readonly SolidColorBrush NotRunningTextBrush = FrozenBrush(0xFF, 0xCB, 0xD5, 0xE1);
        private static readonly SolidColorBrush NotRunningBadgeBackgroundBrush = FrozenBrush(0xFF, 0x26, 0x32, 0x48);
        private static readonly SolidColorBrush NotRunningBadgeBorderBrush = FrozenBrush(0xFF, 0x3B, 0x4C, 0x6B);

        private static readonly Color AntigravityAccentStart = Color.FromRgb(0x22, 0xD3, 0xEE);
        private static readonly Color AntigravityAccentEnd = Color.FromRgb(0x38, 0xBD, 0xF8);
        private static readonly Color CodexAccentStart = Color.FromRgb(0x34, 0xD3, 0x99);
        private static readonly Color CodexAccentEnd = Color.FromRgb(0x10, 0xB9, 0x81);
        private static readonly Color DeepSeekAccentStart = Color.FromRgb(0x63, 0x66, 0xF1);
        private static readonly Color DeepSeekAccentEnd = Color.FromRgb(0x8B, 0x5C, 0xF6);
        private static readonly Color CommandCodeAccentStart = Color.FromRgb(0xF9, 0x73, 0x16);
        private static readonly Color CommandCodeAccentEnd = Color.FromRgb(0xFB, 0xBF, 0x24);
        private static readonly Color AntigravityBarStart = Color.FromRgb(0x22, 0xD3, 0xEE);
        private static readonly Color AntigravityBarEnd = Color.FromRgb(0x38, 0xBD, 0xF8);
        private static readonly Color CodexBarStart = Color.FromRgb(0x34, 0xD3, 0x99);
        private static readonly Color CodexBarEnd = Color.FromRgb(0x10, 0xB9, 0x81);
        private static readonly Color CommandCodeBarStart = Color.FromRgb(0xF9, 0x73, 0x16);
        private static readonly Color CommandCodeBarEnd = Color.FromRgb(0xFB, 0xBF, 0x24);
        private static readonly Color ThirdPartyBarStart = Color.FromRgb(0xA7, 0x8B, 0xFA);
        private static readonly Color ThirdPartyBarEnd = Color.FromRgb(0x22, 0xD3, 0xEE);

        private readonly AppSettings _settings;
        private readonly QuotaCollector _collector;
        private readonly bool _previewMode;
        private readonly FontFamily _fontFamily;
        private TriQuotaSnapshot _snapshot;
        private Grid _root;
        private Border _card;
        private WpfPath _resizeGrip;
        private int _layoutMode;
        private bool _previewCompact;
        private bool _loaded;
        private bool _allowClose;
        private bool _applyingTopmost;
        private HwndSource _hwndSource;
        private readonly SemaphoreSlim _refreshGate = new SemaphoreSlim(1, 1);
        private CancellationTokenSource _antigravityLifetime = new CancellationTokenSource();
        private CancellationTokenSource _codexLifetime = new CancellationTokenSource();
        private CancellationTokenSource _deepSeekLifetime = new CancellationTokenSource();
        private CancellationTokenSource _commandCodeLifetime = new CancellationTokenSource();
        private bool _automaticRefresh;
        private double _lastExpandedWidth;
        private double _lastExpandedHeight;
        private DateTime _lastUpdatedLocal;
        private DispatcherTimer _saveTimer;

        public event EventHandler HiddenToTray;
        public event EventHandler AutoRefreshChanged;

        public WidgetWindow(AppSettings settings, TriQuotaSnapshot snapshot, QuotaCollector collector, bool previewMode)
        {
            _settings = settings != null ? settings : new AppSettings();
            _snapshot = snapshot;
            _collector = collector;
            _previewMode = previewMode;
            _fontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = !_previewMode;
            Title = "Tri-Quota Widget";
            ResizeMode = ResizeMode.NoResize;
            MinWidth = ExpandedMinWidth;
            MinHeight = 58.0;
            MaxWidth = 980.0;
            MaxHeight = 840.0;
            FontFamily = _fontFamily;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            if (!_previewMode)
            {
                double w = Clamp(_settings.Width, MinWidth, MaxWidth);
                double h = Clamp(_settings.Height, MinHeight, MaxHeight);
                Width = w;
                Height = h;
                Left = _settings.Left;
                Top = _settings.Top;
                Topmost = _settings.Topmost;
                Opacity = Clamp(_settings.Opacity, 0.1, 1.0);
                _lastExpandedWidth = w;
                _lastExpandedHeight = h >= HeightBreakpoint ? h : DefaultExpandedHeight;
                if (_lastExpandedHeight < HeightBreakpoint)
                {
                    _lastExpandedHeight = DefaultExpandedHeight;
                }
                if (_lastExpandedWidth < MinWidth)
                {
                    _lastExpandedWidth = DefaultExpandedWidth;
                }
                ClampToVirtualScreen();
            }
            else
            {
                Width = _settings.Width > 0 ? _settings.Width : DefaultExpandedWidth;
                Height = _settings.Height > 0 ? _settings.Height : DefaultExpandedHeight;
                Left = 0.0;
                Top = 0.0;
                Opacity = 1.0;
                _lastExpandedWidth = DefaultExpandedWidth;
                _lastExpandedHeight = DefaultExpandedHeight;
            }

            SyncLastUpdated();
            BuildChrome();
            _layoutMode = ComputeLayoutMode();
            RebuildContent();

            if (!_previewMode)
            {
                ContextMenu = CreateMonitoringMenu();
                Loaded += OnWindowLoaded;
                Activated += OnWindowActivationChanged;
                Deactivated += OnWindowActivationChanged;
                SizeChanged += OnWindowSizeChanged;
                LocationChanged += OnWindowLocationChanged;
                StateChanged += OnWindowStateChanged;
                Closing += OnWindowClosing;
                Closed += OnWindowClosed;
            }
        }

        public AppSettings Settings
        {
            get { return _settings; }
        }

        // The Command Code pill adds a fourth provider; give the strip enough
        // room that both of its percentages stay readable.
        public static double ResolveCompactWidth(AppSettings settings)
        {
            return settings != null && settings.CommandCodeEnabled
                ? CompactWideDefaultWidth : CompactDefaultWidth;
        }

        private static double ResolveCompactMinWidth(AppSettings settings)
        {
            return settings != null && settings.CommandCodeEnabled
                ? CompactWideMinWidth : CompactMinWidth;
        }

        public bool IsRefreshing
        {
            get { return _refreshGate.CurrentCount == 0; }
        }

        public bool IsCompactEffective
        {
            get { return ComputeLayoutMode() == 0; }
        }

        // ------------------------------------------------------------------
        // Public actions used by the tray / controller / preview
        // ------------------------------------------------------------------

        public void ShowWindow()
        {
            if (_previewMode)
            {
                return;
            }
            if (!_loaded)
            {
                ClampToVirtualScreen();
            }
            Topmost = _settings.Topmost;
            Opacity = Clamp(_settings.Opacity, 0.1, 1.0);
            if (!IsVisible)
            {
                Show();
            }
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            EnsureHwndHook();
            ApplyNativeTopmost();
            try
            {
                Activate();
            }
            catch (Exception)
            {
                // Activation is best effort.
            }
        }

        public void HideToTray()
        {
            if (_previewMode)
            {
                return;
            }
            FlushPendingSave();
            if (!IsVisible)
            {
                return;
            }
            Hide();
            EventHandler handler = HiddenToTray;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
            try
            {
                GC.Collect(1, GCCollectionMode.Optimized);
            }
            catch (Exception)
            {
                // Memory trimming is best effort.
            }
        }

        public void AllowCloseAndClose()
        {
            _allowClose = true;
            DetachHwndHook();
            _antigravityLifetime.Cancel();
            _codexLifetime.Cancel();
            _deepSeekLifetime.Cancel();
            FlushPendingSave();
            try
            {
                if (IsVisible || IsLoaded)
                {
                    Close();
                }
            }
            catch (Exception)
            {
                // Window cleanup is best effort.
            }
        }

        public void ToggleCompact()
        {
            if (IsCompactEffective)
            {
                ExpandFromCompact();
            }
            else
            {
                EnterCompact();
            }
        }

        public void SetTopmost(bool value)
        {
            _settings.Topmost = value;
            Topmost = value;
            ApplyNativeTopmost();
            SaveSettingsNow();
            RebuildContent();
        }

        public void ToggleTopmost()
        {
            SetTopmost(!_settings.Topmost);
        }

        private void OnWindowActivationChanged(object sender, EventArgs e)
        {
            if (_settings.Topmost && IsVisible)
            {
                ApplyNativeTopmost();
            }
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            if (_previewMode || _allowClose)
            {
                return;
            }
            if (WindowState != WindowState.Minimized && IsVisible && _settings.Topmost)
            {
                ApplyNativeTopmost();
            }
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            DetachHwndHook();
        }

        private void EnsureHwndHook()
        {
            if (_previewMode || _hwndSource != null)
            {
                return;
            }
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }
            HwndSource source = HwndSource.FromHwnd(hwnd);
            if (source != null)
            {
                _hwndSource = source;
                _hwndSource.AddHook(WndProc);
            }
        }

        private void DetachHwndHook()
        {
            if (_hwndSource != null)
            {
                try
                {
                    _hwndSource.RemoveHook(WndProc);
                }
                catch (Exception)
                {
                }
                _hwndSource = null;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_previewMode && !_allowClose && IsVisible && WindowState != WindowState.Minimized)
            {
                if (msg == Win32Helper.WmActivateApp || msg == Win32Helper.WmDisplayChange)
                {
                    ApplyNativeTopmost();
                }
            }
            return IntPtr.Zero;
        }

        private void ApplyNativeTopmost()
        {
            if (_previewMode || _allowClose || _applyingTopmost)
            {
                return;
            }
            _applyingTopmost = true;
            try
            {
                EnsureHwndHook();
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    Win32Helper.SetWindowTopmost(hwnd, _settings.Topmost);
                }
            }
            finally
            {
                _applyingTopmost = false;
            }
        }

        public void SetLanguage(string language)
        {
            bool english = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
            bool chinese = string.Equals(language, "zh", StringComparison.OrdinalIgnoreCase);
            if (!english && !chinese)
            {
                return;
            }
            _settings.Language = english ? "en" : "zh";
            SaveSettingsNow();
            RebuildContent();
        }

        public void ToggleLanguage()
        {
            SetLanguage(IsEnglish ? "zh" : "en");
        }

        public void CycleOpacity()
        {
            double[] values = new double[] { 0.96, 0.85, 0.72, 0.60 };
            int nextIndex = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (Math.Abs(_settings.Opacity - values[i]) < 0.005)
                {
                    nextIndex = (i + 1) % values.Length;
                    break;
                }
            }
            _settings.Opacity = values[nextIndex];
            Opacity = values[nextIndex];
            SaveSettingsNow();
            RebuildContent();
        }

        public void ToggleThirdPartyPool()
        {
            _settings.ShowThirdPartyPool = !_settings.ShowThirdPartyPool;
            SaveSettingsNow();
            RebuildContent();
        }

        public void ResetBounds()
        {
            MinWidth = ExpandedMinWidth;
            double w = DefaultExpandedWidth;
            double h = DefaultExpandedHeight;
            double workLeft = SystemParameters.WorkArea.Left;
            double workTop = SystemParameters.WorkArea.Top;
            double workWidth = SystemParameters.WorkArea.Width;
            double workHeight = SystemParameters.WorkArea.Height;
            double left = workLeft + Math.Max(0.0, (workWidth - w) / 2.0);
            double top = workTop + Math.Max(0.0, (workHeight - h) / 2.0);

            _settings.CompactMode = false;
            Left = left;
            Top = top;
            Width = w;
            Height = h;
            _lastExpandedWidth = w;
            _lastExpandedHeight = h;
            ClampToVirtualScreen();
            _layoutMode = ComputeLayoutMode();
            RebuildContent();
            SaveBoundsNow();
        }

        internal void ToggleMonitoring(MonitoringOption option)
        {
            switch (option)
            {
                case MonitoringOption.AutoRefresh:
                    _settings.AutoRefreshEnabled = !_settings.AutoRefreshEnabled;
                    if (!_settings.AutoRefreshEnabled)
                    {
                        if (_automaticRefresh)
                        {
                            ResetRefreshLifetime(ref _antigravityLifetime);
                            ResetRefreshLifetime(ref _deepSeekLifetime);
                        }
                        ResetRefreshLifetime(ref _codexLifetime);
                        if (_collector != null)
                        {
                            _collector.StopCodex();
                        }
                    }
                    break;
                case MonitoringOption.Antigravity:
                    _settings.AntigravityEnabled = !_settings.AntigravityEnabled;
                    if (!_settings.AntigravityEnabled)
                    {
                        ResetRefreshLifetime(ref _antigravityLifetime);
                    }
                    break;
                case MonitoringOption.Codex:
                    _settings.CodexEnabled = !_settings.CodexEnabled;
                    if (!_settings.CodexEnabled)
                    {
                        ResetRefreshLifetime(ref _codexLifetime);
                        if (_collector != null)
                        {
                            _collector.StopCodex();
                        }
                    }
                    break;
                case MonitoringOption.DeepSeek:
                    _settings.DeepSeekEnabled = !_settings.DeepSeekEnabled;
                    if (!_settings.DeepSeekEnabled)
                    {
                        ResetRefreshLifetime(ref _deepSeekLifetime);
                    }
                    break;
                case MonitoringOption.CommandCode:
                    _settings.CommandCodeEnabled = !_settings.CommandCodeEnabled;
                    if (!_settings.CommandCodeEnabled)
                    {
                        ResetRefreshLifetime(ref _commandCodeLifetime);
                    }
                    break;
            }
            SaveSettingsNow();
            RebuildContent();
            if (option == MonitoringOption.AutoRefresh && AutoRefreshChanged != null)
            {
                AutoRefreshChanged(this, EventArgs.Empty);
            }
        }

        private static void ResetRefreshLifetime(ref CancellationTokenSource lifetime)
        {
            CancellationTokenSource previous = lifetime;
            lifetime = new CancellationTokenSource();
            previous.Cancel();
            previous.Dispose();
        }

        private Button CreateSettingsButton()
        {
            Button button = CreateToolbarButton("⚙", L("刷新设置", "Refresh Settings"), false, 13.0, delegate { });
            button.ContextMenu = CreateMonitoringMenu();
            button.Click += delegate
            {
                button.ContextMenu.PlacementTarget = button;
                button.ContextMenu.Placement = PlacementMode.Bottom;
                button.ContextMenu.IsOpen = true;
            };
            return button;
        }

        private ContextMenu CreateMonitoringMenu()
        {
            ContextMenu menu = new ContextMenu();
            MenuItem topmost = new MenuItem { IsCheckable = true, FontWeight = FontWeights.SemiBold };
            menu.Opened += delegate
            {
                topmost.Header = L("置顶", "Always on Top");
                topmost.IsChecked = _settings.Topmost;
                topmost.Foreground = topmost.IsChecked ? SystemColors.HighlightBrush : SystemColors.MenuTextBrush;
            };
            topmost.Click += delegate { ToggleTopmost(); };
            menu.Items.Add(topmost);
            menu.Items.Add(new Separator());
            AddMonitoringMenuItem(menu, () => L("自动刷新", "Auto Refresh"), () => _settings.AutoRefreshEnabled, MonitoringOption.AutoRefresh);
            menu.Items.Add(new Separator());
            AddMonitoringMenuItem(menu, () => "Antigravity", () => _settings.AntigravityEnabled, MonitoringOption.Antigravity);
            AddMonitoringMenuItem(menu, () => "Codex", () => _settings.CodexEnabled, MonitoringOption.Codex);
            AddMonitoringMenuItem(menu, () => "DeepSeek", () => _settings.DeepSeekEnabled, MonitoringOption.DeepSeek);
            AddMonitoringMenuItem(menu, () => "Command Code", () => _settings.CommandCodeEnabled, MonitoringOption.CommandCode);
            return menu;
        }

        private void AddMonitoringMenuItem(ContextMenu menu, Func<string> label, Func<bool> enabled, MonitoringOption option)
        {
            MenuItem item = new MenuItem { IsCheckable = true };
            menu.Opened += delegate
            {
                item.Header = label();
                item.IsChecked = enabled();
            };
            item.Click += delegate { ToggleMonitoring(option); };
            menu.Items.Add(item);
        }

        public Task RefreshAllAsync(bool forceAll, bool automatic = false)
        {
            return RefreshAsync(null, forceAll, automatic);
        }

        public Task RefreshCodexOnlyAsync()
        {
            return RefreshAsync(MonitoringOption.Codex, true, false);
        }

        public Task RefreshDeepSeekOnlyAsync()
        {
            return RefreshAsync(MonitoringOption.DeepSeek, true, false);
        }

        public Task RefreshCommandCodeOnlyAsync()
        {
            return RefreshAsync(MonitoringOption.CommandCode, true, false);
        }

        private async Task RefreshAsync(MonitoringOption? provider, bool force, bool automatic)
        {
            if (_collector == null || _allowClose || (automatic && !_settings.AutoRefreshEnabled)
                || (provider == MonitoringOption.Codex && !_settings.CodexEnabled)
                || (provider == MonitoringOption.DeepSeek && !_settings.DeepSeekEnabled)
                || (provider == MonitoringOption.CommandCode && !_settings.CommandCodeEnabled)
                || (!_settings.AntigravityEnabled && !_settings.CodexEnabled && !_settings.DeepSeekEnabled
                    && !_settings.CommandCodeEnabled)
                || !_refreshGate.Wait(0))
            {
                return;
            }

            try
            {
                _automaticRefresh = automatic;
                CancellationToken antigravity = _antigravityLifetime.Token;
                CancellationToken codex = _codexLifetime.Token;
                CancellationToken deepSeek = _deepSeekLifetime.Token;
                CancellationToken commandCode = _commandCodeLifetime.Token;
                RebuildContent();

                TriQuotaSnapshot result;
                if (provider == MonitoringOption.Codex)
                {
                    result = new TriQuotaSnapshot
                    {
                        Codex = await _collector.CollectCodexAsync(force, _settings.QueryOnlyWhenRunning, codex)
                    };
                }
                else if (provider == MonitoringOption.DeepSeek)
                {
                    result = new TriQuotaSnapshot
                    {
                        DeepSeek = await _collector.CollectDeepSeekAsync(force, _settings.QueryOnlyWhenRunning, deepSeek)
                    };
                }
                else if (provider == MonitoringOption.CommandCode)
                {
                    result = new TriQuotaSnapshot
                    {
                        CommandCode = await _collector.CollectCommandCodeAsync(commandCode)
                    };
                }
                else
                {
                    result = await _collector.CollectAsync(_settings, force, force, antigravity, codex, deepSeek, commandCode);
                }

                bool hasAntigravity = result.Antigravity != null && !antigravity.IsCancellationRequested;
                bool hasCodex = result.Codex != null && !codex.IsCancellationRequested;
                bool hasDeepSeek = result.DeepSeek != null && !deepSeek.IsCancellationRequested;
                bool hasCommandCode = result.CommandCode != null && !commandCode.IsCancellationRequested;
                if (!_allowClose && (hasAntigravity || hasCodex || hasDeepSeek || hasCommandCode))
                {
                    if (_snapshot == null)
                    {
                        _snapshot = new TriQuotaSnapshot();
                    }
                    if (hasAntigravity) { _snapshot.Antigravity = result.Antigravity; }
                    if (hasCodex) { _snapshot.Codex = result.Codex; }
                    if (hasDeepSeek) { _snapshot.DeepSeek = result.DeepSeek; }
                    if (hasCommandCode) { _snapshot.CommandCode = result.CommandCode; }
                    _snapshot.FetchedAt = result.FetchedAt ?? DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                    SyncLastUpdated();
                }
            }
            catch (OperationCanceledException)
            {
                // A monitoring switch changed while this refresh was running.
            }
            finally
            {
                _automaticRefresh = false;
                _refreshGate.Release();
                if (!_allowClose)
                {
                    RebuildContent();
                }
            }
        }

        public void RenderPreviewToPng(string path, int width, int height, bool compact)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("Preview path is required", "path");
            }
            if (width < 1)
            {
                width = (int)Math.Round(DefaultExpandedWidth);
            }
            if (height < 1)
            {
                height = (int)Math.Round(DefaultExpandedHeight);
            }
            _previewCompact = compact;
            Width = width;
            Height = height;
            _layoutMode = ComputeLayoutMode();
            RebuildContent();
            if (_root == null)
            {
                throw new InvalidOperationException("Widget visual root is not initialized");
            }
            _root.Width = width;
            _root.Height = height;
            _root.Measure(new Size(width, height));
            _root.Arrange(new Rect(0.0, 0.0, width, height));
            _root.UpdateLayout();

            double scale = 2.0;
            int pixelWidth = (int)Math.Round(width * scale);
            int pixelHeight = (int)Math.Round(height * scale);
            RenderTargetBitmap bitmap = new RenderTargetBitmap(
                pixelWidth,
                pixelHeight,
                96.0 * scale,
                96.0 * scale,
                PixelFormats.Pbgra32);
            bitmap.Render(_root);

            string fullPath = IOPath.GetFullPath(path);
            string directory = IOPath.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(stream);
                stream.Flush();
            }
        }

        // ------------------------------------------------------------------
        // Window chrome, resize thumbs, grip
        // ------------------------------------------------------------------

        private void BuildChrome()
        {
            Grid root = new Grid();
            root.Background = Brushes.Transparent;
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
            _root = root;

            _card = new Border();
            _card.CornerRadius = new CornerRadius(16);
            _card.Margin = new Thickness(10);
            LinearGradientBrush background = new LinearGradientBrush(
                Color.FromArgb(0xF0, 0x0C, 0x11, 0x1D),
                Color.FromArgb(0xF2, 0x14, 0x1C, 0x2E),
                new Point(0.0, 0.0),
                new Point(1.0, 1.0));
            _card.Background = background;
            _card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            _card.BorderThickness = new Thickness(1);

            DropShadowEffect shadow = new DropShadowEffect();
            shadow.Color = Color.FromRgb(0x00, 0x00, 0x00);
            shadow.BlurRadius = 14.0;
            shadow.ShadowDepth = 2.0;
            shadow.Direction = 315.0;
            shadow.Opacity = 0.45;
            _card.Effect = shadow;
            root.Children.Add(_card);

            AddResizeGrip(root);
            AddResizeThumbs(root);
            Content = root;
        }

        private void AddResizeGrip(Grid root)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(new Point(1.0, 11.0), false, false);
                context.LineTo(new Point(11.0, 1.0), true, false);
                context.BeginFigure(new Point(5.0, 12.0), false, false);
                context.LineTo(new Point(12.0, 5.0), true, false);
                context.BeginFigure(new Point(9.0, 12.0), false, false);
                context.LineTo(new Point(12.0, 9.0), true, false);
            }
            geometry.Freeze();

            WpfPath path = new WpfPath();
            path.Data = geometry;
            path.Stroke = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
            path.StrokeThickness = 1.2;
            path.StrokeStartLineCap = PenLineCap.Round;
            path.StrokeEndLineCap = PenLineCap.Round;
            path.Width = 13.0;
            path.Height = 13.0;
            path.HorizontalAlignment = HorizontalAlignment.Right;
            path.VerticalAlignment = VerticalAlignment.Bottom;
            path.Margin = new Thickness(0.0, 0.0, 15.0, 15.0);
            path.IsHitTestVisible = false;
            _resizeGrip = path;
            root.Children.Add(path);
        }

        private void UpdateResizeGrip()
        {
            if (_resizeGrip == null)
            {
                return;
            }
            _resizeGrip.RenderTransformOrigin = new Point(1.0, 1.0);
            if (_layoutMode == 0)
            {
                _resizeGrip.RenderTransform = new ScaleTransform(0.78, 0.78);
                _resizeGrip.Margin = new Thickness(0.0, 0.0, 14.0, 14.0);
            }
            else
            {
                _resizeGrip.RenderTransform = null;
                _resizeGrip.Margin = new Thickness(0.0, 0.0, 15.0, 15.0);
            }
        }

        private void AddResizeThumbs(Grid root)
        {
            AddResizeThumb(root, "N", HorizontalAlignment.Stretch, VerticalAlignment.Top, 0.0, 12.0, new Thickness(12.0, 2.0, 12.0, 0.0), Cursors.SizeNS);
            AddResizeThumb(root, "S", HorizontalAlignment.Stretch, VerticalAlignment.Bottom, 0.0, 12.0, new Thickness(12.0, 0.0, 12.0, 2.0), Cursors.SizeNS);
            AddResizeThumb(root, "W", HorizontalAlignment.Left, VerticalAlignment.Stretch, 12.0, 0.0, new Thickness(2.0, 12.0, 0.0, 12.0), Cursors.SizeWE);
            AddResizeThumb(root, "E", HorizontalAlignment.Right, VerticalAlignment.Stretch, 12.0, 0.0, new Thickness(0.0, 12.0, 2.0, 12.0), Cursors.SizeWE);
            AddResizeThumb(root, "NW", HorizontalAlignment.Left, VerticalAlignment.Top, 16.0, 16.0, new Thickness(2.0, 2.0, 0.0, 0.0), Cursors.SizeNWSE);
            AddResizeThumb(root, "NE", HorizontalAlignment.Right, VerticalAlignment.Top, 16.0, 16.0, new Thickness(0.0, 2.0, 2.0, 0.0), Cursors.SizeNESW);
            AddResizeThumb(root, "SW", HorizontalAlignment.Left, VerticalAlignment.Bottom, 16.0, 16.0, new Thickness(2.0, 0.0, 0.0, 2.0), Cursors.SizeNESW);
            AddResizeThumb(root, "SE", HorizontalAlignment.Right, VerticalAlignment.Bottom, 16.0, 16.0, new Thickness(0.0, 0.0, 2.0, 2.0), Cursors.SizeNWSE);
        }

        private void AddResizeThumb(
            Grid root,
            string direction,
            HorizontalAlignment horizontalAlignment,
            VerticalAlignment verticalAlignment,
            double width,
            double height,
            Thickness margin,
            Cursor cursor)
        {
            Thumb thumb = new Thumb();
            thumb.Background = Brushes.Transparent;
            thumb.Focusable = false;
            ControlTemplate template = new ControlTemplate(typeof(Thumb));
            FrameworkElementFactory borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            template.VisualTree = borderFactory;
            thumb.Template = template;
            thumb.HorizontalAlignment = horizontalAlignment;
            thumb.VerticalAlignment = verticalAlignment;
            if (width > 0.0)
            {
                thumb.Width = width;
            }
            if (height > 0.0)
            {
                thumb.Height = height;
            }
            thumb.Margin = margin;
            thumb.Cursor = cursor;
            thumb.Tag = direction;
            thumb.DragDelta += ResizeThumb_DragDelta;
            Panel.SetZIndex(thumb, 50);
            root.Children.Add(thumb);
        }

        private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Thumb thumb = sender as Thumb;
            if (thumb == null)
            {
                return;
            }
            string direction = thumb.Tag as string;
            if (string.IsNullOrEmpty(direction))
            {
                return;
            }
            double oldWidth = Width;
            double oldHeight = Height;
            if (double.IsNaN(oldWidth) || oldWidth <= 0.0)
            {
                oldWidth = ActualWidth > 0.0 ? ActualWidth : MinWidth;
            }
            if (double.IsNaN(oldHeight) || oldHeight <= 0.0)
            {
                oldHeight = ActualHeight > 0.0 ? ActualHeight : MinHeight;
            }
            double oldLeft = Left;
            double oldTop = Top;
            double newWidth = oldWidth;
            double newHeight = oldHeight;
            double newLeft = oldLeft;
            double newTop = oldTop;

            if (direction.IndexOf('E') >= 0)
            {
                newWidth = Clamp(oldWidth + e.HorizontalChange, MinWidth, MaxWidth);
            }
            if (direction.IndexOf('W') >= 0)
            {
                newWidth = Clamp(oldWidth - e.HorizontalChange, MinWidth, MaxWidth);
                newLeft = oldLeft + (oldWidth - newWidth);
            }
            if (direction.IndexOf('S') >= 0)
            {
                newHeight = Clamp(oldHeight + e.VerticalChange, MinHeight, MaxHeight);
            }
            if (direction.IndexOf('N') >= 0)
            {
                newHeight = Clamp(oldHeight - e.VerticalChange, MinHeight, MaxHeight);
                newTop = oldTop + (oldHeight - newHeight);
            }

            Left = newLeft;
            Top = newTop;
            Width = newWidth;
            Height = newHeight;
            e.Handled = true;
        }

        // ------------------------------------------------------------------
        // Window events / bounds persistence
        // ------------------------------------------------------------------

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            _loaded = true;
            if (_previewMode)
            {
                return;
            }
            EnsureHwndHook();
            ClampToVirtualScreen();
            Topmost = _settings.Topmost;
            ApplyNativeTopmost();
            Opacity = Clamp(_settings.Opacity, 0.1, 1.0);
            int mode = ComputeLayoutMode();
            if (mode != _layoutMode)
            {
                _layoutMode = mode;
                RebuildContent();
            }
        }

        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_previewMode)
            {
                return;
            }
            int mode = ComputeLayoutMode();
            if (mode != _layoutMode)
            {
                _layoutMode = mode;
                RebuildContent();
            }
            if (_loaded)
            {
                double w = Width;
                double h = Height;
                if (mode != 0 && w >= MinWidth && h >= HeightBreakpoint)
                {
                    _lastExpandedWidth = w;
                    _lastExpandedHeight = h;
                }
                ScheduleSave();
            }
        }

        private void OnWindowLocationChanged(object sender, EventArgs e)
        {
            if (!_previewMode && _loaded)
            {
                ScheduleSave();
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                HideToTray();
            }
        }

        private void ScheduleSave()
        {
            if (_previewMode || !_loaded)
            {
                return;
            }
            if (_saveTimer == null)
            {
                _saveTimer = new DispatcherTimer();
                _saveTimer.Interval = TimeSpan.FromMilliseconds(400.0);
                _saveTimer.Tick += delegate
                {
                    if (_saveTimer != null)
                    {
                        _saveTimer.Stop();
                    }
                    SaveBoundsNow();
                };
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void SaveSettingsNow()
        {
            if (_previewMode)
            {
                return;
            }
            SettingsStore.Save(_settings);
        }

        private void FlushPendingSave()
        {
            if (_previewMode)
            {
                return;
            }
            bool pending = _saveTimer != null && _saveTimer.IsEnabled;
            if (_saveTimer != null)
            {
                _saveTimer.Stop();
            }
            if (pending)
            {
                SaveBoundsNow();
            }
        }

        private void SaveBoundsNow()
        {
            if (_previewMode)
            {
                return;
            }
            try
            {
                if (!double.IsNaN(Left) && !double.IsInfinity(Left))
                {
                    _settings.Left = Left;
                }
                if (!double.IsNaN(Top) && !double.IsInfinity(Top))
                {
                    _settings.Top = Top;
                }
                double w = Width;
                double h = Height;
                if (double.IsNaN(w) || w <= 0.0)
                {
                    w = ActualWidth;
                }
                if (double.IsNaN(h) || h <= 0.0)
                {
                    h = ActualHeight;
                }
                if (w > 0.0)
                {
                    _settings.Width = w;
                }
                if (h > 0.0)
                {
                    _settings.Height = h;
                }
                SettingsStore.Save(_settings);
            }
            catch (Exception)
            {
                // Settings persistence is best effort.
            }
        }

        private void ClampToVirtualScreen()
        {
            double screenLeft = SystemParameters.VirtualScreenLeft;
            double screenTop = SystemParameters.VirtualScreenTop;
            double screenWidth = SystemParameters.VirtualScreenWidth;
            double screenHeight = SystemParameters.VirtualScreenHeight;
            if (double.IsNaN(screenWidth) || screenWidth <= 0.0)
            {
                screenWidth = SystemParameters.PrimaryScreenWidth;
            }
            if (double.IsNaN(screenHeight) || screenHeight <= 0.0)
            {
                screenHeight = SystemParameters.PrimaryScreenHeight;
            }
            double w = Width;
            double h = Height;
            if (double.IsNaN(w) || w <= 0.0)
            {
                w = ActualWidth > 0.0 ? ActualWidth : MinWidth;
            }
            if (double.IsNaN(h) || h <= 0.0)
            {
                h = ActualHeight > 0.0 ? ActualHeight : MinHeight;
            }
            double left = Left;
            double top = Top;
            if (double.IsNaN(left) || double.IsInfinity(left))
            {
                left = screenLeft + 100.0;
            }
            if (double.IsNaN(top) || double.IsInfinity(top))
            {
                top = screenTop + 100.0;
            }
            double maxLeft = screenLeft + Math.Max(0.0, screenWidth - w);
            double maxTop = screenTop + Math.Max(0.0, screenHeight - h);
            if (left < screenLeft)
            {
                left = screenLeft;
            }
            if (left > maxLeft)
            {
                left = maxLeft;
            }
            if (top < screenTop)
            {
                top = screenTop;
            }
            if (top > maxTop)
            {
                top = maxTop;
            }
            Left = left;
            Top = top;
        }

        private void EnterCompact()
        {
            MinWidth = ResolveCompactMinWidth(_settings);
            double w = Width > 0.0 ? Width : ActualWidth;
            double h = Height > 0.0 ? Height : ActualHeight;
            if (h >= HeightBreakpoint && w > 0.0)
            {
                _lastExpandedWidth = w;
                _lastExpandedHeight = h;
            }
            _settings.CompactMode = true;
            Width = ResolveCompactWidth(_settings);
            Height = CompactDefaultHeight;
            ClampToVirtualScreen();
            _layoutMode = ComputeLayoutMode();
            RebuildContent();
            SaveBoundsNow();
        }

        private void ExpandFromCompact()
        {
            _settings.CompactMode = false;
            MinWidth = ExpandedMinWidth;
            double w = _lastExpandedWidth;
            double h = _lastExpandedHeight;
            if (double.IsNaN(w) || w < ExpandedMinWidth)
            {
                w = DefaultExpandedWidth;
            }
            if (double.IsNaN(h) || h < HeightBreakpoint)
            {
                h = DefaultExpandedHeight;
            }
            Width = Clamp(w, ExpandedMinWidth, MaxWidth);
            Height = Clamp(h, MinHeight, MaxHeight);
            ClampToVirtualScreen();
            _layoutMode = ComputeLayoutMode();
            RebuildContent();
            SaveBoundsNow();
        }

        private int ComputeLayoutMode()
        {
            double w = Width;
            double h = Height;
            if (double.IsNaN(w) || w <= 0.0)
            {
                w = ActualWidth > 0.0 ? ActualWidth : _settings.Width;
            }
            if (double.IsNaN(h) || h <= 0.0)
            {
                h = ActualHeight > 0.0 ? ActualHeight : _settings.Height;
            }
            if (_previewCompact || (!_previewMode && _settings.CompactMode) || h < HeightBreakpoint)
            {
                return 0;
            }
            if (w < WidthBreakpoint)
            {
                return 1;
            }
            return 2;
        }

        // ------------------------------------------------------------------
        // Refresh helpers
        // ------------------------------------------------------------------

        private void SyncLastUpdated()
        {
            if (_snapshot != null && !string.IsNullOrEmpty(_snapshot.FetchedAt))
            {
                DateTime parsed;
                if (DateTime.TryParse(
                    _snapshot.FetchedAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out parsed))
                {
                    _lastUpdatedLocal = parsed.ToLocalTime();
                    return;
                }
            }
            _lastUpdatedLocal = DateTime.Now;
        }

        // ------------------------------------------------------------------
        // Main content composition
        // ------------------------------------------------------------------

        private void RebuildContent()
        {
            if (_card == null)
            {
                return;
            }
            ApplyLayoutMinWidth(_layoutMode);
            UpdateResizeGrip();
            Grid content = new Grid();
            if (_layoutMode == 0)
            {
                _card.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
                content.Children.Add(BuildCompactBar());
            }
            else
            {
                _card.Padding = new Thickness(12.0, 8.0, 12.0, 8.0);
                content.RowDefinitions.Add(MakeRow(GridLength.Auto));
                content.RowDefinitions.Add(MakeRow(new GridLength(1.0, GridUnitType.Star)));
                FrameworkElement titleBar = BuildTitleBar();
                Grid.SetRow(titleBar, 0);
                content.Children.Add(titleBar);
                FrameworkElement cardsArea = BuildCardsArea(_layoutMode);
                cardsArea.Margin = new Thickness(0.0, _layoutMode == 1 ? 3.0 : 4.0, 0.0, 0.0);
                Grid.SetRow(cardsArea, 1);
                content.Children.Add(cardsArea);
            }
            _card.Child = content;
        }

        private void ApplyLayoutMinWidth(int mode)
        {
            double minWidth = mode == 0 ? ResolveCompactMinWidth(_settings) : ExpandedMinWidth;
            MinWidth = minWidth;
            if (mode != 0)
            {
                return;
            }
            double currentWidth = Width;
            if (double.IsNaN(currentWidth) || currentWidth <= 0.0)
            {
                currentWidth = ActualWidth;
            }
            if (!double.IsNaN(currentWidth) && currentWidth > 0.0 && currentWidth < minWidth)
            {
                Width = minWidth;
            }
        }

        private FrameworkElement BuildTitleBar()
        {
            Grid bar = new Grid();
            bar.Background = Brushes.Transparent;
            bar.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            bar.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            bar.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            bar.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            bar.MouseLeftButtonDown += TitleBar_MouseLeftButtonDown;

            StackPanel dots = new StackPanel();
            dots.Orientation = Orientation.Horizontal;
            dots.VerticalAlignment = VerticalAlignment.Center;
            if (_settings.AntigravityEnabled) { dots.Children.Add(BuildStatusDot(AntigravityAccentStart, GetAntigravityState())); }
            if (_settings.CodexEnabled) { dots.Children.Add(BuildStatusDot(CodexAccentStart, GetCodexState())); }
            if (_settings.DeepSeekEnabled) { dots.Children.Add(BuildStatusDot(DeepSeekAccentStart, GetDeepSeekState())); }
            if (_settings.CommandCodeEnabled) { dots.Children.Add(BuildStatusDot(CommandCodeAccentStart, GetCommandCodeState())); }
            Grid.SetColumn(dots, 0);
            bar.Children.Add(dots);

            TextBlock title = MakeText(L("三额度看板", "Tri-Quota"), 12.0, FontWeights.SemiBold, ChipTextBrush);
            title.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
            Grid.SetColumn(title, 1);
            bar.Children.Add(title);

            string updatedText = L("更新 ", "Updated ") + _lastUpdatedLocal.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            TextBlock updated = MakeText(updatedText, 9.5, FontWeights.Normal, SoftLabelBrush);
            updated.Margin = new Thickness(6.0, 0.0, 4.0, 0.0);
            updated.TextTrimming = TextTrimming.CharacterEllipsis;
            updated.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(updated, 2);
            bar.Children.Add(updated);

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.VerticalAlignment = VerticalAlignment.Center;

            Button refreshButton = CreateToolbarButton("↻", L("刷新", "Refresh"), false, 13.0, delegate
            {
                FireAndForget(RefreshAllAsync(false));
            });
            ApplyRefreshAnimation(refreshButton);
            buttons.Children.Add(refreshButton);
            buttons.Children.Add(CreateSettingsButton());

            Button compactButton = CreateToolbarButton(CreateCollapseIcon(), L("紧凑模式", "Compact Mode"), false, 12.0, delegate
            {
                ToggleCompact();
            });
            buttons.Children.Add(compactButton);

            buttons.Children.Add(CreateTopmostButton());

            int opacityPercent = (int)Math.Round(_settings.Opacity * 100.0);
            Button opacityButton = CreateToolbarButton("◐", L("不透明度 ", "Opacity ") + opacityPercent.ToString(CultureInfo.InvariantCulture) + "%", false, 12.5, delegate
            {
                CycleOpacity();
            });
            buttons.Children.Add(opacityButton);

            string languageText = IsEnglish ? "EN" : "中";
            Button languageButton = CreateToolbarButton(languageText, L("切换到英文", "Switch to Chinese"), false, 9.5, delegate
            {
                ToggleLanguage();
            });
            buttons.Children.Add(languageButton);

            Button hideButton = CreateToolbarButton(CreateHideIcon(), L("隐藏到托盘", "Hide to Tray"), false, 12.0, true, delegate
            {
                HideToTray();
            });
            buttons.Children.Add(hideButton);

            Grid.SetColumn(buttons, 3);
            bar.Children.Add(buttons);
            return bar;
        }

        private Ellipse BuildStatusDot(Color color, string state)
        {
            Ellipse dot = new Ellipse();
            dot.Width = 5.0;
            dot.Height = 5.0;
            dot.Fill = new SolidColorBrush(color);
            dot.Opacity = StatusDotOpacity(state);
            dot.Margin = new Thickness(0.0, 0.0, 2.5, 0.0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            DropShadowEffect glow = new DropShadowEffect();
            glow.Color = color;
            glow.BlurRadius = 7.0;
            glow.ShadowDepth = 0.0;
            glow.Opacity = 0.9;
            dot.Effect = glow;
            return dot;
        }

        private static double StatusDotOpacity(string state)
        {
            if (string.Equals(state, "ready", StringComparison.OrdinalIgnoreCase))
            {
                return 1.0;
            }
            if (string.Equals(state, "not_running", StringComparison.OrdinalIgnoreCase))
            {
                return 0.55;
            }
            if (string.Equals(state, "error", StringComparison.OrdinalIgnoreCase))
            {
                return 0.32;
            }
            return 0.45;
        }

        private string GetAntigravityState()
        {
            if (_snapshot == null || _snapshot.Antigravity == null)
            {
                return "loading";
            }
            if (_snapshot.Antigravity.Ok)
            {
                return "ready";
            }
            return string.Equals(_snapshot.Antigravity.State, "error", StringComparison.OrdinalIgnoreCase) ? "error" : "loading";
        }

        private string GetCodexState()
        {
            if (_snapshot == null || _snapshot.Codex == null)
            {
                return "loading";
            }
            return _snapshot.Codex.State;
        }

        private string GetDeepSeekState()
        {
            if (_snapshot == null || _snapshot.DeepSeek == null)
            {
                return "loading";
            }
            return _snapshot.DeepSeek.State;
        }

        private string GetCommandCodeState()
        {
            if (_snapshot == null || _snapshot.CommandCode == null)
            {
                return "loading";
            }
            return _snapshot.CommandCode.State;
        }

        private FrameworkElement BuildCompactBar()
        {
            Grid bar = new Grid();
            bar.Background = Brushes.Transparent;
            bar.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            bar.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            bar.MouseLeftButtonDown += TitleBar_MouseLeftButtonDown;

            Grid pills = new Grid();
            pills.VerticalAlignment = VerticalAlignment.Center;

            bool english = IsEnglish;
            if (_settings.AntigravityEnabled)
            {
                string value;
                string state;
                GetCompactAntigravity(_snapshot != null ? _snapshot.Antigravity : null, english, out value, out state);
                pills.Children.Add(BuildCompactPill("G ", value, AntigravityAccentStart, state, pills.ColumnDefinitions.Count));
                pills.ColumnDefinitions.Add(MakeColumn(new GridLength(1.25, GridUnitType.Star)));
            }
            if (_settings.CodexEnabled)
            {
                string value;
                string state;
                GetCompactCodex(_snapshot != null ? _snapshot.Codex : null, english, out value, out state);
                pills.Children.Add(BuildCompactPill("C ", value, CodexAccentStart, state, pills.ColumnDefinitions.Count));
                pills.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            }
            if (_settings.DeepSeekEnabled)
            {
                string value;
                string state;
                GetCompactDeepSeek(_snapshot != null ? _snapshot.DeepSeek : null, english, out value, out state);
                pills.Children.Add(BuildCompactPill("DS ", value, DeepSeekAccentStart, state, pills.ColumnDefinitions.Count));
                pills.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            }
            if (_settings.CommandCodeEnabled)
            {
                string value;
                string state;
                GetCompactCommandCode(_snapshot != null ? _snapshot.CommandCode : null, english, out value, out state);
                pills.Children.Add(BuildCompactPill("CC ", value, CommandCodeAccentStart, state, pills.ColumnDefinitions.Count));
                pills.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            }

            Grid.SetColumn(pills, 0);
            bar.Children.Add(pills);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            actions.Margin = new Thickness(0.0, 0.0, 14.0, 0.0);

            Button refreshButton = CreateToolbarButton("↻", L("刷新", "Refresh"), false, 13.0, delegate
            {
                FireAndForget(RefreshAllAsync(false));
            });
            refreshButton.Margin = new Thickness(3.0, 0.0, 0.0, 0.0);
            refreshButton.VerticalAlignment = VerticalAlignment.Center;
            ApplyRefreshAnimation(refreshButton);
            actions.Children.Add(refreshButton);
            actions.Children.Add(CreateTopmostButton());
            actions.Children.Add(CreateSettingsButton());

            Button expandButton = CreateToolbarButton(CreateExpandIcon(), L("展开卡片", "Expand Cards"), false, 12.0, delegate
            {
                ToggleCompact();
            });
            expandButton.Margin = new Thickness(3.0, 0.0, 0.0, 0.0);
            expandButton.VerticalAlignment = VerticalAlignment.Center;
            actions.Children.Add(expandButton);

            Grid.SetColumn(actions, 1);
            bar.Children.Add(actions);
            return bar;
        }

        private void GetCompactAntigravity(AntigravityQuota quota, bool english, out string value, out string stateKey)
        {
            value = "—";
            stateKey = "muted";
            if (quota == null)
            {
                return;
            }
            if (quota.Ok && quota.Gemini != null)
            {
                value = FormatCompactPercent(quota.Gemini.FiveHour) + " · " + FormatCompactPercent(quota.Gemini.Weekly);
                stateKey = "bright";
                return;
            }
            if (string.Equals(quota.State, "error", StringComparison.OrdinalIgnoreCase) || !quota.Ok)
            {
                value = english ? "Error" : "错误";
                stateKey = "error";
            }
        }

        private void GetCompactCodex(CodexQuota quota, bool english, out string value, out string stateKey)
        {
            value = "—";
            stateKey = "muted";
            if (quota == null)
            {
                return;
            }
            if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                value = FormatCompactPercent(quota.FiveHour) + " · " + FormatCompactPercent(quota.Weekly);
                stateKey = "bright";
                return;
            }
            if (string.Equals(quota.State, "not_running", StringComparison.OrdinalIgnoreCase))
            {
                value = english ? "Not Running" : "未启动";
                stateKey = "muted";
                return;
            }
            value = english ? "Error" : "错误";
            stateKey = "error";
        }

        private void GetCompactDeepSeek(DeepSeekQuota quota, bool english, out string value, out string stateKey)
        {
            value = "—";
            stateKey = "muted";
            if (quota == null)
            {
                return;
            }
            if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                value = FormatMoney(quota.PrimaryCurrency, quota.TotalBalance);
                stateKey = "bright";
                return;
            }
            if (string.Equals(quota.State, "not_running", StringComparison.OrdinalIgnoreCase))
            {
                value = english ? "Not Running" : "未启动";
                stateKey = "muted";
                return;
            }
            value = english ? "Error" : "错误";
            stateKey = "error";
        }

        private void GetCompactCommandCode(CommandCodeQuota quota, bool english, out string value, out string stateKey)
        {
            value = "—";
            stateKey = "muted";
            if (quota == null)
            {
                return;
            }
            if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                value = FormatCompactPercent(quota.FiveHour) + " · " + FormatCompactPercent(quota.Weekly);
                stateKey = "bright";
                return;
            }
            if (string.Equals(quota.State, "not_configured", StringComparison.OrdinalIgnoreCase))
            {
                value = english ? "No Key" : "未配置";
                stateKey = "muted";
                return;
            }
            value = english ? "Error" : "错误";
            stateKey = "error";
        }

        private FrameworkElement BuildCompactPill(string prefix, string value, Color prefixColor, string stateKey, int column)
        {
            Border pill = new Border();
            pill.CornerRadius = new CornerRadius(9.0);
            pill.Background = FrozenBrush(0x0E, 0xFF, 0xFF, 0xFF);
            pill.BorderBrush = FrozenBrush(0x14, 0xFF, 0xFF, 0xFF);
            pill.BorderThickness = new Thickness(1.0);
            pill.Padding = new Thickness(4.0, 2.0, 4.0, 2.0);
            pill.Margin = new Thickness(2.0, 0.0, 2.0, 0.0);
            pill.VerticalAlignment = VerticalAlignment.Center;

            Grid content = new Grid();
            content.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            content.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            Ellipse dot = new Ellipse();
            dot.Width = 5.0;
            dot.Height = 5.0;
            dot.Fill = new SolidColorBrush(prefixColor);
            dot.Margin = new Thickness(0.0, 0.0, 4.0, 0.0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(dot);

            Color valueColor = BrightTextBrush.Color;
            if (stateKey == "muted")
            {
                valueColor = Color.FromRgb(0x94, 0xA3, 0xB8);
            }
            else if (stateKey == "error")
            {
                valueColor = Color.FromRgb(0xFD, 0xA4, 0xAF);
            }
            TextBlock textBlock = new TextBlock();
            textBlock.FontSize = 10.5;
            textBlock.FontWeight = FontWeights.SemiBold;
            textBlock.VerticalAlignment = VerticalAlignment.Center;
            textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            Run prefixRun = new Run(prefix);
            prefixRun.Foreground = new SolidColorBrush(prefixColor);
            prefixRun.FontWeight = FontWeights.Bold;
            Run valueRun = new Run(value);
            valueRun.Foreground = new SolidColorBrush(valueColor);
            textBlock.Inlines.Add(prefixRun);
            textBlock.Inlines.Add(valueRun);
            Grid.SetColumn(textBlock, 1);
            content.Children.Add(textBlock);
            pill.Child = content;
            Grid.SetColumn(pill, column);
            return pill;
        }

        private FrameworkElement BuildCardsArea(int mode)
        {
            Grid host = new Grid();
            ScrollViewer scroller = new ScrollViewer();
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.PanningMode = PanningMode.VerticalOnly;
            scroller.Focusable = false;
            scroller.Padding = new Thickness(0.0, 0.0, 0.0, 14.0);

            List<Border> cards = new List<Border>();
            if (_settings.AntigravityEnabled) { cards.Add(BuildAntigravityCard()); }
            if (_settings.CodexEnabled) { cards.Add(BuildCodexCard()); }
            if (_settings.DeepSeekEnabled) { cards.Add(BuildDeepSeekCard()); }
            if (_settings.CommandCodeEnabled) { cards.Add(BuildCommandCodeCard()); }

            if (mode == 1)
            {
                StackPanel stack = new StackPanel();
                foreach (Border card in cards)
                {
                    card.Margin = new Thickness(0.0, 0.0, 0.0, 4.0);
                    stack.Children.Add(card);
                }
                scroller.Content = stack;
            }
            else
            {
                Grid grid = new Grid();
                grid.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
                if (cards.Count > 1)
                {
                    grid.ColumnDefinitions.Add(MakeColumn(new GridLength(6.0)));
                    grid.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
                }
                grid.RowDefinitions.Add(MakeRow(GridLength.Auto));
                if (cards.Count > 2)
                {
                    grid.RowDefinitions.Add(MakeRow(new GridLength(6.0)));
                    grid.RowDefinitions.Add(MakeRow(GridLength.Auto));
                }
                for (int i = 0; i < cards.Count; i++)
                {
                    Grid.SetColumn(cards[i], (i % 2) * 2);
                    Grid.SetRow(cards[i], (i / 2) * 2);
                    grid.Children.Add(cards[i]);
                }
                scroller.Content = grid;
            }
            host.Children.Add(scroller);
            return host;
        }

        private Border BuildAntigravityCard()
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            AntigravityQuota quota = _snapshot != null ? _snapshot.Antigravity : null;

            List<UIElement> badges = new List<UIElement>();
            if (quota != null
                && quota.Ok
                && quota.Gemini != null
                && string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                badges.Add(MakeBadge(
                    L("实时", "LIVE"),
                    Color.FromArgb(0x24, 0x22, 0xD3, 0xEE),
                    Color.FromArgb(0x44, 0x22, 0xD3, 0xEE),
                    Color.FromRgb(0x67, 0xE8, 0xF9)));
            }
            body.Children.Add(BuildCardHeader("Antigravity · Gemini", badges.ToArray()));

            if (quota == null)
            {
                body.Children.Add(BuildPlaceholder());
            }
            else if (quota.Ok && quota.State == "ready" && quota.Gemini != null)
            {
                body.Children.Add(BuildMetricBlock(
                    L("5小时", "5h"),
                    quota.Gemini.FiveHour,
                    IsEnglish,
                    AntigravityBarStart,
                    AntigravityBarEnd,
                    17.0,
                    new Thickness(0.0)));
                body.Children.Add(BuildMetricBlock(
                    L("周额度", "Weekly"),
                    quota.Gemini.Weekly,
                    IsEnglish,
                    AntigravityBarStart,
                    AntigravityBarEnd,
                    17.0,
                    new Thickness(0.0, 3.0, 0.0, 0.0)));
                body.Children.Add(BuildThirdPartySection(quota.ThirdParty));
            }
            else
            {
                string error = quota.Error;
                if (string.IsNullOrEmpty(error) && quota.Gemini == null)
                {
                    error = L("Gemini 额度数据不可用", "Gemini quota data is unavailable");
                }
                body.Children.Add(BuildErrorBody(error, delegate
                {
                    FireAndForget(RefreshAllAsync(false));
                }));
            }
            return WrapCard(body, AntigravityAccentStart, AntigravityAccentEnd);
        }

        private Border BuildCodexCard()
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            CodexQuota quota = _snapshot != null ? _snapshot.Codex : null;

            List<UIElement> badges = new List<UIElement>();
            if (quota != null)
            {
                if (!string.IsNullOrEmpty(quota.PlanType))
                {
                    badges.Add(MakeBadge(
                        quota.PlanType.Trim().ToUpperInvariant(),
                        Color.FromArgb(0x24, 0x34, 0xD3, 0x99),
                        Color.FromArgb(0x44, 0x34, 0xD3, 0x99),
                        Color.FromRgb(0x6E, 0xE7, 0xB7)));
                }
                if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(quota.Source, "live", StringComparison.OrdinalIgnoreCase))
                    {
                        badges.Add(MakeBadge(
                            L("实时", "LIVE"),
                            Color.FromArgb(0x24, 0x34, 0xD3, 0x99),
                            Color.FromArgb(0x44, 0x34, 0xD3, 0x99),
                            Color.FromRgb(0x6E, 0xE7, 0xB7)));
                    }
                    else if (string.Equals(quota.Source, "session_cache", StringComparison.OrdinalIgnoreCase))
                    {
                        badges.Add(MakeBadge(
                            L("缓存", "Cache"),
                            Color.FromArgb(0x22, 0xF5, 0x9E, 0x0B),
                            Color.FromArgb(0x44, 0xF5, 0x9E, 0x0B),
                            Color.FromRgb(0xFC, 0xD3, 0x4D)));
                    }
                }
            }
            body.Children.Add(BuildCardHeader("OpenAI Codex", badges.ToArray()));

            if (quota == null)
            {
                body.Children.Add(BuildPlaceholder());
            }
            else if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                body.Children.Add(BuildMetricBlock(
                    L("5小时", "5h"),
                    quota.FiveHour,
                    IsEnglish,
                    CodexBarStart,
                    CodexBarEnd,
                    17.0,
                    new Thickness(0.0)));
                body.Children.Add(BuildMetricBlock(
                    L("周额度", "Weekly"),
                    quota.Weekly,
                    IsEnglish,
                    CodexBarStart,
                    CodexBarEnd,
                    17.0,
                    new Thickness(0.0, 3.0, 0.0, 0.0)));
            }
            else if (string.Equals(quota.State, "not_running", StringComparison.OrdinalIgnoreCase))
            {
                body.Children.Add(BuildNotRunningBody(
                    L("Codex 客户端未运行", "Codex desktop app not running"),
                    IsRefreshing,
                    CodexAccentStart,
                    Color.FromRgb(0xA7, 0xF3, 0xD0),
                    delegate
                    {
                        FireAndForget(RefreshCodexOnlyAsync());
                    }));
            }
            else
            {
                body.Children.Add(BuildErrorBody(quota.Error, delegate
                {
                    FireAndForget(RefreshCodexOnlyAsync());
                }));
            }
            return WrapCard(body, CodexAccentStart, CodexAccentEnd);
        }

        private Border BuildDeepSeekCard()
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            DeepSeekQuota quota = _snapshot != null ? _snapshot.DeepSeek : null;

            List<UIElement> badges = new List<UIElement>();
            if (quota != null && string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(quota.Source, "dsh_account", StringComparison.OrdinalIgnoreCase))
                {
                    badges.Add(MakeBadge(
                        L("账号余额", "Account"),
                        Color.FromArgb(0x22, 0x63, 0x66, 0xF1),
                        Color.FromArgb(0x44, 0x63, 0x66, 0xF1),
                        Color.FromRgb(0xC4, 0xB5, 0xFD)));
                }
                else if (string.Equals(quota.Source, "api_key", StringComparison.OrdinalIgnoreCase))
                {
                    badges.Add(MakeBadge(
                        "API Key",
                        Color.FromArgb(0x22, 0x63, 0x66, 0xF1),
                        Color.FromArgb(0x44, 0x63, 0x66, 0xF1),
                        Color.FromRgb(0xC4, 0xB5, 0xFD)));
                }
            }
            body.Children.Add(BuildCardHeader("DeepSeek", badges.ToArray()));

            if (quota == null)
            {
                body.Children.Add(BuildPlaceholder());
            }
            else if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                body.Children.Add(BuildDeepSeekReadyBody(quota));
            }
            else if (string.Equals(quota.State, "not_running", StringComparison.OrdinalIgnoreCase))
            {
                body.Children.Add(BuildNotRunningBody(
                    L("DeepSeek 客户端未运行", "DeepSeek desktop app not running"),
                    IsRefreshing,
                    DeepSeekAccentEnd,
                    Color.FromRgb(0xC7, 0xD2, 0xFE),
                    delegate
                    {
                        FireAndForget(RefreshDeepSeekOnlyAsync());
                    }));
            }
            else
            {
                body.Children.Add(BuildErrorBody(quota.Error, delegate
                {
                    FireAndForget(RefreshDeepSeekOnlyAsync());
                }));
            }
            return WrapCard(body, DeepSeekAccentStart, DeepSeekAccentEnd);
        }

        private Border BuildCommandCodeCard()
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            CommandCodeQuota quota = _snapshot != null ? _snapshot.CommandCode : null;

            List<UIElement> badges = new List<UIElement>();
            if (quota != null)
            {
                if (!string.IsNullOrEmpty(quota.PlanName))
                {
                    badges.Add(MakeBadge(
                        quota.PlanName.Trim().ToUpperInvariant(),
                        Color.FromArgb(0x24, 0xF9, 0x73, 0x16),
                        Color.FromArgb(0x44, 0xF9, 0x73, 0x16),
                        Color.FromRgb(0xFD, 0xBA, 0x74)));
                }
                if (!string.IsNullOrEmpty(quota.PlanStatus)
                    && !string.Equals(quota.PlanStatus.Trim(), "active", StringComparison.OrdinalIgnoreCase))
                {
                    badges.Add(MakeBadge(
                        quota.PlanStatus.Trim().ToUpperInvariant(),
                        Color.FromArgb(0x22, 0xF5, 0x9E, 0x0B),
                        Color.FromArgb(0x44, 0xF5, 0x9E, 0x0B),
                        Color.FromRgb(0xFC, 0xD3, 0x4D)));
                }
            }
            body.Children.Add(BuildCardHeader("Command Code", badges.ToArray()));

            if (quota == null)
            {
                body.Children.Add(BuildPlaceholder());
            }
            else if (string.Equals(quota.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                body.Children.Add(BuildCommandCodeReadyBody(quota));
            }
            else if (string.Equals(quota.State, "not_configured", StringComparison.OrdinalIgnoreCase))
            {
                body.Children.Add(BuildCommandCodeSetupBody());
            }
            else
            {
                body.Children.Add(BuildErrorBody(quota.Error, delegate
                {
                    FireAndForget(RefreshCommandCodeOnlyAsync());
                }));
            }
            return WrapCard(body, CommandCodeAccentStart, CommandCodeAccentEnd);
        }

        private FrameworkElement BuildCommandCodeReadyBody(CommandCodeQuota quota)
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;

            if (quota.FiveHour != null || quota.Weekly != null)
            {
                body.Children.Add(BuildMetricBlock(
                    L("5小时", "5h"),
                    quota.FiveHour,
                    IsEnglish,
                    CommandCodeBarStart,
                    CommandCodeBarEnd,
                    17.0,
                    new Thickness(0.0)));
                body.Children.Add(BuildMetricBlock(
                    L("周额度", "Weekly"),
                    quota.Weekly,
                    IsEnglish,
                    CommandCodeBarStart,
                    CommandCodeBarEnd,
                    17.0,
                    new Thickness(0.0, 3.0, 0.0, 0.0)));
            }
            else
            {
                TextBlock noWindows = MakeText(
                    L("按量计费，未返回 5 小时 / 周窗口额度", "Pay-as-you-go: no 5-hour / weekly windows reported"),
                    9.5,
                    FontWeights.Normal,
                    SoftLabelBrush);
                noWindows.TextWrapping = TextWrapping.Wrap;
                noWindows.Margin = new Thickness(0.0, 2.0, 0.0, 0.0);
                body.Children.Add(noWindows);
            }

            bool hasDays = quota.DaysLeft.HasValue && quota.DaysLeft.Value >= 0;
            if (quota.HasCreditsInfo || hasDays)
            {
                Border detailPill = new Border();
                detailPill.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
                detailPill.Padding = new Thickness(7.0, 2.0, 7.0, 2.0);
                detailPill.CornerRadius = new CornerRadius(8.0);
                detailPill.Background = SlotBackgroundBrush;
                detailPill.BorderBrush = SlotBorderBrush;
                detailPill.BorderThickness = new Thickness(1.0);

                WrapPanel details = new WrapPanel();
                details.Orientation = Orientation.Horizontal;
                if (quota.HasCreditsInfo)
                {
                    AddDetailSegment(details, L("剩余", "Left"), FormatMoney("USD", quota.MonthlyCredits));
                    if (quota.PurchasedCredits > 0.0005)
                    {
                        AddDetailSeparator(details);
                        AddDetailSegment(details, L("加量", "Extra"), FormatMoney("USD", quota.PurchasedCredits));
                    }
                    if (quota.FreeCredits > 0.0005)
                    {
                        AddDetailSeparator(details);
                        AddDetailSegment(details, L("赠送", "Bonus"), FormatMoney("USD", quota.FreeCredits));
                    }
                }
                if (hasDays)
                {
                    if (quota.HasCreditsInfo)
                    {
                        AddDetailSeparator(details);
                    }
                    string days = quota.DaysLeft.Value.ToString(CultureInfo.InvariantCulture)
                        + L("天", "d");
                    AddDetailSegment(details, L("续费", "Renews"), days);
                }
                detailPill.Child = details;
                body.Children.Add(detailPill);
            }
            return body;
        }

        private FrameworkElement BuildCommandCodeSetupBody()
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;

            Border badge = MakeBadge(
                L("未配置", "Not Configured"),
                Color.FromArgb(0x22, 0xF9, 0x73, 0x16),
                Color.FromArgb(0x44, 0xF9, 0x73, 0x16),
                Color.FromRgb(0xFD, 0xBA, 0x74));
            badge.Margin = new Thickness(0.0);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(badge);

            TextBlock hint = MakeText(
                L("未找到 Command Code 密钥：请在 DSH 设置 → Command Code 登录，或运行 cmd login / cmdc login。",
                    "No Command Code key: sign in from DSH Settings → Command Code, or run cmd login / cmdc login."),
                9.5,
                FontWeights.Normal,
                SoftLabelBrush);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
            body.Children.Add(hint);

            Button retry = CreatePillButton(
                L("重新检测", "Recheck"),
                L("重新读取 DSH / Command Code 密钥并查询", "Read the DSH / Command Code key again and query"),
                CommandCodeAccentStart,
                Color.FromRgb(0xFE, 0xD7, 0xAA),
                delegate
                {
                    FireAndForget(RefreshCommandCodeOnlyAsync());
                });
            retry.HorizontalAlignment = HorizontalAlignment.Left;
            retry.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
            body.Children.Add(retry);
            return body;
        }

        private Border WrapCard(UIElement body, Color accentStart, Color accentEnd)
        {
            Grid cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(MakeRow(GridLength.Auto));
            cardGrid.RowDefinitions.Add(MakeRow(GridLength.Auto));
            Border accent = new Border();
            accent.Height = 3.0;
            accent.CornerRadius = new CornerRadius(1.5);
            accent.Background = MakeGradient(accentStart, accentEnd);
            accent.Margin = new Thickness(0.0, 0.0, 0.0, 3.0);
            Grid.SetRow(accent, 0);
            cardGrid.Children.Add(accent);
            FrameworkElement bodyElement = body as FrameworkElement;
            if (bodyElement != null)
            {
                Grid.SetRow(bodyElement, 1);
                cardGrid.Children.Add(bodyElement);
            }
            Border card = new Border();
            card.Background = CardBackgroundBrush;
            card.BorderBrush = CardBorderBrush;
            card.BorderThickness = new Thickness(1.0);
            card.CornerRadius = new CornerRadius(12.0);
            card.Padding = _layoutMode == 1
                ? new Thickness(10.0, 5.0, 10.0, 5.0)
                : new Thickness(10.0, 6.0, 10.0, 6.0);
            card.Child = cardGrid;
            return card;
        }

        private FrameworkElement BuildCardHeader(string title, params UIElement[] badges)
        {
            Grid header = new Grid();
            header.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            header.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            header.Margin = new Thickness(0.0, 0.0, 0.0, 2.0);

            TextBlock titleBlock = MakeText(title, 12.0, FontWeights.SemiBold, ChipTextBrush);
            titleBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            titleBlock.Margin = new Thickness(0.0, 0.0, 4.0, 0.0);
            Grid.SetColumn(titleBlock, 0);
            header.Children.Add(titleBlock);

            if (badges != null && badges.Length > 0)
            {
                StackPanel badgePanel = new StackPanel();
                badgePanel.Orientation = Orientation.Horizontal;
                badgePanel.VerticalAlignment = VerticalAlignment.Center;
                for (int i = 0; i < badges.Length; i++)
                {
                    if (badges[i] != null)
                    {
                        badgePanel.Children.Add(badges[i]);
                    }
                }
                Grid.SetColumn(badgePanel, 1);
                header.Children.Add(badgePanel);
            }
            return header;
        }

        private Border MakeBadge(string text, Color background, Color border, Color foreground)
        {
            Border badge = new Border();
            badge.CornerRadius = new CornerRadius(5.0);
            badge.Background = new SolidColorBrush(background);
            badge.BorderBrush = new SolidColorBrush(border);
            badge.BorderThickness = new Thickness(1.0);
            badge.Padding = new Thickness(5.0, 1.0, 5.0, 1.0);
            badge.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
            badge.VerticalAlignment = VerticalAlignment.Center;
            TextBlock textBlock = new TextBlock();
            textBlock.Text = text;
            textBlock.FontSize = 9.0;
            textBlock.FontWeight = FontWeights.SemiBold;
            textBlock.Foreground = new SolidColorBrush(foreground);
            badge.Child = textBlock;
            return badge;
        }

        private FrameworkElement BuildMetricBlock(
            string label,
            QuotaBucket bucket,
            bool english,
            Color highStart,
            Color highEnd,
            double percentFontSize,
            Thickness margin)
        {
            Grid block = new Grid();
            block.Margin = margin;
            block.RowDefinitions.Add(MakeRow(GridLength.Auto));
            block.RowDefinitions.Add(MakeRow(GridLength.Auto));

            Grid top = new Grid();
            top.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            top.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            TextBlock labelBlock = MakeText(label, 10.0, FontWeights.Normal, SoftLabelBrush);
            Grid.SetColumn(labelBlock, 0);
            top.Children.Add(labelBlock);

            string countdown = "";
            if (bucket != null)
            {
                countdown = english ? bucket.ResetInTextEn : bucket.ResetInTextZh;
                if (!string.IsNullOrEmpty(countdown))
                {
                    countdown = "↻ " + countdown;
                }
            }
            TextBlock countdownBlock = MakeText(countdown, 9.0, FontWeights.Normal, SoftLabelBrush);
            countdownBlock.HorizontalAlignment = HorizontalAlignment.Right;
            countdownBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(countdownBlock, 1);
            top.Children.Add(countdownBlock);
            Grid.SetRow(top, 0);
            block.Children.Add(top);

            Grid bottom = new Grid();
            bottom.Margin = new Thickness(0.0, 1.0, 0.0, 0.0);
            bottom.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            bottom.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            string percentText = bucket != null
                ? bucket.RemainingPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%"
                : "—";
            TextBlock percentBlock = MakeText(percentText, percentFontSize, FontWeights.Bold, GetPercentBrush(bucket));
            percentBlock.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
            Grid.SetColumn(percentBlock, 0);
            bottom.Children.Add(percentBlock);
            FrameworkElement bar = BuildProgressBar(bucket, highStart, highEnd);
            bar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(bar, 1);
            bottom.Children.Add(bar);
            Grid.SetRow(bottom, 1);
            block.Children.Add(bottom);
            return block;
        }

        private FrameworkElement BuildProgressBar(QuotaBucket bucket, Color highStart, Color highEnd)
        {
            Border track = new Border();
            track.Height = 9.0;
            track.CornerRadius = new CornerRadius(4.5);
            track.Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
            track.BorderBrush = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
            track.BorderThickness = new Thickness(1.0);
            track.Padding = new Thickness(1.0);
            track.VerticalAlignment = VerticalAlignment.Center;

            double remaining = 0.0;
            if (bucket != null)
            {
                remaining = bucket.RemainingPercent;
                if (remaining < 0.0)
                {
                    remaining = 0.0;
                }
                if (remaining > 100.0)
                {
                    remaining = 100.0;
                }
            }
            Grid inner = new Grid();
            if (remaining > 0.0)
            {
                inner.ColumnDefinitions.Add(MakeColumn(new GridLength(remaining, GridUnitType.Star)));
                inner.ColumnDefinitions.Add(MakeColumn(new GridLength(100.0 - remaining, GridUnitType.Star)));
                Border fill = new Border();
                fill.CornerRadius = new CornerRadius(2.5);
                fill.Background = GetBarBrush(remaining, highStart, highEnd);
                fill.HorizontalAlignment = HorizontalAlignment.Stretch;
                Grid.SetColumn(fill, 0);
                inner.Children.Add(fill);
            }
            track.Child = inner;
            return track;
        }

        private static Brush GetPercentBrush(QuotaBucket bucket)
        {
            if (bucket == null)
            {
                return BrightTextBrush;
            }
            double remaining = bucket.RemainingPercent;
            if (double.IsNaN(remaining) || double.IsInfinity(remaining))
            {
                return BrightTextBrush;
            }
            if (remaining < 20.0)
            {
                return DangerPercentBrush;
            }
            if (remaining <= 50.0)
            {
                return WarningPercentBrush;
            }
            return BrightTextBrush;
        }

        private Brush GetBarBrush(double remaining, Color highStart, Color highEnd)
        {
            if (remaining > 50.0)
            {
                return MakeGradient(highStart, highEnd);
            }
            if (remaining >= 20.0)
            {
                return MakeGradient(Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xFB, 0xBF, 0x24));
            }
            return MakeGradient(Color.FromRgb(0xF4, 0x3F, 0x5E), Color.FromRgb(0xFB, 0x71, 0x85));
        }

        private FrameworkElement BuildThirdPartySection(QuotaGroup thirdParty)
        {
            StackPanel section = new StackPanel();
            section.Orientation = Orientation.Vertical;
            section.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);

            bool expanded = _settings.ShowThirdPartyPool;
            Button toggle = new Button();
            toggle.Padding = new Thickness(6.0, 2.0, 6.0, 2.0);
            toggle.BorderThickness = new Thickness(1.0);
            toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
            toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            toggle.VerticalContentAlignment = VerticalAlignment.Center;
            toggle.Focusable = false;
            toggle.Cursor = Cursors.Hand;
            toggle.Template = CreateFlatButtonTemplate(8.0);
            AttachHover(
                toggle,
                Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0xFF, 0xCB, 0xD5, 0xE1),
                Color.FromArgb(0xFF, 0xF8, 0xFA, 0xFC));
            SetToolTip(toggle, L("展开或收起 Claude / GPT 第三方池", "Toggle Claude / GPT third-party pool"));

            Grid row = new Grid();
            row.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));
            row.ColumnDefinitions.Add(MakeColumn(new GridLength(1.0, GridUnitType.Star)));
            row.ColumnDefinitions.Add(MakeColumn(GridLength.Auto));

            StackPanel left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.VerticalAlignment = VerticalAlignment.Center;
            TextBlock chevron = MakeText(expanded ? "▾" : "▸", 11.5, FontWeights.SemiBold, SoftLabelBrush);
            left.Children.Add(chevron);
            TextBlock label = MakeText("Claude / GPT", 10.0, FontWeights.SemiBold, new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)));
            label.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
            left.Children.Add(label);
            Grid.SetColumn(left, 0);
            row.Children.Add(left);

            string summary = "—";
            if (thirdParty != null)
            {
                summary = FormatCompactPercent(thirdParty.FiveHour) + " · " + FormatCompactPercent(thirdParty.Weekly);
            }
            TextBlock summaryBlock = MakeText(summary, 9.5, FontWeights.Normal, SoftLabelBrush);
            summaryBlock.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(summaryBlock, 2);
            row.Children.Add(summaryBlock);

            toggle.Content = row;
            toggle.Click += delegate
            {
                ToggleThirdPartyPool();
            };
            section.Children.Add(toggle);

            if (expanded)
            {
                StackPanel inner = new StackPanel();
                inner.Orientation = Orientation.Vertical;
                inner.Margin = new Thickness(2.0, 4.0, 0.0, 0.0);
                if (thirdParty == null)
                {
                    TextBlock empty = MakeText(L("暂无第三方池数据", "No third-party pool data"), 10.0, FontWeights.Normal, SoftLabelBrush);
                    inner.Children.Add(empty);
                }
                else
                {
                    inner.Children.Add(BuildMetricBlock(
                        L("5小时", "5h"),
                        thirdParty.FiveHour,
                        IsEnglish,
                        ThirdPartyBarStart,
                        ThirdPartyBarEnd,
                        13.5,
                        new Thickness(0.0)));
                    inner.Children.Add(BuildMetricBlock(
                        L("周额度", "Weekly"),
                        thirdParty.Weekly,
                        IsEnglish,
                        ThirdPartyBarStart,
                        ThirdPartyBarEnd,
                        13.5,
                        new Thickness(0.0, 3.0, 0.0, 0.0)));
                }
                section.Children.Add(inner);
            }
            return section;
        }

        private FrameworkElement BuildDeepSeekReadyBody(DeepSeekQuota quota)
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            string primary = string.IsNullOrEmpty(quota.PrimaryCurrency) ? "CNY" : quota.PrimaryCurrency;

            TextBlock amount = MakeText(FormatMoney(primary, quota.TotalBalance), 25.0, FontWeights.Bold, BrightTextBrush);
            amount.Margin = new Thickness(0.0, 0.0, 0.0, 0.0);
            amount.TextTrimming = TextTrimming.CharacterEllipsis;
            body.Children.Add(amount);

            Border detailPill = new Border();
            detailPill.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
            detailPill.Padding = new Thickness(7.0, 2.0, 7.0, 2.0);
            detailPill.CornerRadius = new CornerRadius(8.0);
            detailPill.Background = SlotBackgroundBrush;
            detailPill.BorderBrush = SlotBorderBrush;
            detailPill.BorderThickness = new Thickness(1.0);

            WrapPanel details = new WrapPanel();
            details.Orientation = Orientation.Horizontal;
            AddDetailSegment(details, L("充值", "Topped up"), FormatMoney(primary, quota.ToppedUpBalance));
            AddDetailSeparator(details);
            AddDetailSegment(details, L("赠送", "Bonus"), FormatMoney(primary, quota.BonusBalance));

            Dictionary<string, double> extraTotals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            List<string> extraOrder = new List<string>();
            CollectExtraWallets(quota.NormalWallets, primary, extraTotals, extraOrder);
            CollectExtraWallets(quota.BonusWallets, primary, extraTotals, extraOrder);
            for (int i = 0; i < extraOrder.Count; i++)
            {
                string currency = extraOrder[i];
                double value;
                if (!extraTotals.TryGetValue(currency, out value))
                {
                    continue;
                }
                if (Math.Abs(value) < 1e-9)
                {
                    continue;
                }
                string formatted = FormatMoney(currency, value);
                string prefix = currency + " ";
                if (formatted.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    formatted = formatted.Substring(prefix.Length);
                }
                AddDetailSeparator(details);
                AddDetailSegment(details, currency, formatted);
            }
            detailPill.Child = details;
            body.Children.Add(detailPill);
            return body;
        }

        private static void CollectExtraWallets(
            List<WalletItem> wallets,
            string primary,
            Dictionary<string, double> totals,
            List<string> order)
        {
            if (wallets == null)
            {
                return;
            }
            for (int i = 0; i < wallets.Count; i++)
            {
                WalletItem item = wallets[i];
                if (item == null || string.IsNullOrEmpty(item.Currency))
                {
                    continue;
                }
                string currency = item.Currency.Trim().ToUpperInvariant();
                if (string.Equals(currency, primary, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (currency.Length == 0)
                {
                    continue;
                }
                double existing;
                if (totals.TryGetValue(currency, out existing))
                {
                    totals[currency] = existing + item.Balance;
                }
                else
                {
                    totals[currency] = item.Balance;
                    order.Add(currency);
                }
            }
        }

        private static void AddDetailSegment(WrapPanel panel, string label, string value)
        {
            TextBlock block = new TextBlock();
            block.FontSize = 9.5;
            block.VerticalAlignment = VerticalAlignment.Center;
            Run labelRun = new Run(label + " ");
            labelRun.Foreground = SoftLabelBrush;
            Run valueRun = new Run(value);
            valueRun.Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
            valueRun.FontWeight = FontWeights.SemiBold;
            block.Inlines.Add(labelRun);
            block.Inlines.Add(valueRun);
            panel.Children.Add(block);
        }

        private static void AddDetailSeparator(WrapPanel panel)
        {
            TextBlock separator = new TextBlock();
            separator.Text = "·";
            separator.FontSize = 9.5;
            separator.Foreground = MutedTextBrush;
            separator.Margin = new Thickness(4.0, 0.0, 4.0, 0.0);
            separator.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(separator);
        }

        private FrameworkElement BuildNotRunningBody(
            string subtitle,
            bool busy,
            Color accentColor,
            Color accentForeground,
            Action onClick)
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            body.Children.Add(BuildNotRunningBadge());
            TextBlock sub = MakeText(subtitle, 9.5, FontWeights.Normal, SoftLabelBrush);
            sub.TextWrapping = TextWrapping.Wrap;
            sub.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
            body.Children.Add(sub);
            string buttonText = busy ? L("查询中…", "Querying...") : L("手动查一次", "Query Once");
            Button queryButton = CreatePillButton(
                buttonText,
                L("只查询这一路，忽略未运行状态", "Query this provider once, even if its app is not running"),
                accentColor,
                accentForeground,
                onClick);
            queryButton.HorizontalAlignment = HorizontalAlignment.Left;
            queryButton.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
            if (busy)
            {
                queryButton.Opacity = 0.6;
            }
            body.Children.Add(queryButton);
            return body;
        }

        private Border BuildNotRunningBadge()
        {
            Border badge = new Border();
            badge.CornerRadius = new CornerRadius(8.0);
            badge.Background = NotRunningBadgeBackgroundBrush;
            badge.BorderBrush = NotRunningBadgeBorderBrush;
            badge.BorderThickness = new Thickness(1.0);
            badge.Padding = new Thickness(7.0, 1.5, 8.0, 1.5);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            StackPanel content = new StackPanel();
            content.Orientation = Orientation.Horizontal;
            Ellipse dot = new Ellipse();
            dot.Width = 4.5;
            dot.Height = 4.5;
            dot.Fill = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            dot.Margin = new Thickness(0.0, 0.0, 5.0, 0.0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(dot);
            TextBlock text = MakeText(L("未启动", "Not Running"), 9.5, FontWeights.SemiBold, NotRunningTextBrush);
            content.Children.Add(text);
            badge.Child = content;
            return badge;
        }

        private FrameworkElement BuildErrorBody(string error, Action onRetry)
        {
            StackPanel body = new StackPanel();
            body.Orientation = Orientation.Vertical;
            Border badge = MakeBadge(
                L("暂不可用", "Unavailable"),
                Color.FromArgb(0x22, 0xF4, 0x3F, 0x5E),
                Color.FromArgb(0x44, 0xF4, 0x3F, 0x5E),
                Color.FromRgb(0xFD, 0xA4, 0xAF));
            badge.Margin = new Thickness(0.0);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(badge);

            string fullError = string.IsNullOrEmpty(error) ? L("未知错误", "Unknown error") : error;
            TextBlock message = MakeText(MakeShortError(fullError), 10.0, FontWeights.Normal, ErrorTextBrush);
            message.TextWrapping = TextWrapping.NoWrap;
            message.TextTrimming = TextTrimming.CharacterEllipsis;
            message.MaxHeight = 18.0;
            message.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
            SetToolTip(message, fullError);
            body.Children.Add(message);

            Button retry = CreatePillButton(
                L("重试", "Retry"),
                fullError,
                Color.FromRgb(0xF4, 0x3F, 0x5E),
                Color.FromRgb(0xFE, 0xCD, 0xD3),
                onRetry);
            retry.HorizontalAlignment = HorizontalAlignment.Left;
            retry.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
            body.Children.Add(retry);
            return body;
        }

        private FrameworkElement BuildPlaceholder()
        {
            TextBlock waiting = MakeText(L("等待数据…", "Waiting for data…"), 10.5, FontWeights.Normal, SoftLabelBrush);
            waiting.Margin = new Thickness(0.0, 2.0, 0.0, 2.0);
            return waiting;
        }

        // ------------------------------------------------------------------
        // Small UI factories
        // ------------------------------------------------------------------

        private Button CreateTopmostButton()
        {
            Button button = CreateToolbarButton(L("置顶", "Pin"), L("始终置顶", "Always on Top"),
                _settings.Topmost, 11.5, true, ToggleTopmost);
            button.Width = 40.0;
            return button;
        }

        private Button CreateToolbarButton(
            object content,
            string tooltip,
            bool active,
            double fontSize,
            Action onClick)
        {
            return CreateToolbarButton(content, tooltip, active, fontSize, false, onClick);
        }

        private Button CreateToolbarButton(
            object content,
            string tooltip,
            bool active,
            double fontSize,
            bool brightNormalGlyph,
            Action onClick)
        {
            Button button = new Button();
            button.Content = content;
            button.Width = 24.0;
            button.Height = 24.0;
            button.Padding = new Thickness(0.0);
            button.FontSize = fontSize;
            button.FontWeight = FontWeights.SemiBold;
            button.BorderThickness = new Thickness(1.0);
            button.Margin = new Thickness(2.0, 0.0, 0.0, 0.0);
            button.Template = CreateFlatButtonTemplate(6.0);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.Focusable = false;
            button.Cursor = Cursors.Hand;
            button.VerticalAlignment = VerticalAlignment.Center;

            Color normalBackground = active
                ? Color.FromArgb(0x2A, 0x22, 0xD3, 0xEE)
                : Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF);
            Color hoverBackground = active
                ? Color.FromArgb(0x3A, 0x22, 0xD3, 0xEE)
                : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);
            Color normalBorder = active
                ? Color.FromArgb(0x55, 0x22, 0xD3, 0xEE)
                : Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF);
            Color hoverBorder = active
                ? Color.FromArgb(0x88, 0x22, 0xD3, 0xEE)
                : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
            Color normalForeground = active
                ? Color.FromRgb(0x67, 0xE8, 0xF9)
                : (brightNormalGlyph ? Color.FromRgb(0xCB, 0xD5, 0xE1) : Color.FromRgb(0x94, 0xA3, 0xB8));
            Color hoverForeground = active
                ? Color.FromRgb(0xA5, 0xF3, 0xFC)
                : Color.FromRgb(0xF8, 0xFA, 0xFC);
            AttachHover(button, normalBackground, hoverBackground, normalBorder, hoverBorder, normalForeground, hoverForeground);
            SetToolTip(button, tooltip);
            if (onClick != null)
            {
                button.Click += delegate { onClick(); };
            }
            return button;
        }

        private static Binding CreateForegroundBinding()
        {
            Binding binding = new Binding("Foreground");
            binding.RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1);
            return binding;
        }

        private static FrameworkElement CreateCollapseIcon()
        {
            Canvas canvas = new Canvas();
            canvas.Width = 14.0;
            canvas.Height = 14.0;
            canvas.HorizontalAlignment = HorizontalAlignment.Center;
            canvas.VerticalAlignment = VerticalAlignment.Center;

            Border frame = new Border();
            frame.Width = 12.0;
            frame.Height = 8.0;
            frame.CornerRadius = new CornerRadius(2.2);
            frame.BorderThickness = new Thickness(1.4);
            frame.SetBinding(Border.BorderBrushProperty, CreateForegroundBinding());
            Canvas.SetLeft(frame, 1.0);
            Canvas.SetTop(frame, 3.0);
            canvas.Children.Add(frame);

            Border strip = new Border();
            strip.Width = 7.4;
            strip.Height = 2.2;
            strip.CornerRadius = new CornerRadius(1.1);
            strip.SetBinding(Border.BackgroundProperty, CreateForegroundBinding());
            Canvas.SetLeft(strip, 3.3);
            Canvas.SetTop(strip, 5.9);
            canvas.Children.Add(strip);
            return canvas;
        }

        private static FrameworkElement CreateExpandIcon()
        {
            Canvas canvas = new Canvas();
            canvas.Width = 14.0;
            canvas.Height = 14.0;
            canvas.HorizontalAlignment = HorizontalAlignment.Center;
            canvas.VerticalAlignment = VerticalAlignment.Center;
            double[] lefts = new double[] { 1.2, 5.45, 9.7 };
            for (int i = 0; i < lefts.Length; i++)
            {
                Border card = new Border();
                card.Width = 3.1;
                card.Height = 8.4;
                card.CornerRadius = new CornerRadius(1.1);
                card.SetBinding(Border.BackgroundProperty, CreateForegroundBinding());
                Canvas.SetLeft(card, lefts[i]);
                Canvas.SetTop(card, 2.8);
                canvas.Children.Add(card);
            }
            return canvas;
        }

        private static FrameworkElement CreateHideIcon()
        {
            Canvas canvas = new Canvas();
            canvas.Width = 14.0;
            canvas.Height = 14.0;
            canvas.HorizontalAlignment = HorizontalAlignment.Center;
            canvas.VerticalAlignment = VerticalAlignment.Center;

            Border line = new Border();
            line.Width = 10.0;
            line.Height = 1.8;
            line.CornerRadius = new CornerRadius(0.9);
            line.SetBinding(Border.BackgroundProperty, CreateForegroundBinding());
            Canvas.SetLeft(line, 2.0);
            Canvas.SetTop(line, 6.1);
            canvas.Children.Add(line);
            return canvas;
        }

        private Button CreatePillButton(
            string text,
            string tooltip,
            Color accentColor,
            Color accentForeground,
            Action onClick)
        {
            Button button = new Button();
            button.Content = text;
            button.Padding = new Thickness(9.0, 3.0, 9.0, 3.0);
            button.FontSize = 10.0;
            button.FontWeight = FontWeights.SemiBold;
            button.BorderThickness = new Thickness(1.0);
            button.Template = CreateFlatButtonTemplate(11.0);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.Focusable = false;
            button.Cursor = Cursors.Hand;
            Color normalBackground = Color.FromArgb(0x26, accentColor.R, accentColor.G, accentColor.B);
            Color hoverBackground = Color.FromArgb(0x46, accentColor.R, accentColor.G, accentColor.B);
            Color normalBorder = Color.FromArgb(0x55, accentColor.R, accentColor.G, accentColor.B);
            Color hoverBorder = Color.FromArgb(0xA0, accentColor.R, accentColor.G, accentColor.B);
            AttachHover(
                button,
                normalBackground,
                hoverBackground,
                normalBorder,
                hoverBorder,
                accentForeground,
                Color.FromRgb(0xF8, 0xFA, 0xFC));
            SetToolTip(button, tooltip);
            if (onClick != null)
            {
                button.Click += delegate { onClick(); };
            }
            return button;
        }

        private static ControlTemplate CreateFlatButtonTemplate(double cornerRadius)
        {
            FrameworkElementFactory borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            borderFactory.SetValue(Border.SnapsToDevicePixelsProperty, true);
            FrameworkElementFactory presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            borderFactory.AppendChild(presenterFactory);
            ControlTemplate template = new ControlTemplate(typeof(Button));
            template.VisualTree = borderFactory;
            return template;
        }

        private static void AttachHover(
            Button button,
            Color normalBackground,
            Color hoverBackground,
            Color normalBorder,
            Color hoverBorder,
            Color normalForeground,
            Color hoverForeground)
        {
            button.Background = new SolidColorBrush(normalBackground);
            button.BorderBrush = new SolidColorBrush(normalBorder);
            button.Foreground = new SolidColorBrush(normalForeground);
            button.MouseEnter += delegate
            {
                button.Background = new SolidColorBrush(hoverBackground);
                button.BorderBrush = new SolidColorBrush(hoverBorder);
                button.Foreground = new SolidColorBrush(hoverForeground);
            };
            button.MouseLeave += delegate
            {
                button.Background = new SolidColorBrush(normalBackground);
                button.BorderBrush = new SolidColorBrush(normalBorder);
                button.Foreground = new SolidColorBrush(normalForeground);
            };
        }

        private void ApplyRefreshAnimation(Button button)
        {
            if (!IsRefreshing || button == null)
            {
                return;
            }
            RotateTransform transform = new RotateTransform(0.0);
            button.RenderTransformOrigin = new Point(0.5, 0.5);
            button.RenderTransform = transform;
            DoubleAnimation animation = new DoubleAnimation(0.0, 360.0, new Duration(TimeSpan.FromSeconds(0.9)));
            animation.RepeatBehavior = RepeatBehavior.Forever;
            transform.BeginAnimation(RotateTransform.AngleProperty, animation);
            button.Opacity = 0.85;
        }

        private void SetToolTip(FrameworkElement element, string text)
        {
            if (element == null || string.IsNullOrEmpty(text))
            {
                return;
            }
            ToolTip tip = new ToolTip();
            tip.Content = text;
            tip.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x0F, 0x17, 0x2A));
            tip.Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
            tip.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            tip.BorderThickness = new Thickness(1.0);
            tip.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
            tip.FontSize = 11.0;
            tip.FontFamily = _fontFamily;
            element.ToolTip = tip;
            ToolTipService.SetInitialShowDelay(element, 350);
            ToolTipService.SetShowDuration(element, 8000);
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed)
            {
                return;
            }
            if (IsInsideButton(e.OriginalSource))
            {
                return;
            }
            try
            {
                DragMove();
            }
            catch (Exception)
            {
                // DragMove throws when the mouse button was already released.
            }
            e.Handled = true;
        }

        private static bool IsInsideButton(object source)
        {
            DependencyObject current = source as DependencyObject;
            int guard = 0;
            while (current != null && guard < 64)
            {
                if (current is Button || current is Thumb)
                {
                    return true;
                }
                FrameworkElement element = current as FrameworkElement;
                if (element != null && element.TemplatedParent != null)
                {
                    current = element.TemplatedParent;
                }
                else
                {
                    try
                    {
                        current = LogicalTreeHelper.GetParent(current);
                    }
                    catch (Exception)
                    {
                        current = null;
                    }
                }
                guard++;
            }
            return false;
        }

        // ------------------------------------------------------------------
        // Formatting helpers
        // ------------------------------------------------------------------

        private bool IsEnglish
        {
            get { return string.Equals(_settings.Language, "en", StringComparison.OrdinalIgnoreCase); }
        }

        private string L(string chinese, string english)
        {
            return IsEnglish ? english : chinese;
        }

        private static string FormatCompactPercent(QuotaBucket bucket)
        {
            if (bucket == null)
            {
                return "—";
            }
            return FormatCompactPercentValue(bucket.RemainingPercent);
        }

        private static string FormatCompactPercentValue(double remainingPercent)
        {
            double value = Math.Round(remainingPercent, 1, MidpointRounding.AwayFromZero);
            if (value < 0.0)
            {
                value = 0.0;
            }
            if (value > 100.0)
            {
                value = 100.0;
            }
            return value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatWholePercent(double remainingPercent)
        {
            double value = Math.Round(remainingPercent, 0, MidpointRounding.AwayFromZero);
            if (value < 0.0)
            {
                value = 0.0;
            }
            if (value > 100.0)
            {
                value = 100.0;
            }
            return value.ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatMoney(string currency, double value)
        {
            string code = string.IsNullOrEmpty(currency) ? "CNY" : currency.Trim().ToUpperInvariant();
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                value = 0.0;
            }
            double rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
            if (Math.Abs(rounded) < 0.005)
            {
                rounded = 0.0;
            }
            string number = rounded.ToString("0.00", CultureInfo.InvariantCulture);
            if (code == "CNY" || code == "RMB")
            {
                return "¥" + number;
            }
            if (code == "USD")
            {
                return "$" + number;
            }
            if (code == "EUR")
            {
                return "€" + number;
            }
            if (code == "GBP")
            {
                return "£" + number;
            }
            return code + " " + number;
        }

        private static string MakeShortError(string error)
        {
            if (string.IsNullOrEmpty(error))
            {
                return "";
            }
            string text = error.Replace("\r", " ").Replace("\n", " ").Trim();
            while (text.IndexOf("  ", StringComparison.Ordinal) >= 0)
            {
                text = text.Replace("  ", " ");
            }
            if (text.Length > 96)
            {
                text = text.Substring(0, 95).TrimEnd() + "…";
            }
            return text;
        }

        private static TextBlock MakeText(string text, double fontSize, FontWeight weight, Brush foreground)
        {
            TextBlock block = new TextBlock();
            block.Text = text;
            block.FontSize = fontSize;
            block.FontWeight = weight;
            block.Foreground = foreground;
            block.VerticalAlignment = VerticalAlignment.Center;
            return block;
        }

        private static LinearGradientBrush MakeGradient(Color start, Color end)
        {
            return new LinearGradientBrush(start, end, new Point(0.0, 0.0), new Point(1.0, 0.0));
        }

        private static RowDefinition MakeRow(GridLength height)
        {
            RowDefinition definition = new RowDefinition();
            definition.Height = height;
            return definition;
        }

        private static ColumnDefinition MakeColumn(GridLength width)
        {
            ColumnDefinition definition = new ColumnDefinition();
            definition.Width = width;
            return definition;
        }

        private static void FireAndForget(Task task)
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

        private static SolidColorBrush FrozenBrush(byte alpha, byte red, byte green, byte blue)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
            brush.Freeze();
            return brush;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return min;
            }
            if (value < min)
            {
                return min;
            }
            if (value > max)
            {
                return max;
            }
            return value;
        }
    }
}
