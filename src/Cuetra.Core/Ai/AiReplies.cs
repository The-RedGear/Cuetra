using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Ai;

/// <summary>
/// Connections > AI services, saved in UserData/Connections/ai-replies.json: which service answers AI
/// steps, each service's model, the saved personalities (one is the default) and the longest reply.
/// Every service's key lives in SecretStore (see <see cref="AiService.SecretName"/>), never in this file.
/// </summary>
public sealed class AiReplySettings
{
    public const string FileName = "ai-replies.json";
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

    /// <summary>Which AI answers in AI steps that do not pick one: <see cref="AiService.Claude"/> or <see cref="AiService.ChatGpt"/>.</summary>
    public string Service { get; set; } = AiService.Claude;

    /// <summary>The OpenAI model ChatGPT answers with. Picked from the account's list once a key is saved.</summary>
    public string OpenAiModel { get; set; } = "";


    /// <summary>The OpenRouter model, like anthropic/claude-sonnet-5.5. Picked from OpenRouter's list after signing in.</summary>
    public string OpenRouterModel { get; set; } = "";

    public int Longest { get; set; } = DefaultLongest;

    /// <summary>The name the first personality gets: the one every new show starts with.</summary>
    public const string FirstName = "Friendly host";

    /// <summary>Saved personalities. AI steps pick one by name; an empty pick means <see cref="Default"/>.</summary>
    public List<AiPersonality> Personalities { get; set; } = new();

    /// <summary>The name of the personality AI reply uses when its step does not pick one.</summary>
    public string Default { get; set; } = "";

    /// <summary>
    /// Files from before saved personalities kept one personality here. <see cref="Normalize"/> moves it
    /// into <see cref="Personalities"/>, so it is never written again.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Personality { get; set; }

    public AiPersonality? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Personalities.FirstOrDefault(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The default personality. There is always one after <see cref="Normalize"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public AiPersonality DefaultPersonality => Find(Default) ?? Personalities.FirstOrDefault() ?? new AiPersonality { Name = FirstName, Text = DefaultPersonalityText };

    /// <summary>
    /// Makes sure there is at least one personality and the default names one of them. An old file's
    /// single personality becomes the first saved one, named <see cref="FirstName"/>.
    /// </summary>
    public AiReplySettings Normalize()
    {
        Personalities.RemoveAll(p => string.IsNullOrWhiteSpace(p.Name));
        if (Personalities.Count == 0)
            Personalities.Add(new AiPersonality { Name = FirstName, Text = string.IsNullOrWhiteSpace(Personality) ? DefaultPersonalityText : Personality.Trim() });
        Personality = null;
        if (Service != AiService.ChatGpt && Service != AiService.OpenRouter) Service = AiService.Claude;
        if (Find(Default) is not { } d) Default = Personalities[0].Name;
        else Default = d.Name;
        return this;
    }

    public static AiReplySettings Load(UserDataPaths paths)
    {
        var path = Path.Combine(paths.Connections, FileName);
        if (!File.Exists(path)) return new AiReplySettings().Normalize();
        return (AtomicFile.ReadJson<AiReplySettings>(path) ?? new AiReplySettings()).Normalize();
    }

    public void Save(UserDataPaths paths)
    {
        Normalize();
        Directory.CreateDirectory(paths.Connections);
        AtomicFile.WriteJson(Path.Combine(paths.Connections, FileName), this);
    }

    /// <summary>A copy, so a change can be made and saved without touching the settings in use.</summary>
    public AiReplySettings Copy() => new()
    {
        Model = Model, Longest = Longest, Default = Default, Service = Service, OpenAiModel = OpenAiModel, OpenRouterModel = OpenRouterModel,
        Personalities = Personalities.Select(p => new AiPersonality { Name = p.Name, Text = p.Text }).ToList(),
    };
}

/// <summary>One saved personality: who the AI is and how it talks. The text takes %variables%.</summary>
public sealed class AiPersonality
{
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed record AiAnswer(string Text, int InputTokens, int OutputTokens, bool Cut, string Model);

/// <summary>The AI services the AI steps can ask. Steps and settings name them in plain words.</summary>
public static class AiService
{
    public const string Claude = "claude";
    public const string ChatGpt = "chatgpt";
    public const string OpenRouter = "openrouter";

