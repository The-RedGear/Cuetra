using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// Scene, source, filter and connection lists for OBS, Streamlabs Desktop and Meld Studio step editors.
/// Connected: a dropdown. Not connected: type a name or a %variable%, with a note to connect.
/// A Source list follows the picked scene, and a Filter list follows the picked source or scene.
/// </summary>
public sealed class ObsPickers(AppSession session, IShellServices ui)
{
    public static bool IsAppStep(string kind) =>
        kind.StartsWith("obs.", StringComparison.OrdinalIgnoreCase)
        || kind.StartsWith("slobs.", StringComparison.OrdinalIgnoreCase)
        || kind.StartsWith("meld.", StringComparison.OrdinalIgnoreCase);

    public void Bind(StepEditorDialog dialog, string kind)
    {
        if (!IsAppStep(kind)) return;
        var connection = dialog.Fields.FirstOrDefault(f => f.Spec.Name == "connection");
        void Refresh() => Apply(dialog, kind, connection?.Value);
        Refresh();
        if (connection is not null) connection.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.Value)) Refresh(); };
        // Typing a scene or source only changes which filters to list, so only the filter list follows it,
        // and only once you stop typing for a moment: not every list in the window on every letter.
        foreach (var source in dialog.Fields.Where(f => f.Spec.Name is "source" or "scene" or "on"))
            source.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.Value)) FiltersLater(dialog, kind, connection?.Value); };
        // Picking a scene narrows Source to what is in that scene, the same way: once you stop typing.
        if (dialog.Fields.FirstOrDefault(f => f.Spec.Name == "scene") is { } sceneField)
            sceneField.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.Value)) SourcesLater(dialog, kind, connection?.Value); };
    }

    int _sourceAsk;
    int _sourceLoad;
    string? _sourcesFor;

    /// <summary>The Source box of a step that also names a scene, like Source visibility. Filter steps pick a source or a scene, not both, so they have none.</summary>
    static ArgField? SceneSourceField(StepEditorDialog dialog, string kind) =>
        dialog.Fields.Any(f => f.Spec.Name == "scene")
            ? dialog.Fields.FirstOrDefault(f => f.Spec.Name != "scene" && Role(kind, f.Spec.Name) == "source")
            : null;

    static string SceneOf(StepEditorDialog dialog) => dialog.Fields.FirstOrDefault(f => f.Spec.Name == "scene")?.Value.Trim() ?? "";

    void SourcesLater(StepEditorDialog dialog, string kind, string? connectionName)
    {
        if (SceneSourceField(dialog, kind) is not { } field) return;
        if (Pick(Page(kind), connectionName) is not { Execute: not null } link) return;
        var ask = ++_sourceAsk;
        _ = Later();
        async Task Later()
        {
            await Task.Delay(TypingPause).ConfigureAwait(false);
            ui.Post(() =>
            {
                if (ask != _sourceAsk) return;   // still typing
                var scene = SceneOf(dialog);
                if (scene == _sourcesFor) return;
                _ = LoadSceneSources(field, link, scene);
            });
        }
    }

    /// <summary>
    /// Lists the sources in the picked scene. No scene, a %variable% scene, or an app that cannot say lists
    /// every source, so a name is never missing from the list.
    /// </summary>
    async Task LoadSceneSources(ArgField field, AppLink link, string scene)
    {
        _sourcesFor = scene;
        var load = ++_sourceLoad;
        IReadOnlyList<string>? inScene = null;
        // Asked off the calling thread: the answer comes back through ui.Post, so nothing waits on that thread.
        if (scene.Length > 0 && !scene.Contains('%'))
        {
            try { inScene = await Task.Run(() => link.ListSceneSourcesAsync(scene)).ConfigureAwait(false); }
            catch (Exception) { inScene = null; }
        }
        ui.Post(() =>
        {
            if (load != _sourceLoad) return;   // a newer scene was picked meanwhile
            var list = inScene is null ? Names(link, "source") : Distinct(inScene);
            field.SetOffer(true, WithCurrent(list, field.Value),
                inScene is { Count: 0 } ? () => "Nothing in that scene yet. You can still type a name or a %variable%." : null);
        });
    }

    /// <summary>How long typing pauses before the filter list is asked for again.</summary>
    internal static TimeSpan TypingPause = TimeSpan.FromMilliseconds(300);
    int _filterAsk;
    string? _filtersFor;

    void FiltersLater(StepEditorDialog dialog, string kind, string? connectionName)
    {
        if (dialog.Fields.FirstOrDefault(f => Role(kind, f.Spec.Name) == "filter") is not { } field) return;
        if (Pick(Page(kind), connectionName) is not { Execute: not null } link) return;
        var ask = ++_filterAsk;
        _ = Later();
        async Task Later()
        {
            await Task.Delay(TypingPause).ConfigureAwait(false);
            ui.Post(() =>
            {
                if (ask != _filterAsk) return;   // still typing
                var source = FilterSource(dialog, kind);
                if (source == _filtersFor) return;
                field.SetOffer(true, WithCurrent(field.Choices, field.Value), () => "Loading filters...");
                _ = LoadFilters(field, link, source);
            });
        }
    }

    void Apply(StepEditorDialog dialog, string kind, string? connectionName)
    {
        var page = Page(kind);
        var app = AppName(kind);
        var link = Pick(page, connectionName);
        var names = page.Links.Select(l => l.Name).ToList();
        foreach (var field in dialog.Fields)
        {
            var role = Role(kind, field.Spec.Name);
            if (role is null) continue;
            if (role == "connection")
            {
                if (names.Count == 0)
                    field.SetOffer(false, [], () => $"Add {app} on Connections, then connect it. You can still type a name.");
                else
                    field.SetOffer(true, WithCurrent(names, field.Value), null);
                continue;
            }
            if (link?.Execute is null)
            {
                field.SetOffer(false, [], () => $"Connect {app} on Connections to pick {(role == "audio input" ? "an audio input" : "a " + (role == "source only" ? "source" : role))}. You can still type a name or a %variable%.");
                continue;
            }
            if (role == "transition")
            {
                field.SetOffer(true, WithCurrent(field.Choices, field.Value), () => "Loading transitions...");
                _ = LoadTransitions(field, link);
                continue;
            }
            if (role == "filter")
            {
                var source = FilterSource(dialog, kind);
                field.SetOffer(true, WithCurrent(field.Choices, field.Value), () => "Loading filters...");
                _ = LoadFilters(field, link, source);
                _filtersFor = source;
                continue;
            }
            field.SetOffer(true, WithCurrent(Names(link, role), field.Value), null);
            if (field == SceneSourceField(dialog, kind) && SceneOf(dialog) is { Length: > 0 } scene) _ = LoadSceneSources(field, link, scene);
        }
    }

    async Task LoadTransitions(ArgField field, AppLink link)
    {
        IReadOnlyList<string> list;
        try { list = await Task.Run(link.ListTransitionsAsync).ConfigureAwait(false); }
        catch (Exception) { list = []; }
        ui.Post(() => field.SetOffer(true, WithCurrent(list, field.Value), list.Count == 0 ? () => "OBS listed no transitions. You can still type a name or a %variable%." : null));
    }

    async Task LoadFilters(ArgField field, AppLink link, string source)
    {
        IReadOnlyList<string> list;
        // Asked off the calling thread: the answer comes back through ui.Post, so nothing waits on that thread.
        try { list = source.Length == 0 || source.Contains('%') ? [] : await Task.Run(() => link.ListFiltersAsync(source)).ConfigureAwait(false); }
        catch (Exception) { list = []; }
        _filtersFor = source;
        ui.Post(() => field.SetOffer(true, WithCurrent(list, field.Value),
            list.Count == 0 ? () => source.Length == 0 ? "Pick a source first, then its filters show here. You can still type a name."
                : source.Contains('%') ? "A %variable% source is only known when the step runs, so type the filter's name."
                : "No filters on that source yet. You can still type a name or a %variable%." : null));
    }

    ConnectionsPage Page(string kind) =>
        kind.StartsWith("meld.", StringComparison.OrdinalIgnoreCase) ? session.Meld
        : kind.StartsWith("slobs.", StringComparison.OrdinalIgnoreCase) ? session.Streamlabs
        : session.Obs;

    static string AppName(string kind) =>
        kind.StartsWith("meld.", StringComparison.OrdinalIgnoreCase) ? "Meld Studio"
        : kind.StartsWith("slobs.", StringComparison.OrdinalIgnoreCase) ? "Streamlabs Desktop"
        : "OBS Studio";

    static AppLink? Pick(ConnectionsPage page, string? name)
    {
        if (name?.Trim() is { Length: > 0 } n && !n.Contains('%'))
            return page.Links.FirstOrDefault(l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        return page.Links.FirstOrDefault(l => page.IsDefault(l)) ?? page.Links.FirstOrDefault();
    }

    static string? Role(string kind, string arg) => arg switch
    {
        "connection" => "connection",
        "scene" => "scene",
        "source" when kind is "obs.screenshot" => "scene or source",
        "source" when kind is "meld.media" => null, // a file path, not a layer name
        "input" when kind is Cuetra.Core.Hosting.AudioLevels.IfStep or Cuetra.Core.Hosting.AudioLevels.GetStep => "audio input",
        "source" when kind is "obs.filter" or "obs.random-filter" or "obs.filters-off" => "source only", // scenes have their own choice
        "on" => null,
        "source" or "input" or "layer" or "track" or "group" => "source",
        "filter" or "effect" => "filter",
        "transition" => "transition",
        _ => null,
    };

    /// <summary>The source or scene whose filters to list. Source wins when a step has both, like Streamlabs filter on a source.</summary>
    static string FilterSource(StepEditorDialog dialog, string kind)
    {
        // OBS filter steps: Filter on says whether the scene or the source is the one.
        if (dialog.Fields.FirstOrDefault(f => f.Spec.Name == "on") is { } on && kind.StartsWith("obs.", StringComparison.OrdinalIgnoreCase))
        {
            var scene = string.Equals((on.Value.Trim() is { Length: > 0 } v ? v : on.Spec.Default)?.Trim(), "scene", StringComparison.OrdinalIgnoreCase);
            return dialog.Fields.FirstOrDefault(f => f.Spec.Name == (scene ? "scene" : "source"))?.Value.Trim() ?? "";
        }
        foreach (var name in new[] { "source", "input", "layer", "scene" })
            if (dialog.Fields.FirstOrDefault(f => f.Spec.Name == name)?.Value.Trim() is { Length: > 0 } value)
                return value;
        return "";
    }

    static IReadOnlyList<string> Names(AppLink link, string role)
    {
        if (role == "scene") return Distinct(link.Scenes);
        if (role == "audio input") return Distinct(link.Audio.Select(a => a.Name));
        if (role == "scene or source") return Distinct(link.Scenes.Concat(Sources(link)));
        if (role == "source only")
        {
            var scenes = new HashSet<string>(link.Scenes, StringComparer.OrdinalIgnoreCase);
            return Distinct(Sources(link).Where(n => !scenes.Contains(n)));
        }
        return Distinct(Sources(link));
    }

    static IEnumerable<string> Sources(AppLink link) =>
        link.Inputs.Concat(link.Items).Concat(link.Audio.Select(a => a.Name)).Concat(link.Scenes);

    static IReadOnlyList<string> Distinct(IEnumerable<string> names) =>
        names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static IReadOnlyList<string> WithCurrent(IReadOnlyList<string> list, string? current) =>
        current?.Trim() is { Length: > 0 } c && !c.Contains('%') && !list.Contains(c, StringComparer.OrdinalIgnoreCase) ? list.Append(c).ToList() : list;
}
