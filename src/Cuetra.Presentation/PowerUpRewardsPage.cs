using Cuetra.Core.Hosting;
using Cuetra.Core.Rewards;

namespace Cuetra.Presentation;

/// <summary>Rewards > Power Up Rewards: Twitch Custom Power-ups, paid with Bits.</summary>
public sealed class PowerUpRewardsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string _note = "";

    public PowerUpRewardsPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        RefreshList = new AsyncCommand(_ => RefreshAsync(), ex => Note = ex.Message);
        NewPowerUp = new RelayCommand(() => Edit(null));
        host.PowerUps.Changed += () => { if (_ui is null) Reload(); else _ui.Post(Reload); };
        Reload();
    }

    public override string Title => "Power Up Rewards";
    public override string? Subtitle => "Twitch Custom Power-ups, paid with Bits. Cuetra can change the ones it made.";

    public AsyncCommand RefreshList { get; }
    public RelayCommand NewPowerUp { get; }

    public IReadOnlyList<PowerUpRow> PowerUps { get; private set; } = Array.Empty<PowerUpRow>();
    public bool HasPowerUps => PowerUps.Count > 0;
    public bool HasNone => PowerUps.Count == 0;
    public IReadOnlyList<PowerUpRedemptionRow> Recent { get; private set; } = Array.Empty<PowerUpRedemptionRow>();
    public bool HasRecent => Recent.Count > 0;
    public bool TwitchConnected => _host.PowerUps.Twitch.Api is not null;
    public string TwitchLine => TwitchConnected
        ? "Twitch is connected. Refresh reads every Custom Power-up. Cuetra can turn on, pause, change or delete the ones it made."
        : "Twitch is not connected. Sign in as the streamer on Connections > Twitch to list and change Custom Power-ups.";

    public string Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => _note.Length > 0;

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New Power Up reward...", () => Edit(null), Glyphs.Add),
        MenuEntry.Do("Refresh", () => RefreshList.Execute(null), Glyphs.Reload),
    };

    void Reload()
    {
        PowerUps = _host.PowerUps.Listed.Select(p => new PowerUpRow(this, p)).ToList();
        Recent = _host.PowerUps.Recent.Take(50).Select(r => new PowerUpRedemptionRow(r)).ToList();
        foreach (var name in new[] { nameof(PowerUps), nameof(HasPowerUps), nameof(HasNone), nameof(Recent), nameof(HasRecent), nameof(TwitchConnected), nameof(TwitchLine) })
            Raise(name);
    }

    async Task RefreshAsync()
    {
        Note = "Reading Custom Power-ups...";
        Note = await _host.PowerUps.RefreshAsync().ConfigureAwait(true);
        Reload();
    }

    internal void Edit(TwitchPowerUpInfo? power)
    {
        if (_ui is null) return;
        var dialog = new PowerUpEditorDialog(_host, power, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        _ = SaveAsync(power, dialog);
    }

    async Task SaveAsync(TwitchPowerUpInfo? before, PowerUpEditorDialog dialog)
    {
        try
        {
            var color = dialog.PickedColor.Length == 0 ? null : dialog.PickedColor;
            if (before is null)
                await _host.PowerUps.CreateAsync(dialog.Name, dialog.BitsValue, dialog.Prompt, dialog.Enabled, dialog.AsksForText, color).ConfigureAwait(true);
            else
                await _host.PowerUps.UpdateAsync(before.Id, dialog.Name, dialog.BitsValue, dialog.Prompt, dialog.AsksForText, color).ConfigureAwait(true);
            Note = $"Saved {dialog.Name.Trim()}.";
        }
        catch (RewardException ex) { Note = ex.Message; }
        Reload();
    }

    internal async Task SetEnabled(PowerUpRow row, bool enabled)
    {
        try { await _host.PowerUps.SetEnabledAsync(row.Info.Id, enabled).ConfigureAwait(true); }
        catch (RewardException ex) { Note = ex.Message; Reload(); }
    }

    internal async Task SetPaused(PowerUpRow row, bool paused)
    {
        try { await _host.PowerUps.SetPausedAsync(row.Info.Id, paused).ConfigureAwait(true); }
        catch (RewardException ex) { Note = ex.Message; Reload(); }
    }

    internal void Delete(PowerUpRow row)
    {
        if (_ui is null) return;
        var c = new ConfirmDialog("Delete Power Up reward", $"Delete {row.Name}?", "Delete");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        _ = DeleteAsync(row);
    }

    async Task DeleteAsync(PowerUpRow row)
    {
        try { await _host.PowerUps.DeleteAsync(row.Info.Id).ConfigureAwait(true); Note = $"Deleted {row.Name}."; }
        catch (RewardException ex) { Note = ex.Message; }
        Reload();
    }
}

