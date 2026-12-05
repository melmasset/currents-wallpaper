using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CurrentsWallpaper;

/// <summary>
/// Renders an image as animated, full-colour ASCII art.
/// Each cell takes the exact colour of the source pixel under it; glyphs are blitted from
/// pre-rendered masks into one pixel buffer, so the frame loop does not allocate.
/// </summary>
internal sealed class AsciiRenderer : IDisposable
{
    private readonly string Ramp;       // glyphs from lightest to densest ink coverage
    private readonly float BackgroundDim, GlyphBoost, _flowSpeed;

    private readonly Font _font;
    private readonly Size _cell;
    private readonly byte[][] _glyphs; // per Ramp char: cellW*cellH alpha mask

    private readonly CoverImage _source;

    private int _cols, _rows;
    private Bitmap? _frame;
    private int[] _pixels = [];
    private int[] _cellColor = [];
    private byte[] _cellGlyph = [];
    private int[] _packed = [];

    public AsciiRenderer(CoverImage source, Settings settings)
    {
        _source = source;
        Ramp = settings.Ramp.Length >= 2 ? settings.Ramp[..Math.Min(256, settings.Ramp.Length)] : " #";
        BackgroundDim = settings.BackgroundDim;
        GlyphBoost = settings.GlyphBoost;
        _flowSpeed = settings.FlowSpeed;
        _font = new Font(settings.FontName, settings.FontSize);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        Size ten = TextRenderer.MeasureText("MMMMMMMMMM", _font, Size.Empty, flags);
        _cell = new Size(Math.Max(1, ten.Width / 10), ten.Height);
        _glyphs = BuildGlyphMasks(flags);
    }

