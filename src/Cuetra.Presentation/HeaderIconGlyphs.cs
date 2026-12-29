using Cuetra.Core.Chat;

namespace Cuetra.Presentation;

/// <summary>An icon a header line can have, with the glyph the Chat window draws for it.</summary>
public sealed record HeaderIconChoice(string Name, string Glyph)
{
    public bool IsNone => Glyph.Length == 0;
    public string Label => IsNone ? "No icon" : Name;
}

/// <summary>The glyphs for <see cref="HeaderIcons"/>. Core only knows the names.</summary>
public static class HeaderIconGlyphs
{
    static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bell"] = "\uEA8F", ["star"] = "\uE734", ["heart"] = "\uEB51", ["alert"] = "\uE7BA", ["info"] = "\uE946",
        ["clock"] = "\uE823", ["megaphone"] = "\uE789", ["flag"] = "\uE7C1", ["check"] = "\uE73E", ["pin"] = "\uE718",
        ["bolt"] = "\uE945", ["chat"] = "\uE8F2", ["person"] = "\uE77B", ["music"] = "\uE8D6", ["game"] = "\uE7FC",
        ["camera"] = "\uE714", ["mic"] = "\uE720", ["calendar"] = "\uE787", ["smile"] = "\uE76E", ["live"] = "\uE93E",
        ["lightbulb"] = "\uEA80",
    };

    /// <summary>The glyph for an icon name, or empty for none or an unknown name.</summary>
    public static string Of(string? name) => name is { Length: > 0 } n && Map.TryGetValue(n, out var g) ? g : "";

    /// <summary>Every icon, "none" first.</summary>
    public static IReadOnlyList<HeaderIconChoice> Choices { get; } = HeaderIcons.All.Select(n => new HeaderIconChoice(n, Of(n))).ToList();
}
