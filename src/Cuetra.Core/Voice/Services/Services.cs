using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cuetra.Core.Voice.Services;

// The voice services Yaploq had, the same calls it made. Each asks for WAV or raw PCM where the
// service offers it, so MP3 decoding is only needed for UberDuck and TTS.Monster links.

static class J
{
    public static string S(JsonNode? n, string key) => n?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    public static IEnumerable<JsonNode> Items(JsonNode? n) => (n as JsonArray)?.OfType<JsonNode>() ?? Enumerable.Empty<JsonNode>();
}

public sealed class ElevenLabsService(VoiceServices owner) : VoiceService(owner)
{
    public const string Base = "https://api.elevenlabs.io";
    public override string Id => "elevenlabs";
    public override string Title => "ElevenLabs";
    public override string KeyUrl => "https://elevenlabs.io/app/settings/api-keys";
    public override IReadOnlyList<ServiceField> Fields { get; } = [new("key", "API key", Secret: true)];

    HttpRequestMessage Req(HttpMethod m, string path)
    {
        var r = new HttpRequestMessage(m, Base + path);
        r.Headers.Add("xi-api-key", Need("key"));
        return r;
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var data = await SendJsonAsync(Req(HttpMethod.Get, "/v1/voices"), ct).ConfigureAwait(false);
        return J.Items(data["voices"]).Where(v => J.S(v, "voice_id").Length > 0)
            .Select(v => new EngineVoice(J.S(v, "voice_id"), J.S(v, "name") is { Length: > 0 } n ? n : J.S(v, "voice_id"), J.S(v["labels"], "accent"))).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var r = Req(HttpMethod.Post, $"/v1/text-to-speech/{Uri.EscapeDataString(voice.EngineVoice)}?output_format=pcm_16000");
        r.Content = JsonBody(new
        {
            text,
            model_id = "eleven_multilingual_v2",
            voice_settings = new { stability = 0.5, similarity_boost = 0.75, style = 0.0, speed = Math.Clamp(Rate(voice.Speed), 0.7, 1.2) },
        });
        var pcm = await SendAsync(r, ct).ConfigureAwait(false);
        return AudioFormats.IsWav(pcm) ? Audio(pcm) : new SpeechAudio(pcm[..(pcm.Length & ~1)], 16000, 1, 16);
    }
}

public sealed class AzureSpeechService(VoiceServices owner) : VoiceService(owner)
{
    public override string Id => "azure";
    public override string Title => "Azure Speech";
    public override string KeyUrl => "https://portal.azure.com/#create/Microsoft.CognitiveServicesSpeechServices";
    public override bool HasPitch => true;
    public override IReadOnlyList<ServiceField> Fields { get; } =
        [new("key", "Key", Secret: true), new("region", "Region", Default: "eastus", Hint: "Like eastus or westeurope")];

    string Host => $"https://{Uri.EscapeDataString(Or("region"))}.tts.speech.microsoft.com";

    HttpRequestMessage Req(HttpMethod m, string path)
    {
        var r = new HttpRequestMessage(m, Host + path);
        r.Headers.Add("Ocp-Apim-Subscription-Key", Need("key"));
        r.Headers.UserAgent.ParseAdd("Cuetra");
        return r;
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var data = await SendJsonAsync(Req(HttpMethod.Get, "/cognitiveservices/voices/list"), ct).ConfigureAwait(false);
        return J.Items(data).Where(v => J.S(v, "ShortName").Length > 0).Select(v =>
        {
            var locale = J.S(v, "Locale");
            var name = J.S(v, "LocalName") is { Length: > 0 } n ? n : J.S(v, "ShortName");
            return new EngineVoice(J.S(v, "ShortName"), locale.Length > 0 ? $"{name} ({locale})" : name, locale);
        }).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var parts = voice.EngineVoice.Split('-');
        var locale = parts.Length >= 2 ? parts[0] + "-" + parts[1] : "en-US";
        var ssml = $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='{Xml(locale)}'><voice name='{Xml(voice.EngineVoice)}'>" +
                   $"<prosody rate='{RatePercent(voice.Speed)}' pitch='{Math.Clamp(voice.Pitch, -10, 10) * 5:+0;-0;+0}%'>{Xml(text)}</prosody></voice></speak>";
        var r = Req(HttpMethod.Post, "/cognitiveservices/v1");
        r.Headers.Add("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
        r.Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml");
        return Audio(await SendAsync(r, ct).ConfigureAwait(false));
    }
}

public sealed class GoogleSpeechService(VoiceServices owner) : VoiceService(owner)
{
    public const string Base = "https://texttospeech.googleapis.com/v1";
    public override string Id => "google";
    public override string Title => "Google Cloud";
    public override string KeyUrl => "https://console.cloud.google.com/apis/library/texttospeech.googleapis.com";
    public override bool HasPitch => true;
    public override IReadOnlyList<ServiceField> Fields { get; } =
    [
        new("key", "API key", Secret: true, Optional: true),
        new("account", "Service account file", Optional: true, Hint: "Or a service account .json file instead of a key"),
    ];