    public void Render(Graphics g, Size size, float t)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        EnsureBuffers(size);
        ComputeCells(t);
        Blit(size);
        CopyToFrame(size);
        g.DrawImageUnscaled(_frame!, 0, 0);
    }

    public Size CellSize => _cell;
    public int Cols => _cols;
    public int Rows => _rows;
    public float Dim => BackgroundDim;
    public float Boost => GlyphBoost;
    /// <summary>Glyph masks (cellW×cellH bytes each), in ramp order.</summary>
    public IReadOnlyList<byte[]> GlyphMasks => _glyphs;

    /// <summary>
    /// Computes one frame's cells only (the GPU draws the glyphs): per cell, 0xGGRRGGBB = glyph index in
    /// the top byte, colour below. Row-major, <see cref="Cols"/> per row. The buffer is reused.
    /// </summary>
    public int[] ComputeCellData(Size size, float t)
    {
        EnsureGrid(size);
        ComputeCells(t);
        for (int i = 0; i < _packed.Length; i++) _packed[i] = _cellGlyph[i] << 24 | _cellColor[i];
        return _packed;
    }

    private void EnsureGrid(Size size)
    {
        int cols = (size.Width + _cell.Width - 1) / _cell.Width, rows = (size.Height + _cell.Height - 1) / _cell.Height;
        if (cols == _cols && rows == _rows && _packed.Length == cols * rows) return;
        _cols = cols; _rows = rows;
        _cellColor = new int[_cols * _rows];
        _cellGlyph = new byte[_cols * _rows];
        _packed = new int[_cols * _rows];
        _source.Resample(_cols, _rows, (float)_cell.Width / _cell.Height);
    }

    private byte[][] BuildGlyphMasks(TextFormatFlags flags)
    {
        var masks = new byte[Ramp.Length][];
        using var bmp = new Bitmap(_cell.Width, _cell.Height, PixelFormat.Format32bppRgb);
        for (int i = 0; i < Ramp.Length; i++)
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                TextRenderer.DrawText(g, Ramp[i].ToString(), _font, Point.Empty, Color.White, Color.Black, flags);
            }
            var mask = new byte[_cell.Width * _cell.Height];
            for (int y = 0; y < _cell.Height; y++)
                for (int x = 0; x < _cell.Width; x++)
                    mask[y * _cell.Width + x] = bmp.GetPixel(x, y).G;
            masks[i] = mask;
        }
        return masks;
    }

    private void EnsureBuffers(Size size)
    {
        if (_frame != null && _frame.Width == size.Width && _frame.Height == size.Height) return;
        _frame?.Dispose();
        _frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        _pixels = new int[size.Width * size.Height];
        _cols = (size.Width + _cell.Width - 1) / _cell.Width;
        _rows = (size.Height + _cell.Height - 1) / _cell.Height;
        _cellColor = new int[_cols * _rows];
        _cellGlyph = new byte[_cols * _rows];
        _source.Resample(_cols, _rows, (float)_cell.Width / _cell.Height);
    }

    /// <summary>Duration of one flow-map cycle, in seconds.</summary>
    private const float FlowCycle = 3f;
    /// <summary>Distance (uv) the texture travels during one cycle at free-stream speed.</summary>
    private const float FlowDistance = 0.03f;
    /// <summary>Debug: false renders the still image (no advection).</summary>
    public static bool FlowEnabled { get; set; } = true;

    /// <summary>
    /// Flow-map advection: the image is sampled twice, displaced backwards along the velocity by two
    /// phases half a cycle apart, and cross-faded. The texture streams continuously without ever
    /// stretching; the sphere (zero velocity) stays still.
    /// </summary>
    private void ComputeCells(float t)
    {
        RectangleF crop = _source.Crop;
        t *= _flowSpeed;
        float p0 = Frac(t / FlowCycle), p1 = Frac(t / FlowCycle + 0.5f);
        float w0 = 1f - MathF.Abs(2f * p0 - 1f), w1 = 1f - w0;
        float dist = FlowEnabled ? FlowDistance : 0f;
        float d0 = p0 * dist, d1 = p1 * dist;

        for (int r = 0; r < _rows; r++)
        {
            float v = crop.Y + (r + 0.5f) / _rows * crop.Height;
            for (int c = 0; c < _cols; c++)
            {
                float u = crop.X + (c + 0.5f) / _cols * crop.Width;
                var (vx, vy) = FlowField.Velocity(u, v, t);
                int a, b;
                if (FlowField.InsideSphere(u, v))
                    a = b = _source.Sample(u, v);
                else
                {
                    float u0 = u - vx * d0, v0 = v - vy * d0, u1 = u - vx * d1, v1 = v - vy * d1;
                    FlowField.PushOutOfSphere(ref u0, ref v0);
                    FlowField.PushOutOfSphere(ref u1, ref v1);
                    a = _source.Sample(u0, v0);
                    b = _source.Sample(u1, v1);
                }
                int rr = (int)(((a >> 16) & 0xFF) * w0 + ((b >> 16) & 0xFF) * w1);
                int gg = (int)(((a >> 8) & 0xFF) * w0 + ((b >> 8) & 0xFF) * w1);
                int bb = (int)((a & 0xFF) * w0 + (b & 0xFF) * w1);

                float lum = (0.299f * rr + 0.587f * gg + 0.114f * bb) / 255f;
                int i = r * _cols + c;
                _cellColor[i] = (rr << 16) | (gg << 8) | bb;
                _cellGlyph[i] = (byte)(lum * (Ramp.Length - 1) + 0.5f);
            }
        }
    }

    private static float Frac(float x) => x - MathF.Floor(x);

    private void Blit(Size size)
    {
        int w = size.Width, cw = _cell.Width, ch = _cell.Height;
        for (int r = 0; r < _rows; r++)
        {
            int y0 = r * ch, yMax = Math.Min(ch, size.Height - y0);
            for (int c = 0; c < _cols; c++)
            {
                int i = r * _cols + c;
                int color = _cellColor[i];
                int sr = (color >> 16) & 0xFF, sg = (color >> 8) & 0xFF, sb = color & 0xFF;
                int br = (int)(sr * BackgroundDim), bgc = (int)(sg * BackgroundDim), bb = (int)(sb * BackgroundDim);
                int fr = Math.Min(255, (int)(sr * GlyphBoost)), fg = Math.Min(255, (int)(sg * GlyphBoost)), fb = Math.Min(255, (int)(sb * GlyphBoost));
                byte[] mask = _glyphs[_cellGlyph[i]];
                int x0 = c * cw, xMax = Math.Min(cw, w - x0);

                for (int y = 0; y < yMax; y++)
                {
                    int row = (y0 + y) * w + x0, m = y * cw;
                    for (int x = 0; x < xMax; x++)
                    {
                        int a = mask[m + x];
                        _pixels[row + x] =
                            ((br + ((fr - br) * a >> 8)) << 16) |
                            ((bgc + ((fg - bgc) * a >> 8)) << 8) |
                            (bb + ((fb - bb) * a >> 8));
                    }
                }
            }
        }
    }

    private void CopyToFrame(Size size)
    {
        int w = size.Width;
        BitmapData data = _frame!.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            if (data.Stride == w * 4) Marshal.Copy(_pixels, 0, data.Scan0, _pixels.Length);
            else
                for (int y = 0; y < size.Height; y++)
                    Marshal.Copy(_pixels, y * w, data.Scan0 + y * data.Stride, w);
        }
        finally { _frame.UnlockBits(data); }
    }

    public void Dispose()
    {
        _frame?.Dispose();
        _font.Dispose();
    }
}
