using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CurrentsWallpaper;

/// <summary>
/// The source picture, downsampled to a colour grid (2× the ASCII grid) and sampled in image
/// coordinates (u, v in 0..1), so the flow can displace the texture freely.
/// The album cover is NOT shipped with the app: the user supplies a copy (see <see cref="FindCoverPath"/>),
/// otherwise it is downloaded on first run (<see cref="CoverDownloader"/>).
/// </summary>
internal sealed class CoverImage
{
    private const int Oversample = 2;

    private readonly Bitmap? _image;
    private int _gw, _gh;
    private int[] _grid = [];
    private RectangleF _crop = new(0, 0, 1, 1); // visible part of the image, in uv

    /// <summary>Title lettering on the cover (uv), erased at load time.</summary>
    private static readonly RectangleF[] TitleAreas =
    [
        new(0.025f, 0f, 0.24f, 0.058f),  // "TAME IMPALA", top-left
        new(0.77f, 0f, 0.20f, 0.058f),   // "CURRENTS", top-right
    ];

    public CoverImage(string? path)
    {
        if (path == null || !File.Exists(path)) return;
        using var loaded = Image.FromFile(path);
        _image = new Bitmap(loaded.Width, loaded.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(_image)) g.DrawImage(loaded, 0, 0, loaded.Width, loaded.Height);
        EraseTitles(_image);
        MeasureEdges(_image);
        MeasureShade(_image);
    }

    /// <summary>
    /// The cover fades to near-black in its upper part. Those grooves are repainted with the same colouring
    /// as the side fill (see <see cref="ExtendSides"/>); this measures where, as a 0..1 mask.
    /// </summary>
    private const int ShadeN = 32;
    private readonly float[,] _shade = new float[ShadeN, ShadeN];
    private float _shadeTarget;

