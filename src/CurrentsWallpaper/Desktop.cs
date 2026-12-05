using System.Runtime.InteropServices;
using System.Text;

namespace CurrentsWallpaper;

/// <summary>Win32 helpers to host a window behind the desktop icons.</summary>
internal static class Desktop
{
    private const int SPI_GETDESKWALLPAPER = 0x0073;
    private const int SPI_SETDESKWALLPAPER = 0x0014;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_POPUP = 0x80000000L, WS_CHILD = 0x40000000L, WS_VISIBLE = 0x10000000L;
    private const long WS_CAPTION = 0x00C00000L, WS_SYSMENU = 0x00080000L, WS_THICKFRAME = 0x00040000L, WS_CLIPSIBLINGS = 0x04000000L;
    private const long WS_EX_LAYERED = 0x00080000L, WS_EX_NOACTIVATE = 0x08000000L, WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOREDIRECTIONBITMAP = 0x00200000L;
    private const uint LWA_ALPHA = 0x2;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    private const uint SWP_FRAMECHANGED = 0x20, SWP_SHOWWINDOW = 0x40;
    private static readonly IntPtr HWND_BOTTOM = new(1);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(int action, int param, StringBuilder? pv, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfoStr(int action, int param, string pv, int flags);

    private struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>
    /// Where the wallpaper window lives. Raised = Windows 11 24H2+ (Progman has no redirection bitmap;
    /// icons and the wallpaper WorkerW are its children): the window goes into Progman just below the icons.
    /// </summary>
    public readonly record struct Host(IntPtr Parent, IntPtr Icons, IntPtr WallpaperWorkerW, bool Raised);

    /// <summary>"desktop" (default) or "window" (debug: plain top-level window).</summary>
    public static string Mode { get; set; } = "desktop";

    public static Host GetHost()
    {
        IntPtr progman = FindWindow("Progman", null);
        // Ask Explorer to split the wallpaper into its own WorkerW.
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), 0, 1000, out _);

        IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr innerWorkerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        bool raised = (GetWindowLongPtr(progman, GWL_EXSTYLE).ToInt64() & WS_EX_NOREDIRECTIONBITMAP) != 0
                      || (defView != IntPtr.Zero && innerWorkerW != IntPtr.Zero);
        if (raised) return new Host(progman, defView, innerWorkerW, true);

        // Classic layout (Win10 / Win11 before 24H2): top-level WorkerW right after the one holding the icons.
        IntPtr workerW = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                workerW = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);
        return new Host(workerW != IntPtr.Zero ? workerW : progman, IntPtr.Zero, IntPtr.Zero, false);
    }

    /// <summary>Parents the window into the desktop host and places it at screen-space <paramref name="bounds"/>.</summary>
    public static void Attach(IntPtr hWnd, Host host, Rectangle bounds)
    {
        long style = GetWindowLongPtr(hWnd, GWL_STYLE).ToInt64();
        style = (style & ~(WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_CLIPSIBLINGS)) | WS_CHILD | WS_VISIBLE;
        SetWindowLongPtr(hWnd, GWL_STYLE, new IntPtr(style));
        long ex = GetWindowLongPtr(hWnd, GWL_EXSTYLE).ToInt64();
        bool selfLayered = (ex & WS_EX_LAYERED) != 0; // e.g. WPF AllowsTransparency: it updates its own layer
        ex |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        if (host.Raised) ex |= WS_EX_LAYERED; // the raised desktop composites its children only when layered
        SetWindowLongPtr(hWnd, GWL_EXSTYLE, new IntPtr(ex));
        SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        if (host.Raised && !selfLayered) SetLayeredWindowAttributes(hWnd, 0, 255, LWA_ALPHA);

        if (GetParent(hWnd) != host.Parent) SetParent(hWnd, host.Parent);

        GetWindowRect(host.Parent, out RECT p);
        int x = bounds.X - p.Left, y = bounds.Y - p.Top;
        if (host.Raised)
        {
            // Just below the icons, with the system's wallpaper WorkerW below us.
            SetWindowPos(hWnd, host.Icons, x, y, bounds.Width, bounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            if (host.WallpaperWorkerW != IntPtr.Zero)
                SetWindowPos(host.WallpaperWorkerW, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        else
        {
            SetWindowPos(hWnd, IntPtr.Zero, x, y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }


    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out int value, int size);

    /// <summary>True while the window is still where it must be: in the current desktop host, above the wallpaper.</summary>
    public static bool IsAttached(IntPtr hWnd, Host host)
    {
        if (GetParent(hWnd) != host.Parent || !IsWindowVisible(hWnd)) return false;
        if (!host.Raised || host.WallpaperWorkerW == IntPtr.Zero) return true;
        // Siblings in z-order, top first: we must come before the system wallpaper.
        for (IntPtr w = GetWindow(host.Parent, 5 /* GW_CHILD */); w != IntPtr.Zero; w = GetWindow(w, 2 /* GW_HWNDNEXT */))
        {
            if (w == hWnd) return true;
            if (w == host.WallpaperWorkerW) return false;
        }
        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    /// <summary>
    /// True when the active window (another app's) is maximised or full-screen on this screen: the user is
    /// working in it and cannot see the wallpaper there. Only the foreground window counts, so the wallpaper
    /// animates again as soon as the desktop is shown or another, smaller window is activated.
    /// </summary>
    public static bool IsScreenCovered(Rectangle screen)
    {
        IntPtr w = GetForegroundWindow();
        if (w == IntPtr.Zero) return false;
        w = GetAncestor(w, 2 /* GA_ROOT */);
        if (!IsWindowVisible(w) || IsIconic(w)) return false;
        GetWindowThreadProcessId(w, out uint pid);
        if (pid == (uint)Environment.ProcessId) return false;
        if (DwmGetWindowAttribute(w, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return false;
        var cls = new StringBuilder(64);
        GetClassName(w, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!GetWindowRect(w, out RECT r)) return false;
        var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        bool onScreen = screen.Contains(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        return onScreen && (IsZoomed(w) || rect.Contains(screen));
    }
    /// <summary>Debug mode: a plain top-level window covering the screen.</summary>
    public static void PlaceTopLevel(IntPtr hWnd, Rectangle bounds) =>
        SetWindowPos(hWnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Re-applies the user's current wallpaper so the desktop repaints cleanly.</summary>
    public static void RestoreWallpaper()
    {
        var sb = new StringBuilder(260);
        if (SystemParametersInfo(SPI_GETDESKWALLPAPER, sb.Capacity, sb, 0))
            SystemParametersInfoStr(SPI_SETDESKWALLPAPER, 0, sb.ToString(), 0);
    }
}
