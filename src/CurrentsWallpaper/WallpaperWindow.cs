using System.Diagnostics;

namespace CurrentsWallpaper;

/// <summary>
/// One screen's wallpaper, built like Lively Wallpaper's player: a WinForms window that becomes a layered
/// child of the desktop, holding a child surface whose frames are shown through DirectComposition.
/// Frames are rendered on the CPU (<see cref="AsciiRenderer"/>) and uploaded to the GPU.
/// </summary>
internal sealed class WallpaperWindow : Form
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private readonly Rectangle _bounds; // physical pixels
    private readonly Desktop.Host _host;
    private readonly AsciiRenderer _renderer;
    private readonly CompositionSurface _surface = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _timer;
    private DCompPresenter? _presenter;

    public WallpaperWindow(Screen screen, Desktop.Host host, string? coverPath, Settings settings)
    {
        _bounds = screen.Bounds;
        _host = host;
        _renderer = new AsciiRenderer(new CoverImage(coverPath), settings);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = _bounds;
        BackColor = Color.Black;
        Controls.Add(_surface);

        _timer = new System.Windows.Forms.Timer { Interval = Math.Max(1, 1000 / Math.Clamp(settings.Fps, 1, 60)) };
        _timer.Tick += (_, _) => DrawFrame();
    }

    public Rectangle ScreenBounds => _bounds;

    public void SetPaused(bool paused)
    {
        if (_presenter != null) _timer.Enabled = !paused;
    }

    public bool IsHostedBy(Desktop.Host host) => IsHandleCreated && Desktop.IsAttached(Handle, host);

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    public void Start() => Show();

    // Attach only once WinForms has finished showing the form; earlier, it re-parks the window
    // under its own hidden parking window.
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (Desktop.Mode != "window") Desktop.Attach(Handle, _host, _bounds);
        _renderer.ComputeCellData(_bounds.Size, 0); // sizes the cell grid
        _presenter = new DCompPresenter(_surface.Handle, _bounds.Width, _bounds.Height, _renderer);
        DrawFrame();
        _timer.Start();
    }

    private void DrawFrame()
    {
        if (_presenter == null) return;
        _presenter.Present(_renderer.ComputeCellData(_bounds.Size, (float)Clock.Elapsed.TotalSeconds));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _presenter?.Dispose(); _renderer.Dispose(); }
        base.Dispose(disposing);
    }

    /// <summary>Child window without a GDI redirection surface: DirectComposition content only.</summary>
    private sealed class CompositionSurface : Control
    {
        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOREDIRECTIONBITMAP;
                return cp;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }
    }
}
