using System.ComponentModel;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// How a step's settings sit in the editor, so long steps stay short: short settings two to a row,
/// long text across the whole width, sliders one line each, switches as a row of chips, and a small
/// heading where a setting starts a part of its own (Sound, Queue). The order of the settings is kept.
/// </summary>
public static class StepLayout
{
    public static IReadOnlyList<object> Rows(IReadOnlyList<ArgField> fields)
    {
        var rows = new List<object>();
        var i = 0;
        while (i < fields.Count)
        {
            var f = fields[i];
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
                case Shape.Short when i + 1 < fields.Count && KindOf(fields[i + 1]) == Shape.Short && fields[i + 1].Spec.Section is null:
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

    /// <summary>The settings under a heading: from it up to the next heading.</summary>
    static IReadOnlyList<ArgField> Until(IReadOnlyList<ArgField> fields, int from)
    {
        var list = new List<ArgField> { fields[from] };
        for (var j = from + 1; j < fields.Count && fields[j].Spec.Section is null; j++) list.Add(fields[j]);
        return list;
    }

    internal enum Shape { Short, Wide, Slider, Switch, Editor }

    internal static Shape KindOf(ArgField f) => f.Spec switch
    {
        { Kind: ArgKind.Bool } => Shape.Switch,
        { Kind: ArgKind.Filters or ArgKind.FolderSounds } => Shape.Editor,
        { Kind: ArgKind.Color or ArgKind.Icon } => Shape.Wide,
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
