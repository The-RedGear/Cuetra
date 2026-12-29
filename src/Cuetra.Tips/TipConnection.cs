using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Tips;

public enum TipState { Off, Connecting, Connected, Problem }

/// <summary>Stored in UserData/Connections. Holds no secrets: the token is in SecretStore.</summary>
public sealed class TipSettings
{
    /// <summary>Connect when Cuetra starts. On from Connect until Disconnect.</summary>
    public bool AutoConnect { get; set; }
}

/// <summary>The service answered, and it does not accept the token.</summary>
sealed class TokenRefusedException : Exception;

/// <summary>
/// One tip service, connected from this PC outward with a token the streamer copies from its website, so
/// nothing on this PC has to be reachable from the internet. Keeps the connection up, and turns each tip into
/// one event on the bus: never two for the same tip, also not after a reconnect or a restart.
/// </summary>
public abstract class TipConnection : IAsyncDisposable
{
    readonly SemaphoreSlim _switching = new(1, 1);
    readonly SeenTips _seen;
    readonly string _settingsPath;
    CancellationTokenSource? _stop;
    Task? _loop;
    string _token = "";
    string? _lastFailure;
    long _upSince;

    protected TipConnection(ShowHost host, string source, Uri endpoint)
    {
        Host = host;
        Source = source;
        Endpoint = endpoint;
        _settingsPath = Path.Combine(host.Paths.Connections, source + "-tips.json");
        _seen = new SeenTips(Path.Combine(host.Paths.Services, source + "-tips.json"), source, host.Activity);
        Settings = LoadSettings();
    }

    protected ShowHost Host { get; }
    protected Uri Endpoint { get; }

    /// <summary>The event source, like streamelements. Its files are named after it, like streamelements-tips.json.</summary>
    public string Source { get; }
    /// <summary>The service's own name, like StreamElements.</summary>
    public abstract string Name { get; }
    /// <summary>What the token is called on the service's website, so messages say what to look for.</summary>
    public abstract string TokenName { get; }
    /// <summary>Its page under Connections. "Streamlabs tips" is not "Streamlabs Desktop", so that one says tips.</summary>
    public virtual string PageName => Name;

    public TipSettings Settings { get; private set; }
    public TipState State { get; private set; }
    /// <summary>What is wrong and what to do about it. Only while State is Problem.</summary>
    public string? Problem { get; private set; }
    public Tip? LastTip { get; private set; }
    public DateTimeOffset? LastTipAt { get; private set; }
    public bool HasToken => Host.Secrets.Load(SecretName) is { Length: > 0 };
    public bool IsRunning => _stop is not null;

    /// <summary>State, Problem, the saved token or the last tip changed. Any thread.</summary>
    public event Action? Changed;

    string SecretName => Source + "-tips";

    internal TimeSpan FirstRetry { get; set; } = TimeSpan.FromSeconds(1);
    internal TimeSpan LongestRetry { get; set; } = TimeSpan.FromMinutes(1);
    /// <summary>A refused token is tried again this often, in case the service had a hiccup in the middle of a stream.</summary>
    internal TimeSpan RefusedRetry { get; set; } = TimeSpan.FromMinutes(5);
    /// <summary>How long to wait for the service while connecting.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(20);

