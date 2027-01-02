using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

/// <summary>Where live captions' words go: the words so far, and whether that line is finished.</summary>
public delegate void CaptionSink(string text, bool final);

/// <summary>Something that turns your microphone into caption lines, until it is cancelled.</summary>
public interface ICaptionEngine
{
    /// <summary>
    /// Listens until <paramref name="ct"/> is cancelled. Lines in progress come with final false, finished lines
    /// with final true. Throws <see cref="CaptionException"/> with what to do when it can not go on.
    /// </summary>
    Task RunAsync(CaptionSink sink, CancellationToken ct);
}

/// <summary>Captions stopped and why, in words for the streamer. <see cref="TryAgain"/> is false when only you can fix it, like a wrong key.</summary>
public sealed class CaptionException(string message, bool tryAgain = false) : Exception(message)
{
    public bool TryAgain { get; } = tryAgain;
}

/// <summary>Connections/captions.json: how live captions listen. The AssemblyAI key lives in the secret store, never here.</summary>
public sealed class CaptionSettings
{
    public const string FileName = "captions.json";
    public const string Windows = "windows", AssemblyAi = "assemblyai";
    public const string MostAccurate = "assemblyai-stt-3-7-realtime-agent", Cheaper = "assemblyai-stt-3-7-realtime";

    /// <summary>windows (built in) or assemblyai.</summary>
    public string Engine { get; set; } = Windows;
    /// <summary>The AssemblyAI model: <see cref="MostAccurate"/> or <see cref="Cheaper"/>.</summary>
    public string Model { get; set; } = MostAccurate;
    /// <summary>Like en or en-US. Empty: Windows' language, and any language for AssemblyAI.</summary>
    public string Language { get; set; } = "";
    /// <summary>Names and words to get right, like your channel name, friends and games. AssemblyAI takes up to 100.</summary>
    public List<string> KeyTerms { get; set; } = new();
    /// <summary>The mic, by name. Empty is the Windows default.</summary>
    public string Mic { get; set; } = "";
    /// <summary>An OBS Text source to write captions into as well. Empty for none.</summary>
    public string ObsText { get; set; } = "";
}

/// <summary>Live captions' settings and key, and the engine they pick.</summary>
public sealed class CaptionsSetup(string connections, SecretStore secrets, Func<IMicInput?> mic)
{
    public const string KeyName = "assemblyai";
    public const int MostKeyTerms = 100;
    string FilePath => Path.Combine(connections, CaptionSettings.FileName);

    /// <summary>The saved settings, or the usual ones. A broken file reads as the usual ones and says so.</summary>
    public CaptionSettings Load(Action<string>? problem = null)
    {
        try { return AtomicFile.ReadJson<CaptionSettings>(FilePath) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            problem?.Invoke($"Connections/{CaptionSettings.FileName} could not be read ({e.Message}), so captions use the usual settings. Save them again in your Captions widget on Overlays > Canvas.");
            return new();
        }
    }

