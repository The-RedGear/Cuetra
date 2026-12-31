using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// Text settings that name something you made (a queue, a command, a giveaway, a signal) get a dropdown
/// of those names. It stays a box you can type in, so a brand new name or a %variable% still works.
/// </summary>
public sealed class NamePickers(Func<NameList, IReadOnlyList<string>> names)
{
    public void Bind(StepEditorDialog dialog, string kind)
    {
        foreach (var field in dialog.Fields)
        {
            if (field.Spec.Kind != ArgKind.Text || NameLists.Of(kind, field.Spec.Name) is not { } list) continue;
            var found = names(list);
            var offered = field.Value.Trim() is { Length: > 0 } c && !c.Contains('%') && !found.Contains(c, StringComparer.OrdinalIgnoreCase) ? found.Append(c).ToList() : found;
            field.SetOffer(true, offered, found.Count == 0 ? () => Empty(list) : null);
        }
    }

    /// <summary>What an empty list says: where these names come from. Exposed for tests.</summary>
    internal static string Empty(NameList list) => list switch
    {
        NameList.RecipeGroup => "No recipe groups yet. Type a name, or make one on the Recipes page.",
        NameList.CommandGroup => "No command groups yet. Type a name, or make one on the Commands page.",
        NameList.Command => "No commands yet. Type it as it is typed in chat, like !hello.",
        NameList.VTubeHotkey or NameList.VTubeExpression or NameList.VTubeModel => "Nothing from VTube Studio yet. Press Connect on Connections > VTube Studio, or type a name.",
        NameList.LumiaLight => "No Lumia lights yet. Press Test on Connections > Lumia and IFTTT, or type a light's name.",
        NameList.LumiaCommand => "No Lumia commands yet. Paste your token on Connections > Lumia and IFTTT and press Test, or type a command's name.",
        NameList.Queue => "No queues yet. Type a name, or add one on the Queues page.",
        NameList.Reward => "No rewards yet. Add one on the Rewards page.",
        NameList.RewardGroup => "No reward groups yet. Set a reward's group on the Rewards page.",
        NameList.Giveaway or NameList.RequestList or NameList.Vote or NameList.Scoreboard => "None yet. Type a new name, or a %variable%.",
        NameList.FileWatcher or NameList.FileTail or NameList.ProcessWatcher => "None yet. Add one on Recipes > Watchers.",
        NameList.SocketClient or NameList.SocketServer => "None yet. Add one on Dev tools > Custom WebSockets.",
        NameList.MidiOutput => "No MIDI outputs yet. Add one on Controls > MIDI.",
        NameList.VoiceCommand => "No voice commands yet. Add one on Controls > Voice control.",
        NameList.CSharpStep => "No Run C# steps with a Name yet. Give one a Name, then pick it here.",
        NameList.PngExpression => "Add expressions in your PNG Tuber widget on Overlays > Canvases.",
        NameList.PngPart => "Add parts in your PNG Tuber widget on Overlays > Canvases, in Parts.",
        NameList.PngMove => "Make moves in your PNG Tuber widget on Overlays > Canvases, under the stage.",
        NameList.PngAvatar => "Add avatars in your PNG Tuber widget on Overlays > Canvases, in the row under the title.",
        _ => "None yet. Type a new name, or a %variable%.",
    };
}
