using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Presentation;

/// <summary>What a box in the node view stands for.</summary>
public enum NodeKind { Trigger, Step, If, Group }

/// <summary>
/// An output dot on a box. Wiring it to another step moves that step to this place in the recipe:
/// after the box (Next), first in a True or False result, first inside a group, or first in the recipe (Start).
/// </summary>
public enum PortKind { Start, Next, True, False, Inside }

public sealed class NodePort
{
    internal NodePort(NodeBox owner, PortKind kind, List<Step> list, int index, double x, double y)
    {
        Owner = owner; Kind = kind; List = list; Index = index; X = x; Y = y;
    }

    public NodeBox Owner { get; }
    public PortKind Kind { get; }

    /// <summary>The step list a step wired here lands in, and where in it.</summary>
    public List<Step> List { get; }
    public int Index { get; }

    /// <summary>The dot's middle on the canvas.</summary>
    public double X { get; }
    public double Y { get; }

    /// <summary>The word beside the dot, empty for a plain step's single output.</summary>
    public string Label => Kind switch { PortKind.True => "True", PortKind.False => "False", PortKind.Next when Owner.Kind is NodeKind.If => "After", _ => "" };
}

/// <summary>A wire from an output dot to a box's input. Dim wires lead into a random pick or into steps that start together.</summary>
public sealed record NodeWire(double X1, double Y1, double X2, double Y2, bool Dim = false);

/// <summary>One box in the node view: a trigger, a step, an If / else or a group that holds steps.</summary>
public sealed class NodeBox : IHasMenu
{
    readonly RecipesViewModel _page;

    internal NodeBox(RecipesViewModel page, NodeKind kind, string key)
    {
        _page = page; Kind = kind; Key = key;
    }

    public NodeKind Kind { get; }

    /// <summary>Its place in the recipe, like "t0" or "s1/then/0". Kept across saves, so the selection survives a reload.</summary>
    public string Key { get; }
    public Step? Step { get; internal init; }
    public Trigger? Trigger { get; internal init; }

    /// <summary>The list the step sits in. Null for a trigger.</summary>
    public List<Step>? Parent { get; internal init; }

    /// <summary>The group box this one sits inside, or null on the canvas itself.</summary>
    public NodeBox? Container { get; internal init; }

    public string Title { get; internal init; } = "";
    public string Summary { get; internal init; } = "";
    public string Category { get; internal init; } = "";
    public bool Enabled { get; internal init; } = true;
    /// <summary>Settings > Recipes: a Comment's color or the turned-off color for the summary. Null: the usual color.</summary>
    public string? TextColor { get; internal init; }
    /// <summary>Off with no turned-off color: the box fades.</summary>
    public bool Faded { get; internal init; }
    public bool IsFailed { get; internal init; }

    /// <summary>For a group: one of its steps runs, picked at random.</summary>
    public bool IsRandom { get; internal init; }

    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Width { get; internal set; }
    public double Height { get; internal set; }

    /// <summary>Where its saved spot counts from: the canvas corner, or the inside of its group.</summary>
    public double OriginX { get; internal init; }
    public double OriginY { get; internal init; }

    /// <summary>True once someone moved it; otherwise it is laid out after the box before it.</summary>
    public bool Placed => (Step?.Node ?? Trigger?.Node) is not null;

    public bool IsSelected => _page.SelectedNodeKey == Key;
    public bool IsTrigger => Kind == NodeKind.Trigger;
    public bool IsGroup => Kind == NodeKind.Group;
    public bool HasInput => Kind != NodeKind.Trigger;
    public double InX => X;
    public double InY => Y + (Kind == NodeKind.Group ? NodeGraph.GroupHeader / 2 : NodeGraph.StepHeight / 2);

    public List<NodePort> Outputs { get; } = new();
    public NodePort? Next => Outputs.FirstOrDefault(p => p.Kind is PortKind.Next or PortKind.Start);
    public NodePort? Inside => Outputs.FirstOrDefault(p => p.Kind == PortKind.Inside);

    public bool Contains(double x, double y) => x >= X && x <= X + Width && y >= Y && y <= Y + Height;

    public RelayCommand EditCommand => new(() => _page.EditNode(this));
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.NodeMenu(this);
}