    public override bool IsSetUp => !string.IsNullOrWhiteSpace(Value("key")) || !string.IsNullOrWhiteSpace(Value("account"));

    string? _token;
    DateTimeOffset _tokenUntil;
    readonly SemaphoreSlim _tokenGate = new(1, 1);

    async Task<HttpRequestMessage> ReqAsync(HttpMethod m, string path, CancellationToken ct)
    {
        var r = new HttpRequestMessage(m, Base + path);
        if (Value("key") is { Length: > 0 } key) r.Headers.Add("X-Goog-Api-Key", key.Trim());
        else if (Value("account") is { Length: > 0 } file) r.Headers.Authorization = new("Bearer", await TokenAsync(file.Trim(), ct).ConfigureAwait(false));
        else throw new InvalidOperationException($"{Title} is not set up. Add an API key on Connections > Voice services.");
        return r;
    }

    /// <summary>A service account signs in with a signed note (JWT), traded for an hour-long token.</summary>
    async Task<string> TokenAsync(string file, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_token is not null && DateTimeOffset.UtcNow < _tokenUntil) return _token;
            JsonNode account;
            try { account = JsonNode.Parse(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)) ?? throw new JsonException(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                throw new InvalidOperationException($"{Title}: the service account file could not be read ({Path.GetFileName(file)}). Pick it again on Connections > Voice services.");
            }
            var email = J.S(account, "client_email");
            var pem = J.S(account, "private_key");
            var tokenUri = J.S(account, "token_uri") is { Length: > 0 } u ? u : "https://oauth2.googleapis.com/token";
            if (email.Length == 0 || pem.Length == 0) throw new InvalidOperationException($"{Title}: that file is not a service account key. Download a JSON key for the service account.");
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var head = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
            var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new { iss = email, scope = "https://www.googleapis.com/auth/cloud-platform", aud = tokenUri, iat = now, exp = now + 3600 }));
            using var rsa = System.Security.Cryptography.RSA.Create();
            try { rsa.ImportFromPem(pem); }
            catch (ArgumentException) { throw new InvalidOperationException($"{Title}: the service account key in that file could not be read."); }
            var sig = B64(rsa.SignData(Encoding.ASCII.GetBytes(head + "." + claims), System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1));
            var r = new HttpRequestMessage(HttpMethod.Post, tokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = head + "." + claims + "." + sig }),
            };
            var data = await SendJsonAsync(r, ct).ConfigureAwait(false);
            _token = J.S(data, "access_token") is { Length: > 0 } t ? t : throw new InvalidOperationException($"{Title} did not sign the service account in.");
            _tokenUntil = DateTimeOffset.UtcNow.AddMinutes(50);
            return _token;
        }
        finally { _tokenGate.Release(); }
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var data = await SendJsonAsync(await ReqAsync(HttpMethod.Get, "/voices", ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        return J.Items(data["voices"]).Where(v => J.S(v, "name").Length > 0).Select(v =>
        {
            var lang = (v["languageCodes"] as JsonArray)?.FirstOrDefault()?.GetValue<string>() ?? "en-US";
            return new EngineVoice(J.S(v, "name") + "|" + lang, J.S(v, "name"), lang);
        }).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var parts = voice.EngineVoice.Split('|', 2);
        var lang = parts.Length > 1 ? parts[1] : parts[0].Split('-') is { Length: >= 2 } p ? p[0] + "-" + p[1] : "en-US";
        var r = await ReqAsync(HttpMethod.Post, "/text:synthesize", ct).ConfigureAwait(false);
        r.Content = JsonBody(new
        {
            input = new { text },
            voice = new { languageCode = lang, name = parts[0] },
            audioConfig = new { audioEncoding = "LINEAR16", sampleRateHertz = 24000, speakingRate = Rate(voice.Speed), pitch = Math.Clamp(voice.Pitch, -10, 10) * 2.0 },
        });
        var data = await SendJsonAsync(r, ct).ConfigureAwait(false);
        var b64 = J.S(data, "audioContent");
        if (b64.Length == 0) throw new InvalidOperationException($"{Title} sent back no audio.");
        var bytes = Convert.FromBase64String(b64);
        return AudioFormats.IsWav(bytes) ? Audio(bytes) : new SpeechAudio(bytes[..(bytes.Length & ~1)], 24000, 1, 16);
    }
}

