using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Lumia and IFTTT: the Lumia Stream token and the IFTTT Webhooks key. Both are kept
/// encrypted on this PC and never shown again once saved. Test checks each one.
/// </summary>
public sealed class LightsAndAppsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;

    public LightsAndAppsPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        Lumia = new KeyRow("Lumia Stream token", "In Lumia Stream open Settings, scroll to API, turn it on and press Copy token. Lumia has to be open on this PC.",
            () => host.LightsAndApps.HasLumia, host.LightsAndApps.SetLumiaToken, async () =>
            {
                var commands = (await host.LightsAndApps.LumiaCheckAsync().ConfigureAwait(true)).Count;
                var lights = host.LightsAndApps.LumiaLights.Count;
                return $"Lumia Stream answered. It has {commands} chat command{(commands == 1 ? "" : "s")} and {lights} light{(lights == 1 ? "" : "s")}.";
            }, host, "lumia");
        Ifttt = new KeyRow("IFTTT Webhooks key", "On ifttt.com open the Webhooks service and its Documentation page, then copy your key. Make applets with Receive a web request.",
            () => host.LightsAndApps.HasIfttt, host.LightsAndApps.SetIftttKey, async () =>
            {
                await host.LightsAndApps.IftttSendAsync("cuetra_test", "Test from Cuetra").ConfigureAwait(true);
                return "IFTTT took the event cuetra_test. An applet listening for that name runs now.";
            }, host, "ifttt");
        OpenIfttt = new RelayCommand(() => ui?.OpenUrl("https://ifttt.com/maker_webhooks"));
    }

    public override string Title => "Lumia and IFTTT";
    public override string? Subtitle => "Change your smart lights with Lumia Stream and start IFTTT applets from recipes.";

    public KeyRow Lumia { get; }
    public KeyRow Ifttt { get; }
    public RelayCommand OpenIfttt { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Test Lumia Stream", () => Lumia.Test.Execute(null), Glyphs.Lightbulb),
        MenuEntry.Do("Test IFTTT", () => Ifttt.Test.Execute(null), Glyphs.Link),
        MenuEntry.Do("Open IFTTT Webhooks", () => OpenIfttt.Execute(null), Glyphs.Globe),
    };

    /// <summary>"Lumia set up, IFTTT not set up", for the Connections card.</summary>
    public string Summary => (Lumia.HasKey, Ifttt.HasKey) switch
    {
        (true, true) => "Lumia Stream and IFTTT",
        (true, false) => "Lumia Stream",
        (false, true) => "IFTTT",
        _ => "",
    };
}

/// <summary>One secret on the page: a box to paste it in, Save, Test and Forget.</summary>
public sealed class KeyRow : ObservableObject, ISecretField
{
    readonly Func<bool> _has;
    readonly Action<string> _save;
    string _typed = "", _note = "";

    internal KeyRow(string name, string hint, Func<bool> has, Action<string> save, Func<Task<string>> test, ShowHost host, string category)
    {
        Name = name;
        Hint = hint;
        _has = has;
        _save = save;
        Save = new RelayCommand(() =>
        {
            if (_typed.Trim().Length == 0) { Note = $"Paste the {name} first."; return; }
            _save(_typed);
            _typed = "";
            Raise(nameof(Secret));   // empties the box
            Note = "Saved. Press Test to check it.";
            Changed();
        });
        Forget = new RelayCommand(() => { _save(""); Note = "Forgotten. Steps that use it stop with a message until you paste a new one."; Changed(); });
        Test = new AsyncCommand(async () =>
        {
            Note = "Checking...";
            try
            {
                Note = await test().ConfigureAwait(true);
                host.Activity.Info(category, Note);
            }
            catch (InvalidOperationException ex)
            {
                Note = ex.Message;
                host.Activity.Error(category, ex.Message);
            }
        }, ex => Note = ex.Message);
    }

    public string Name { get; }
    public string Hint { get; }
    public bool HasKey => _has();
    public string State => HasKey ? "Saved on this PC" : "Not set up";
    public string Secret { set => _typed = value ?? ""; }
    public RelayCommand Save { get; }
    public RelayCommand Forget { get; }
    public AsyncCommand Test { get; }
    public string Note { get => _note; private set => Set(ref _note, value); }

    void Changed() { Raise(nameof(HasKey)); Raise(nameof(State)); }
}
