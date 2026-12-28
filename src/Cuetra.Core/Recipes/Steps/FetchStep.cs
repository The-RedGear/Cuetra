using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>web.fetch: asks a web address for something and keeps the answer in variables.</summary>
public sealed class FetchStep : IStepHandler
{
    public const string KindName = "web.fetch";
    public const int MaxBytes = 1024 * 1024, MaxKept = 100_000, DefaultTimeout = 10, MaxTimeout = 60;
    static readonly string[] Methods = { "GET", "POST", "PUT", "PATCH", "DELETE" };
    static readonly HttpClient Shared = new(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 }) { Timeout = Timeout.InfiniteTimeSpan };
    readonly HttpClient _http;

    public FetchStep(HttpClient? http = null)
    {
        _http = http ?? Shared;
    }

    public string Kind => KindName;
    public string Summary => "Fetch a web address";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "url");

    public static readonly StepInfo Info = new(KindName, "Files and web", "Fetch URL",
        "Asks a web address for something, like a weather API or your own server, and keeps the answer. Sets %fetchStatus%, %fetchOk%, %fetchBody% and, with a JSON value to pick, %fetchValue%. Simulated runs still GET, but send nothing else.", new ArgSpec[]
        {
            new("url", "Address", ArgKind.Text, true, "Starts with https:// or http://. %variables% work; viewer text in an address can reach places you did not mean."),
            new("method", "Method", ArgKind.Choice, Default: "GET", Choices: Methods),
            new("body", "Body", ArgKind.LongText, Help: "Sent with POST, PUT, PATCH and DELETE."),
            new("contentType", "Body type", ArgKind.Choice, Default: "application/json", Choices: new[] { "application/json", "text/plain", "application/x-www-form-urlencoded" }),
            new("headers", "Headers", ArgKind.LongText, Help: "One per line, like Accept: application/json. Keep keys out of shared recipes."),
            new("pick", "JSON value to pick", ArgKind.Text, Help: "A path into a JSON answer, like current.temp or items.0.name. Goes in %fetchValue%."),
            new("timeout", "Stop after (seconds)", ArgKind.Number, Default: "10") { Min = 1, Max = MaxTimeout },
            new("failOnError", "Stop the recipe when the answer is an error", ArgKind.Bool, Default: "true", Help: "Off: carry on and check %fetchOk% and %fetchStatus% yourself."),
        });

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Fetch URL";
        var url = ctx.RequireArg(step, "url").Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new StepException($"{title}: \"{url}\" is not a web address. It has to start with https:// or http://.");
        var method = (ctx.OptionalArg(step, "method") ?? "GET").Trim().ToUpperInvariant();
        if (method.Length == 0) method = "GET";
        if (!Methods.Contains(method)) throw new StepException($"{title}: the method must be one of {string.Join(", ", Methods)}, not \"{method}\".");
        var seconds = DefaultTimeout;
        if (ctx.OptionalArg(step, "timeout")?.Trim() is { Length: > 0 } t &&
            (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) || seconds < 1 || seconds > MaxTimeout))
            throw new StepException($"{title}: stop after must be a whole number of seconds from 1 to {MaxTimeout}.");
        var failOnError = KitSteps.Bool(ctx, step, "failOnError", true);
        var shown = uri.GetLeftPart(UriPartial.Path);

        if (ctx.Simulated && (method != "GET" || ctx.Practice))
        {
            ctx.Vars["fetchStatus"] = 0;
            ctx.Vars["fetchOk"] = true;
            ctx.Vars["fetchBody"] = "";
            ctx.Vars["fetchValue"] = "";
            ToolSteps.Say(ctx, $"Would {method} {shown} (simulated: nothing was sent).");
            return StepOutcome.Continue;
        }

        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        request.Headers.UserAgent.ParseAdd("Cuetra/1.0");
        if (method != "GET" && ctx.OptionalArg(step, "body") is { Length: > 0 } body)
        {
            var type = ctx.OptionalArg(step, "contentType")?.Trim() is { Length: > 0 } ct ? ct : "application/json";
            request.Content = new StringContent(body, Encoding.UTF8);
            try { request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type); }
            catch (FormatException) { throw new StepException($"{title}: \"{type}\" is not a body type."); }
        }
        foreach (var line in (ctx.OptionalArg(step, "headers") ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) throw new StepException($"{title}: the header \"{line}\" needs a name, a colon and a value, like Accept: application/json.");
            var (name, value) = (line[..colon].Trim(), line[(colon + 1)..].Trim());
            if (!request.Headers.TryAddWithoutValidation(name, value) && !(request.Content?.Headers.TryAddWithoutValidation(name, value) ?? false))
                throw new StepException($"{title}: Cuetra cannot send the header \"{name}\".");
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        int status;
        string text;
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            status = (int)response.StatusCode;
            text = await ReadCapped(response.Content, limit.Token).ConfigureAwait(false)
                ?? throw new StepException($"{title}: the answer from {shown} is bigger than {MaxBytes / 1024 / 1024} MB, so Cuetra left it.");
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ctx.CancellationToken.IsCancellationRequested)
        {
            throw new StepException($"{title}: {shown} did not answer within {seconds} second{(seconds == 1 ? "" : "s")}.");
        }
        catch (HttpRequestException ex)
        {
            throw new StepException($"{title}: could not reach {shown} ({ex.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "that name was not found",
                HttpRequestError.ConnectionError => "the connection was refused or dropped",
                HttpRequestError.SecureConnectionError => "the secure connection failed",
                _ => ex.Message,
            }}). Check the address and that the site is up.");
        }

        var ok = status is >= 200 and < 300;
        ctx.Vars["fetchStatus"] = status;
        ctx.Vars["fetchOk"] = ok;
        ctx.Vars["fetchBody"] = text.Length <= MaxKept ? text : text[..MaxKept];
        ctx.Vars["fetchValue"] = "";
        if (ok && ctx.OptionalArg(step, "pick")?.Trim() is { Length: > 0 } path)
            ctx.Vars["fetchValue"] = Pick(text, path, title);
        if (!ok && failOnError)
        {
            var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            if (first.Length > 200) first = first[..200] + "...";
            throw new StepException($"{title}: {shown} answered {status}{(first.Length > 0 ? ": " + first : "")}");
        }
        ToolSteps.Say(ctx, $"{method} {shown}: {status}, {text.Length} characters.");
        return StepOutcome.Continue;
    }

    static async Task<string?> ReadCapped(HttpContent content, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (bytes.Length + n > MaxBytes) return null;
            bytes.Write(buffer, 0, n);
        }
        var charset = content.Headers.ContentType?.CharSet;
        Encoding encoding;
        try { encoding = string.IsNullOrEmpty(charset) ? Encoding.UTF8 : Encoding.GetEncoding(charset.Trim('"')); }
        catch (ArgumentException) { encoding = Encoding.UTF8; }
        return encoding.GetString(bytes.ToArray());
    }

    /// <summary>Follows a path like current.temp or items.0.name into JSON. Text comes out as is, the rest as JSON.</summary>
    internal static string Pick(string json, string path, string title)
    {
        JsonElement at;
        try { at = JsonDocument.Parse(json).RootElement; }
        catch (JsonException) { throw new StepException($"{title}: the answer is not JSON, so \"{path}\" cannot be picked from it. Leave JSON value to pick empty and use %fetchBody%."); }
        foreach (var part in path.Split('.', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (at.ValueKind == JsonValueKind.Object && TryProperty(at, part, out var next)) at = next;
            else if (at.ValueKind == JsonValueKind.Array && int.TryParse(part, out var i) && i >= 0 && i < at.GetArrayLength()) at = at[i];
            else throw new StepException($"{title}: the answer has no \"{part}\" in \"{path}\".");
        }
        return at.ValueKind switch
        {
            JsonValueKind.String => at.GetString() ?? "",
            JsonValueKind.Null => "",
            _ => at.GetRawText(),
        };
    }

    static bool TryProperty(JsonElement o, string name, out JsonElement value)
    {
        if (o.TryGetProperty(name, out value)) return true;
        foreach (var p in o.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        return false;
    }
}