public sealed class PollyService(VoiceServices owner) : VoiceService(owner)
{
    public override string Id => "polly";
    public override string Title => "Amazon Polly";
    public override string KeyUrl => "https://console.aws.amazon.com/iam/home#/security_credentials";
    public override IReadOnlyList<ServiceField> Fields { get; } =
    [
        new("access", "Access key ID", Secret: true),
        new("secret", "Secret access key", Secret: true),
        new("region", "Region", Default: "us-east-1", Hint: "Like us-east-1"),
        new("session", "Session token", Secret: true, Optional: true),
    ];

    /// <summary>Overridable in tests so the signing date is fixed.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    string Region => Or("region");
    string Host => $"polly.{Region}.amazonaws.com";

    HttpRequestMessage Signed(HttpMethod m, string path, string query, byte[] body)
    {
        var r = new HttpRequestMessage(m, $"https://{Host}{path}{(query.Length > 0 ? "?" + query : "")}");
        if (body.Length > 0 || m == HttpMethod.Post) { r.Content = new ByteArrayContent(body); r.Content.Headers.ContentType = new("application/json"); }
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["host"] = Host };
        if (r.Content is not null) headers["content-type"] = "application/json";
        if (Value("session") is { Length: > 0 } token) { headers["x-amz-security-token"] = token.Trim(); r.Headers.Add("X-Amz-Security-Token", token.Trim()); }
        var auth = AwsSigV4.Sign(m.Method, path, query, headers, body, Need("access"), Need("secret"), Region, "polly", Now(), out var amzDate);
        r.Headers.Add("X-Amz-Date", amzDate);
        r.Headers.TryAddWithoutValidation("Authorization", auth);
        return r;
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var list = new List<EngineVoice>();
        string? next = null;
        do
        {
            var query = next is null ? "" : "NextToken=" + AwsSigV4.Encode(next);
            var data = await SendJsonAsync(Signed(HttpMethod.Get, "/v1/voices", query, []), ct).ConfigureAwait(false);
            foreach (var v in J.Items(data["Voices"]))
            {
                var engines = (v["SupportedEngines"] as JsonArray)?.Select(e => e?.GetValue<string>() ?? "").ToList() ?? new() { "standard" };
                var engine = engines.Contains("neural") ? "neural" : engines.FirstOrDefault() ?? "standard";
                var lang = J.S(v, "LanguageCode");
                list.Add(new EngineVoice(J.S(v, "Id") + "|" + engine, $"{J.S(v, "Name")} ({lang}, {engine})", lang));
            }
            next = J.S(data, "NextToken") is { Length: > 0 } t ? t : null;
        } while (next is not null && list.Count < 2000);
        return list;
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var parts = voice.EngineVoice.Split('|', 2);
        var body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            ["VoiceId"] = parts[0],
            ["Engine"] = parts.Length > 1 ? parts[1] : "standard",
            ["OutputFormat"] = "pcm",
            ["SampleRate"] = "16000",
            ["TextType"] = voice.Speed == 0 ? "text" : "ssml",
            ["Text"] = voice.Speed == 0 ? text : $"<speak><prosody rate=\"{(int)Math.Round(Rate(voice.Speed) * 100)}%\">{Xml(text)}</prosody></speak>",
        });
        var pcm = await SendAsync(Signed(HttpMethod.Post, "/v1/speech", "", body), ct).ConfigureAwait(false);
        return new SpeechAudio(pcm[..(pcm.Length & ~1)], 16000, 1, 16);
    }
}