    public void Save(CaptionSettings s)
    {
        Directory.CreateDirectory(connections);
        s.KeyTerms = s.KeyTerms.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(MostKeyTerms).ToList();
        AtomicFile.WriteJson(FilePath, s);
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(secrets.Load(KeyName));
    public void SaveKey(string key) { if (key.Trim().Length > 0) secrets.Save(KeyName, key.Trim()); }
    public void ForgetKey() => secrets.Delete(KeyName);

    /// <summary>Where AssemblyAI is. Tests point it at a pretend one.</summary>
    public Uri AssemblyAiEndpoint { get; set; } = AssemblyAiCaptions.Endpoint;

    /// <summary>The engine for these settings, or null for Windows dictation. Throws <see cref="CaptionException"/> when AssemblyAI is picked but can not run.</summary>
    public ICaptionEngine? Engine(CaptionSettings s)
    {
        if (s.Engine != CaptionSettings.AssemblyAi) return null;
        var key = secrets.Load(KeyName);
        if (string.IsNullOrWhiteSpace(key)) throw new CaptionException("Captions are set to AssemblyAI, but there is no AssemblyAI key yet. Paste one in your Captions widget on Overlays > Canvas.");
        if (mic() is not { } input) throw new CaptionException("AssemblyAI captions need a microphone, and this copy of Cuetra has none (the runner can not hear you). Use the desktop app.");
        return new AssemblyAiCaptions(key, input, s.Mic, s.Model, s.Language, s.KeyTerms, AssemblyAiEndpoint);
    }
}

/// <summary>
/// AssemblyAI's live speech to text (v3): your mic as 16 kHz 16-bit audio in 50 ms frames over a WebSocket, and
/// lines back while you talk. Each Turn replaces the last one for the same turn; it is finished when it is the end
/// of the turn and formatted. Key terms help it spell names and game words.
/// </summary>
public sealed class AssemblyAiCaptions(string key, IMicInput mic, string device, string model, string language, IReadOnlyList<string> keyTerms, Uri? endpoint = null) : ICaptionEngine
{
    public static readonly Uri Endpoint = new("wss://streaming.assemblyai.com/v3/ws");
    public const int Rate = 16000, FrameSamples = 800;   // 50 ms

