using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using Cuetra.Core.PngTuber;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Draws PNG Tuber filters on the stage around its content, in order: each filter (or run of color
/// filters) gets its own layer, because WPF gives an element one effect. Blur, glow, outline and
/// shadow use WPF's own effects, see-through is opacity, and the color filters share one small shader.
/// </summary>
public sealed class PngFilterHost : Decorator
{
    public static readonly DependencyProperty FiltersProperty = DependencyProperty.Register(
        nameof(Filters), typeof(IReadOnlyList<PngFilter>), typeof(PngFilterHost), new PropertyMetadata(null, (d, _) => ((PngFilterHost)d).Build()));

    public IReadOnlyList<PngFilter>? Filters
    {
        get => (IReadOnlyList<PngFilter>?)GetValue(FiltersProperty);
        set => SetValue(FiltersProperty, value);
    }

    UIElement? _inner;
    readonly List<Border> _layers = new();
    string _shape = "";

    public PngFilterHost() => Loaded += (_, _) => Build();

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        Build();
    }

    /// <summary>One layer: what it is (so the layers are only remade when that changes) and how to set it.</summary>
    readonly record struct Layer(string Kind, Action<Border> Set);

    void Build()
    {
        _inner ??= Child;
        if (_inner is null) return;
        var layers = Layers(Filters ?? []);
        var shape = string.Join("|", layers.Select(l => l.Kind));
        if (shape != _shape)
        {
            foreach (var l in _layers) l.Child = null;
            Child = null;
            _layers.Clear();
            var at = _inner;
            // The first filter is the innermost layer, so it applies first, like CSS.
            foreach (var _ in layers)
            {
                var b = new Border { Child = at, IsHitTestVisible = false };
                _layers.Add(b);
                at = b;
            }
            Child = at;
            _shape = shape;
        }
        for (var i = 0; i < layers.Count; i++) layers[i].Set(_layers[i]);
    }

    List<Layer> Layers(IReadOnlyList<PngFilter> filters)
    {
        var list = new List<Layer>();
        static Color Of(string c, out double alpha)
        {
            var (r, g, b, a) = PngFilters.Rgba(c);
            alpha = a;
            return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
        }
        static void Shadow(Border b, double depth, double direction, double blur, string color)
        {
            var c = Of(color, out var alpha);
            if (b.Effect is not DropShadowEffect e) b.Effect = e = new DropShadowEffect();
            (e.ShadowDepth, e.Direction, e.BlurRadius, e.Color, e.Opacity, e.RenderingBias) = (depth, direction, blur, c, alpha, RenderingBias.Quality);
            b.Opacity = 1;
        }
        for (var i = 0; i < filters.Count; i++)
        {
            var f = filters[i];
            var kind = PngFilters.Kind(f.Kind);
            if (kind is null) continue;
            if (kind.IsColor)
            {
                var run = new List<PngFilter> { f };
                while (i + 1 < filters.Count && PngFilters.Kind(filters[i + 1].Kind)?.IsColor == true) run.Add(filters[++i]);
                if (PngColorShader.Make() is not { } shaderFor) { TellPage(PngColorShader.Problem ?? "no shader"); continue; }
                var m = PngFilters.ColorMatrix(run);
                list.Add(new Layer("color", b =>
                {
                    if (b.Effect is not PngColorShader s) b.Effect = s = shaderFor();
                    s.Set(m);
                    b.Opacity = 1;
                }));
                continue;
            }
            var a = f.Amount;
            // CSS blur and drop-shadow take a spread; WPF's radius covers about two and a half of them.
            const double Spread = 2.5;
            switch (kind.Id)
            {
                case "blur":
                    list.Add(new Layer("blur", b =>
                    {
                        if (b.Effect is not BlurEffect e) b.Effect = e = new BlurEffect { KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
                        e.Radius = a * Spread;
                        b.Opacity = 1;
                    }));
                    break;
                case "glow": list.Add(new Layer("glow", b => Shadow(b, 0, 0, a * Spread, f.Color))); break;
                case "outline":
                    foreach (var dir in new[] { 0.0, 180, 270, 90 }) list.Add(new Layer("outline", b => Shadow(b, a, dir, 0, f.Color)));
                    break;
                case "shadow": list.Add(new Layer("shadow", b => Shadow(b, a * Math.Sqrt(2), 315, f.Softness * Spread, f.Color))); break;
                case "seethrough": list.Add(new Layer("seethrough", b => { b.Effect = null; b.Opacity = 1 - a / 100; })); break;
            }
        }
        return list;
    }

    void TellPage(string why)
    {
        for (DependencyObject? d = this; d is not null; d = UiTree.Parent(d))
            if (d is FrameworkElement { DataContext: PngTuberPage page }) { page.StageColorsFailed(why); return; }
    }
}

/// <summary>
/// The color filters as one pixel shader: a color matrix on straight colors, the same sums as CSS. The
/// shader ships as HLSL source below and is compiled once with Windows' own d3dcompiler_47.dll, so
/// there is no package and no generated file.
/// </summary>
public sealed class PngColorShader : ShaderEffect
{
    const string Source = """
        sampler2D input : register(s0);
        float4 row0 : register(c0);
        float4 row1 : register(c1);
        float4 row2 : register(c2);
        float4 offs : register(c3);
        float4 main(float2 uv : TEXCOORD) : COLOR
        {
            float4 c = tex2D(input, uv);
            float3 s = c.rgb / max(c.a, 0.0001);
            float3 o = saturate(float3(dot(row0.xyz, s), dot(row1.xyz, s), dot(row2.xyz, s)) + offs.xyz);
            return float4(o * c.a, c.a);
        }
        """;

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(PngColorShader), 0);
    public static readonly DependencyProperty Row0Property = Constant("Row0", 0, new Point4D(1, 0, 0, 0));
    public static readonly DependencyProperty Row1Property = Constant("Row1", 1, new Point4D(0, 1, 0, 0));
    public static readonly DependencyProperty Row2Property = Constant("Row2", 2, new Point4D(0, 0, 1, 0));
    public static readonly DependencyProperty OffsetProperty = Constant("Offset", 3, new Point4D(0, 0, 0, 0));

    static DependencyProperty Constant(string name, int register, Point4D start) =>
        DependencyProperty.Register(name, typeof(Point4D), typeof(PngColorShader), new UIPropertyMetadata(start, PixelShaderConstantCallback(register)));

    static PixelShader? _shader;
    static bool _tried;

    /// <summary>Why the shader could not be made, or null.</summary>
    public static string? Problem { get; private set; }

    PngColorShader(PixelShader shader)
    {
        PixelShader = shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(Row0Property);
        UpdateShaderValue(Row1Property);
        UpdateShaderValue(Row2Property);
        UpdateShaderValue(OffsetProperty);
    }

    /// <summary>A maker for new shader effects, or null when the shader can not be compiled on this PC (see <see cref="Problem"/>).</summary>
    public static Func<PngColorShader>? Make()
    {
        if (!_tried)
        {
            _tried = true;
            try
            {
                var ps = new PixelShader();
                ps.SetStreamSource(new MemoryStream(Compile(Source)));
                ps.Freeze();
                _shader = ps;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or COMException or ArgumentException or IOException)
            {
                Problem = e.Message;
            }
        }
        return _shader is { } s ? () => new PngColorShader(s) : null;
    }

    /// <summary>Three rows of four from <see cref="PngFilters.ColorMatrix"/>.</summary>
    public void Set(double[] m)
    {
        Row0 = new Point4D(m[0], m[1], m[2], 0);
        Row1 = new Point4D(m[4], m[5], m[6], 0);
        Row2 = new Point4D(m[8], m[9], m[10], 0);
        Offset = new Point4D(m[3], m[7], m[11], 0);
    }

    Point4D Row0 { set => SetValue(Row0Property, value); }
    Point4D Row1 { set => SetValue(Row1Property, value); }
    Point4D Row2 { set => SetValue(Row2Property, value); }
    Point4D Offset { set => SetValue(OffsetProperty, value); }

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3DBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] UIntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern int D3DCompile(string src, UIntPtr size, string? name, IntPtr defines, IntPtr include, string entry, string target, uint flags1, uint flags2,
        out ID3DBlob? code, out ID3DBlob? errors);

    static byte[] Compile(string source)
    {
        var hr = D3DCompile(source, (UIntPtr)source.Length, "PngColorShader", IntPtr.Zero, IntPtr.Zero, "main", "ps_2_0", 0, 0, out var code, out var errors);
        try
        {
            if (hr < 0 || code is null)
            {
                var why = errors is null ? $"error 0x{hr:X8}" : Marshal.PtrToStringAnsi(errors.GetBufferPointer(), (int)errors.GetBufferSize()).Trim('\0', ' ', '\r', '\n');
                throw new InvalidOperationException("the color shader would not compile: " + why);
            }
            var bytes = new byte[(int)code.GetBufferSize()];
            Marshal.Copy(code.GetBufferPointer(), bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            if (code is not null) Marshal.ReleaseComObject(code);
            if (errors is not null) Marshal.ReleaseComObject(errors);
        }
    }
}