/// <summary>AWS Signature Version 4, for Amazon Polly without the AWS SDK.</summary>
public static class AwsSigV4
{
    public static string Encode(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var c = (char)b;
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.' or '~') sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }

    static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    static byte[] Hmac(byte[] key, string data) => System.Security.Cryptography.HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    /// <summary>The Authorization header value. Headers are lower-case names; the query is already encoded.</summary>
    public static string Sign(string method, string path, string query, IReadOnlyDictionary<string, string> headers, byte[] body,
        string accessKey, string secretKey, string region, string service, DateTime utc, out string amzDate)
    {
        amzDate = utc.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var date = amzDate[..8];
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in headers) all[k.ToLowerInvariant()] = v.Trim();
        all["x-amz-date"] = amzDate;
        var sortedQuery = string.Join("&", query.Split('&', StringSplitOptions.RemoveEmptyEntries).OrderBy(p => p, StringComparer.Ordinal));
        var signed = string.Join(";", all.Keys);
        var canonical = $"{method}\n{path}\n{sortedQuery}\n{string.Concat(all.Select(h => $"{h.Key}:{h.Value}\n"))}\n{signed}\n{Hex(System.Security.Cryptography.SHA256.HashData(body))}";
        var scope = $"{date}/{region}/{service}/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date), region), service), "aws4_request");
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signed}, Signature={Hex(Hmac(key, toSign))}";
    }
}

public sealed class TtsMonsterService(VoiceServices owner) : VoiceService(owner)
{
    public const string Official = "https://api.console.tts.monster";
    public const string Functions = "https://us-central1-tts-monster.cloudfunctions.net";
    public const string Wutface = "https://wutface.tts.monster/";
    public override string Id => "ttsmonster";
    public override string Title => "TTS.Monster";
    public override string KeyUrl => "https://console.tts.monster";
    public override IReadOnlyList<ServiceField> Fields { get; } =
    [
        new("token", "API token", Secret: true, Optional: true),
        new("overlay", "Overlay link", Secret: true, Optional: true, Hint: "Or your TTS.Monster overlay link instead of a token"),
    ];

    public override bool IsSetUp => !string.IsNullOrWhiteSpace(Value("token")) || Overlay() is not null;

    (string User, string Key)? Overlay()
    {
        var link = Value("overlay")?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(link)) return null;
        var path = Uri.TryCreate(link, UriKind.Absolute, out var u) ? u.AbsolutePath : link;
        var segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segs.Length >= 2 ? (segs[^2], segs[^1]) : null;
    }

    string Token() => Value("token")?.Trim() is { Length: > 0 } t ? t
        : throw new InvalidOperationException($"{Title} is not set up. Add your API token or overlay link on Connections > Voice services.");

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var list = new List<EngineVoice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string id, string name, string lang) { if (id.Length > 0 && seen.Add(id)) list.Add(new EngineVoice(id, name, lang)); }
        if (Overlay() is { } o)
        {
            var data = await SendJsonAsync(new HttpRequestMessage(HttpMethod.Post, Wutface) { Content = JsonBody(new { userId = o.User, apiKey = o.Key }) }, ct).ConfigureAwait(false);
            static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
            foreach (var v in J.Items(data["message"]?["voices"])) { var n = v.ToString(); Add(n, Cap(n), "en-US"); }
            foreach (var v in J.Items(data["message"]?["customVoices"])) { var n = v is JsonObject ? J.S(v, "name") : v.ToString(); Add(n, Cap(n) + " (custom)", "en-US"); }
            return list;
        }
        var r = new HttpRequestMessage(HttpMethod.Post, Official + "/voices") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        r.Headers.TryAddWithoutValidation("Authorization", Token());
        var d = await SendJsonAsync(r, ct).ConfigureAwait(false);
        foreach (var (group, custom) in new[] { ("voices", false), ("customVoices", true) })
            foreach (var v in J.Items(d[group]))
            {
                var lang = J.S(v, "metadata").Split('|')[0];
                Add(J.S(v, "voice_id"), (J.S(v, "name") is { Length: > 0 } n ? n : J.S(v, "voice_id")) + (custom ? " (custom)" : ""), lang.Length > 0 ? lang : "en-US");
            }
        return list;
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        if (Overlay() is { } o)
        {
            var data = await SendJsonAsync(new HttpRequestMessage(HttpMethod.Post, Functions + "/generateTTS")
            {
                Content = JsonBody(new { data = new { userId = o.User, key = o.Key, ai = true, message = $"{voice.EngineVoice}: {text}", details = new { provider = "Cuetra" } } }),
            }, ct).ConfigureAwait(false);
            return await DownloadAsync(J.S(data["data"], "link"), ct).ConfigureAwait(false);
        }
        var r = new HttpRequestMessage(HttpMethod.Post, Official + "/generate") { Content = JsonBody(new { voice_id = voice.EngineVoice, message = text, return_usage = false }) };
        r.Headers.TryAddWithoutValidation("Authorization", Token());
        var d = await SendJsonAsync(r, ct).ConfigureAwait(false);
        return await DownloadAsync(J.S(d, "url"), ct).ConfigureAwait(false);
    }
}

