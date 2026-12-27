using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// The node view of the Recipes page: the same recipe as the steps list, drawn as boxes and wires.
/// Every change here goes through the same edits as the list (ChangeSelected), so both views always
/// show the same recipe and save to the same file. Moving a box only stores its spot on the step.
/// </summary>
public sealed partial class RecipesViewModel
{
    NodeGraph? _nodes;
    string? _selectedNodeKey;

    /// <summary>Settings > Recipes: open recipes in the node view when nobody picked a view for them yet.</summary>
    public Func<bool>? NodesByDefault { get; set; }

    string ViewKey(string id) => "recipes.nodes." + id;

    /// <summary>The steps pane shows the node view instead of the list, remembered per recipe.</summary>
    public bool ShowNodes
    {
        get => Selected is { } r && _layout.Get(ViewKey(r.Id), NodesByDefault?.Invoke() == true ? 1 : 0, 0, 1) >= 0.5;
        set
        {
            if (Selected is not { } r || value == ShowNodes) return;
            _layout.Set(ViewKey(r.Id), value ? 1 : 0);
            _layout.Save();
            Raise();
            Raise(nameof(ShowList));
            BuildNodes();
        }
    }

    public bool ShowList { get => !ShowNodes; set => ShowNodes = !value; }

    public NodeGraph? Nodes { get => _nodes; private set => Set(ref _nodes, value); }

    /// <summary>The box picked last. New steps from the search go after it.</summary>
    public string? SelectedNodeKey => _selectedNodeKey;

    public bool HasNoNodeSteps => Nodes?.IsEmpty ?? false;

    internal void BuildNodes()
    {
        Nodes = _selected is { } row ? NodeGraph.Build(this, row.Recipe, Root(row.Recipe)) : null;
        if (Nodes?.Find(_selectedNodeKey) is null) _selectedNodeKey = null;
        Raise(nameof(ShowNodes));
        Raise(nameof(ShowList));
        Raise(nameof(HasNoNodeSteps));
    }

    public void SelectNode(NodeBox? box)
    {
        if (_selectedNodeKey == box?.Key) return;
        _selectedNodeKey = box?.Key;
        if (box?.Step is { } step) FocusedStep = Steps.FirstOrDefault(s => ReferenceEquals(s.Step, step));
        Raise(nameof(SelectedNodeKey));
    }

    /// <summary>The layout while a box is dragged: the box sits at (x, y) and the wires follow. Saves nothing.</summary>
    public NodeGraph? NodesWhileMoving(NodeBox box, double x, double y)
    {
        if (_selected is not { } row || (box.Step ?? (object?)box.Trigger) is not { } item) return Nodes;
        var spot = SpotFor(box, x, y);
        return NodeGraph.Build(this, row.Recipe, Root(row.Recipe), new Dictionary<object, NodeSpot> { [item] = spot });
    }

    static NodeSpot SpotFor(NodeBox box, double x, double y) =>
        new() { X = Math.Round(Math.Max(0, x - box.OriginX)), Y = Math.Round(Math.Max(0, y - box.OriginY)) };

    /// <summary>Drag a box and let go: it stays there. Only its spot is saved; the recipe runs the same.</summary>
    public void MoveNode(NodeBox box, double x, double y)
    {
        var spot = SpotFor(box, x, y);
        if (box.Step is { } step) ChangeSelected(_ => step.Node = spot);
        else if (box.Trigger is { } trigger) ChangeSelected(_ => trigger.Node = spot);
    }

    /// <summary>Can a wire from this dot go into this box? Not into a trigger, itself, or a step that holds the dot.</summary>
    public bool CanConnect(NodePort from, NodeBox to) =>
        to.Step is { } step && !ReferenceEquals(from.Owner.Step, step) && !Owns(step, from.List);