    /// <summary>The address with its settings, as AssemblyAI takes them.</summary>
    public Uri Address()
    {
        var q = new List<string>
        {
            "speech_model=" + Uri.EscapeDataString(model is CaptionSettings.Cheaper ? CaptionSettings.Cheaper : CaptionSettings.MostAccurate),
            "encoding=pcm_s16le",
            "sample_rate=" + Rate,
        };
        var lang = language.Trim();
        if (lang.Length > 0) q.Add("language_codes=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { lang.Split('-')[0].ToLowerInvariant() })));
        var terms = keyTerms.Select(t => t.Trim()).Where(t => t.Length > 0).Take(CaptionsSetup.MostKeyTerms).ToArray();
        if (terms.Length > 0) q.Add("keyterms_prompt=" + Uri.EscapeDataString(JsonSerializer.Serialize(terms)));
        return new Uri((endpoint ?? Endpoint) + "?" + string.Join("&", q));
    }

    public async Task RunAsync(CaptionSink sink, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Authorization", key);
        try { await ws.ConnectAsync(Address(), ct).ConfigureAwait(false); }
        catch (WebSocketException e) when (!ct.IsCancellationRequested)
        {
            throw new CaptionException($"Could not reach AssemblyAI ({e.Message}). Check your internet connection.", tryAgain: true);
        }

        // The mic hands over 20 ms at a time on its own thread; frames of 50 ms go out in order from here.
        var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        var pending = new List<short>(FrameSamples * 2);
        IDisposable listening;
        try
        {
            listening = mic.Listen(device, (samples, count) =>
            {
                lock (pending)
                {
                    for (var i = 0; i < count; i++) pending.Add(samples[i]);
                    while (pending.Count >= FrameSamples)
                    {
                        var bytes = new byte[FrameSamples * 2];
                        for (var i = 0; i < FrameSamples; i++) { bytes[2 * i] = (byte)pending[i]; bytes[2 * i + 1] = (byte)(pending[i] >> 8); }
                        pending.RemoveRange(0, FrameSamples);
                        frames.Writer.TryWrite(bytes);
                    }
                }
            });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new CaptionException($"Captions could not open the microphone: {e.Message}");
        }

        using (listening)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var sending = SendAsync(ws, frames.Reader, stop.Token);
            try { await ReadAsync(ws, sink, ct).ConfigureAwait(false); }
            finally
            {
                stop.Cancel();
                try { await sending.ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
    }

    internal static async Task SendAsync(WebSocket ws, ChannelReader<byte[]> frames, CancellationToken ct)
    {
        try
        {
            // Turning off stops the wait for the next frame, never a frame on its way: a send cancelled halfway
            // breaks the connection, and then the Terminate below could not go out and the last words were lost.
            await foreach (var frame in frames.ReadAllAsync(ct).ConfigureAwait(false))
            {
                using var stuck = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await ws.SendAsync(frame, WebSocketMessageType.Binary, true, stuck.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }   // the reader says why it closed
        if (ws.State == WebSocketState.Open)
        {
            // Turned off: ask AssemblyAI to finish, so the last words still arrive before it closes.
            try
            {
                using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await ws.SendAsync("""{"type":"Terminate"}"""u8.ToArray(), WebSocketMessageType.Text, true, soon.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
        }
    }

    async Task ReadAsync(ClientWebSocket ws, CaptionSink sink, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var message = new MemoryStream();
        string? error = null;
        // Once turned off, wait a moment for the last words, then go.
        using var wrapUp = new CancellationTokenSource();
        using var _ = ct.Register(() => wrapUp.CancelAfter(TimeSpan.FromSeconds(3)));
        while (ws.State is WebSocketState.Open or WebSocketState.CloseSent)
        {
            WebSocketReceiveResult part;
            try { part = await ws.ReceiveAsync(buffer, wrapUp.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (WebSocketException e)
            {
                if (ct.IsCancellationRequested) return;
                throw new CaptionException($"AssemblyAI dropped the connection ({e.Message}).", tryAgain: true);
            }
            if (part.MessageType == WebSocketMessageType.Close) break;
            message.Write(buffer, 0, part.Count);
            if (!part.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            using var doc = JsonDocument.Parse(text);
            var d = doc.RootElement;
            switch (d.TryGetProperty("type", out var t) ? t.GetString() : null)
            {
                case "Turn":
                    var words = d.TryGetProperty("transcript", out var tr) ? tr.GetString() ?? "" : "";
                    var final = d.TryGetProperty("end_of_turn", out var e) && e.ValueKind == JsonValueKind.True
                        && d.TryGetProperty("turn_is_formatted", out var f) && f.ValueKind == JsonValueKind.True;
                    if (words.Length > 0 || final) sink(words.Trim(), final);
                    break;
                case "Termination":
                    return;
                case "Error":
                    error = d.TryGetProperty("error", out var er) ? er.GetString() : null;
                    break;
            }
        }
        if (ct.IsCancellationRequested) return;
        var why = error ?? ws.CloseStatusDescription ?? "";
        throw Explain(ws.CloseStatus, why);
    }

    /// <summary>What a close from AssemblyAI means for you.</summary>
    internal static CaptionException Explain(WebSocketCloseStatus? status, string why)
    {
        var code = (int?)status;
        if (why.Contains("Invalid API key", StringComparison.OrdinalIgnoreCase) || why.Contains("Missing Authorization", StringComparison.OrdinalIgnoreCase))
            return new("AssemblyAI says the key is wrong. Copy it again from your AssemblyAI dashboard and paste it in your Captions widget on Overlays > Canvas.");
        if (why.Contains("Insufficient funds", StringComparison.OrdinalIgnoreCase) || why.Contains("metronome", StringComparison.OrdinalIgnoreCase))
            return new("Your AssemblyAI account is out of credit or has no billing set up. Add credit on assemblyai.com, then turn captions on again.");
        if (why.Contains("disabled", StringComparison.OrdinalIgnoreCase))
            return new("AssemblyAI says this key or account is turned off. Check your AssemblyAI dashboard.");
        if (why.Contains("Too many concurrent", StringComparison.OrdinalIgnoreCase))
            return new("AssemblyAI is busy with too many starts at once. Captions try again in a minute.", tryAgain: true);
        if (code == 3008)
            return new("AssemblyAI ends a session after 3 hours. Captions start a new one.", tryAgain: true);
        return new($"AssemblyAI stopped captions{(why.Length > 0 ? $": {why}" : "")}{(code is { } c ? $" (code {c})" : "")}.", tryAgain: code is null or 1011 or 3005 or 1006);
    }
}
