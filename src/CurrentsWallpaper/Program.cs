using Microsoft.Win32;

namespace CurrentsWallpaper;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // --mode=window: plain window, not attached to the desktop (debug).
        // --cover=path overrides the default cover location.
        // --snapshot=file.png renders one 1920×1080 frame to a PNG and exits (visual checks).
        // --install / --uninstall: copy to %LOCALAPPDATA% and start with Windows / undo it.
        string? cover = null, snapshot = null;
        foreach (string a in args)
        {
            if (a.StartsWith("--mode=")) Desktop.Mode = a["--mode=".Length..];
            else if (a.StartsWith("--cover=")) cover = a["--cover=".Length..];
            else if (a.StartsWith("--snapshot=")) snapshot = a["--snapshot=".Length..];
            else if (a == "--noflow") AsciiRenderer.FlowEnabled = false;
            else if (a == "--install") { Installer.Install(); return; }
            else if (a == "--uninstall") { Installer.Uninstall(); return; }
        }

        var settings = Settings.Load();
        if (snapshot != null)
        {
            using var bmp = new Bitmap(1920, 1080);
            var image = new CoverImage(CoverImage.FindCoverPath(cover));
            using var renderer = new AsciiRenderer(image, settings);
            using (var g = Graphics.FromImage(bmp)) renderer.Render(g, bmp.Size, 1.3f);
            if (image.HasImage) File.WriteAllText(Path.ChangeExtension(snapshot, ".txt"), image.GrooveInfo);
            bmp.Save(snapshot, System.Drawing.Imaging.ImageFormat.Png);
            return;
        }

        using var single = new Mutex(true, "CurrentsWallpaper.SingleInstance", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => TrayContext.Trace(e.Exception.ToString());
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        // First run: fetch the artwork (not shipped with the app) if the user has not supplied a copy.
        string? coverPath = CoverImage.FindCoverPath(cover) ?? CoverDownloader.TryDownload();
        Application.Run(new TrayContext(coverPath, settings));
    }
}

/// <summary>
/// Owns one wallpaper window per screen and the tray icon. Keeps the wallpaper alive: rebuilds it when
/// Explorer restarts or the screens change, re-attaches it if the desktop drops it, and pauses the
/// animation when nobody can see it (locked session, covered screen, battery).
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly List<WallpaperWindow> _windows = [];
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _pause, _autostart;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 1000 };
    private readonly MessageWindow _messages;
    private readonly string? _coverPath;
    private readonly Settings _settings;
    private bool _locked;
    private int _ticks;

    public TrayContext(string? coverPath, Settings settings)
    {
        _coverPath = coverPath;
        _settings = settings;
        BuildWindows();

        _pause = new ToolStripMenuItem("Pause", null, (_, _) => { _pause!.Checked = !_pause.Checked; UpdatePause(); });
        _autostart = new ToolStripMenuItem("Start with Windows", null, (_, _) =>
        {
            if (Installer.IsAutostartEnabled) Installer.DisableAutostart(); else Installer.EnableAutostart(Environment.ProcessPath!);
            _autostart!.Checked = Installer.IsAutostartEnabled;
        }) { Checked = Installer.IsAutostartEnabled };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_pause);
        menu.Items.Add(_autostart);
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Currents Wallpaper",
            ContextMenuStrip = menu,
            Visible = true,
        };
        if (coverPath == null)
            _tray.ShowBalloonTip(8000, "Album cover not found",
                $"Could not download it. Put a copy of the cover in {Settings.Folder}\\cover.jpg and restart the app.", ToolTipIcon.Info);

        _messages = new MessageWindow(RebuildIfChanged);
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        _watch.Tick += (_, _) => Watch();
        _watch.Start();
        UpdatePause();
    }

    private void BuildWindows()
    {
        _layout = Layout();
        var host = Desktop.GetHost();
        foreach (Screen screen in Screen.AllScreens)
        {
            var window = new WallpaperWindow(screen, host, _coverPath, _settings);
            _windows.Add(window);
            window.Start();
        }
    }

    /// <summary>Drops every window and builds them again (Explorer restarted, screens changed).</summary>
    private void Rebuild()
    {
        Trace("rebuild");
        foreach (var w in _windows) { w.Close(); w.Dispose(); }
        _windows.Clear();
        BuildWindows();
        UpdatePause();
    }

    private string _layout = "";

    /// <summary>Screens and desktop host, as a string: rebuild only when it really changed (Explorer and the system send these events often).</summary>
    private static string Layout() =>
        string.Join(";", Screen.AllScreens.Select(s => s.Bounds.ToString())) + "|" + Desktop.GetHost().Parent;

    private void RebuildIfChanged()
    {
        if (Layout() != _layout) Rebuild();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => _messages.BeginInvoke(RebuildIfChanged);
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) _locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) _locked = false;
        _messages.BeginInvoke(UpdatePause);
    }
    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e) => _messages.BeginInvoke(UpdatePause);

    /// <summary>Once a second: pause what nobody sees; every few seconds, make sure the desktop still hosts us.</summary>
    private void Watch()
    {
        UpdatePause();
        if (++_ticks % 5 != 0 || Desktop.Mode == "window") return;
        var host = Desktop.GetHost();
        foreach (var w in _windows)
            if (!w.IsHostedBy(host)) { Trace("not hosted"); Rebuild(); return; }
    }

    internal static void Trace(string s) => File.AppendAllText(Path.Combine(Path.GetTempPath(), "currents.log"), $"{DateTime.Now:HH:mm:ss.fff} {s}{Environment.NewLine}");

    private void UpdatePause()
    {
        bool all = _pause.Checked || _locked
                   || (_settings.PauseOnBattery && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline);
        foreach (var w in _windows)
            w.SetPaused(all || (_settings.PauseWhenCovered && Desktop.IsScreenCovered(w.ScreenBounds)));
    }

    private static void OpenSettings()
    {
        Settings.Load(); // writes the defaults if the file does not exist yet
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Settings.Folder, "settings.json")) { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        _watch.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        _tray.Visible = false;
        _tray.Dispose();
        foreach (var w in _windows) w.Close();
        _messages.DestroyHandle();
        Desktop.RestoreWallpaper();
        base.ExitThreadCore();
    }

    /// <summary>Hidden window: marshals events to the UI thread and hears Explorer restarts ("TaskbarCreated").</summary>
    private sealed class MessageWindow : NativeWindow
    {
        private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private readonly Action _onExplorerRestart;
        private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        public MessageWindow(Action onExplorerRestart)
        {
            _onExplorerRestart = onExplorerRestart;
            CreateHandle(new CreateParams());
        }

        public void BeginInvoke(Action action) => _ui.Post(_ => action(), null);

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == TaskbarCreated) BeginInvoke(_onExplorerRestart);
            base.WndProc(ref m);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);
    }
}