public sealed class UberDuckService(VoiceServices owner) : VoiceService(owner)
{
    public const string Base = "https://api.uberduck.ai";
    public override string Id => "uberduck";
    public override string Title => "UberDuck";
    public override string KeyUrl => "https://app.uberduck.ai/account/manage";
    public override IReadOnlyList<ServiceField> Fields { get; } = [new("key", "API key", Secret: true)];

    HttpRequestMessage Req(HttpMethod m, string path)
    {
        var r = new HttpRequestMessage(m, Base + path);
        r.Headers.Authorization = new("Bearer", Need("key"));
        return r;
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var data = await SendJsonAsync(Req(HttpMethod.Get, "/v1/voices"), ct).ConfigureAwait(false);
        var items = data is JsonArray ? data : data["voices"];
        return J.Items(items).Select(v => (Id: J.S(v, "uuid") is { Length: > 0 } u ? u : J.S(v, "name"), v)).Where(x => x.Id.Length > 0)
            .Select(x => new EngineVoice(x.Id, J.S(x.v, "display_name") is { Length: > 0 } d ? d : J.S(x.v, "name") is { Length: > 0 } n ? n : x.Id,
                J.S(x.v, "language") is { Length: > 0 } l ? l : "en-US")).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var r = Req(HttpMethod.Post, "/v1/text-to-speech");
        r.Content = JsonBody(new { text, voice = voice.EngineVoice });
        var data = await SendJsonAsync(r, ct).ConfigureAwait(false);
        return await DownloadAsync(J.S(data, "audio_url"), ct).ConfigureAwait(false);
    }
}

public sealed class WatsonService(VoiceServices owner) : VoiceService(owner)
{
    public override string Id => "watson";
    public override string Title => "IBM Watson";
    public override string KeyUrl => "https://cloud.ibm.com/catalog/services/text-to-speech";
    public override bool HasPitch => true;
    public override IReadOnlyList<ServiceField> Fields { get; } =
        [new("key", "API key", Secret: true), new("url", "Service URL", Hint: "From your Watson service's Manage page")];