/// <summary>
/// The node view of one recipe's steps: boxes, dots and wires, laid out from the recipe itself.
/// Nothing here is a second copy of the recipe: the boxes point at its triggers and steps, the order
/// of the wires is the order of the steps, and a box someone moved remembers its spot on the step
/// (Step.Node), which the runtime never reads.
/// </summary>
public sealed class NodeGraph
{
    public const double StepWidth = 210, StepHeight = 62, IfHeight = 92, TriggerWidth = 180, TriggerHeight = 46;
    public const double GapX = 64, GapY = 30, GroupHeader = 34, GroupPad = 16, StepsLeft = TriggerWidth + GapX * 1.5;
    public const double GroupMinWidth = 250, GroupMinHeight = 70;

    readonly RecipesViewModel _page;
    readonly Recipe _recipe;
    readonly IReadOnlyDictionary<object, NodeSpot>? _moving;
    readonly List<NodeBox> _boxes = new();
    readonly List<NodeWire> _wires = new();

    NodeGraph(RecipesViewModel page, Recipe recipe, IReadOnlyDictionary<object, NodeSpot>? moving)
    {
        _page = page; _recipe = recipe; _moving = moving;
    }

    /// <summary>Groups first, so they are drawn under the steps inside them.</summary>
    public IReadOnlyList<NodeBox> Boxes { get; private set; } = Array.Empty<NodeBox>();
    public IReadOnlyList<NodeWire> Wires => _wires;
    public bool IsEmpty { get; private set; }
    public double Width { get; private set; }
    public double Height { get; private set; }

    public NodeBox? Find(string? key) => key is null ? null : Boxes.FirstOrDefault(b => b.Key == key);

    /// <summary>The box drawn on top at a point: a step before the group around it.</summary>
    public NodeBox? HitTest(double x, double y) => Boxes.LastOrDefault(b => b.Contains(x, y));

    /// <summary>
    /// Lays out the triggers and the given steps (the recipe's, or the open state's). While a box is
    /// being dragged, <paramref name="moving"/> holds its spot so the wires follow the mouse; nothing in
    /// the recipe changes until the drag ends.
    /// </summary>
    public static NodeGraph Build(RecipesViewModel page, Recipe recipe, List<Step> root, IReadOnlyDictionary<object, NodeSpot>? moving = null)
    {
        var g = new NodeGraph(page, recipe, moving);
        g.Lay(root);
        return g;
    }

    NodeSpot? SpotOf(object item, NodeSpot? saved) => _moving is not null && _moving.TryGetValue(item, out var m) ? m : saved;

    void Lay(List<Step> root)
    {
        // Triggers stand in a column on the left; every one starts the first step.
        var starts = new List<NodePort>();
        double nextY = 0;
        for (var i = 0; i < _recipe.Triggers.Count; i++)
        {
            var t = _recipe.Triggers[i];
            var item = new TriggerItem(t, _page);
            var box = new NodeBox(_page, NodeKind.Trigger, "t" + i)
            {
                Trigger = t, Title = item.Type, Summary = item.What.Length > 0 ? item.What : item.Criteria, Category = item.Category, Enabled = t.Enabled, Faded = !t.Enabled,
                Width = TriggerWidth, Height = TriggerHeight,
            };
            var spot = SpotOf(t, t.Node);
            box.X = spot?.X ?? 0;
            box.Y = spot?.Y ?? nextY;
            nextY = Math.Max(nextY, box.Y + TriggerHeight + GapY / 2);
            box.Outputs.Add(new NodePort(box, PortKind.Start, root, 0, box.X + TriggerWidth, box.Y + TriggerHeight / 2));
            starts.Add(box.Outputs[^1]);
            _boxes.Add(box);
        }

        var together = _recipe.Random || _recipe.Concurrent;
        Chain(root, "s", StepsLeft, 0, null, 0, 0, starts, together);
        IsEmpty = root.Count == 0;

        Boxes = _boxes.OrderBy(b => b.Kind == NodeKind.Group ? Depth(b) : int.MaxValue).ToList();
        Width = _boxes.Count == 0 ? 0 : _boxes.Max(b => b.X + b.Width);
        Height = _boxes.Count == 0 ? 0 : _boxes.Max(b => b.Y + b.Height);
    }

    static int Depth(NodeBox b)
    {
        var d = 0;
        for (var c = b.Container; c is not null; c = c.Container) d++;
        return d;
    }