    TipSettings LoadSettings()
    {
        try { return AtomicFile.ReadJson<TipSettings>(_settingsPath) ?? new TipSettings(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Host.Activity.Error(Source, $"Connections/{Path.GetFileName(_settingsPath)} could not be read ({ex.Message}). Press Connect on Connections > {PageName} to write it again.");
            return new TipSettings();
        }
    }

    void SaveAutoConnect(bool on)
    {
        Settings = new TipSettings { AutoConnect = on };
        AtomicFile.WriteJson(_settingsPath, Settings);
    }

    /// <summary>Connects when it was connected the last time Cuetra ran.</summary>
    public async Task StartSavedAsync()
    {
        if (!Settings.AutoConnect) return;
        if (!HasToken)
        {
            // A backup put back on a new PC brings the settings but never the token.
            Set(TipState.Problem, $"Paste your {TokenName} on Connections > {PageName}. There is none saved on this PC.");
            Host.Activity.Warn(Source, $"{Name} is not connected: no {TokenName} is saved on this PC. Paste it on Connections > {PageName}.");
            return;
        }
        await ConnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Connects, and stays connected from now on, also after a restart. A new token replaces the saved one;
    /// without one the saved token is used. Returns once connecting has started: State says how it goes.
    /// </summary>
    public async Task ConnectAsync(string? newToken = null)
    {
        var token = Clean(newToken) is { Length: > 0 } typed ? Check(typed) : Host.Secrets.Load(SecretName);
        if (string.IsNullOrEmpty(token)) throw new ArgumentException($"Paste your {TokenName} first.");
        await _switching.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopAsync().ConfigureAwait(false);
            if (newToken is not null && token != Host.Secrets.Load(SecretName)) Host.Secrets.Save(SecretName, token);
            SaveAutoConnect(true);
            _token = token;
            _lastFailure = null;
            _stop = new CancellationTokenSource();
            Set(TipState.Connecting);
            var ct = _stop.Token;
            _loop = Task.Run(() => RunAsync(token, ct));
        }
        finally { _switching.Release(); }
    }

    /// <summary>Disconnects and stays off, also after a restart. The token stays saved.</summary>
    public async Task DisconnectAsync()
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopAsync().ConfigureAwait(false);
            if (Settings.AutoConnect) SaveAutoConnect(false);
            Set(TipState.Off);
        }
        finally { _switching.Release(); }
    }

    /// <summary>Disconnects and deletes the saved token from this PC.</summary>
    public async Task ForgetTokenAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        Host.Secrets.Delete(SecretName);
        Changed?.Invoke();
    }

    async Task StopAsync()
    {
        if (_stop is not { } stop) return;
        stop.Cancel();
        if (_loop is { } loop) await loop.ConfigureAwait(false);
        stop.Dispose();
        _stop = null;
        _loop = null;
        await DownAsync(TipState.Off).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try { await StopAsync().ConfigureAwait(false); }
        finally { _switching.Release(); }
        GC.SuppressFinalize(this);
    }

    /// <summary>People copy a token with a line break or quotes around it.</summary>
    static string Clean(string? token) => (token ?? "").Trim().Trim('"', '\'').Trim();

    string Check(string token) =>
        token.Length < 10 || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? throw new ArgumentException($"That does not look like a {TokenName}. Copy it again, all of it and nothing else.")
            : token;

    async Task RunAsync(string token, CancellationToken ct)
    {
        var delay = FirstRetry;
        while (!ct.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                await SessionAsync(token, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;
                throw new IOException("it closed the connection");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (TokenRefusedException)
            {
                await DownAsync(TipState.Problem, $"{Name} did not accept the {TokenName}. Copy it again from {Name} and paste it here.").ConfigureAwait(false);
                if (_lastFailure != "refused")
                    Host.Activity.Error(Source, $"{Name} did not accept the {TokenName}, so tips do not start recipes. Copy it again and paste it on Connections > {PageName}. Cuetra also tries again every few minutes.");
                _lastFailure = "refused";
                wait = RefusedRetry;
            }
            catch (Exception ex)
            {
                var why = Hide(ex.Message).TrimEnd('.');
                // Back quickly after a good while. A service that drops everyone right away gets more and more room.
                if (State == TipState.Connected && Host.Time.GetElapsedTime(_upSince) > LongestRetry) delay = FirstRetry;
                // Said once per reason: a night without internet should not fill Activity.
                if (_lastFailure != why)
                    Host.Activity.Warn(Source, $"No connection to {Name}: {why}. Cuetra keeps trying. Tips sent while it is down do not start recipes.");
                _lastFailure = why;
                await DownAsync(TipState.Problem, $"Cannot reach {Name}: {why}. Cuetra keeps trying.").ConfigureAwait(false);
                wait = delay;
                delay = TimeSpan.FromTicks(Math.Min(LongestRetry.Ticks, delay.Ticks * 2));
            }
            try { await Task.Delay(wait, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One connection, from opening it until it ends. Calls UpAsync once tips can arrive.</summary>
    protected abstract Task SessionAsync(string token, CancellationToken ct);

    protected abstract ShowEvent ToEvent(Tip tip);

    protected async Task UpAsync()
    {
        if (State == TipState.Connected) return;
        _lastFailure = null;
        _upSince = Host.Time.GetTimestamp();
        Set(TipState.Connected);
        Host.Activity.Info(Source, $"{Name} connected. Tips now start your recipes.");
        await Host.Bus.PublishAsync(new ShowEvent { Source = Source, Type = "connected" }).ConfigureAwait(false);
    }

    async Task DownAsync(TipState state, string? problem = null)
    {
        var was = State == TipState.Connected;
        Set(state, problem);
        if (was) await Host.Bus.PublishAsync(new ShowEvent { Source = Source, Type = "disconnected" }).ConfigureAwait(false);
    }

    void Set(TipState state, string? problem = null)
    {
        if (State == state && Problem == problem) return;
        (State, Problem) = (state, problem);
        Changed?.Invoke();
    }

    /// <summary>Starts the recipes for a tip, unless this tip already did. Returns false when it was seen before.</summary>
    protected async Task<bool> DeliverAsync(Tip tip)
    {
        if (!_seen.Add(tip.Id)) return false;
        (LastTip, LastTipAt) = (tip, Host.Time.GetUtcNow());
        Host.Activity.Info(Source, $"{(tip.IsTest ? "Test tip" : "Tip")} from {tip.Line}.");
        if (tip.Currency.Length == 0) Host.Activity.Warn(Source, $"{Name} did not say which currency the tip from {tip.From} is in. The currency variable is empty.");
        Changed?.Invoke();
        await Host.Bus.PublishAsync(ToEvent(tip)).ConfigureAwait(false);
        return true;
    }

    protected void SaySeenBefore(Tip tip) =>
        Host.Activity.Info(Source, $"{Name} sent the tip from {tip.Line} again. Its recipes already ran, so nothing was started.");

    protected void SayUnreadable(string from, string amount) =>
        Host.Activity.Error(Source, $"A tip from {from} did not start recipes: Cuetra could not read its amount ({(amount.Length == 0 ? "none was sent" : $"\"{amount}\"")}).");

    /// <summary>The token must never reach Activity, whatever text an error or the service brings.</summary>
    protected string Hide(string text) => _token.Length == 0 ? text : text.Replace(_token, "[token]").Replace(Uri.EscapeDataString(_token), "[token]");
}