public sealed class PowerUpRow : ObservableObject, IHasMenu
{
    readonly PowerUpRewardsPage _page;

    internal PowerUpRow(PowerUpRewardsPage page, TwitchPowerUpInfo info)
    {
        _page = page;
        Info = info;
        Edit = new RelayCommand(() => _page.Edit(info));
    }

    public TwitchPowerUpInfo Info { get; }
    public string Name => Info.Title;
    public string Price => $"{Info.Bits:N0} Bits";
    public string? Prompt => Info.Prompt;
    public bool HasPrompt => !string.IsNullOrEmpty(Info.Prompt);
    public string Detail => Info.Manageable ? "Made by Cuetra" : "Made on Twitch or by another app. Cuetra can try to change it; Twitch may refuse.";
    public bool IsOn { get => Info.Enabled; set => _ = _page.SetEnabled(this, value); }
    public bool IsPaused { get => Info.Paused; set => _ = _page.SetPaused(this, value); }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(Info), Glyphs.Edit),
        MenuEntry.Do(Info.Enabled ? "Turn off" : "Turn on", () => _ = _page.SetEnabled(this, !Info.Enabled), null),
        MenuEntry.Do(Info.Paused ? "Resume" : "Pause", () => _ = _page.SetPaused(this, !Info.Paused), null),
        MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete),
    };
}

public sealed class PowerUpRedemptionRow
{
    internal PowerUpRedemptionRow(PowerUpRedemption redemption) => Redemption = redemption;
    public PowerUpRedemption Redemption { get; }
    public string Title => $"{Redemption.Name}: {Redemption.Title}";
    public string Detail => string.Join(" · ", new[] { Redemption.Input is { Length: > 0 } i ? $"\"{i}\"" : null, $"{Redemption.Bits:N0} Bits", Redemption.Status }.OfType<string>());
}

public sealed class PowerUpEditorDialog : IconColorDialog
{
    readonly bool _isNew;
    string _name, _prompt, _bits;
    bool _enabled, _asksForText;

    public PowerUpEditorDialog(ShowHost host, TwitchPowerUpInfo? power, IShellServices ui)
        : base("", power?.Color, host.Icons, host.Iconify, ui)
    {
        _isNew = power is null;
        _name = power?.Title ?? "";
        _prompt = power?.Prompt ?? "";
        _bits = (power?.Bits ?? 50).ToString();
        _enabled = power?.Enabled ?? true;
        _asksForText = power?.AsksForText ?? false;
    }

    public override string Title => _isNew ? "New Power Up reward" : "Edit Power Up reward";
    public override string OkText => _isNew ? "Add Power Up" : "Save";
    public override double Width => 580;
    public override bool ColorOnly => true;
    public override string PreviewName => _name.Trim().Length == 0 ? "New Power Up" : _name.Trim();

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(PreviewName)); } }
    public string Prompt { get => _prompt; set => Set(ref _prompt, value); }
    public string Bits { get => _bits; set => Set(ref _bits, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool AsksForText { get => _asksForText; set => Set(ref _asksForText, value); }
    public long BitsValue { get; private set; }
    /// <summary>The color as #RRGGBB, or empty for none.</summary>
    public string PickedColor { get; private set; } = "";

    protected override bool TryAccept()
    {
        if (Name.Trim().Length is < 1 or > 45) { Error = "A Custom Power-up name is 1 to 45 characters."; return false; }
        if (!long.TryParse(Bits.Trim().Replace(",", ""), out var bits) || bits is < 10 or > 10000) { Error = "Bits must be from 10 to 10000."; return false; }
        if (AsksForText && string.IsNullOrWhiteSpace(Prompt)) { Error = "Viewer types a message is on, so the description needs the words the viewer sees."; return false; }
        if (NormalizedColor() is not { } color) { Error = "Pick a color, or leave it empty for Twitch's usual one."; return false; }
        BitsValue = bits;
        PickedColor = color;
        return true;
    }
}
