using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TriQuotaWidget
{
    internal sealed class TrayManager : IDisposable
    {
        private readonly AppController _host;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly Icon _icon;
        private readonly bool _ownsIcon;
        private readonly TaskbarCreatedWatcher _taskbarWatcher;
        private readonly ToolStripMenuItem _showHideItem;
        private readonly ToolStripMenuItem _refreshItem;
        private readonly ToolStripMenuItem _compactItem;
        private readonly ToolStripMenuItem _topmostItem;
        private readonly ToolStripMenuItem _autoFollowItem;
        private readonly ToolStripMenuItem _queryOnlyItem;
        private readonly ToolStripMenuItem _autoRefreshItem;
        private readonly ToolStripMenuItem _antigravityItem;
        private readonly ToolStripMenuItem _codexItem;
        private readonly ToolStripMenuItem _deepSeekItem;
        private readonly ToolStripMenuItem _commandCodeItem;
        private readonly ToolStripMenuItem _autoStartItem;
        private readonly ToolStripMenuItem _languageMenu;
        private readonly ToolStripMenuItem _languageZhItem;
        private readonly ToolStripMenuItem _languageEnItem;
        private readonly ToolStripMenuItem _resetBoundsItem;
        private readonly ToolStripMenuItem _exitItem;
        private int _lastClickTick;
        private bool _disposed;

        public TrayManager(AppController host)
        {
            _host = host;
            try
            {
                _icon = CreateTrayIcon();
                _ownsIcon = true;
            }
            catch (Exception)
            {
                _icon = SystemIcons.Application;
            }
            _menu = new ContextMenuStrip();
            _menu.Font = SystemFonts.MessageBoxFont;

            _showHideItem = new ToolStripMenuItem();
            _showHideItem.Click += delegate { _host.ToggleWindowFromTray(); };
            _refreshItem = new ToolStripMenuItem();
            _refreshItem.Click += delegate { _host.RefreshNow(); };
            _compactItem = new ToolStripMenuItem();
            _compactItem.Click += delegate { _host.ToggleCompactFromTray(); };
            _topmostItem = new ToolStripMenuItem();
            _topmostItem.CheckOnClick = false;
            _topmostItem.Click += delegate { _host.SetTopmost(!_host.Settings.Topmost); };
            _autoFollowItem = new ToolStripMenuItem();
            _autoFollowItem.CheckOnClick = false;
            _autoFollowItem.Click += delegate { _host.ToggleAutoFollowAntigravity(); };
            _queryOnlyItem = new ToolStripMenuItem();
            _queryOnlyItem.CheckOnClick = false;
            _queryOnlyItem.Click += delegate { _host.ToggleQueryOnlyWhenRunning(); };
            _autoRefreshItem = CreateMonitoringItem("", MonitoringOption.AutoRefresh);
            _antigravityItem = CreateMonitoringItem("Antigravity", MonitoringOption.Antigravity);
            _codexItem = CreateMonitoringItem("Codex", MonitoringOption.Codex);
            _deepSeekItem = CreateMonitoringItem("DeepSeek", MonitoringOption.DeepSeek);
            _commandCodeItem = CreateMonitoringItem("Command Code", MonitoringOption.CommandCode);
            _autoStartItem = new ToolStripMenuItem();
            _autoStartItem.CheckOnClick = false;
            _autoStartItem.Click += delegate { _host.ToggleAutoStart(); };

            _languageMenu = new ToolStripMenuItem();
            _languageZhItem = new ToolStripMenuItem();
            _languageZhItem.Click += delegate { _host.SetLanguage("zh"); };
            _languageEnItem = new ToolStripMenuItem();
            _languageEnItem.Click += delegate { _host.SetLanguage("en"); };
            _languageMenu.DropDownItems.Add(_languageZhItem);
            _languageMenu.DropDownItems.Add(_languageEnItem);

            _resetBoundsItem = new ToolStripMenuItem();
            _resetBoundsItem.Click += delegate { _host.ResetWindowBounds(); };
            _exitItem = new ToolStripMenuItem();
            _exitItem.Click += delegate { _host.ExitApplication(); };

            _menu.Items.Add(_showHideItem);
            _menu.Items.Add(_topmostItem);
            _menu.Items.Add(_refreshItem);
            _menu.Items.Add(_autoRefreshItem);
            _menu.Items.Add(_antigravityItem);
            _menu.Items.Add(_codexItem);
            _menu.Items.Add(_deepSeekItem);
            _menu.Items.Add(_commandCodeItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_compactItem);
            _menu.Items.Add(_autoFollowItem);
            _menu.Items.Add(_queryOnlyItem);
            _menu.Items.Add(_autoStartItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_languageMenu);
            _menu.Items.Add(_resetBoundsItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_exitItem);
            _menu.Opening += OnMenuOpening;

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _icon;
            _notifyIcon.Text = "Tri-Quota Widget";
            _notifyIcon.ContextMenuStrip = _menu;
            _notifyIcon.MouseClick += OnNotifyIconMouseClick;

            EnsureVisible(false);
            try
            {
                _taskbarWatcher = new TaskbarCreatedWatcher(delegate { EnsureVisible(true); });
            }
            catch (Exception)
            {
                // The icon also gets re-registered on an application wake.
            }
            TryUpdateMenu();
        }

        public void EnsureVisible(bool reRegister)
        {
            if (_disposed)
            {
                return;
            }
            try
            {
                if (reRegister)
                {
                    _notifyIcon.Visible = false;
                }
                _notifyIcon.Visible = true;
            }
            catch (Exception)
            {
                // Explorer may still be restarting.
            }
        }

        private ToolStripMenuItem CreateMonitoringItem(string label, MonitoringOption option)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Click += delegate { _host.ToggleMonitoring(option); };
            return item;
        }

        private void OnMenuOpening(object sender, CancelEventArgs e)
        {
            TryUpdateMenu();
        }

        private void TryUpdateMenu()
        {
            try
            {
                UpdateMenu();
            }
            catch (Exception)
            {
                // Keep the notification icon registered if a menu item cannot update.
            }
        }

        private void OnNotifyIconMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            int now = Environment.TickCount;
            if (unchecked(now - _lastClickTick) < 320)
            {
                return;
            }
            _lastClickTick = now;
            _host.ToggleWindowFromTray();
        }

        private void UpdateMenu()
        {
            bool english = string.Equals(_host.Settings.Language, "en", StringComparison.OrdinalIgnoreCase);
            bool visible = _host.IsWindowVisible;
            bool compact = _host.IsCompactEffective;

            if (english)
            {
                _showHideItem.Text = visible ? "Hide Widget" : "Show Widget";
                _refreshItem.Text = "Refresh Now";
                _compactItem.Text = compact ? "Expand Cards" : "Compact Strip";
                _topmostItem.Text = "Always on Top";
                _autoFollowItem.Text = "Show When Antigravity Opens";
                _queryOnlyItem.Text = "Query Only When Running";
                _autoStartItem.Text = "Start at Login";
                _languageMenu.Text = "Language";
                _languageZhItem.Text = "中文";
                _languageEnItem.Text = "English";
                _resetBoundsItem.Text = "Reset Window Bounds";
                _exitItem.Text = "Exit";
            }
            else
            {
                _showHideItem.Text = visible ? "隐藏悬浮窗" : "显示悬浮窗";
                _refreshItem.Text = "立即刷新";
                _compactItem.Text = compact ? "展开卡片" : "紧凑小条";
                _topmostItem.Text = "置顶";
                _autoFollowItem.Text = "打开 Antigravity 时自动弹出";
                _queryOnlyItem.Text = "仅在软件运行时查询";
                _autoStartItem.Text = "开机自动启动";
                _languageMenu.Text = "语言";
                _languageZhItem.Text = "中文";
                _languageEnItem.Text = "English";
                _resetBoundsItem.Text = "重置窗口位置和大小";
                _exitItem.Text = "退出";
            }

            _autoRefreshItem.Text = english ? "Auto Refresh" : "自动刷新";
            _autoRefreshItem.Checked = _host.Settings.AutoRefreshEnabled;
            _antigravityItem.Checked = _host.Settings.AntigravityEnabled;
            _codexItem.Checked = _host.Settings.CodexEnabled;
            _deepSeekItem.Checked = _host.Settings.DeepSeekEnabled;
            _commandCodeItem.Checked = _host.Settings.CommandCodeEnabled;
            _topmostItem.Checked = _host.Settings.Topmost;
            _topmostItem.ForeColor = _topmostItem.Checked ? SystemColors.Highlight : SystemColors.MenuText;
            _autoFollowItem.Checked = _host.Settings.AutoFollowAntigravity;
            _queryOnlyItem.Checked = _host.Settings.QueryOnlyWhenRunning;
            try
            {
                _autoStartItem.Checked = SettingsStore.IsAutoStartEnabled();
            }
            catch (Exception)
            {
                _autoStartItem.Checked = false;
            }
            _languageZhItem.Checked = !english;
            _languageEnItem.Checked = english;
        }

        private static Icon CreateTrayIcon()
        {
            using (Bitmap bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    RectangleF backgroundRect = new RectangleF(2f, 2f, 28f, 28f);
                    using (GraphicsPath backgroundPath = CreateRoundedRect(backgroundRect, 8f))
                    {
                        using (LinearGradientBrush backgroundBrush = new LinearGradientBrush(
                            backgroundRect,
                            Color.FromArgb(255, 27, 36, 56),
                            Color.FromArgb(255, 11, 16, 28),
                            90f))
                        {
                            g.FillPath(backgroundBrush, backgroundPath);
                        }
                        using (Pen borderPen = new Pen(Color.FromArgb(110, 255, 255, 255), 1.2f))
                        {
                            g.DrawPath(borderPen, backgroundPath);
                        }
                    }

                    DrawRoundedBar(g, 7f, 8.5f, 18f, 4f, Color.FromArgb(255, 56, 189, 248));
                    DrawRoundedBar(g, 7f, 14.5f, 13.5f, 4f, Color.FromArgb(255, 52, 211, 153));
                    DrawRoundedBar(g, 7f, 20.5f, 15.5f, 4f, Color.FromArgb(255, 129, 140, 248));
                }

                IntPtr hIcon = bitmap.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temporary.Clone();
                    }
                }
                finally
                {
                    Win32Helper.DestroyIconHandle(hIcon);
                }
            }
        }

        private static void DrawRoundedBar(Graphics g, float x, float y, float width, float height, Color color)
        {
            RectangleF rect = new RectangleF(x, y, width, height);
            using (GraphicsPath path = CreateRoundedRect(rect, height / 2f))
            {
                using (SolidBrush glowBrush = new SolidBrush(Color.FromArgb(70, color)))
                {
                    RectangleF glowRect = new RectangleF(x - 1f, y - 1f, width + 2f, height + 2f);
                    using (GraphicsPath glowPath = CreateRoundedRect(glowRect, (height + 2f) / 2f))
                    {
                        g.FillPath(glowBrush, glowPath);
                    }
                }
                using (SolidBrush brush = new SolidBrush(color))
                {
                    g.FillPath(brush, path);
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float diameter = radius * 2f;
            if (diameter > rect.Width)
            {
                diameter = rect.Width;
            }
            if (diameter > rect.Height)
            {
                diameter = rect.Height;
            }
            if (diameter <= 0f)
            {
                path.AddRectangle(rect);
                path.CloseFigure();
                return path;
            }
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try
            {
                if (_taskbarWatcher != null)
                {
                    _taskbarWatcher.DestroyHandle();
                }
            }
            catch (Exception)
            {
                // Continue disposing the icon and menu.
            }
            try
            {
                _notifyIcon.MouseClick -= OnNotifyIconMouseClick;
                _menu.Opening -= OnMenuOpening;
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            catch (Exception)
            {
                // Tray cleanup is best effort.
            }
            try
            {
                _menu.Dispose();
            }
            catch (Exception)
            {
                // Menu cleanup is best effort.
            }
            try
            {
                if (_ownsIcon)
                {
                    _icon.Dispose();
                }
            }
            catch (Exception)
            {
                // Icon cleanup is best effort.
            }
        }

        private sealed class TaskbarCreatedWatcher : NativeWindow
        {
            private readonly int _message;
            private readonly Action _onCreated;

            public TaskbarCreatedWatcher(Action onCreated)
            {
                _onCreated = onCreated;
                _message = RegisterWindowMessage("TaskbarCreated");
                if (_message != 0)
                {
                    CreateHandle(new CreateParams());
                }
            }

            protected override void WndProc(ref Message message)
            {
                if (_message != 0 && message.Msg == _message)
                {
                    _onCreated();
                }
                base.WndProc(ref message);
            }

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            private static extern int RegisterWindowMessage(string name);
        }
    }
}
