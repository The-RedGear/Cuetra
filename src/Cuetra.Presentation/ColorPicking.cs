using System.Globalization;

namespace Cuetra.Presentation;

/// <summary>One color to pick in a color setting. An empty Hex is your accent color.</summary>
public sealed class ColorSwatch(string name, string hex, Action<string> pick) : ObservableObject
{
    bool _selected;
    public string Name { get; } = name;
    public string Hex { get; } = hex;
    public bool IsAccent => Hex.Length == 0;
    public bool IsSelected { get => _selected; internal set => Set(ref _selected, value); }
    public RelayCommand Pick { get; } = new(() => pick(hex));
}

/// <summary>
/// A color setting: your accent color, the named colors, and a custom color made with hue, strength
/// and brightness sliders or typed as #RRGGBB. Keeps the value as #RRGGBB, or empty for the accent color.
/// </summary>
public sealed class ColorPicker : ObservableObject
{
    readonly Func<string> _get;
    readonly Action<string> _set;
    double _hue, _saturation = 75, _brightness = 100;
    bool _customOpen, _sliding;

    public ColorPicker(Func<string> get, Action<string> set)
    {
        _get = get;
        _set = set;
        Swatches = new[] { new ColorSwatch("Accent color", "", Choose) }
            .Concat(NamedColor.Presets.Select(c => new ColorSwatch(c.Name, c.Hex, Choose))).ToList();
        ToggleCustom = new RelayCommand(() => CustomOpen = !CustomOpen);
        Refresh();
    }

    public IReadOnlyList<ColorSwatch> Swatches { get; }
    public RelayCommand ToggleCustom { get; }

    /// <summary>The value as typed: #RRGGBB, or empty for the accent color.</summary>
    public string Hex => _get().Trim();
    public bool IsAccent => Hex.Length == 0;
    /// <summary>Not one of the swatches: a color of your own.</summary>
    public bool IsCustom => !IsAccent && !Swatches.Any(s => s.IsSelected);
    public string Summary => IsAccent ? "Accent color" : Swatches.FirstOrDefault(s => s.IsSelected)?.Name ?? Hex.ToUpperInvariant();
    /// <summary>What the custom box shows: the color, or the sliders' color while the accent is picked.</summary>
    public string PreviewHex => TryParse(Hex, out _, out _, out _) ? Hex.ToUpperInvariant() : FromHsv(_hue, _saturation, _brightness);

    public bool CustomOpen { get => _customOpen; set => Set(ref _customOpen, value); }

    public double Hue { get => _hue; set => Slide(ref _hue, Math.Clamp(value, 0, 360)); }
    public double Saturation { get => _saturation; set => Slide(ref _saturation, Math.Clamp(value, 0, 100)); }
    public double Brightness { get => _brightness; set => Slide(ref _brightness, Math.Clamp(value, 0, 100)); }

    /// <summary>The hue slider's color at full strength, for the strength slider's track.</summary>
    public string HueHex => FromHsv(_hue, 100, 100);

    /// <summary>The box beside the sliders: #RRGGBB. Anything else waits until it is a color.</summary>
    public string Typed
    {
        get => Hex;
        set
        {
            var t = (value ?? "").Trim();
            if (t.Length > 0 && !t.StartsWith('#')) t = "#" + t;
            if (t.Length == 0 || TryParse(t, out _, out _, out _)) _set(t.ToUpperInvariant());
        }
    }

    void Choose(string hex) => _set(hex);

    void Slide(ref double field, double value)
    {
        if (Math.Abs(field - value) < 0.001) return;
        field = value;
        _sliding = true;
        try { _set(FromHsv(_hue, _saturation, _brightness)); }
        finally { _sliding = false; }
        Raise(nameof(HueHex));
    }

    /// <summary>Called when the value changed, from here or elsewhere.</summary>
    internal void Refresh()
    {
        var hex = Hex;
        foreach (var s in Swatches) s.IsSelected = string.Equals(s.Hex, hex, StringComparison.OrdinalIgnoreCase);
        if (!_sliding && TryParse(hex, out var r, out var g, out var b))
        {
            (_hue, _saturation, _brightness) = ToHsv(r, g, b);
            foreach (var n in new[] { nameof(Hue), nameof(Saturation), nameof(Brightness), nameof(HueHex) }) Raise(n);
        }
        foreach (var n in new[] { nameof(Hex), nameof(IsAccent), nameof(IsCustom), nameof(Summary), nameof(PreviewHex), nameof(Typed) }) Raise(n);
    }

    public static bool TryParse(string? hex, out int r, out int g, out int b)
    {
        r = g = b = 0;
        var t = (hex ?? "").Trim();
        if (t.Length != 7 || t[0] != '#') return false;
        return int.TryParse(t.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
            && int.TryParse(t.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
            && int.TryParse(t.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
    }

    /// <summary>Hue 0 to 360, strength and brightness 0 to 100, as #RRGGBB.</summary>
    public static string FromHsv(double h, double s, double v)
    {
        s /= 100; v /= 100;
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (h % 360) switch
        {
            < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
            < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x),
        };
        int To(double n) => (int)Math.Round((n + m) * 255);
        return $"#{To(r):X2}{To(g):X2}{To(b):X2}";
    }

    public static (double H, double S, double V) ToHsv(int r, int g, int b)
    {
        double rf = r / 255d, gf = g / 255d, bf = b / 255d;
        var max = Math.Max(rf, Math.Max(gf, bf));
        var min = Math.Min(rf, Math.Min(gf, bf));
        var d = max - min;
        var h = d == 0 ? 0 : max == rf ? 60 * ((gf - bf) / d % 6) : max == gf ? 60 * ((bf - rf) / d + 2) : 60 * ((rf - gf) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max * 100, max * 100);
    }
}
