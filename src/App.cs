// Touchpad Smoother - tray app.
// Using lines sit inside the namespace so this file can be appended to Core.cs and compiled as one (PowerShell launcher).
namespace TouchpadSmoother
{
    using System;
    using System.Drawing;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Windows.Forms;
    using Microsoft.Win32;

    public static class Program
    {
        // Command line used for "Start with Windows". The PowerShell launcher sets this; the .exe uses its own path.
        public static string StartupCommand = null;

        [STAThread]
        public static int Main(string[] args)
        {
            Native.MakeDpiAware();

            int durationSec = 0;
            for (int i = 0; i < args.Length; i++)
                if (args[i] == "--duration" && i + 1 < args.Length) int.TryParse(args[i + 1], out durationSec);

            bool created;
            using (var mutex = new Mutex(true, "Local\\TouchpadSmoother_SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("Touchpad Smoother is already running (look for it in the system tray).", "Touchpad Smoother");
                    return 1;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var ctx = new TrayContext(durationSec);
                Application.Run(ctx);
            }
            return 0;
        }
    }

    sealed class TrayContext : ApplicationContext
    {
        const string RegKey = @"Software\TouchpadSmoother";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "TouchpadSmoother";

        readonly Engine engine = new Engine();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly HotkeyWindow hotkey;
        readonly TouchpadRawInput rawInput;
        readonly System.Windows.Forms.Timer fsTimer = new System.Windows.Forms.Timer();
        readonly Icon iconOn, iconOff, iconPaused;
        MenuItem miEnabled, miSmooth, miLowLag, miSync, miFullscreen, miStartup, miHotkey;
        bool pauseInFullscreen = true;

        public TrayContext(int durationSec)
        {
            iconOn = MakeIcon(Color.FromArgb(46, 204, 113));
            iconOff = MakeIcon(Color.FromArgb(150, 150, 150));
            iconPaused = MakeIcon(Color.FromArgb(243, 156, 18));

            LoadSettings();

            miEnabled = new MenuItem("Smoothing on", (s, e) => SetEnabled(!engine.Enabled));
            miSmooth = new MenuItem("Smoothest  (~10 ms added)", (s, e) => SetLowLag(false)) { RadioCheck = true };
            miLowLag = new MenuItem("Lower lag  (~5 ms added)", (s, e) => SetLowLag(true)) { RadioCheck = true };
            miSync = new MenuItem("Sync to screen refresh  (most even, ~1.5 ms more)", (s, e) => { engine.DisableVsync = !engine.DisableVsync; SaveSettings(); Refresh(); });
            miFullscreen = new MenuItem("Pause when a fullscreen app is in front", (s, e) => { pauseInFullscreen = !pauseInFullscreen; SaveSettings(); Refresh(); });
            miStartup = new MenuItem("Start with Windows", (s, e) => ToggleStartup());
            var menu = new ContextMenu(new[] {
                miEnabled,
                new MenuItem("-"),
                miSmooth, miLowLag, miSync,
                new MenuItem("-"),
                miFullscreen, miStartup,
                new MenuItem("-"),
                (miHotkey = new MenuItem("Toggle hotkey: Ctrl+Alt+Shift+M") { Enabled = false }),
                new MenuItem("Exit", (s, e) => ExitThread())
            });
            tray.ContextMenu = menu;
            tray.DoubleClick += (s, e) => SetEnabled(!engine.Enabled);
            tray.Visible = true;

            engine.Start();
            rawInput = new TouchpadRawInput(engine);

            hotkey = new HotkeyWindow(() => SetEnabled(!engine.Enabled));
            miHotkey.Text = hotkey.Registered
                ? "Toggle hotkey: Ctrl+Alt+Shift+M"
                : "Hotkey Ctrl+Alt+Shift+M is taken by another app - double-click the icon to toggle";

            fsTimer.Interval = 750;
            fsTimer.Tick += (s, e) => { CheckFullscreen(); RefreshIfMouseChanged(); };
            fsTimer.Start();

            if (durationSec > 0)
            {
                var t = new System.Windows.Forms.Timer { Interval = durationSec * 1000 };
                t.Tick += (s, e) => ExitThread();
                t.Start();
            }

            Refresh();
            if (!rawInput.Registered)
            {
                tray.ShowBalloonTip(5000, "Touchpad Smoother: touchpad not registered",
                    "Windows did not accept the precision-touchpad Raw Input registration. Smoothing will not work. See %LOCALAPPDATA%\\TouchpadSmoother\\diag.log.",
                    ToolTipIcon.Warning);
            }
            else
            {
                tray.ShowBalloonTip(2500, "Touchpad Smoother is running",
                    hotkey.Registered
                        ? "Right-click the tray icon for options. Ctrl+Alt+Shift+M toggles it."
                        : "Ctrl+Alt+Shift+M is used by another app. Double-click the tray icon to toggle instead.",
                    hotkey.Registered ? ToolTipIcon.Info : ToolTipIcon.Warning);
            }
        }

        void SetEnabled(bool on) { engine.Enabled = on; SaveSettings(); Refresh(); }
        void SetLowLag(bool low) { engine.LowLag = low; SaveSettings(); Refresh(); }

        void CheckFullscreen()
        {
            bool p = pauseInFullscreen && IsFullscreenAppInFront();
            if (p != engine.Paused) { engine.Paused = p; Refresh(); }
        }

