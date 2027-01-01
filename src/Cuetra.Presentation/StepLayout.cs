using System.ComponentModel;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// How a step's settings sit in the editor, so long steps stay short: short settings two to a row,
/// long text across the whole width, sliders one line each, switches as a row of chips, and a small
/// heading where a setting starts a part of its own (Sound, Queue). The order of the settings is kept,
/// except icon and color: they share one row at the top, with one Change button.
/// </summary>
public static class StepLayout
{
    public static IReadOnlyList<object> Rows(IReadOnlyList<ArgField> fields)
    {
        fields = SwitchesTogether(fields);
        var rows = new List<object>();
        var looks = fields.Where(f => KindOf(f) == Shape.Look).ToList();
        if (looks.Count > 0) rows.Add(new FieldLookRow(looks));
        var i = 0;
        while (i < fields.Count)
        {
            var f = fields[i];
            if (KindOf(f) == Shape.Look) { i++; continue; }
            if (f.Spec.Section is { Length: > 0 } section) rows.Add(new FieldSectionRow(section, Until(fields, i)));
            switch (KindOf(f))
            {
                case Shape.Switch:
                    var chips = new List<ArgField> { f };
                    while (i + 1 < fields.Count && KindOf(fields[i + 1]) == Shape.Switch && fields[i + 1].Spec.Section is null) chips.Add(fields[++i]);
                    rows.Add(new FieldChipRow(chips));
                    break;
                case Shape.Slider:
                    rows.Add(new FieldSliderRow(f));
                    break;
                case Shape.Editor:
                    rows.Add(new FieldEditorRow(f));
                    break;
                case Shape.Short when i + 1 < fields.Count && KindOf(fields[i + 1]) == Shape.Short && fields[i + 1].Spec.Section is null && !TakesTurns(f, fields) && !TakesTurns(fields[i + 1], fields):
                    rows.Add(new FieldPairRow(f, fields[++i]));
                    break;
                default:
                    rows.Add(new FieldPairRow(f, null));
                    break;
            }
            i++;
        }
        return rows;
    }

    /// <summary>
    /// A setting that only shows under a switch, like Pin for under Pin it, moves to just after the run of
    /// switches it sits in, so the switches stay in one card and it appears right below them.
    /// </summary>
    internal static IReadOnlyList<ArgField> SwitchesTogether(IReadOnlyList<ArgField> fields)
    {
        var result = new List<ArgField>();
        var i = 0;
        while (i < fields.Count)
        {
            if (KindOf(fields[i]) != Shape.Switch) { result.Add(fields[i++]); continue; }
            var run = new List<ArgField> { fields[i] };
            var later = new List<ArgField>();
            var j = i + 1;
            for (; j < fields.Count && fields[j].Spec.Section is null; j++)
            {
                var next = fields[j];
                if (KindOf(next) == Shape.Switch) run.Add(next);
                else if (next.Spec.ShownWhen?.Split('=')[0] is { } on && run.Any(r => r.Spec.Name == on) && KindOf(next) != Shape.Look) later.Add(next);
                else break;
            }
            result.AddRange(run);
            result.AddRange(later);
            i = j;
        }
        return result;
    }

    /// <summary>
    /// Two settings that take turns, like an OBS filter step's Source and Scene (only one shows, by
    /// Filter on): each gets the whole row, so the one that shows is not left in half of it.
    /// </summary>
    static bool TakesTurns(ArgField f, IReadOnlyList<ArgField> fields) =>
        Choice(f) is { } key && fields.Any(o => o != f && Choice(o) == key && o.Spec.ShownWhen != f.Spec.ShownWhen);

    /// <summary>The choice a setting's ShownWhen depends on ("on" for "on=scene"), or null.</summary>
    static string? Choice(ArgField f) => f.Spec.ShownWhen is { } w && w.IndexOf('=') is > 0 and var i ? w[..i] : null;

    /// <summary>The settings under a heading: from it up to the next heading.</summary>
    static IReadOnlyList<ArgField> Until(IReadOnlyList<ArgField> fields, int from)
    {
        var list = new List<ArgField> { fields[from] };
        for (var j = from + 1; j < fields.Count && fields[j].Spec.Section is null; j++) list.Add(fields[j]);
        return list;
    }

    internal enum Shape { Short, Wide, Slider, Switch, Editor, Look }