    /// <summary>
    /// Wire a dot into a box: the box's step moves to run from that dot, exactly like dragging it in the
    /// list. It is laid out again next to its new place.
    /// </summary>
    public void ConnectNodes(NodePort from, NodeBox to)
    {
        if (to.Step is not { } step || to.Parent is not { } parent) return;
        if (ReferenceEquals(from.Owner.Step, step) || Owns(step, from.List))
        {
            LastResult = "A step cannot run inside itself. Wire it from a step outside it.";
            return;
        }
        var title = to.Title;
        ChangeSelected(_ =>
        {
            var index = from.Index;
            var at = parent.IndexOf(step);
            if (ReferenceEquals(parent, from.List) && at >= 0 && at < index) index--;
            parent.Remove(step);
            step.Node = null;
            from.List.Insert(Math.Clamp(index, 0, from.List.Count), step);
        });
        LastResult = $"Moved {title}.";
    }

    /// <summary>Drop a box on a group: the step goes in last, like dropping it on the group in the list.</summary>
    public void DropNodeInto(NodeBox box, NodeBox group)
    {
        if (box.Step is not { } step || box.Parent is not { } parent || group.Step is not { } owner || group.Kind != NodeKind.Group) return;
        if (Contains(step, owner))
        {
            LastResult = "A group cannot go inside itself.";
            return;
        }
        ChangeSelected(_ =>
        {
            parent.Remove(step);
            step.Node = null;
            (owner.Steps ??= new()).Add(step);
        });
        LastResult = $"Moved {box.Title} into {group.Title}.";
    }

    internal void EditNode(NodeBox box)
    {
        SelectNode(box);
        if (box.Trigger is { } t) EditTrigger(new TriggerItem(t, this));
        else if (box.Step is { } s && box.Parent is { } p) EditStep(new StepItem(s, p, 0, "", this));
    }

    /// <summary>Right-click a box: the list's own menu for it, plus putting a moved box back in line.</summary>
    internal IReadOnlyList<MenuEntry> NodeMenu(NodeBox box)
    {
        SelectNode(box);
        IEnumerable<MenuEntry> menu = box.Trigger is { } t
            ? TriggerMenu(new TriggerItem(t, this))
            : StepMenu(new StepItem(box.Step!, box.Parent!, 0, "", this)).Where(m => m.Header is not ("Expand" or "Collapse"));
        var list = menu.ToList();
        if (box.Placed)
        {
            list.Add(MenuEntry.Separator);
            list.Add(MenuEntry.Do("Put back in line", () => ClearSpot(box)));
        }
        return list;
    }

    void ClearSpot(NodeBox box)
    {
        if (box.Step is { } s) ChangeSelected(_ => s.Node = null);
        else if (box.Trigger is { } t) ChangeSelected(_ => t.Node = null);
    }

    /// <summary>Right-click the canvas.</summary>
    IReadOnlyList<MenuEntry> NodesMenu()
    {
        if (Selected is not { } row) return Array.Empty<MenuEntry>();
        var root = Root(row.Recipe);
        return new[]
        {
            MenuEntry.Sub("Add step", Glyphs.Add, StepAddMenu(info => AddStep(info, root, root.Count))),
            MenuEntry.Separator,
            MenuEntry.Do("Tidy up", () => TidyNodes(), "", Nodes?.Boxes.Any(b => b.Placed) == true),
        };
    }

    /// <summary>Puts every moved box back in line, for the shown steps and the triggers.</summary>
    public void TidyNodes()
    {
        if (Selected is not { } row) return;
        var root = Root(row.Recipe);
        ChangeSelected(r =>
        {
            foreach (var t in r.Triggers) t.Node = null;
            Walk(root, s => s.Node = null);
        });
        LastResult = "Tidied up the boxes.";
    }

    /// <summary>Where a step picked from the search goes in the node view: after the picked box, else last.</summary>
    (List<Step> List, int Index)? NodeAddPlace()
    {
        if (!ShowNodes || Nodes?.Find(_selectedNodeKey) is not { Step: not null } box || box.Next is not { } next) return null;
        return (next.List, next.Index);
    }
}