        static bool IsFullscreenAppInFront()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == Native.GetShellWindow() || fg == Native.GetDesktopWindow()) return false;
            var sb = new System.Text.StringBuilder(64);
            Native.GetClassName(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            var mi = new Native.MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO));
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST), ref mi)) return false;
            return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                   r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        }

        void Refresh()
        {
            miEnabled.Checked = engine.Enabled;
            miSmooth.Checked = !engine.LowLag;
            miLowLag.Checked = engine.LowLag;
            miFullscreen.Checked = pauseInFullscreen;
            miSync.Checked = !engine.DisableVsync;
            miStartup.Checked = IsStartupEnabled();
            string state;
            if (!engine.Enabled) { tray.Icon = iconOff; state = "off"; }
            else if (engine.Paused) { tray.Icon = iconPaused; state = "paused (fullscreen app)"; }
            else { tray.Icon = iconOn; state = engine.LowLag ? "on - lower lag" : "on - smoothest"; }
            int hz = engine.MouseHz;
            string rate = hz > 0 ? " (" + hz + " Hz)" : "";
            string text = "Touchpad Smoother: " + state + rate;
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text; // Windows limit
        }

        int lastHzShown = -1;
        void RefreshIfMouseChanged()
        {
            // Round so the tooltip doesn't refresh on every tiny change.
            int bucket = (engine.MouseHz + 5) / 10;
            if (bucket != lastHzShown) { lastHzShown = bucket; Refresh(); }
        }

        void LoadSettings()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
            {
                if (k == null) return;
                engine.Enabled = (int)k.GetValue("Enabled", 1) != 0;
                engine.LowLag = (int)k.GetValue("LowLag", 0) != 0;
                engine.DisableVsync = (int)k.GetValue("SyncToRefresh", 1) == 0;
                pauseInFullscreen = (int)k.GetValue("PauseInFullscreen", 1) != 0;
            }
        }

        void SaveSettings()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
            {
                k.SetValue("Enabled", engine.Enabled ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("LowLag", engine.LowLag ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("SyncToRefresh", engine.DisableVsync ? 0 : 1, RegistryValueKind.DWord);
                k.SetValue("PauseInFullscreen", pauseInFullscreen ? 1 : 0, RegistryValueKind.DWord);
            }
        }

        static bool IsStartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunName) != null;
        }

        void ToggleStartup()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (k.GetValue(RunName) != null) k.DeleteValue(RunName, false);
                else k.SetValue(RunName, Program.StartupCommand ?? ("\"" + Application.ExecutablePath + "\""));
            }
            Refresh();
        }

        static Icon MakeIcon(Color c)
        {
            using (var bmp = new Bitmap(16, 16))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                // A little arrow cursor with motion dots.
                var arrow = new[] { new Point(6, 1), new Point(6, 14), new Point(9, 11), new Point(11, 15), new Point(13, 14), new Point(11, 10), new Point(15, 10) };
                using (var b = new SolidBrush(c)) g.FillPolygon(b, arrow);
                using (var p = new Pen(Color.FromArgb(40, 40, 40), 1)) g.DrawPolygon(p, arrow);
                using (var b = new SolidBrush(Color.FromArgb(160, c))) { g.FillEllipse(b, 0, 4, 3, 3); g.FillEllipse(b, 1, 9, 3, 3); }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        protected override void ExitThreadCore()
        {
            fsTimer.Stop();
            hotkey.Dispose();
            engine.Stop();
            if (rawInput != null) rawInput.Dispose();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }
    }

    sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;
        readonly Action onHotkey;

        public HotkeyWindow(Action onHotkey)
        {
            this.onHotkey = onHotkey;
            CreateHandle(new CreateParams());
            Registered = Native.RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.M);
        }

        public readonly bool Registered;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) onHotkey();
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            Native.UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }
    }

    // Listens for raw precision-touchpad HID reports (digitizer page 0x0D, touch pad usage 0x05).
    // Only mouse moves that happen while the touchpad is reporting are smoothed; mouse moves
    // are passed straight through to Windows.
    sealed class TouchpadRawInput : NativeWindow, IDisposable
    {
        readonly Engine engine;
        public bool Registered { get; private set; }
        bool seenFirst;

        public TouchpadRawInput(Engine engine)
        {
            this.engine = engine;
            var cp = new CreateParams();
            cp.Parent = Native.HWND_MESSAGE;
            cp.Caption = "TouchpadSmootherRawInput";
            CreateHandle(cp);
            var devices = new Native.RAWINPUTDEVICE[1];
            devices[0].usUsagePage = Native.HID_USAGE_PAGE_DIGITIZER;
            devices[0].usUsage = Native.HID_USAGE_DIGITIZER_TOUCH_PAD;
            devices[0].dwFlags = Native.RIDEV_INPUTSINK;
            devices[0].hwndTarget = Handle;
            Registered = Native.RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)));
            if (Registered) Diag.Write("touchpad raw input registered");
            else Diag.Write("touchpad raw input registration failed, error=" + Marshal.GetLastWin32Error());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_INPUT)
            {
                try
                {
                    uint size = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));
                    IntPtr buf = Marshal.AllocHGlobal((int)size);
                    try
                    {
                        uint got = Native.GetRawInputData(m.LParam, Native.RID_HEADER, buf, ref size, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER)));
                        if (got != unchecked((uint)-1))
                        {
                            uint dwType = (uint)Marshal.ReadInt32(buf, 0);
                            if (dwType == Native.RIM_TYPEHID)
                            {
                                engine.NoteTouchpadRawInput();
                                if (!seenFirst) { seenFirst = true; Diag.Write("first touchpad raw HID report seen"); }
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
                catch { }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            try { DestroyHandle(); } catch { }
        }
    }

    static class Diag
    {
        static readonly string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TouchpadSmoother");
        public static void Write(string s)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Dir);
                string path = System.IO.Path.Combine(Dir, "diag.log");
                var f = new System.IO.FileInfo(path);
                if (f.Exists && f.Length > 64 * 1024) f.Delete();
                System.IO.File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\r\n");
            }
            catch { }
        }
    }
}