    public static string Label(string service) => service switch { ChatGpt => "ChatGPT", OpenRouter => "OpenRouter", _ => "Claude" };

    /// <summary>Every service, in the order Connections > AI services lists them: the easiest first.</summary>
    public static readonly IReadOnlyList<string> All = new[] { OpenRouter, Claude, ChatGpt };

    /// <summary>The one SecretStore name a service's key is saved under. Nothing else holds AI keys.</summary>
    public static string SecretName(string service) => $"ai-service-{service}";

    /// <summary>Where Cuetra kept the key before AI services had one place. <see cref="AiReplies.MoveOldKeys"/> moves them.</summary>
    public static string OldSecretName(string service) => service switch { ChatGpt => "openai-api-key", OpenRouter => "openrouter-api-key", _ => "claude-api-key" };

    /// <summary>
    /// A service as a step names it: Claude, ChatGPT (or OpenAI). Empty or Default is <paramref name="fallback"/>.
    /// Anything else stops with a message.
    /// </summary>
    public static string Parse(string? text, string fallback)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Equals("default", StringComparison.OrdinalIgnoreCase) || t.StartsWith("default ", StringComparison.OrdinalIgnoreCase)) return fallback;
        if (t.Equals("claude", StringComparison.OrdinalIgnoreCase)) return Claude;
        if (t.Equals("chatgpt", StringComparison.OrdinalIgnoreCase) || t.Equals("openai", StringComparison.OrdinalIgnoreCase) || t.Equals("gpt", StringComparison.OrdinalIgnoreCase)) return ChatGpt;
        if (t.Equals("openrouter", StringComparison.OrdinalIgnoreCase)) return OpenRouter;
        throw new AiReplyException($"AI service is \"{t}\". Use Claude, ChatGPT or OpenRouter, or leave it empty for your default.");
    }

    /// <summary>
    /// Whose API key this text is, when it is one whole key and nothing else: <see cref="Claude"/> for
    /// sk-ant-api keys, <see cref="OpenRouter"/> for sk-or- keys, <see cref="ChatGpt"/> for OpenAI's
    /// other sk- keys, else null. Admin keys can not answer AI steps, so they are left alone.
    /// </summary>
    public static string? SpotKey(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length is < 30 or > 400 || !t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        if (t.StartsWith("sk-ant-api", StringComparison.Ordinal)) return Claude;
        if (t.StartsWith("sk-or-", StringComparison.Ordinal)) return OpenRouter;
        if (t.StartsWith("sk-ant-", StringComparison.Ordinal) || t.StartsWith("sk-admin-", StringComparison.Ordinal)) return null;
        return t.StartsWith("sk-", StringComparison.Ordinal) ? ChatGpt : null;
    }

    /// <summary>Where to make a key for the service, opened by Get a key.</summary>
    public static string KeyPage(string service) => service == ChatGpt ? "https://platform.openai.com/api-keys" : "https://console.anthropic.com/settings/keys";
}

