using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;

namespace CurrentsWallpaper;

/// <summary>
/// Shows the ASCII frames in a window through DirectComposition (a composition swap chain bound to the HWND).
/// On Windows 11 24H2+ the raised desktop composites DirectComposition content of its children, but not
/// GDI or redirected content (that is how Lively's WebView2 player gets displayed).
/// The CPU only uploads one texel per cell (colour + glyph index); a pixel shader expands the glyphs.
/// </summary>
internal sealed class DCompPresenter : IDisposable
{
    private const string Shader = """
        Texture2D<float4> cells : register(t0);   // rgb = cell colour, a = glyph index / 255
        Texture2D<float>  atlas : register(t1);   // glyph masks side by side, one cell wide each
        cbuffer Params : register(b0) { float2 cell; float dim; float boost; };

        float4 VS(uint id : SV_VertexID) : SV_Position
        {
            float2 uv = float2((id << 1) & 2, id & 2);
            return float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
        }

        float4 PS(float4 pos : SV_Position) : SV_Target
        {
            uint2 p = uint2(pos.xy);
            uint2 c = p / uint2(cell);
            float4 cc = cells.Load(int3(c, 0));
            uint g = (uint)round(cc.a * 255);
            uint2 local = p - c * uint2(cell);
            float m = atlas.Load(int3(g * (uint)cell.x + local.x, local.y, 0));
            float3 bg = cc.rgb * dim, fg = min(cc.rgb * boost, 1);
            return float4(lerp(bg, fg, m), 1);
        }
        """;

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGISwapChain1 _swapChain;
    private readonly IDCompositionDevice _dcomp;
    private readonly IDCompositionTarget _target;
    private readonly IDCompositionVisual _visual;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11Buffer _params;
    private readonly ID3D11Texture2D _atlas, _cells;
    private readonly ID3D11ShaderResourceView _atlasView, _cellsView;
    private readonly ID3D11RenderTargetView _rtv; // flip model: buffer 0 always is the current back buffer
    private readonly int _width, _height, _cols, _rows;

    public DCompPresenter(IntPtr hwnd, int width, int height, AsciiRenderer renderer)
    {
        _width = width; _height = height;
        _cols = renderer.Cols; _rows = renderer.Rows;
        Size cell = renderer.CellSize;

        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0, FeatureLevel.Level_10_0], out _device!, out _context!).CheckError();

        using IDXGIDevice dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using IDXGIFactory2 factory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);
        _swapChain = factory.CreateSwapChainForComposition(_device, new SwapChainDescription1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new SampleDescription(1, 0),
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
            Scaling = Scaling.Stretch,
        });

        _dcomp = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
        _dcomp.CreateTargetForHwnd(hwnd, true, out _target!).CheckError();
        _visual = _dcomp.CreateVisual();
        _visual.SetContent(_swapChain);
        _target.SetRoot(_visual);
        _dcomp.Commit();

        using (var back = _swapChain.GetBuffer<ID3D11Texture2D>(0)) _rtv = _device.CreateRenderTargetView(back);

        ReadOnlyMemory<byte> vsCode = Compiler.Compile(Shader, "VS", "ascii.hlsl", "vs_4_0");
        ReadOnlyMemory<byte> psCode = Compiler.Compile(Shader, "PS", "ascii.hlsl", "ps_4_0");
        _vs = _device.CreateVertexShader(vsCode.Span);
        _ps = _device.CreatePixelShader(psCode.Span);

        // Glyph atlas: all masks side by side.
        var masks = renderer.GlyphMasks;
        int aw = cell.Width * masks.Count;
        var atlasBytes = new byte[aw * cell.Height];
        for (int g = 0; g < masks.Count; g++)
            for (int y = 0; y < cell.Height; y++)
                Array.Copy(masks[g], y * cell.Width, atlasBytes, y * aw + g * cell.Width, cell.Width);
        _atlas = CreateTexture(aw, cell.Height, Format.R8_UNorm, ResourceUsage.Immutable, atlasBytes, aw);
        _atlasView = _device.CreateShaderResourceView(_atlas);

        _cells = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_cols, Height = (uint)_rows, MipLevels = 1, ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Dynamic, BindFlags = BindFlags.ShaderResource, CPUAccessFlags = CpuAccessFlags.Write,
        });
        _cellsView = _device.CreateShaderResourceView(_cells);

        float[] p = [cell.Width, cell.Height, renderer.Dim, renderer.Boost];
        _params = _device.CreateBuffer(p, BindFlags.ConstantBuffer);
    }

    private ID3D11Texture2D CreateTexture(int w, int h, Format format, ResourceUsage usage, byte[] data, int pitch)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            return _device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = format,
                SampleDescription = new SampleDescription(1, 0), Usage = usage, BindFlags = BindFlags.ShaderResource,
            }, new SubresourceData(handle.AddrOfPinnedObject(), (uint)pitch));
        }
        finally { handle.Free(); }
    }

    /// <summary>Uploads one frame's cells (see <see cref="AsciiRenderer.ComputeCellData"/>) and presents it.</summary>
    public unsafe void Present(int[] cells)
    {
        MappedSubresource map = _context.Map(_cells, 0, MapMode.WriteDiscard);
        try
        {
            fixed (int* src = cells)
            {
                int rowBytes = _cols * 4;
                for (int y = 0; y < _rows; y++)
                    Buffer.MemoryCopy(src + y * _cols, (byte*)map.DataPointer + y * map.RowPitch, rowBytes, rowBytes);
            }
        }
        finally { _context.Unmap(_cells, 0); }

        _context.OMSetRenderTargets(_rtv);
        _context.RSSetViewport(0, 0, _width, _height);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vs);
        _context.PSSetShader(_ps);
        _context.PSSetShaderResources(0, [_cellsView, _atlasView]);
        _context.PSSetConstantBuffer(0, _params);
        _context.Draw(3, 0);
        _swapChain.Present(1, PresentFlags.None);
    }

    public void Dispose()
    {
        _rtv.Dispose();
        _cellsView.Dispose(); _cells.Dispose();
        _atlasView.Dispose(); _atlas.Dispose();
        _params.Dispose(); _ps.Dispose(); _vs.Dispose();
        _visual.Dispose(); _target.Dispose(); _dcomp.Dispose();
        _swapChain.Dispose(); _context.Dispose(); _device.Dispose();
    }
}