    private void MeasureShade(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var px = new int[w * h];
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(data.Scan0, px, 0, px.Length); }
        finally { bmp.UnlockBits(data); }
        static float Lum(int c) => 0.299f * ((c >> 16) & 0xFF) + 0.587f * ((c >> 8) & 0xFF) + 0.114f * (c & 0xFF);
        var cnt = new int[ShadeN, ShadeN];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int bx = x * ShadeN / w, by = y * ShadeN / h;
                _shade[bx, by] += Lum(px[y * w + x]); cnt[bx, by]++;
            }
        float target = 0; int tc = 0;
        for (int by = 0; by < ShadeN; by++)
            for (int bx = 0; bx < ShadeN; bx++)
            {
                _shade[bx, by] /= Math.Max(1, cnt[bx, by]);
                float bu = (bx + 0.5f) / ShadeN, bv = (by + 0.5f) / ShadeN;
                if (bu > 0.08f && bu < 0.4f && bv > 0.1f && bv < 0.45f) { target += _shade[bx, by]; tc++; }
            }
        _shadeTarget = target / Math.Max(1, tc);
    }

    /// <summary>1 where the cover's upper part is too dark (repainted), 0 where it is kept.</summary>
    private float ShadeMask(float u, float v)
    {
        float weight = Smooth((0.6f - v) / 0.2f);
        if (weight <= 0 || _shadeTarget <= 0) return 0;
        float fx = Math.Clamp(u * ShadeN - 0.5f, 0, ShadeN - 1.001f), fy = Math.Clamp(v * ShadeN - 0.5f, 0, ShadeN - 1.001f);
        int ix = (int)fx, iy = (int)fy; float tx = fx - ix, ty = fy - iy;
        float local = (_shade[ix, iy] * (1 - tx) + _shade[ix + 1, iy] * tx) * (1 - ty)
                    + (_shade[ix, iy + 1] * (1 - tx) + _shade[ix + 1, iy + 1] * tx) * ty;
        return weight * Smooth((0.85f * _shadeTarget - local) / (0.35f * _shadeTarget));
    }

    /// <summary>
    /// Replaces the title lettering with the grooves just below it: each pixel is copied from a point
    /// further along the groove direction, so lines (and the red line) continue seamlessly.
    /// </summary>
    private static void EraseTitles(Bitmap bmp)
    {
        const float shift = 0.075f; // uv distance along the grooves
        int w = bmp.Width, h = bmp.Height;
        var px = new int[w * h];
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            Marshal.Copy(data.Scan0, px, 0, px.Length); // 32bpp rows have no padding
            int ox = (int)(shift * FlowField.Dx * w), oy = (int)(shift * FlowField.Dy * h);
            foreach (RectangleF a in TitleAreas)
            {
                int x0 = (int)(a.X * w), y0 = (int)(a.Y * h), x1 = (int)(a.Right * w), y1 = (int)(a.Bottom * h);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        px[y * w + x] = px[Math.Min(h - 1, y + oy) * w + Math.Min(w - 1, x + ox)];
            }
            Marshal.Copy(px, 0, data.Scan0, px.Length);
        }
        finally { bmp.UnlockBits(data); }
    }

    public bool HasImage => _image != null;

    /// <summary>Visible part of the image in uv (0..1); the screen shows exactly this rectangle.</summary>
    public RectangleF Crop => _crop;

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CurrentsWallpaper");

    /// <summary>--cover=path, else &lt;repo&gt;/assets/cover.* (dev, git-ignored), else %APPDATA%\CurrentsWallpaper\cover.*.</summary>
    public static string? FindCoverPath(string? overridePath)
    {
        if (!string.IsNullOrEmpty(overridePath)) return overridePath;
        var folders = new List<string>();
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            folders.Add(Path.Combine(dir.FullName, "assets"));
        folders.Add(DefaultFolder);

        foreach (string folder in folders)
            foreach (string ext in new[] { "jpg", "jpeg", "png" })
            {
                string p = Path.Combine(folder, "cover." + ext);
                if (File.Exists(p)) return p;
            }
        return null;
    }

    /// <summary>
    /// Rebuilds the colour grid for a cols×rows ASCII grid. The whole image is shown ("contain"),
    /// centred; the extra space on the sides (or top/bottom) stays black.
    /// </summary>
    public void Resample(int cols, int rows, float cellAspect)
    {
        _gw = cols * Oversample; _gh = rows * Oversample;
        _grid = new int[_gw * _gh];

        // Physical aspect of the screen vs. the image's: the visible uv rect extends past 0..1 on one axis.
        float target = cols * cellAspect / rows;
        float imgAspect = _image == null ? 1f : (float)_image.Width / _image.Height;
        if (target > imgAspect)
        {
            float w = target / imgAspect;
            _crop = new RectangleF((1 - w) / 2, 0, w, 1);
        }
        else
        {
            float h = imgAspect / target;
            _crop = new RectangleF(0, (1 - h) / 2, 1, h);
        }

        if (_image == null) { FillPlaceholder(); return; }

        // Where uv 0..1 (the image) lands in the grid.
        var dest = new RectangleF(-_crop.X / _crop.Width * _gw, -_crop.Y / _crop.Height * _gh,
            _gw / _crop.Width, _gh / _crop.Height);

        using var small = new Bitmap(_gw, _gh, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attrs = new ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY); // avoids dark fringes on the image edges
            g.DrawImage(_image, Rectangle.Round(dest), 0, 0, _image.Width, _image.Height, GraphicsUnit.Pixel, attrs);
        }

        BitmapData data = small.LockBits(new Rectangle(0, 0, _gw, _gh), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < _gh; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, _grid, y * _gw, _gw);
        }
        finally { small.UnlockBits(data); }

        ExtendSides();
    }

    // ---- Side fill: each groove that reaches the cover's left/right edge is prolonged in a straight line ----

    private const int EdgeBins = 64;
    private readonly float[] _leftSlope = new float[EdgeBins];  // groove slope dv/du along the left edge
    private readonly float[] _rightSlope = new float[EdgeBins]; // ... and along the right edge
    private readonly float[] _leftSpacing = new float[EdgeBins];  // vertical distance between grooves at the edge (uv)
    private readonly float[] _rightSpacing = new float[EdgeBins];

    /// <summary>
    /// Measures, along both side edges of the cover, the local direction of the grooves (structure tensor)
    /// and their spacing. The cover is in perspective, so both change from top to bottom.
    /// </summary>
    private void MeasureEdges(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var px = new int[w * h];
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(data.Scan0, px, 0, px.Length); }
        finally { bmp.UnlockBits(data); }

        var lum = new float[w * h];
        for (int i = 0; i < px.Length; i++)
            lum[i] = 0.299f * ((px[i] >> 16) & 0xFF) + 0.587f * ((px[i] >> 8) & 0xFF) + 0.114f * (px[i] & 0xFF);

        MeasureStrip(lum, w, h, 0.01f, 0.07f, _leftSlope, _leftSpacing);
        MeasureStrip(lum, w, h, 0.93f, 0.99f, _rightSlope, _rightSpacing);
        _upstreamSlope = MeasureSlope(lum, w, h, new RectangleF(0.08f, 0.06f, 0.30f, 0.18f));
        FitVanishingPoint(lum, w, h);
        MeasureProfile(px, w, h);
        _leftPeriodG = MeasureEdgePeriod(lum, w, h, 0.02f, LeftBandLo, LeftBandHi);
        _rightPeriodG = MeasureEdgePeriod(lum, w, h, 0.98f, RightBandLo, RightBandHi);
    }

    // ---- Perspective model: grooves are parallel on the (tilted) surface, so in the picture they all
    // converge to one vanishing point. Each groove = one line through that point. ----

    private float _vpU = -0.5f, _vpV = -1.5f; // vanishing point (uv), fitted on the cover
    private const float RefV = 0.208f;        // reference line (v = const) where grooves are indexed

    /// <summary>
    /// Measures groove orientation on a grid of patches over the clean upper part of the cover and
    /// finds the point all those lines go through (least squares).
    /// </summary>
    private void FitVanishingPoint(float[] lum, int w, int h)
    {
        double a11 = 0, a12 = 0, a22 = 0, b1 = 0, b2 = 0;
        int used = 0;
        for (float pv = 0.06f; pv < 0.52f; pv += 0.04f)
            for (float pu = 0.04f; pu < 0.96f; pu += 0.04f)
            {
                // Stay away from the sphere and its wake.
                float du = pu - FlowField.SphereX, dv = pv - FlowField.SphereY;
                if (du * du + dv * dv < 0.3f * 0.3f) continue;

                var (slope, coherence, energy) = PatchOrientation(lum, w, h, new RectangleF(pu - 0.02f, pv - 0.02f, 0.04f, 0.04f));
                if (coherence < 0.6 || energy < 300 || slope < 0.3f || slope > 3f) continue;

                // Line through (pu, pv) with slope s: VPv - s·VPu = pv - s·pu.
                double wgt = coherence, s = slope, rhs = pv - s * pu;
                a11 += wgt * s * s; a12 += -wgt * s; a22 += wgt; b1 += -wgt * s * rhs; b2 += wgt * rhs;
                used++;
            }
        double det = a11 * a22 - a12 * a12;
        if (used >= 6 && Math.Abs(det) > 1e-9)
        {
            _vpU = (float)((b1 * a22 - a12 * b2) / det);
            _vpV = (float)((a11 * b2 - a12 * b1) / det);
        }
        _vpUsed = used;
        FlowField.VanishU = _vpU; FlowField.VanishV = _vpV;
    }

    private int _vpUsed;

    private static (float slope, double coherence, double energy) PatchOrientation(float[] lum, int w, int h, RectangleF area)
    {
        double jxx = 0, jyy = 0, jxy = 0;
        int x0 = Math.Max(1, (int)(area.X * w)), x1 = Math.Min(w - 2, (int)(area.Right * w));
        int y0 = Math.Max(1, (int)(area.Y * h)), y1 = Math.Min(h - 2, (int)(area.Bottom * h));
        int n = 0;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++, n++)
            {
                float gx = lum[y * w + x + 1] - lum[y * w + x - 1];
                float gy = lum[(y + 1) * w + x] - lum[(y - 1) * w + x];
                jxx += gx * gx; jyy += gy * gy; jxy += gx * gy;
            }
        double e = jxx + jyy;
        double coh = e > 1e-6 ? Math.Sqrt((jxx - jyy) * (jxx - jyy) + 4 * jxy * jxy) / e : 0;
        double phi = 0.5 * Math.Atan2(2 * jxy, jxx - jyy);
        double dx = -Math.Sin(phi), dy = Math.Cos(phi);
        if (dx < 0) { dx = -dx; dy = -dy; }
        return ((float)(dy / Math.Max(dx, 0.05)), coh, e / Math.Max(1, n));
    }

    /// <summary>
    /// Groove coordinate (image px): where the line from the vanishing point through (u, v) crosses the
    /// reference line. Equal values = same groove; the profile repeats every <c>_period</c>.
    /// </summary>
    private float GrooveCoord(float u, float v)
    {
        float dv = v - _vpV;
        if (MathF.Abs(dv) < 1e-4f) dv = 1e-4f;
        return (_vpU + (RefV - _vpV) * (u - _vpU) / dv) * _image!.Width;
    }

    /// <summary>Slope dv/du of the grooves upstream (top-left), where they are all parallel.</summary>
    private float _upstreamSlope = 1.06f;

    private static float MeasureSlope(float[] lum, int w, int h, RectangleF area)
    {
        double jxx = 0, jyy = 0, jxy = 0;
        int x0 = Math.Max(1, (int)(area.X * w)), x1 = Math.Min(w - 2, (int)(area.Right * w));
        int y0 = Math.Max(1, (int)(area.Y * h)), y1 = Math.Min(h - 2, (int)(area.Bottom * h));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float gx = lum[y * w + x + 1] - lum[y * w + x - 1];
                float gy = lum[(y + 1) * w + x] - lum[(y - 1) * w + x];
                jxx += gx * gx; jyy += gy * gy; jxy += gx * gy;
            }
        double phi = 0.5 * Math.Atan2(2 * jxy, jxx - jyy);
        double dx = Math.Abs(Math.Sin(phi)), dy = Math.Cos(phi) * -Math.Sign(Math.Sin(phi));
        return (float)(dy / Math.Max(dx, 0.15));
    }

    private static void MeasureStrip(float[] lum, int w, int h, float u0, float u1, float[] slope, float[] spacing)
    {
        int x0 = (int)(u0 * w), x1 = (int)(u1 * w);
        var slopeOk = new bool[EdgeBins];
        var spacingOk = new bool[EdgeBins];
        for (int b = 0; b < EdgeBins; b++)
        {
            // Window around this bin, a bit taller than the bin for stability.
            int yc = (int)((b + 0.5f) / EdgeBins * h), half = Math.Max(8, h / EdgeBins);
            int y0 = Math.Max(1, yc - half), y1 = Math.Min(h - 2, yc + half);

            double jxx = 0, jyy = 0, jxy = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = Math.Max(1, x0); x <= Math.Min(w - 2, x1); x++)
                {
                    float gx = lum[y * w + x + 1] - lum[y * w + x - 1];
                    float gy = lum[(y + 1) * w + x] - lum[(y - 1) * w + x];
                    jxx += gx * gx; jyy += gy * gy; jxy += gx * gy;
                }
            // Dominant gradient angle; grooves run perpendicular to it.
            double phi = 0.5 * Math.Atan2(2 * jxy, jxx - jyy);
            double dx = -Math.Sin(phi), dy = Math.Cos(phi);
            if (dx < 0) { dx = -dx; dy = -dy; }               // always pointing to the right
            dx = Math.Max(dx, 0.15);                          // never vertical (keeps the slope finite)
            slope[b] = (float)(dy / dx);
            // Coherence: 1 = perfectly parallel lines, 0 = no orientation (dark area, turbulence).
            double energy = jxx + jyy;
            double coherence = energy > 1e-6 ? Math.Sqrt((jxx - jyy) * (jxx - jyy) + 4 * jxy * jxy) / energy : 0;
            slopeOk[b] = coherence > 0.55 && energy / ((y1 - y0 + 1) * (x1 - x0 + 1)) > 200 && slope[b] > 0.2f && slope[b] < 4f;

            // Spacing: first autocorrelation peak (after the first dip) of luminance down the strip's
            // middle column = vertical distance between consecutive grooves.
            int xm = (x0 + x1) / 2, n = y1 - y0 + 1;
            float mean = 0;
            for (int y = y0; y <= y1; y++) mean += lum[y * w + xm];
            mean /= n;
            int maxLag = Math.Min(40, n / 2);
            var ac = new float[maxLag + 1];
            for (int lag = 1; lag <= maxLag; lag++)
            {
                float s = 0;
                for (int y = y0; y + lag <= y1; y++) s += (lum[y * w + xm] - mean) * (lum[(y + lag) * w + xm] - mean);
                ac[lag] = s / (n - lag);
            }
            int lagFound = 0;
            bool dipped = false;
            for (int lag = 2; lag < maxLag; lag++)
            {
                if (!dipped && ac[lag] < ac[lag - 1] && ac[lag] <= ac[lag + 1]) dipped = ac[lag] < 0;
                else if (dipped && ac[lag] >= ac[lag - 1] && ac[lag] >= ac[lag + 1] && ac[lag] > 0) { lagFound = lag; break; }
            }
            spacingOk[b] = slopeOk[b] && lagFound >= 5;
            spacing[b] = lagFound / (float)h;
        }
        FillUnreliable(slope, slopeOk, 1f);
        FillUnreliable(spacing, spacingOk, 10f / h);
        Smooth3(slope); Smooth3(spacing);
    }

    /// <summary>Replaces unreliable bins by linear interpolation between the nearest reliable ones.</summary>
    private static void FillUnreliable(float[] a, bool[] ok, float fallback)
    {
        int n = a.Length;
        for (int i = 0; i < n; i++)
        {
            if (ok[i]) continue;
            int p = i - 1; while (p >= 0 && !ok[p]) p--;
            int q = i + 1; while (q < n && !ok[q]) q++;
            a[i] = p >= 0 && q < n ? a[p] + (a[q] - a[p]) * (i - p) / (float)(q - p)
                 : p >= 0 ? a[p] : q < n ? a[q] : fallback;
        }
    }

    private static void Smooth3(float[] a)
    {
        var c = (float[])a.Clone();
        for (int i = 0; i < a.Length; i++)
            a[i] = (c[Math.Max(0, i - 1)] + 2 * c[i] + c[Math.Min(a.Length - 1, i + 1)]) / 4f;
    }

    private static float Lookup(float[] table, float v)
    {
        float f = Math.Clamp(v, 0f, 1f) * EdgeBins - 0.5f;
        int i = Math.Clamp((int)MathF.Floor(f), 0, EdgeBins - 2);
        float t = Math.Clamp(f - i, 0f, 1f);
        return table[i] * (1 - t) + table[i + 1] * t;
    }

    // ---- Grooves for the sides: lines through the vanishing point, with the cover's own look ----

    private const int ProfileBins = 48;
    private readonly int[] _profile = new int[ProfileBins];
    private float _period = 9.4f;      // groove spacing along the reference line, image pixels
    private float _phaseOrigin;        // groove coordinate (px) of the profile's bin 0

    /// <summary>Measures groove spacing and colour profile along the reference line, in the clean top-left area.</summary>
    private void MeasureProfile(int[] px, int w, int h)
    {
        // Horizontal segment on the reference line, right of the red line, away from the dark top-right.
        float cx = 0.36f * w, cy = RefV * h, nx = 1f, ny = 0f;
        int half = (int)(0.05f * w);
        int At(float d)
        {
            float fx = Math.Clamp(cx + nx * d, 0, w - 1.001f), fy = Math.Clamp(cy + ny * d, 0, h - 1.001f);
            int x = (int)fx, y = (int)fy;
            int top = LerpColor(px[y * w + x], px[y * w + x + 1], fx - x);
            int bot = LerpColor(px[(y + 1) * w + x], px[(y + 1) * w + x + 1], fx - x);
            return LerpColor(top, bot, fy - y);
        }
        static float Lum(int c) => 0.299f * ((c >> 16) & 0xFF) + 0.587f * ((c >> 8) & 0xFF) + 0.114f * (c & 0xFF);

        const float step = 0.1f;
        int count = (int)(2 * half / step) + 1;
        var lum = new float[count];
        for (int i = 0; i < count; i++) lum[i] = Lum(At(-half + i * step));

        // Spacing = the one whose folded profile has the most contrast.
        float bestVar = -1;
        var sums = new float[ProfileBins];
        var counts = new int[ProfileBins];
        for (float p = 0.005f * w; p <= 0.014f * w; p += 0.01f)
        {
            Array.Clear(sums); Array.Clear(counts);
            for (int i = 0; i < count; i++)
            {
                float ph = (-half + i * step) / p;
                int bin = (int)((ph - MathF.Floor(ph)) * ProfileBins) % ProfileBins;
                sums[bin] += lum[i]; counts[bin]++;
            }
            float m = 0, m2 = 0;
            for (int b = 0; b < ProfileBins; b++) { float a = sums[b] / Math.Max(1, counts[b]); m += a; m2 += a * a; }
            m /= ProfileBins;
            float variance = m2 / ProfileBins - m * m;
            if (variance > bestVar) { bestVar = variance; _period = p; }
        }

        var acc = new long[ProfileBins, 4];
        for (float d = -half; d <= half; d += step)
        {
            float ph = d / _period;
            int bin = (int)((ph - MathF.Floor(ph)) * ProfileBins) % ProfileBins;
            int c = At(d);
            acc[bin, 0] += (c >> 16) & 0xFF; acc[bin, 1] += (c >> 8) & 0xFF; acc[bin, 2] += c & 0xFF; acc[bin, 3]++;
        }
        for (int b = 0; b < ProfileBins; b++)
        {
            long n = Math.Max(1, acc[b, 3]);
            _profile[b] = (int)(acc[b, 0] / n) << 16 | (int)(acc[b, 1] / n) << 8 | (int)(acc[b, 2] / n);
        }
        // On the reference line the groove coordinate is just x, so bin 0 sits at the segment centre.
        _phaseOrigin = GrooveCoord(cx / w, RefV);
    }

    private int StreamlineGroove(float u, float v)
    {
        float ph = (GrooveCoord(u, v) - _phaseOrigin) / _period;
        float fb = (ph - MathF.Floor(ph)) * ProfileBins;
        int b0 = (int)fb % ProfileBins;
        return LerpColor(_profile[b0], _profile[(b0 + 1) % ProfileBins], fb - MathF.Floor(fb));
    }

    /// <summary>Averaged over the grid pixel (4×4), like the cover's own bicubic downscale (no aliasing).</summary>
    private int StreamlineGrooveAveraged(float u, float v)
    {
        const int n = 4;
        float du = _crop.Width / _gw, dv = _crop.Height / _gh;
        int r = 0, g = 0, b = 0;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int c = StreamlineGroove(u + ((i + 0.5f) / n - 0.5f) * du, v + ((j + 0.5f) / n - 0.5f) * dv);
                r += (c >> 16) & 0xFF; g += (c >> 8) & 0xFF; b += c & 0xFF;
            }
        return (r / (n * n) << 16) | (g / (n * n) << 8) | b / (n * n);
    }

    // Usable part of each edge: straight, lit grooves (not the wavy bottom-left, the black top-right
    // or the sphere's wake on the right).
    private const float LeftBandLo = 0.09f, LeftBandHi = 0.72f, RightBandLo = 0.36f, RightBandHi = 0.62f;
    /// <summary>Distance from the edge over which the cover's own groove fades into the band's one.</summary>
    private const float JoinWidth = 0.08f;
    private const float EdgeU = 0.003f;
    private float _leftPeriodG = 14f, _rightPeriodG = 14f; // groove period in groove-coordinate px, along each band

    /// <summary>Groove period along an edge band, in groove-coordinate units (folded-profile contrast).</summary>
    private float MeasureEdgePeriod(float[] lum, int w, int h, float u, float vLo, float vHi)
    {
        int x = Math.Clamp((int)(u * w), 0, w - 1);
        var g = new List<float>();
        var l = new List<float>();
        for (float y = vLo * h; y < vHi * h - 1; y += 0.25f)
        {
            int y0 = (int)y;
            float f = y - y0;
            l.Add(lum[y0 * w + x] * (1 - f) + lum[(y0 + 1) * w + x] * f);
            g.Add(GrooveCoord(u, y / h));
        }
        // Folded-profile contrast for each candidate period. Large periods also fold the slow shading,
        // and multiples of the true period score well too: keep the smallest one near the best score.
        var scores = new List<(float p, float v)>();
        var sums = new float[ProfileBins];
        var counts = new int[ProfileBins];
        for (float p = 6f; p <= 40f; p += 0.02f)
        {
            Array.Clear(sums); Array.Clear(counts);
            for (int i = 0; i < g.Count; i++)
            {
                float ph = g[i] / p;
                int bin = (int)((ph - MathF.Floor(ph)) * ProfileBins) % ProfileBins;
                sums[bin] += l[i]; counts[bin]++;
            }
            float m = 0, m2 = 0;
            for (int b = 0; b < ProfileBins; b++) { float a = sums[b] / Math.Max(1, counts[b]); m += a; m2 += a * a; }
            m /= ProfileBins;
            scores.Add((p, m2 / ProfileBins - m * m));
        }
        float best = scores.Max(s => s.v);
        // First local maximum reaching 70% of the best score.
        for (int i = 1; i < scores.Count - 1; i++)
            if (scores[i].v >= 0.7f * best && scores[i].v >= scores[i - 1].v && scores[i].v >= scores[i + 1].v)
                return scores[i].p;
        return scores.First(s => s.v == best).p;
    }

    /// <summary>Height on the edge (u = edgeU) where the groove with coordinate g crosses it.</summary>
    private float EdgeHeightFor(float g, float edgeU)
    {
        float gu = g / _image!.Width - _vpU;
        if (MathF.Abs(gu) < 1e-5f) gu = 1e-5f;
        return _vpV + (RefV - _vpV) * (edgeU - _vpU) / gu;
    }

    /// <summary>
    /// Fills the area left and right of the cover. Every point lies on one groove = one line through the
    /// vanishing point; it takes the colour of that same groove where it crosses the cover's edge, so the
    /// lines continue exactly (same direction, spacing and look). Grooves that would cross the edge outside
    /// its usable band are moved by a whole number of groove periods into the band.
    /// </summary>
    private void ExtendSides()
    {
        for (int gy = 0; gy < _gh; gy++)
        {
            float v = _crop.Y + (gy + 0.5f) / _gh * _crop.Height;
            for (int gx = 0; gx < _gw; gx++)
            {
                float u = _crop.X + (gx + 0.5f) / _gw * _crop.Width;
                if (u >= 0 && u <= 1) continue;

                bool left = u < 0;
                float eu = left ? EdgeU : 1 - EdgeU;
                float bandLo = left ? LeftBandLo : RightBandLo, bandHi = left ? LeftBandHi : RightBandHi;
                float period = left ? _leftPeriodG : _rightPeriodG;

                float g0 = GrooveCoord(u, v), g = g0;
                float gA = GrooveCoord(eu, bandLo), gB = GrooveCoord(eu, bandHi);
                float gMin = MathF.Min(gA, gB), gMax = MathF.Max(gA, gB);
                float span = period * MathF.Max(1, MathF.Floor((gMax - gMin) / period));
                if (g < gMin) g += span * MathF.Ceiling((gMin - g) / span);
                else if (g > gMax) g -= span * MathF.Ceiling((g - gMax) / span);
                int banded = Nearest(eu, EdgeHeightFor(g, eu));

                // Right next to the cover, show the groove exactly as it leaves the edge, fading to the
                // band's one further out (no hard seam where the edge is dark or wavy).
                float vDirect = EdgeHeightFor(g0, eu);
                float dist = left ? -u : u - 1;
                float mix = Smooth(dist / JoinWidth);
                _grid[gy * _gw + gx] = g == g0 || mix >= 1 || vDirect < 0 || vDirect > 1
                    ? banded
                    : LerpColor(Nearest(eu, vDirect), banded, mix);
            }
        }
        // Upstream (top of the screen, cover and sides alike): every streamline has the same look,
        // the clean grooves of the cover's left edge. Only the red line is kept as it is.
        var repaint = new List<(int i, int c)>();
        for (int gy = 0; gy < _gh; gy++)
        {
            float v = _crop.Y + (gy + 0.5f) / _gh * _crop.Height;
            for (int gx = 0; gx < _gw; gx++)
            {
                float u = _crop.X + (gx + 0.5f) / _gw * _crop.Width;
                float m = UpstreamMask(u, v);
                if (m <= 0) continue;
                repaint.Add((gy * _gw + gx, LerpColor(_grid[gy * _gw + gx], BandColor(u, v, true), m)));
            }
        }
        foreach (var (i, c) in repaint) _grid[i] = c;
    }

    /// <summary>1 upstream of the sphere (away from the red line), fading out towards the sphere's level.</summary>
    private static float UpstreamMask(float u, float v) =>
        Smooth((FlowField.WakeDistance(u, v) - 0.09f - 0.07f * Smooth((v - 0.7f) / 0.3f)) / 0.07f) * Smooth((FlowField.RedLineDistance(u, v) - 0.016f) / 0.012f);

    /// <summary>Colour of the groove through (u, v), taken from the usable band of one cover edge.</summary>
    private int BandColor(float u, float v, bool left)
    {
        float eu = left ? EdgeU : 1 - EdgeU;
        float bandLo = left ? LeftBandLo : RightBandLo, bandHi = left ? LeftBandHi : RightBandHi;
        float period = left ? _leftPeriodG : _rightPeriodG;
        float g = GrooveCoord(u, v);
        float gA = GrooveCoord(eu, bandLo), gB = GrooveCoord(eu, bandHi);
        float gMin = MathF.Min(gA, gB), gMax = MathF.Max(gA, gB);
        float span = period * MathF.Max(1, MathF.Floor((gMax - gMin) / period));
        if (g < gMin) g += span * MathF.Ceiling((gMin - g) / span);
        else if (g > gMax) g -= span * MathF.Ceiling((g - gMax) / span);
        return Nearest(eu, EdgeHeightFor(g, eu));
    }

    public string GrooveInfo =>
        $"vp=({_vpU:F2},{_vpV:F2}) from {_vpUsed} patches, edgePeriodG L={_leftPeriodG:F2} R={_rightPeriodG:F2}\nleftSlope=" +
        string.Join(",", _leftSlope.Where((_, i) => i % 8 == 0).Select(s => s.ToString("F2"))) +
        "\nrightSlope=" + string.Join(",", _rightSlope.Where((_, i) => i % 8 == 0).Select(s => s.ToString("F2")));

    private int Nearest(float u, float v)
    {
        int x = Math.Clamp((int)((Math.Clamp(u, 0, 1) - _crop.X) / _crop.Width * _gw), 0, _gw - 1);
        int y = Math.Clamp((int)((Math.Clamp(v, 0, 1) - _crop.Y) / _crop.Height * _gh), 0, _gh - 1);
        return _grid[y * _gw + x];
    }

    private static int LerpColor(int a, int b, float f)
    {
        int Ch(int s) => (int)(((a >> s) & 0xFF) * (1 - f) + ((b >> s) & 0xFF) * f);
        return (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }

    private static float Smooth(float s)
    {
        s = Math.Clamp(s, 0f, 1f);
        return s * s * (3f - 2f * s);
    }

    /// <summary>Bilinear colour at image coordinates (u, v); clamped to the visible area.</summary>
    public int Sample(float u, float v)
    {
        float x = Math.Clamp((u - _crop.X) / _crop.Width * _gw - 0.5f, 0, _gw - 1.001f);
        float y = Math.Clamp((v - _crop.Y) / _crop.Height * _gh - 0.5f, 0, _gh - 1.001f);
        int x0 = (int)x, y0 = (int)y;
        float fx = x - x0, fy = y - y0;
        int i = y0 * _gw + x0;
        int c00 = _grid[i], c10 = _grid[i + 1], c01 = _grid[i + _gw], c11 = _grid[i + _gw + 1];

        int Ch(int s)
        {
            float top = ((c00 >> s) & 0xFF) * (1 - fx) + ((c10 >> s) & 0xFF) * fx;
            float bot = ((c01 >> s) & 0xFF) * (1 - fx) + ((c11 >> s) & 0xFF) * fx;
            return (int)(top * (1 - fy) + bot * fy);
        }
        return (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }

    /// <summary>Shown when no cover is found: violet/orange diagonal bands as a hint of the expected look.</summary>
    private void FillPlaceholder()
    {
        for (int y = 0; y < _gh; y++)
            for (int x = 0; x < _gw; x++)
                _grid[y * _gw + x] = ((x + y) / 10) % 2 == 1 ? 0x6A2E0C : 0x2A1450;
    }
}
