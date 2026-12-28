using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice.Services;

/// <summary>One thing a service needs to be set up: a key, a region, a username. Secret ones go to SecretStore.</summary>
public sealed record ServiceField(string Key, string Label, bool Secret = false, string? Default = null, bool Optional = false, string? Hint = null);

/// <summary>
/// An online (or local) voice service from Yaploq. Each one lists its voices and makes audio over
/// plain HTTP, with no SDKs. Keys come from SecretStore and never reach Activity or error messages.
/// </summary>
public abstract class VoiceService : ISpeechEngine
{
    readonly VoiceServices _owner;

    protected VoiceService(VoiceServices owner) => _owner = owner;

    public abstract string Id { get; }
    public abstract string Title { get; }
    /// <summary>Where to make an account or get a key.</summary>
    public abstract string KeyUrl { get; }
    public abstract IReadOnlyList<ServiceField> Fields { get; }
    /// <summary>True when the Pitch slider does something with this service.</summary>
    public virtual bool HasPitch => false;
    /// <summary>True when the service has no voice list, so you type the voice's id.</summary>
    public virtual bool TypedVoices => false;

    public virtual bool IsSetUp => Fields.All(f => f.Optional || !string.IsNullOrWhiteSpace(Value(f.Key)));

    /// <summary>The voices found the last time the list was loaded.</summary>
    public IReadOnlyList<EngineVoice> Voices() => _owner.CachedVoices(Id);

    public abstract Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct);
    public abstract Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct);

    // ------------------------------------------------------------------ helpers for each service

    protected HttpClient Http => _owner.Http;

    protected string? Value(string key) => _owner.Value(Id, key);

    /// <summary>A field's value, or its default; throws with what to do when it is missing.</summary>
    protected string Need(string key)
    {
        var field = Fields.First(f => f.Key == key);
        var v = Value(key);
        if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        if (field.Default is { } d) return d;
        throw new InvalidOperationException($"{Title} is not set up. Add your {Lower(field.Label)} on Connections > Voice services.");
    }

    /// <summary>"API key" stays, "Username" becomes "username".</summary>
    public static string Lower(string label) => label.Length > 1 && char.IsUpper(label[1]) ? label : label.Length > 0 ? char.ToLowerInvariant(label[0]) + label[1..] : label;

    protected string Or(string key) => Value(key)?.Trim() is { Length: > 0 } v ? v : Fields.First(f => f.Key == key).Default ?? "";

    /// <summary>Speed -10..10 as a rate: -10 is half speed, 0 normal, 10 double.</summary>
    protected static double Rate(int speed) => Math.Pow(2, Math.Clamp(speed, -10, 10) / 10.0);

    /// <summary>Speed as a percent change for SSML prosody, like +23% or -50%.</summary>
    protected static string RatePercent(int speed) => $"{(int)Math.Round((Rate(speed) - 1) * 100):+0;-0;+0}%";

    protected static string Xml(string text) => System.Security.SecurityElement.Escape(text) ?? "";

    protected SpeechAudio Audio(byte[] data) => AudioFormats.Read(data, _owner.Decoder, Title);

    protected static StringContent JsonBody(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    /// <summary>Sends a request and returns the body, or throws a message a streamer can act on. The address and keys are never in it.</summary>
    protected async Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new InvalidOperationException($"Could not reach {Title}. Check your internet connection{(ex.StatusCode is null ? "" : $" ({(int)ex.StatusCode})")}."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"{Title} took too long to answer. Try again."); }
        using (response)
        {
            var body = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return body;
            throw new InvalidOperationException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"{Title} turned down your key. Check it on Connections > Voice services.",
                HttpStatusCode.PaymentRequired or HttpStatusCode.TooManyRequests => $"{Title} said you are out of credit or sending too fast ({Said(body)}).",
                HttpStatusCode.NotFound => $"{Title} does not know that voice. Pick it again on Voice > Voices.",
                _ => $"{Title} said no ({(int)response.StatusCode}: {Said(body)}).",
            });
        }
    }

    protected async Task<JsonNode> SendJsonAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = await SendAsync(request, ct).ConfigureAwait(false);
        try { return JsonNode.Parse(body) ?? throw new JsonException(); }
        catch (JsonException) { throw new InvalidOperationException($"{Title} sent an answer Cuetra could not read."); }
    }

    /// <summary>Downloads audio from a link the service gave back.</summary>
    protected async Task<SpeechAudio> DownloadAsync(string? url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            throw new InvalidOperationException($"{Title} sent back no audio.");
        return Audio(await SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), ct).ConfigureAwait(false));
    }

    protected static AuthenticationHeaderValue Basic(string user, string password) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password)));

    /// <summary>The service's own message from an error body, kept short.</summary>
    static string Said(byte[] body)
    {
        var text = Encoding.UTF8.GetString(body).Trim();
        try
        {
            var node = JsonNode.Parse(text);
            var msg = node?["detail"]?["message"] ?? node?["detail"] ?? node?["error"]?["message"] ?? node?["message"] ?? node?["error"];
            if (msg is JsonValue v && v.TryGetValue<string>(out var s)) text = s;
        }
        catch (JsonException) { }
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
        return text.Length == 0 ? "no reason given" : text.Length > 140 ? text[..137] + "..." : text;
    }

    public override string ToString() => Title;
}