    HttpRequestMessage Req(HttpMethod m, string pathAndQuery)
    {
        var root = Need("url").TrimEnd('/');
        if (!Uri.TryCreate(root, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException($"{Title}: the service URL should start with https://. Copy it from your Watson service's Manage page.");
        var r = new HttpRequestMessage(m, root + pathAndQuery);
        r.Headers.Authorization = Basic("apikey", Need("key"));
        return r;
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var data = await SendJsonAsync(Req(HttpMethod.Get, "/v1/voices"), ct).ConfigureAwait(false);
        return J.Items(data["voices"]).Where(v => J.S(v, "name").Length > 0).Select(v => new EngineVoice(J.S(v, "name"), J.S(v, "name"), J.S(v, "language"))).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var q = "/v1/synthesize?voice=" + Uri.EscapeDataString(voice.EngineVoice);
        if (voice.Speed != 0) q += "&rate_percentage=" + (int)Math.Round((Rate(voice.Speed) - 1) * 100);
        if (voice.Pitch != 0) q += "&pitch_percentage=" + Math.Clamp(voice.Pitch, -10, 10) * 5;
        var r = Req(HttpMethod.Post, q);
        r.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("audio/wav"));
        r.Content = JsonBody(new { text });
        return Audio(await SendAsync(r, ct).ConfigureAwait(false));
    }
}

public sealed class CereProcService(VoiceServices owner) : VoiceService(owner)
{
    public const string Base = "https://api.cerevoice.com";
    public override string Id => "cereproc";
    public override string Title => "CereProc";
    public override string KeyUrl => "https://www.cereproc.com/en/products/cloud";
    public override IReadOnlyList<ServiceField> Fields { get; } =
        [new("user", "Username"), new("password", "Password", Secret: true)];

    string? _token;
    readonly SemaphoreSlim _gate = new(1, 1);

    async Task<string> TokenAsync(bool fresh, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_token is not null && !fresh) return _token;
            var r = new HttpRequestMessage(HttpMethod.Get, Base + "/v2/auth");
            r.Headers.Authorization = Basic(Need("user"), Need("password"));
            var data = await SendJsonAsync(r, ct).ConfigureAwait(false);
            return _token = J.S(data, "access_token") is { Length: > 0 } t ? t : throw new InvalidOperationException($"{Title} did not sign you in. Check your username and password.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>Signs in once and keeps the token; signs in again when it has run out.</summary>
    async Task<byte[]> AuthedAsync(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var r = make();
            r.Headers.Authorization = new("Bearer", await TokenAsync(attempt > 0, ct).ConfigureAwait(false));
            try { return await SendAsync(r, ct).ConfigureAwait(false); }
            catch (InvalidOperationException ex) when (attempt == 0 && ex.Message.Contains("turned down", StringComparison.Ordinal)) { }
        }
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var body = await AuthedAsync(() => new HttpRequestMessage(HttpMethod.Get, Base + "/v2/voices"), ct).ConfigureAwait(false);
        JsonNode? data;
        try { data = JsonNode.Parse(body); } catch (JsonException) { throw new InvalidOperationException($"{Title} sent an answer Cuetra could not read."); }
        var items = data is JsonArray ? data : data?["voices"];
        return J.Items(items).Where(v => J.S(v, "name").Length > 0).Select(v =>
        {
            var lang = (J.S(v, "language_iso") is { Length: > 0 } l ? l : "en") + "-" + (J.S(v, "country_iso") is { Length: > 0 } c ? c : "GB");
            return new EngineVoice(J.S(v, "name"), $"{J.S(v, "name")} ({lang})", lang);
        }).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var ssml = $"<speak xmlns=\"http://www.w3.org/2001/10/synthesis\"><prosody rate=\"{(int)Math.Round(Rate(voice.Speed) * 100)}%\">{Xml(text)}</prosody></speak>";
        var url = $"{Base}/v2/speak?voice={Uri.EscapeDataString(voice.EngineVoice)}&audio_format=wav";
        return Audio(await AuthedAsync(() => new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(ssml, Encoding.UTF8, "application/xml") }, ct).ConfigureAwait(false));
    }
}

public sealed class AcapelaService(VoiceServices owner) : VoiceService(owner)
{
    public const string Base = "https://vaas.acapela-cloud.com";
    public override string Id => "acapela";
    public override string Title => "Acapela";
    public override string KeyUrl => "https://www.acapela-group.com/voices/acapela-cloud/";
    public override bool TypedVoices => true;
    public override IReadOnlyList<ServiceField> Fields { get; } =
    [
        new("account", "Account"), new("password", "Password", Secret: true),
        new("app", "Application name", Default: "Cuetra", Optional: true),
        new("voices", "Voices", Optional: true, Hint: "Voice ids from your account, like ryan22k, comma between"),
    ];

