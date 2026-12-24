using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Ai;

/// <summary>
/// Connections > AI assistants > AI replies, saved in UserData/Connections/ai-replies.json: which Claude
/// model answers, the default personality and the longest reply. The Claude API key lives in
/// SecretStore under <see cref="KeyName"/>, never in this file.
/// </summary>
public sealed class AiReplySettings
{
    public const string FileName = "ai-replies.json";
    public const string KeyName = "claude-api-key";
    public const int DefaultLongest = 400;
    /// <summary>Twitch takes 500 characters a message, so a reply never goes past this.</summary>
    public const int MaxLongest = 500;
    public const int MinLongest = 50;

    public const string DefaultPersonalityText =
        "You are the friendly bot in %broadcaster%'s Twitch chat. Answer like a fun regular in chat: short, warm, a little playful. " +
        "Talk to %user% directly. Never pretend to be the streamer. If you do not know something, say so instead of making it up.";

    /// <summary>The models the settings offer, cheapest last. The first is the default.</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> Models = new[]
    {
        ("claude-opus-5-5", "Claude Opus 5.5 (smartest)"),
        ("claude-sonnet-5-5", "Claude Sonnet 5.5 (balanced)"),
        ("claude-haiku-5-5", "Claude Haiku 5.5 (fastest, cheapest)"),
    };

    public string Model { get; set; } = Models[0].Id;
    public string Personality { get; set; } = DefaultPersonalityText;
    public int Longest { get; set; } = DefaultLongest;

    public static AiReplySettings Load(UserDataPaths paths)
    {
        var path = Path.Combine(paths.Connections, FileName);
        if (!File.Exists(path)) return new AiReplySettings();
        return AtomicFile.ReadJson<AiReplySettings>(path) ?? new AiReplySettings();
    }

    public void Save(UserDataPaths paths)
    {
        Directory.CreateDirectory(paths.Connections);
        AtomicFile.WriteJson(Path.Combine(paths.Connections, FileName), this);
    }
}

public sealed record AiAnswer(string Text, int InputTokens, int OutputTokens, bool Cut, string Model);

public sealed class AiReplyException(string message) : Exception(message);

/// <summary>
/// Asks Claude for one chat reply: the personality is the system prompt, the viewer's words are the
/// message. Only runs when a recipe asks (the AI reply step or Try it), so tokens are spent on purpose.
/// </summary>
public sealed class AiReplies
{
    public const string DefaultEndpoint = "https://api.anthropic.com/v1/messages";
    HttpClient _http;
    readonly SecretStore _secrets;
    readonly UserDataPaths _paths;
    string _endpoint;

    /// <summary>Tests point this at a fake Claude.</summary>
    internal void Redirect(HttpClient http, string endpoint) { _http = http; _endpoint = endpoint; }

    public AiReplies(UserDataPaths paths, SecretStore secrets, HttpClient? http = null, string? endpoint = null)
    {
        _paths = paths;
        _secrets = secrets;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _endpoint = endpoint ?? DefaultEndpoint;
        Settings = AiReplySettings.Load(paths);
    }

    public AiReplySettings Settings { get; private set; }
    public void Save(AiReplySettings settings) { settings.Save(_paths); Settings = settings; }

    public bool HasKey => !string.IsNullOrEmpty(_secrets.Load(AiReplySettings.KeyName));
    public void SetKey(string key) { if (string.IsNullOrWhiteSpace(key)) _secrets.Delete(AiReplySettings.KeyName); else _secrets.Save(AiReplySettings.KeyName, key.Trim()); }

    /// <summary>Asks once. The reply is held to <paramref name="longest"/> characters, cut at the last full sentence.</summary>
    public async Task<AiAnswer> AskAsync(string personality, string question, int longest, string? model = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new AiReplyException("There is nothing to answer: the question came out empty.");
        longest = Math.Clamp(longest, AiReplySettings.MinLongest, AiReplySettings.MaxLongest);
        var system = personality.Trim() + $"\n\nReply in plain text for a Twitch chat message, no markdown. Keep the whole reply under {longest} characters.";
        var (reply, inTokens, outTokens, used) = await CallAsync(system, question, model, ct).ConfigureAwait(false);
        var clean = Flatten(reply);
        var cut = CutToLength(clean, longest);
        return new AiAnswer(cut, inTokens, outTokens, cut.Length < clean.Length, used);
    }

    /// <summary>The most an Ask AI answer can be, in characters. It goes into a variable, not straight to chat.</summary>
    public const int MaxAnswer = 4000;