/// <summary>
/// Every voice service, their settings in Voice/services.json (no secrets there) and their keys in
/// SecretStore. Voice lists are kept in memory after loading.
/// </summary>
public sealed class VoiceServices
{
    public const string FileName = "services.json";
    readonly string _path;
    readonly SecretStore _secrets;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Dictionary<string, Dictionary<string, string>> _values;
    readonly Dictionary<string, IReadOnlyList<EngineVoice>> _voices = new();
    readonly Dictionary<string, string> _problems = new();

    public VoiceServices(string folder, SecretStore secrets, ActivityLog activity, HttpClient? http = null)
    {
        _secrets = secrets;
        _activity = activity;
        Http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, FileName);
        try { _values = AtomicFile.ReadJson<Dictionary<string, Dictionary<string, string>>>(_path) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _values = new();
            activity.Error("voice", $"Voice/{FileName} could not be read ({ex.Message}). Set your voice services up again on Connections > Voice services.");
        }
        All = new VoiceService[]
        {
            new ElevenLabsService(this), new AzureSpeechService(this), new GoogleSpeechService(this), new PollyService(this),
            new TtsMonsterService(this), new UberDuckService(this), new WatsonService(this), new CereProcService(this),
            new AcapelaService(this), new VoiceStudioService(this),
        };
    }

    public IReadOnlyList<VoiceService> All { get; }
    public VoiceService? Find(string id) => All.FirstOrDefault(s => s.Id == id);
    public IReadOnlyList<VoiceService> SetUp => All.Where(s => s.IsSetUp).ToList();

    public HttpClient Http { get; private set; }
    internal void Redirect(HttpClient http) => Http = http;

    /// <summary>Turns MP3 from services into PCM. Set by the desktop app.</summary>
    public IAudioDecoder? Decoder { get; set; }

    public event Action? Changed;
    /// <summary>A service could not load its voices (a bad key, no credits, it is down), with the reason.</summary>
    public event Action<VoiceService, string>? Failed;

    internal string? Value(string service, string key)
    {
        var field = Find(service)?.Fields.FirstOrDefault(f => f.Key == key);
        if (field?.Secret == true) return _secrets.Load(SecretName(service, key));
        lock (_gate) return _values.TryGetValue(service, out var d) && d.TryGetValue(key, out var v) ? v : null;
    }

    /// <summary>True when a secret field has something saved, without reading it out.</summary>
    public bool HasSaved(string service, string key) => !string.IsNullOrEmpty(Value(service, key));

    /// <summary>The plain (not secret) value of a field, for the setup dialog.</summary>
    public string? PlainValue(string service, string key) =>
        Find(service)?.Fields.FirstOrDefault(f => f.Key == key) is { Secret: false } ? Value(service, key) : null;

    static string SecretName(string service, string key) => $"voice-{service}-{key}";

    /// <summary>Saves a service's fields. A secret left empty keeps the one saved.</summary>
    public void Save(string service, IReadOnlyDictionary<string, string?> values)
    {
        var s = Find(service) ?? throw new InvalidOperationException("That voice service is not in Cuetra.");
        lock (_gate)
        {
            var plain = _values.TryGetValue(service, out var d) ? d : _values[service] = new();
            foreach (var f in s.Fields)
            {
                if (!values.TryGetValue(f.Key, out var v)) continue;
                v = v?.Trim();
                if (f.Secret) { if (!string.IsNullOrEmpty(v)) _secrets.Save(SecretName(service, f.Key), v); }
                else if (string.IsNullOrEmpty(v)) plain.Remove(f.Key);
                else plain[f.Key] = v;
            }
            AtomicFile.WriteJson(_path, _values);
            _voices.Remove(service);
            _problems.Remove(service);
        }
        Changed?.Invoke();
    }

    /// <summary>Forgets a service: its settings and its keys.</summary>
    public void Remove(string service)
    {
        var s = Find(service);
        if (s is null) return;
        lock (_gate)
        {
            foreach (var f in s.Fields.Where(f => f.Secret)) _secrets.Delete(SecretName(service, f.Key));
            _values.Remove(service);
            AtomicFile.WriteJson(_path, _values);
            _voices.Remove(service);
            _problems.Remove(service);
        }
        Changed?.Invoke();
    }

    internal IReadOnlyList<EngineVoice> CachedVoices(string service) { lock (_gate) return _voices.GetValueOrDefault(service) ?? Array.Empty<EngineVoice>(); }

    /// <summary>Why the voice list did not load last time, or null.</summary>
    public string? Problem(string service) { lock (_gate) return _problems.GetValueOrDefault(service); }

    /// <summary>Loads a service's voices, which also checks its key. Returns how many; throws with the reason.</summary>
    public async Task<int> RefreshAsync(string service, CancellationToken ct = default)
    {
        var s = Find(service) ?? throw new InvalidOperationException("That voice service is not in Cuetra.");
        try
        {
            var list = await s.LoadVoicesAsync(ct).ConfigureAwait(false);
            lock (_gate) { _voices[service] = list.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList(); _problems.Remove(service); }
            Changed?.Invoke();
            return list.Count;
        }
        catch (InvalidOperationException ex)
        {
            lock (_gate) _problems[service] = ex.Message;
            _activity.Warn("voice", $"{s.Title}: {ex.Message}");
            Changed?.Invoke();
            Failed?.Invoke(s, ex.Message);
            throw;
        }
    }

    /// <summary>Loads the voices of every service that is set up, for when Cuetra starts.</summary>
    public async Task RefreshAllAsync(CancellationToken ct = default)
    {
        foreach (var s in SetUp)
        {
            try { await RefreshAsync(s.Id, ct).ConfigureAwait(false); }
            catch (InvalidOperationException) { }   // already in Activity and on the Services tab
        }
    }
}
