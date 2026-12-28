using System.Globalization;
using System.Windows.Input;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Tips;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > StreamElements tips and Connections > Streamlabs tips: paste the token from the service's
/// website, press Connect, and every tip starts the recipes with that service's tip trigger.
/// </summary>
public abstract class TipServicePage : PageViewModel, ISecretField, IPageMenu, IConnectionPage
{
    readonly TipConnection _tips;
    readonly IShellServices _ui;
    readonly TriggerInfo _trigger;
    string? _message, _error;
    string _secret = "";

    protected TipServicePage(TipConnection tips, string tipType, IShellServices ui)
    {
        _tips = tips;
        _ui = ui;
        _trigger = Catalog.Triggers.First(t => t.Source == tips.Source && t.Type == tipType);
        Connection = new PlatformStatus(tips.PageName);
        Connect = new AsyncCommand(_ => ConnectAsync(), Fail);
        Disconnect = new AsyncCommand(async _ => { Error = null; await _tips.DisconnectAsync(); Message = $"Disconnected. {_tips.Name} tips do not start recipes until you press Connect."; }, Fail);
        Forget = new AsyncCommand(async _ => { Error = null; await _tips.ForgetTokenAsync(); Message = "Token deleted from this PC."; }, Fail);
        OpenDashboard = new RelayCommand(() => _ui.OpenUrl(DashboardUrl));
        NewRecipe = new RelayCommand(() => NewRecipeFor?.Invoke(_trigger, null));
        tips.Changed += () => _ui.Post(Refresh);
        Refresh();
    }

    public override string Title => _tips.PageName;
    public override string? Subtitle => $"Every {_tips.Name} tip can start your recipes, with the name, amount and message.";

    public PlatformStatus Connection { get; }
    public ICommand Connect { get; }
    public ICommand Disconnect { get; }
    public AsyncCommand Forget { get; }
    public RelayCommand OpenDashboard { get; }
    public RelayCommand NewRecipe { get; }

    /// <summary>Makes a recipe that this service's tips start, and opens it. Set by the shell.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public abstract string DashboardUrl { get; }
    /// <summary>Where the token is on the service's website.</summary>
    public abstract string TokenSteps { get; }
    public string TokenName => _tips.TokenName;
    public string DashboardText => $"Open {_tips.Name}";
    public string TriggerText => $"Add trigger > {_trigger.Path}";
    /// <summary>The variables a tip gives, with percent signs. A list, so a name never breaks over two lines.</summary>
    public IReadOnlyList<string> Variables => _trigger.AllVariables.Where(v => v != "tipAvatar").Select(v => $"%{v}%").ToList();

    /// <summary>From the password box. Saved to SecretStore by Connect and never shown again.</summary>
    public string Secret { private get => _secret; set => _secret = value ?? ""; }

    public bool HasToken => _tips.HasToken;
    public string TokenHint => HasToken ? "A token is saved, encrypted on this PC. Paste a new one to replace it." : TokenSteps;
    public string ConnectText => HasToken && _tips.IsRunning ? "Reconnect" : "Connect";
    public string StateText => Connection.Problem ?? Connection.Phase switch
    {
        ConnectionPhase.Connected => $"Tips start your recipes. Cuetra connects again by itself, also after a restart.",
        ConnectionPhase.Connecting => $"Connecting to {_tips.Name}.",
        _ => HasToken ? "Press Connect to use the saved token." : $"Paste your {TokenName} below and press Connect.",
    };
    public string LastTipText => _tips.LastTip is { } tip
        ? $"{(tip.IsTest ? "Test tip from " : "")}{tip.Line}, at {_tips.LastTipAt!.Value.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}"
        : "None since Cuetra opened.";

    public string? Message { get => _message; private set { if (Set(ref _message, value) && value is not null) Error = null; } }
    public string? Error { get => _error; private set { if (Set(ref _error, value) && value is not null) Message = null; } }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do(ConnectText, () => Connect.Execute(null), Glyphs.Link),
        MenuEntry.Do("Disconnect", () => Disconnect.Execute(null), enabled: _tips.IsRunning),
        MenuEntry.Separator,
        MenuEntry.Do("New recipe for tips", () => NewRecipe.Execute(null), Glyphs.Add),
        MenuEntry.Do(DashboardText, () => OpenDashboard.Execute(null), Glyphs.Globe),
    };

    /// <summary>The box is empty each time the page opens, so what was typed before does not count any more.</summary>
    public override void OnShown() => ClearSecret();

    void ClearSecret()
    {
        _secret = "";
        Raise(nameof(Secret));
    }

    async Task ConnectAsync()
    {
        Error = null;
        Message = null;
        await _tips.ConnectAsync(Secret);
        ClearSecret();
    }

    void Fail(Exception ex) => _ui.Post(() => { Error = ex.Message; Refresh(); });

    void Refresh()
    {
        switch (_tips.State)
        {
            case TipState.Off: Connection.SetOff(); break;
            case TipState.Connecting: Connection.SetConnecting(""); break;
            case TipState.Connected: Connection.SetConnected("Waiting for tips"); break;
            default: Connection.SetProblem(_tips.Problem ?? "Not connected.", ""); break;
        }
        foreach (var name in new[] { nameof(HasToken), nameof(TokenHint), nameof(ConnectText), nameof(StateText), nameof(LastTipText) }) Raise(name);
    }
}

public sealed class StreamElementsPage(AppSession s, IShellServices ui) : TipServicePage(s.Tips.StreamElements, TipEvents.StreamElementsTip, ui)
{
    public override string DashboardUrl => "https://streamelements.com/dashboard/account/channels";
    public override string TokenSteps => "On streamelements.com, click your picture at the top right, then your channel name. Pick your channel, switch on Show secrets and copy the JWT token.";
}

public sealed class StreamlabsTipsPage(AppSession s, IShellServices ui) : TipServicePage(s.Tips.Streamlabs, TipEvents.StreamlabsDonation, ui)
{
    public override string DashboardUrl => "https://streamlabs.com/dashboard#/settings/api-settings";
    public override string TokenSteps => "On streamlabs.com, open Settings > API Settings > API Tokens and copy Your Socket API Token. Not the API Access Token.";
}