    /// <summary>Acapela has no voice list to ask for, so the voices are the ones typed in setup.</summary>
    public override Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        _ = Need("account"); _ = Need("password");
        IReadOnlyList<EngineVoice> list = (Value("voices") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(v => new EngineVoice(v, v, "")).ToList();
        return Task.FromResult(list);
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["req_loginID"] = Need("account"), ["req_passwd"] = Need("password"), ["req_vers"] = "2", ["req_snd_id"] = Or("app"),
            ["req_voice"] = voice.EngineVoice, ["req_text"] = text, ["req_spd"] = Math.Clamp((int)Math.Round(Rate(voice.Speed) * 100), 60, 240).ToString(),
            ["req_vct"] = "100", ["req_vol"] = "100", ["req_snd_type"] = "WAV",
        };
        var body = Encoding.UTF8.GetString(await SendAsync(new HttpRequestMessage(HttpMethod.Post, Base + "/Services/Synthesizer") { Content = new FormUrlEncodedContent(form) }, ct).ConfigureAwait(false));
        // The answer is JSON or a form string like res=OK&snd_url=...
        string? url = null, error = null;
        try { var n = JsonNode.Parse(body); url = J.S(n, "snd_url"); error = J.S(n, "err_msg"); }
        catch (JsonException)
        {
            foreach (var pair in body.Split('&'))
            {
                var kv = pair.Split('=', 2);
                if (kv.Length != 2) continue;
                if (kv[0] == "snd_url") url = WebUtility.UrlDecode(kv[1]);
                if (kv[0] == "err_msg") error = WebUtility.UrlDecode(kv[1]);
            }
        }
        if (string.IsNullOrEmpty(url)) throw new InvalidOperationException($"{Title} said no ({(string.IsNullOrEmpty(error) ? "no reason given" : error)}).");
        return await DownloadAsync(url, ct).ConfigureAwait(false);
    }
}

/// <summary>A local voice server like VoiceStudio. It speaks the OpenAI speech format, so OpenAI-style servers work too.</summary>
public sealed class VoiceStudioService(VoiceServices owner) : VoiceService(owner)
{
    public override string Id => "voicestudio";
    public override string Title => "VoiceStudio";
    public override string KeyUrl => "";
    public override IReadOnlyList<ServiceField> Fields { get; } =
    [
        new("url", "Address", Default: "http://127.0.0.1:3900"),
        new("key", "Key", Secret: true, Optional: true),
    ];

    /// <summary>Set up once its address is saved, since the default only helps when the server runs there.</summary>
    public override bool IsSetUp => !string.IsNullOrWhiteSpace(Value("url"));

    HttpRequestMessage Req(HttpMethod m, string path)
    {
        var root = Or("url").TrimEnd('/');
        if (!Uri.TryCreate(root, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException($"{Title}: the address should look like http://127.0.0.1:3900.");
        var r = new HttpRequestMessage(m, root + path);
        r.Headers.Authorization = new("Bearer", Value("key")?.Trim() is { Length: > 0 } k ? k : "local");
        return r;
    }

    public override async Task<IReadOnlyList<EngineVoice>> LoadVoicesAsync(CancellationToken ct)
    {
        var data = await SendJsonAsync(Req(HttpMethod.Get, "/v1/audio/voices"), ct).ConfigureAwait(false);
        var items = data is JsonArray ? data : data["voices"];
        return J.Items(items).Select(v =>
        {
            if (v is JsonValue) return new EngineVoice(v.ToString(), v.ToString(), "");
            var id = J.S(v, "voice_id") is { Length: > 0 } a ? a : J.S(v, "id") is { Length: > 0 } b ? b : J.S(v, "name");
            return new EngineVoice(id, J.S(v, "name") is { Length: > 0 } n ? n : id, J.S(v, "language"));
        }).Where(v => v.Id.Length > 0).ToList();
    }

    public override async Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct)
    {
        var r = Req(HttpMethod.Post, "/v1/audio/speech");
        r.Content = JsonBody(new { model = "tts-1", voice = voice.EngineVoice.Length > 0 ? voice.EngineVoice : "default", input = text, response_format = "wav", speed = Math.Clamp(Rate(voice.Speed), 0.25, 4.0) });
        return Audio(await SendAsync(r, ct).ConfigureAwait(false));
    }
}