    /// <summary>
    /// Asks Claude for text that goes into a variable (Ask AI, Summarize chat, Moderate): line
    /// breaks are kept, markdown bold is dropped, and the answer is cut to <paramref name="longest"/>.
    /// </summary>
    public async Task<AiAnswer> CompleteAsync(string instructions, string prompt, int longest, string? model = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(prompt)) throw new AiReplyException("There is nothing to ask: the prompt came out empty.");
        longest = Math.Clamp(longest, 1, MaxAnswer);
        var system = (instructions.Trim().Length > 0 ? instructions.Trim() + "\n\n" : "") + $"Answer in plain text, no markdown. Keep the whole answer under {longest} characters.";
        var (reply, inTokens, outTokens, used) = await CallAsync(system, prompt, model, ct).ConfigureAwait(false);
        var clean = reply.Replace("**", "").Replace("__", "").Replace("\r\n", "\n").Trim();
        var cut = CutTo(clean, longest);
        return new AiAnswer(cut, inTokens, outTokens, cut.Length < clean.Length, used);
    }

    /// <summary>One Messages API call. Returns the answer's text blocks joined, the token counts and the model that answered.</summary>
    async Task<(string Text, int In, int Out, string Model)> CallAsync(string system, string user, string? model, CancellationToken ct)
    {
        var key = _secrets.Load(AiReplySettings.KeyName);
        if (string.IsNullOrEmpty(key))
            throw new AiReplyException("AI steps need a Claude API key. Paste one on Connections > AI assistants > AI replies.");
        model ??= Settings.Model;

        var body = new JsonObject
        {
            ["model"] = model,
            // Room for a short think and the answer; the length itself is held by the prompt and the cut.
            ["max_tokens"] = 2000,
            ["output_config"] = new JsonObject { ["effort"] = "low" },
            // The instructions are the same every time, so they are cached when long enough to count.
            ["system"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = system, ["cache_control"] = new JsonObject { ["type"] = "ephemeral" } }),
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user }),
        };
        // A refused request gets one more go on Anthropic's recommended fallback model. Haiku has none.
        var fallback = !model.Contains("haiku", StringComparison.OrdinalIgnoreCase);
        if (fallback) body["fallbacks"] = "default";
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Add("x-api-key", key);
        request.Headers.Add("anthropic-version", "2026-10-21");
        if (fallback) request.Headers.Add("anthropic-beta", "server-side-fallback-2026-07-01");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AiReplyException("Claude took longer than a minute to answer. Try again."); }
        catch (HttpRequestException ex) { throw new AiReplyException($"Could not reach Claude ({ex.Message}). Check the internet connection."); }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            JsonNode? json = null;
            try { json = JsonNode.Parse(text); } catch (JsonException) { }
            if (!response.IsSuccessStatusCode) throw new AiReplyException(Explain(response.StatusCode, json?["error"]?["type"]?.GetValue<string>(), json?["error"]?["message"]?.GetValue<string>()));
            if (json is null) throw new AiReplyException("Claude sent back something Cuetra could not read.");

            var stop = json["stop_reason"]?.GetValue<string>();
            if (stop == "refusal") throw new AiReplyException("Claude chose not to answer this one. Nothing was sent.");
            var reply = string.Join("\n", (json["content"] as JsonArray ?? new JsonArray())
                .Where(b => b?["type"]?.GetValue<string>() == "text")
                .Select(b => b!["text"]!.GetValue<string>().Trim())).Trim();
            if (reply.Length == 0)
                throw new AiReplyException(stop == "max_tokens" ? "Claude ran out of room before it answered. Try a shorter question or personality." : "Claude answered with nothing to say.");
            var usage = json["usage"];
            return (reply, (usage?["input_tokens"]?.GetValue<int>() ?? 0) + (usage?["cache_read_input_tokens"]?.GetValue<int>() ?? 0),
                usage?["output_tokens"]?.GetValue<int>() ?? 0, json["model"]?.GetValue<string>() ?? model);
        }
    }

    static string Explain(HttpStatusCode status, string? type, string? message) => (int)status switch
    {
        401 => "Claude did not accept the API key. Paste a new one on Connections > AI assistants > AI replies.",
        403 => $"Claude says this key may not do that: {message}",
        402 => "Your Claude account is out of credits. Add some under Billing at console.anthropic.com.",
        429 => "Claude says too many requests right now. Wait a minute and try again.",
        529 or 503 => "Claude is busy right now. Try again in a moment.",
        >= 500 => "Claude had a problem on its side. Try again in a moment.",
        _ when message?.Contains("credit balance", StringComparison.OrdinalIgnoreCase) == true => "Your Claude account is out of credits. Add some under Billing at console.anthropic.com.",
        _ => $"Claude turned the request down: {message ?? type ?? status.ToString()}",
    };

    /// <summary>One line, like a chat message: no line breaks, no markdown bold or headings.</summary>
    internal static string Flatten(string text)
    {
        var s = text.Replace("**", "").Replace("__", "").Replace("\r", " ").Replace("\n", " ");
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Trim();
    }

    /// <summary>Fits a reply into <paramref name="limit"/> characters: at the last full sentence, else the last word with "...".</summary>
    public static string CutToLength(string text, int limit) => CutTo(text, Math.Clamp(limit, 1, AiReplySettings.MaxLongest));

    static string CutTo(string text, int limit)
    {
        if (text.Length <= limit) return text;
        var head = text[..limit];
        var end = head.LastIndexOfAny(new[] { '.', '!', '?' });
        if (end >= limit / 3) return head[..(end + 1)].Trim();
        var space = head[..(limit - 3)].LastIndexOf(' ');
        return (space > 0 ? head[..space] : head[..(limit - 3)]).TrimEnd(',', ';', ':', ' ') + "...";
    }
}