    internal static Shape KindOf(ArgField f) => f.Spec switch
    {
        { Kind: ArgKind.Bool } => Shape.Switch,
        { Kind: ArgKind.Filters or ArgKind.FolderSounds } => Shape.Editor,
        { Kind: ArgKind.Color or ArgKind.Icon } => Shape.Look,
        { Kind: ArgKind.Number, Min: not null } s when s.Max is not null || s.SliderTo is not null => Shape.Slider,
        { Kind: ArgKind.LongText } => Shape.Wide,
        { Browse: not null } => Shape.Wide,
        { Segmented: true } => Shape.Wide,
        { Kind: ArgKind.Text, Max: not null } => Shape.Wide,   // a chat message with a character count
        _ => Shape.Short,
    };
}

/// <summary>A row that hides itself when every setting in it is hidden (Pin for, while Pin it is off).</summary>
public abstract class FieldRow : ObservableObject
{
    protected FieldRow(IEnumerable<ArgField> fields)
    {
        Fields = fields.ToList();
        foreach (var f in Fields)
            f.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.IsShown)) Raise(nameof(IsShown)); };
    }

    public IReadOnlyList<ArgField> Fields { get; }
    public bool IsShown => Fields.Any(f => f.IsShown);
}

public sealed class FieldSectionRow(string title, IReadOnlyList<ArgField> under) : FieldRow(under)
{
    public string Title { get; } = title;
}

/// <summary>One setting across the width, or two short ones side by side.</summary>
public sealed class FieldPairRow(ArgField first, ArgField? second) : FieldRow(second is null ? new[] { first } : new[] { first, second })
{
    public ArgField First { get; } = first;
    public ArgField? Second { get; } = second;
    public bool IsPair => Second is not null;
}

/// <summary>Name, slider and number on one line.</summary>
public sealed class FieldSliderRow(ArgField field) : FieldRow(new[] { field })
{
    public ArgField Field { get; } = field;
}

/// <summary>Switches side by side as small chips.</summary>
public sealed class FieldChipRow(IReadOnlyList<ArgField> chips) : FieldRow(chips)
{
}

/// <summary>A setting with an editor of its own across the whole width: a Filters section, or the sounds in a folder.</summary>
public sealed class FieldEditorRow(ArgField field) : FieldRow(new[] { field })
{
    public ArgField Field { get; } = field;
}

/// <summary>
/// A step's icon and color on one line: the icon on its color, what is picked, and one Change button
/// that opens the shared Icon and color window. With {x}, both become boxes for %variables%.
/// </summary>
public sealed class FieldLookRow : FieldRow
{
    public FieldLookRow(IReadOnlyList<ArgField> fields) : base(fields)
    {
        IconField = Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.Icon);
        ColorField = Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.Color);
        foreach (var f in Fields)
            f.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is not (nameof(ArgField.LookSummary) or nameof(ArgField.UseVariable))) return;
                foreach (var n in new[] { nameof(IconImage), nameof(Color), nameof(IsBare), nameof(LookSummary), nameof(UseVariable), nameof(VariableTip) }) Raise(n);
            };
    }

    public ArgField? IconField { get; }
    public ArgField? ColorField { get; }
    public bool ColorOnly => IconField is null;
    public string LookTitle => IconField is null ? "Color" : ColorField is null ? "Icon" : "Icon and color";
    public string ChangeLookName => "Change " + LookTitle.ToLowerInvariant();
    public IconImage IconImage => IconField?.LookIcon ?? IconImage.None;
    public string? Color => ColorField?.LookColor;
    public bool IsBare => IconImage.IsNone && Color is null;

    /// <summary>"Bell icon, Green", "No icon, Accent color".</summary>
    public string LookSummary
    {
        get
        {
            var text = string.Join(", ", new[]
            {
                IconField is null ? null : IconImage.IsNone ? "No icon" : (IconImage.Custom?.Name ?? IconImage.Id) + " icon",
                ColorField?.LookSummary,
            }.Where(s => s is not null));
            return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }
    }

    public RelayCommand? ChangeLook => (IconField ?? ColorField)?.ChangeLook;
    public bool CanUseVariable => true;

    /// <summary>{x}: the icon and the color become boxes for %variables%, and back.</summary>
    public bool UseVariable
    {
        get => Fields.Any(f => f.UseVariable);
        set { foreach (var f in Fields) f.UseVariable = value; }
    }
    public string VariableTip => UseVariable ? "Back to Icon and color" : "Use %variables% instead";
}