    /// <summary>
    /// Lays out one step list starting at (x, y), wired from <paramref name="from"/>. A normal list is a
    /// chain, left to right. A list that runs one step at random, or all at once, stacks its steps and
    /// wires each one from the start. Returns the right and bottom edges it used.
    /// </summary>
    (double Right, double Bottom) Chain(List<Step> list, string key, double x, double y, NodeBox? container, double ox, double oy, List<NodePort> from, bool fan)
    {
        double right = x, bottom = y;
        var feeds = from;
        double cx = x, cy = y;
        for (var i = 0; i < list.Count; i++)
        {
            var step = list[i];
            var info = Catalog.Step(step.Kind);
            var kind = info?.Children switch { StepChildren.ThenElse => NodeKind.If, StepChildren.Inside => NodeKind.Group, _ => NodeKind.Step };
            var spot = SpotOf(step, step.Node);
            var box = new NodeBox(_page, kind, $"{key}/{i}")
            {
                Step = step, Parent = list, Container = container, OriginX = ox, OriginY = oy,
                Title = RecipesViewModel.StepTitle(step), Summary = RecipesViewModel.Summarize(step, _page.RecipeName), Category = info?.Category ?? "Other",
                Enabled = step.Enabled, TextColor = _page.StepLook.TextColor(step, step.Enabled), Faded = _page.StepLook.Fades(step.Enabled), IsFailed = _page.IsFailedStep(step), IsRandom = kind == NodeKind.Group && GroupStep.IsRandom(step),
            };
            box.X = spot is not null ? ox + spot.X : cx;
            box.Y = spot is not null ? oy + spot.Y : cy;
            _boxes.Add(box);

            foreach (var f in feeds) _wires.Add(new NodeWire(f.X, f.Y, box.InX, box.InY, fan));

            double subRight, subBottom;
            switch (kind)
            {
                case NodeKind.If:
                {
                    box.Width = StepWidth; box.Height = IfHeight;
                    step.Then ??= new();
                    step.Else ??= new();
                    var truePort = new NodePort(box, PortKind.True, step.Then, 0, box.X + StepWidth, box.Y + 26);
                    var falsePort = new NodePort(box, PortKind.False, step.Else, 0, box.X + StepWidth, box.Y + 50);
                    box.Outputs.Add(truePort);
                    box.Outputs.Add(falsePort);
                    var bx = box.X + StepWidth + GapX;
                    var (tr, tb) = Chain(step.Then, box.Key + "/then", bx, box.Y, container, ox, oy, new() { truePort }, false);
                    var elseTop = Math.Max(tb, box.Y + IfHeight / 2) + GapY;
                    var (er, eb) = Chain(step.Else, box.Key + "/else", bx, step.Then.Count == 0 ? box.Y + IfHeight / 2 + GapY : elseTop, container, ox, oy, new() { falsePort }, false);
                    subRight = Math.Max(box.X + StepWidth, Math.Max(tr, er));
                    subBottom = Math.Max(box.Y + IfHeight, Math.Max(tb, eb));
                    box.Outputs.Add(new NodePort(box, PortKind.Next, list, i + 1, box.X + StepWidth, box.Y + 74));
                    break;
                }
                case NodeKind.Group:
                {
                    step.Steps ??= new();
                    var ix = box.X + GroupPad;
                    var iy = box.Y + GroupHeader;
                    var inside = new NodePort(box, PortKind.Inside, step.Steps, 0, ix, iy + StepHeight / 2);
                    box.Outputs.Add(inside);
                    var (ir, ib) = Chain(step.Steps, box.Key + "/in", ix + GapX / 2, iy, box, ix + GapX / 2, iy, new() { inside }, box.IsRandom);
                    box.Width = Math.Max(GroupMinWidth, ir - box.X + GroupPad);
                    box.Height = Math.Max(GroupMinHeight, ib - box.Y + GroupPad);
                    box.Outputs.Add(new NodePort(box, PortKind.Next, list, i + 1, box.X + box.Width, box.Y + GroupHeader / 2));
                    subRight = box.X + box.Width;
                    subBottom = box.Y + box.Height;
                    break;
                }
                default:
                    box.Width = StepWidth; box.Height = StepHeight;
                    box.Outputs.Add(new NodePort(box, PortKind.Next, list, i + 1, box.X + StepWidth, box.Y + StepHeight / 2));
                    subRight = box.X + StepWidth;
                    subBottom = box.Y + StepHeight;
                    break;
            }
            right = Math.Max(right, subRight);
            bottom = Math.Max(bottom, subBottom);

            if (fan) cy = subBottom + GapY;
            else
            {
                feeds = new() { box.Next! };
                cx = subRight + GapX;
                cy = box.Y;
            }
        }
        return (right, bottom);
    }
}