public sealed class AiReplyException(string message) : Exception(message)
{
    /// <summary>The service said no to the key itself (wrong, revoked), not that it was busy or out of reach.</summary>
    public bool KeyRejected { get; init; }
}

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

    public const string DefaultOpenAiBase = "https://api.openai.com/v1";
    string _openAiBase = DefaultOpenAiBase;

    /// <summary>Tests point this at a fake OpenAI. <paramref name="baseUrl"/> is the part before /chat/completions.</summary>
    internal void RedirectOpenAi(HttpClient http, string baseUrl) { _http = http; _openAiBase = baseUrl.TrimEnd('/'); }

    public const string DefaultOpenRouterBase = "https://openrouter.ai/api/v1";
    string _openRouterBase = DefaultOpenRouterBase;

    /// <summary>Tests point this at a fake OpenRouter: chat, models and the sign-in's key exchange.</summary>
    internal void RedirectOpenRouter(HttpClient http, string baseUrl) { _http = http; _openRouterBase = baseUrl.TrimEnd('/'); }

    public AiReplies(UserDataPaths paths, SecretStore secrets, HttpClient? http = null, string? endpoint = null)
    {
        _paths = paths;
        _secrets = secrets;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _endpoint = endpoint ?? DefaultEndpoint;
        Settings = AiReplySettings.Load(paths);
    }

    public AiReplySettings Settings { get; private set; }
    public void Save(AiReplySettings settings) { settings.Save(_paths); Settings = settings; Changed?.Invoke(); }

    /// <summary>Raised after the settings are saved, so pages showing the personalities can refresh.</summary>
    public event Action? Changed;

    public const int MaxName = 40;

    /// <summary>
    /// The text of the personality an AI step picked: empty or "default" is the default one. A name that
    /// is not saved stops with a message that lists the saved ones.
    /// </summary>
    public string PersonalityText(string? name)
    {
        var s = Settings;
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Equals("default", StringComparison.OrdinalIgnoreCase)) return s.DefaultPersonality.Text;
        return s.Find(name)?.Text
            ?? throw new AiReplyException($"there is no saved personality called \"{name.Trim()}\". Saved ones: {string.Join(", ", s.Personalities.Select(p => p.Name))}. Add it in Connections > AI services, or pick another.");
    }

    /// <summary>Why a personality name can't be used, or null when it is fine. <paramref name="current"/> is the one being renamed.</summary>
    public string? NameProblem(string name, string? current = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the personality a name.";
        if (name.Length > MaxName) return $"Keep the name under {MaxName} characters.";
        if (name.Contains('%')) return "A personality name can't have % in it, because steps can pick one with a %variable%.";
        if (name.Equals("default", StringComparison.OrdinalIgnoreCase)) return "\"Default\" already means your default personality. Pick another name.";
        if (Settings.Find(name) is { } other && !other.Name.Equals(current ?? "", StringComparison.OrdinalIgnoreCase)) return $"There is already a personality called {other.Name}.";
        return null;
    }

    /// <summary>Adds or changes one personality. A new name for an existing one is a rename.</summary>
    public void SavePersonality(string? current, string name, string text)
    {
        if (NameProblem(name, current) is { } problem) throw new ArgumentException(problem);
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Write the personality first.");
        var s = Settings.Copy();
        var p = s.Find(current);
        if (p is null) s.Personalities.Add(p = new AiPersonality());
        var wasDefault = current is not null && s.Default.Equals(current, StringComparison.OrdinalIgnoreCase);
        p.Name = name.Trim();
        p.Text = text.Trim();
        if (wasDefault) s.Default = p.Name;
        Save(s);
    }

    public void MakeDefault(string name)
    {
        var s = Settings.Copy();
        s.Default = s.Find(name)?.Name ?? throw new ArgumentException($"There is no personality called {name}.");
        Save(s);
    }

    /// <summary>Removes a personality. The default can't be removed: make another the default first.</summary>
    public void DeletePersonality(string name)
    {
        var s = Settings.Copy();
        var p = s.Find(name) ?? throw new ArgumentException($"There is no personality called {name}.");
        if (p.Name.Equals(s.Default, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"{p.Name} is your default personality. Make another one the default first.");
        s.Personalities.Remove(p);
        Save(s);
    }

    // ---- Keys: one store for every AI service, in SecretStore under AiService.SecretName. Every AI step,
    // Try it and the AI services page read keys only through here.

    string? KeyFor(string service) => _secrets.Load(AiService.SecretName(service)) is { Length: > 0 } k ? k : null;
    public bool HasKeyFor(string service) => KeyFor(service) is not null;
    public bool HasKey => HasKeyFor(AiService.Claude);
    public bool HasOpenAiKey => HasKeyFor(AiService.ChatGpt);
    public bool HasOpenRouterKey => HasKeyFor(AiService.OpenRouter);

    /// <summary>Saves the service's key, or deletes it when <paramref name="key"/> is empty.</summary>
    public void SetKeyFor(string service, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) _secrets.Delete(AiService.SecretName(service));
        else _secrets.Save(AiService.SecretName(service), key.Trim());
        Changed?.Invoke();
    }

    /// <summary>The services that have a key, in the order the page lists them.</summary>
    public IReadOnlyList<string> AddedServices => AiService.All.Where(HasKeyFor).ToList();

    /// <summary>
    /// Adds a service: saves its key, and makes it the default when the default can not answer yet (no
    /// key), so the first service a streamer adds just works. True when it became the default.
    /// </summary>
    public bool AddService(string service, string key)
    {
        SetKeyFor(service, key);
        return UseIfNoneAnswers(service);
    }

    /// <summary>Makes <paramref name="service"/> the default when the default has no key. True when it is the default now.</summary>
    public bool UseIfNoneAnswers(string service)
    {
        if (Settings.Service == service) return true;
        if (HasKeyFor(Settings.Service)) return false;
        var s = Settings.Copy();
        s.Service = service;
        Save(s);
        return true;
    }

    /// <summary>
    /// Removes a service's key. When it was the default and another service has a key, that one becomes
    /// the default, so AI steps keep answering. Returns the new default, or null when it did not change.
    /// </summary>
    public string? RemoveService(string service)
    {
        SetKeyFor(service, "");
        if (Settings.Service != service || AddedServices.FirstOrDefault() is not { } next) return null;
        var s = Settings.Copy();
        s.Service = next;
        Save(s);
        return next;
    }

    /// <summary>
    /// Keys saved by Cuetra before AI services had one place (claude-api-key, openai-api-key,
    /// openrouter-api-key) move to the one store, nothing lost. Returns one line per key that moved, for
    /// Activity. A key already in the new place wins; the old copy is then left alone and named.
    /// </summary>
    public IReadOnlyList<(bool Warn, string Text)> MoveOldKeys()
    {
        var said = new List<(bool, string)>();
        foreach (var service in AiService.All)
        {
            var oldName = AiService.OldSecretName(service);
            if (_secrets.Load(oldName) is not { Length: > 0 } old) continue;
            var label = AiService.Label(service);
            if (KeyFor(service) is { } now)
            {
                if (now == old) { _secrets.Delete(oldName); continue; }
                said.Add((true, $"Found an older {label} key next to the one on Connections > AI services. Cuetra uses the one on the page and left the older one in UserData/Secrets/{oldName}."));
                continue;
            }
            _secrets.Save(AiService.SecretName(service), old);
            if (_secrets.Load(AiService.SecretName(service)) != old)
            {
                said.Add((true, $"Could not move your {label} key to AI services. It is still saved under its old name, so nothing is lost. Add it again on Connections > AI services."));
                continue;
            }
            _secrets.Delete(oldName);
            said.Add((false, $"Your saved {label} key moved to Connections > AI services. Nothing to redo: AI steps use it as before."));
        }
        return said;
    }

    /// <summary>
    /// Starts "Sign in with OpenRouter": listens on this PC for OpenRouter to come back, and gives the
    /// address to open in the browser. No app to register and nothing to copy: the streamer signs in
    /// (or makes an account) on OpenRouter's page and Cuetra receives a key paid from their own credits.
    /// </summary>
    public OpenRouterSignIn BeginOpenRouterSignIn(string authorizeUrl = "https://openrouter.ai/auth")
    {
        var loop = Net.OAuthLoopback.Start("OpenRouter", why => new AiReplyException(why));
        var url = $"{authorizeUrl}?callback_url={Uri.EscapeDataString(loop.RedirectUri)}&code_challenge={loop.Challenge}&code_challenge_method=S256"
                  + $"&state={loop.State}&key_label={Uri.EscapeDataString("Cuetra")}";
        return new OpenRouterSignIn(loop, url);
    }

    /// <summary>Waits for the browser to come back, swaps the code for a key and saves it encrypted. The key is never shown or logged.</summary>
    public async Task CompleteOpenRouterSignInAsync(OpenRouterSignIn signIn, CancellationToken ct)
    {
        using (signIn)
        {
            var code = await signIn.Loop.WaitForCodeAsync(ct).ConfigureAwait(false);
            var body = new JsonObject { ["code"] = code, ["code_verifier"] = signIn.Loop.Verifier, ["code_challenge_method"] = "S256" };
            using var request = new HttpRequestMessage(HttpMethod.Post, _openRouterBase + "/auth/keys") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            var json = await SendOpenRouterAsync(request, ct).ConfigureAwait(false);
            var key = json["key"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(key)) throw new AiReplyException("OpenRouter signed you in but sent no key back. Press Sign in with OpenRouter again.");
            SetKeyFor(AiService.OpenRouter, key);
        }
    }

    /// <summary>
    /// The models OpenRouter offers, by id (like anthropic/claude-sonnet-5.5), with the name to show.
    /// Only ones that take text and answer in text.
    /// </summary>
    public async Task<IReadOnlyList<(string Id, string Name)>> OpenRouterModelsAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _openRouterBase + "/models");
        if (KeyFor(AiService.OpenRouter) is { Length: > 0 } key) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var json = await SendOpenRouterAsync(request, ct).ConfigureAwait(false);
        var list = new List<(string, string)>();
        foreach (var m in json["data"] as JsonArray ?? new JsonArray())
        {
            if (m?["id"]?.GetValue<string>() is not { Length: > 0 } id) continue;
            var outputs = m["architecture"]?["output_modalities"] as JsonArray;
            if (outputs is not null && !outputs.Any(o => o?.GetValue<string>() == "text")) continue;
            var name = m["name"]?.GetValue<string>() ?? m["display_name"]?.GetValue<string>() ?? id;
            list.Add((id, name));
        }
        return list.OrderBy(m => m.Item2, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The chat models this OpenAI key can use, newest first. Speech, image, embedding and other
    /// models that can't answer a chat message are left out.
    /// </summary>
    public async Task<IReadOnlyList<string>> OpenAiModelsAsync(CancellationToken ct = default, string? tryKey = null)
    {
        var key = tryKey ?? KeyFor(AiService.ChatGpt);
        if (string.IsNullOrEmpty(key)) throw new AiReplyException("Paste an OpenAI API key first.");
        using var request = new HttpRequestMessage(HttpMethod.Get, _openAiBase + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var json = await SendOpenAiAsync(request, ct).ConfigureAwait(false);
        return (json["data"] as JsonArray ?? new JsonArray())
            .Select(m => (Id: m?["id"]?.GetValue<string>() ?? "", Created: m?["created"]?.GetValue<long>() ?? 0))
            .Where(m => IsChatModel(m.Id))
            .OrderByDescending(m => m.Created).ThenBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => m.Id).ToList();
    }

    static readonly string[] NotChat = { "audio", "realtime", "transcribe", "tts", "image", "search", "embedding", "instruct", "dall-e", "whisper", "moderation", "codex", "computer-use" };

    internal static bool IsChatModel(string id)
    {
        if (id.Length == 0 || NotChat.Any(n => id.Contains(n, StringComparison.OrdinalIgnoreCase))) return false;
        return id.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase) || id.StartsWith("chatgpt-", StringComparison.OrdinalIgnoreCase)
               || (id.Length > 1 && id[0] is 'o' && char.IsDigit(id[1]));
    }

    /// <summary>Asks once. The reply is held to <paramref name="longest"/> characters, cut at the last full sentence.</summary>
    public async Task<AiAnswer> AskAsync(string personality, string question, int longest, string? model = null, CancellationToken ct = default, string? service = null)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new AiReplyException("There is nothing to answer: the question came out empty.");
        longest = Math.Clamp(longest, AiReplySettings.MinLongest, AiReplySettings.MaxLongest);
        var system = personality.Trim() + $"\n\nReply in plain text for a Twitch chat message, no markdown. Keep the whole reply under {longest} characters.";
        var (reply, inTokens, outTokens, used) = await CallAsync(system, question, model, service, ct).ConfigureAwait(false);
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
    public async Task<AiAnswer> CompleteAsync(string instructions, string prompt, int longest, string? model = null, CancellationToken ct = default, string? service = null)
    {
        if (string.IsNullOrWhiteSpace(prompt)) throw new AiReplyException("There is nothing to ask: the prompt came out empty.");
        longest = Math.Clamp(longest, 1, MaxAnswer);
        var system = (instructions.Trim().Length > 0 ? instructions.Trim() + "\n\n" : "") + $"Answer in plain text, no markdown. Keep the whole answer under {longest} characters.";
        var (reply, inTokens, outTokens, used) = await CallAsync(system, prompt, model, service, ct).ConfigureAwait(false);
        var clean = reply.Replace("**", "").Replace("__", "").Replace("\r\n", "\n").Trim();
        var cut = CutTo(clean, longest);
        return new AiAnswer(cut, inTokens, outTokens, cut.Length < clean.Length, used);
    }

    /// <summary>One call to the service the step picked (empty: the default). Returns the text, the token counts and who answered.</summary>
    Task<(string Text, int In, int Out, string Model)> CallAsync(string system, string user, string? model, string? service, CancellationToken ct) =>
        (service ?? Settings.Service) switch
        {
            AiService.ChatGpt => CallOpenAiAsync(system, user, ct),
            AiService.OpenRouter => CallOpenRouterAsync(system, user, ct),
            _ => CallClaudeAsync(system, user, model, ct),
        };

    /// <summary>One chat call through OpenRouter (it speaks OpenAI's format). Shown as "OpenRouter (model)".</summary>
    async Task<(string Text, int In, int Out, string Model)> CallOpenRouterAsync(string system, string user, CancellationToken ct)
    {
        var key = KeyFor(AiService.OpenRouter);
        if (string.IsNullOrEmpty(key))
            throw new AiReplyException("This AI step uses OpenRouter, which is not signed in. Press Sign in with OpenRouter on Connections > AI services.");
        var model = Settings.OpenRouterModel;
        if (string.IsNullOrWhiteSpace(model))
            throw new AiReplyException("Pick an OpenRouter model on Connections > AI services.");
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = 2000,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user }),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, _openRouterBase + "/chat/completions") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.TryAddWithoutValidation("X-Title", "Cuetra");
        var json = await SendOpenRouterAsync(request, ct).ConfigureAwait(false);
        var choice = (json["choices"] as JsonArray)?.FirstOrDefault();
        var finish = choice?["finish_reason"]?.GetValue<string>();
        if (finish == "content_filter") throw new AiReplyException("The model's filter stopped this answer. Nothing was sent.");
        var reply = (choice?["message"]?["content"]?.GetValue<string>() ?? "").Trim();
        if (reply.Length == 0)
            throw new AiReplyException(finish == "length" ? "The model ran out of room before it answered. Try a shorter question, or another model." : "OpenRouter's model answered with nothing to say.");
        var usage = json["usage"];
        return (reply, usage?["prompt_tokens"]?.GetValue<int>() ?? 0, usage?["completion_tokens"]?.GetValue<int>() ?? 0,
            $"OpenRouter ({json["model"]?.GetValue<string>() ?? model})");
    }

    async Task<JsonNode> SendOpenRouterAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AiReplyException("OpenRouter took longer than a minute to answer. Try again."); }
        catch (HttpRequestException ex) { throw new AiReplyException($"Could not reach OpenRouter ({ex.Message}). Check the internet connection."); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            JsonNode? json = null;
            try { json = JsonNode.Parse(text); } catch (JsonException) { }
            if (!response.IsSuccessStatusCode)
            {
                var message = json?["error"]?["message"]?.GetValue<string>();
                throw new AiReplyException((int)response.StatusCode switch
                {
                    401 => "OpenRouter did not accept the sign-in. Press Sign in with OpenRouter again on Connections > AI services.",
                    402 => "Your OpenRouter account is out of credits. Add some at openrouter.ai under Credits.",
                    403 when request.RequestUri!.AbsolutePath.EndsWith("/auth/keys") => "OpenRouter's sign-in code ran out or was already used. Press Sign in with OpenRouter again.",
                    429 => "OpenRouter says too many requests right now. Wait a minute and try again.",
                    >= 500 => "OpenRouter had a problem on its side. Try again in a moment.",
                    _ => $"OpenRouter turned the request down: {message ?? response.StatusCode.ToString()}",
                }) { KeyRejected = response.StatusCode == HttpStatusCode.Unauthorized };
            }
            return json ?? throw new AiReplyException("OpenRouter sent back something Cuetra could not read.");
        }
    }

    /// <summary>One Chat Completions call to OpenAI. The model that answered is shown as "ChatGPT (model)".</summary>
    async Task<(string Text, int In, int Out, string Model)> CallOpenAiAsync(string system, string user, CancellationToken ct)
    {
        var key = KeyFor(AiService.ChatGpt);
        if (string.IsNullOrEmpty(key))
            throw new AiReplyException("This AI step uses ChatGPT, which needs an OpenAI API key. Paste one on Connections > AI services.");
        var model = Settings.OpenAiModel;
        if (string.IsNullOrWhiteSpace(model))
            throw new AiReplyException("Pick a ChatGPT model on Connections > AI services.");
        var body = new JsonObject
        {
            ["model"] = model,
            // Room for any thinking the model does and the answer; the length is held by the prompt and the cut.
            ["max_completion_tokens"] = 2000,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user }),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, _openAiBase + "/chat/completions") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var json = await SendOpenAiAsync(request, ct).ConfigureAwait(false);

        var choice = (json["choices"] as JsonArray)?.FirstOrDefault();
        var message = choice?["message"];
        if (message?["refusal"]?.GetValue<string>() is { Length: > 0 }) throw new AiReplyException("ChatGPT chose not to answer this one. Nothing was sent.");
        var finish = choice?["finish_reason"]?.GetValue<string>();
        if (finish == "content_filter") throw new AiReplyException("OpenAI's filter stopped this answer. Nothing was sent.");
        var reply = (message?["content"]?.GetValue<string>() ?? "").Trim();
        if (reply.Length == 0)
            throw new AiReplyException(finish == "length" ? "ChatGPT ran out of room before it answered. Try a shorter question or personality, or another model." : "ChatGPT answered with nothing to say.");
        var usage = json["usage"];
        return (reply, usage?["prompt_tokens"]?.GetValue<int>() ?? 0, usage?["completion_tokens"]?.GetValue<int>() ?? 0,
            $"ChatGPT ({json["model"]?.GetValue<string>() ?? model})");
    }

    /// <summary>Sends one OpenAI request and returns its JSON, or stops with a message that says what to do.</summary>
    async Task<JsonNode> SendOpenAiAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AiReplyException("ChatGPT took longer than a minute to answer. Try again."); }
        catch (HttpRequestException ex) { throw new AiReplyException($"Could not reach OpenAI ({ex.Message}). Check the internet connection."); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            JsonNode? json = null;
            try { json = JsonNode.Parse(text); } catch (JsonException) { }
            if (!response.IsSuccessStatusCode)
                throw new AiReplyException(ExplainOpenAi(response.StatusCode, json?["error"]?["code"]?.GetValue<string>(), json?["error"]?["message"]?.GetValue<string>()))
                    { KeyRejected = response.StatusCode == HttpStatusCode.Unauthorized };
            return json ?? throw new AiReplyException("OpenAI sent back something Cuetra could not read.");
        }
    }

    static string ExplainOpenAi(HttpStatusCode status, string? code, string? message) => (int)status switch
    {
        401 => "OpenAI did not accept the API key. Make a new one and copy it, or paste it on Connections > AI services.",
        429 when code == "insufficient_quota" => "Your OpenAI account is out of credits. Add some under Billing at platform.openai.com (a ChatGPT Plus plan does not cover this).",
        429 => "OpenAI says too many requests right now. Wait a minute and try again.",
        404 when code == "model_not_found" => "OpenAI does not offer that model to this key. Pick another ChatGPT model on Connections > AI services.",
        403 => $"OpenAI says this key may not do that: {message}",
        >= 500 => "OpenAI had a problem on its side. Try again in a moment.",
        _ => $"OpenAI turned the request down: {message ?? code ?? status.ToString()}",
    };

    /// <summary>One Messages API call. Returns the answer's text blocks joined, the token counts and the model that answered.</summary>
    async Task<(string Text, int In, int Out, string Model)> CallClaudeAsync(string system, string user, string? model, CancellationToken ct)
    {
        var key = KeyFor(AiService.Claude);
        if (string.IsNullOrEmpty(key))
            throw new AiReplyException("AI steps need a Claude API key. Paste one on Connections > AI services.");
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
        401 => "Claude did not accept the API key. Paste a new one on Connections > AI services.",
        403 => $"Claude says this key may not do that: {message}",
        402 => "Your Claude account is out of credits. Add some under Billing at console.anthropic.com.",
        429 => "Claude says too many requests right now. Wait a minute and try again.",
        529 or 503 => "Claude is busy right now. Try again in a moment.",
        >= 500 => "Claude had a problem on its side. Try again in a moment.",
        _ when message?.Contains("credit balance", StringComparison.OrdinalIgnoreCase) == true => "Your Claude account is out of credits. Add some under Billing at console.anthropic.com.",
        _ => $"Claude turned the request down: {message ?? type ?? status.ToString()}",
    };

    /// <summary>
    /// Tries a Claude or OpenAI key without spending anything: lists the models it can use. Throws
    /// with <see cref="AiReplyException.KeyRejected"/> when the service says the key is no good.
    /// </summary>
    public async Task CheckKeyAsync(string service, string key, CancellationToken ct = default)
    {
        if (service == AiService.ChatGpt) { await OpenAiModelsAsync(ct, key).ConfigureAwait(false); return; }
        if (service == AiService.OpenRouter)
        {
            // OpenRouter's own "which key is this" call: free, and 401 for a key it does not know.
            using var check = new HttpRequestMessage(HttpMethod.Get, _openRouterBase + "/key");
            check.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            await SendOpenRouterAsync(check, ct).ConfigureAwait(false);
            return;
        }
        var models = _endpoint.EndsWith("/messages", StringComparison.Ordinal) ? _endpoint[..^"/messages".Length] + "/models" : _endpoint;
        using var request = new HttpRequestMessage(HttpMethod.Get, models);
        request.Headers.Add("x-api-key", key);
        request.Headers.Add("anthropic-version", "2026-10-21");
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AiReplyException("Claude took too long to answer. Try again."); }
        catch (HttpRequestException ex) { throw new AiReplyException($"Could not reach Claude ({ex.Message}). Check the internet connection."); }
        using (response)
        {
            if (response.IsSuccessStatusCode) return;
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            JsonNode? json = null;
            try { json = JsonNode.Parse(text); } catch (JsonException) { }
            throw new AiReplyException(Explain(response.StatusCode, json?["error"]?["type"]?.GetValue<string>(), json?["error"]?["message"]?.GetValue<string>()))
                { KeyRejected = response.StatusCode == HttpStatusCode.Unauthorized };
        }
    }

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

/// <summary>An OpenRouter sign-in in progress: open <see cref="Url"/> in the browser, then complete it.</summary>
public sealed class OpenRouterSignIn(Net.OAuthLoopback loop, string url) : IDisposable
{
    public Net.OAuthLoopback Loop { get; } = loop;
    public string Url { get; } = url;
    public void Dispose() => Loop.Dispose();
}
