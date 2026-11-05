using Cuetra.Core.Icons;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// What to draw for an icon id: a Segoe glyph for the built-in names, or the shapes of an imported
/// icon. The app draws either in the current text color.
/// </summary>
public sealed record IconImage(string Id, string? Glyph, CustomIcon? Custom)
{
    public static IconImage Resolve(string? id, IconLibrary? library)
    {
        if (id is not null && id.StartsWith(IconLibrary.Prefix, StringComparison.OrdinalIgnoreCase) && library?.Get(id) is { } custom)
            return new IconImage(custom.Id, null, custom);
        var name = RecipeIcons.IsKnown(id) ? id! : "bolt";
        return new IconImage(name, Glyphs.ForIcon(name), null);
    }
}
