using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

public class LiveCaptionsTests
{
    /// <summary>A mic that hands over 20 ms of quiet at a time, like the Windows one.</summary>
    sealed class PretendMic : IMicInput
    {
        public string? Opened;
        public IReadOnlyList<string> Devices() => ["Desk mic"];
        public IDisposable Listen(string? device, Action<short[], int> heard)
        {
            Opened = device ?? "";
            var timer = new Timer(_ => heard(new short[320], 320), null, 0, 20);
            return timer;
        }
    }

    /// <summary>AssemblyAI's live speech to text, as its docs describe it, on a real socket.</summary>
    sealed class PretendAssemblyAi : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _stop = new();
        public int Port { get; } = TestPorts.Free();
        public Uri Endpoint => new($"ws://127.0.0.1:{Port}/v3/ws");
        public string? Key, Query;
        public readonly ConcurrentQueue<int> FrameSizes = new();
        public volatile bool Terminated;
        /// <summary>What it does once connected: the default says a partial line, then the finished one.</summary>
        public Func<Func<object, Task>, WebSocket, Task>? Script;

        public PretendAssemblyAi()
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Serve();
        }

        async Task Serve()
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                Key = ctx.Request.Headers["Authorization"];
                Query = ctx.Request.Url!.Query;
                using var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                var ct = _stop.Token;
                Task Send(object o) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o), WebSocketMessageType.Text, true, ct);
                await Send(new { type = "Begin", id = "s1", expires_at = 1795709223 });
                var reading = Read(ws, Send, ct);
                if (Script is { } script) await script(Send, ws);
                else
                {
                    while (FrameSizes.Count < 3) await Task.Delay(10, ct);
                    await Send(new { type = "Turn", turn_order = 0, turn_is_formatted = false, end_of_turn = false, transcript = "gg red" });
                    await Task.Delay(50, ct);
                    await Send(new { type = "Turn", turn_order = 0, turn_is_formatted = true, end_of_turn = true, transcript = "GG, RedGear!" });
                }
                await reading;
            }
            catch (Exception) { }
        }

        async Task Read(WebSocket ws, Func<object, Task> send, CancellationToken ct)
        {
            var buffer = new byte[65536];
            while (ws.State == WebSocketState.Open)
            {
                var part = await ws.ReceiveAsync(buffer, ct);
                if (part.MessageType == WebSocketMessageType.Close) return;
                if (part.MessageType == WebSocketMessageType.Binary) { FrameSizes.Enqueue(part.Count); continue; }
                if (Encoding.UTF8.GetString(buffer, 0, part.Count).Contains("\"Terminate\""))
                {
                    Terminated = true;
                    await send(new { type = "Termination", audio_duration_seconds = 1, session_duration_seconds = 1 });
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", ct);
                    return;
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Turning_captions_off_while_a_frame_is_going_out_still_asks_AssemblyAI_to_finish()
    {
        var ws = new SlowSocket();
        var frames = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        frames.Writer.TryWrite(new byte[1600]);
        using var off = new CancellationTokenSource();
        var sending = AssemblyAiCaptions.SendAsync(ws, frames.Reader, off.Token);
        await ws.FrameStarted.Task.WaitAsync(Wait.Long);
        off.Cancel();                      // turned off while the frame is on its way
        ws.Finish.SetResult();
        await sending.WaitAsync(Wait.Long);
        Assert.Contains("""{"type":"Terminate"}""", ws.Texts);
    }

    /// <summary>A socket whose first frame takes until the test lets it finish. Like a real one, a cancelled send breaks it.</summary>
    sealed class SlowSocket : WebSocket
    {
        WebSocketState _state = WebSocketState.Open;
        public readonly TaskCompletionSource FrameStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentQueue<string> Texts = new();
        public override WebSocketState State => _state;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() => _state = WebSocketState.Aborted;
        public override void Dispose() { }
        public override Task CloseAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct) => throw new NotSupportedException();
        public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken ct)
        {
            if (_state != WebSocketState.Open) throw new WebSocketException("The socket is broken.");
            if (type == WebSocketMessageType.Text) { Texts.Enqueue(Encoding.UTF8.GetString(buffer)); return; }
            FrameStarted.TrySetResult();
            await Finish.Task;
            if (ct.IsCancellationRequested) { _state = WebSocketState.Aborted; throw new OperationCanceledException(ct); }
        }
    }

    static Task Until(Func<bool> done, int seconds = 10) => Wait.Until(done, within: TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task AssemblyAI_captions_show_words_live_then_the_finished_line_everywhere()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var ai = new PretendAssemblyAi();
        var mic = new PretendMic();
        host.PngTubers.Mic = mic;
        var obs = new ConcurrentQueue<(string Source, string Text)>();
        host.SpeechToText.ObsText = (s, t) => { obs.Enqueue((s, t)); return Task.CompletedTask; };
        var setup = host.SpeechToText.Setup!;
        setup.AssemblyAiEndpoint = ai.Endpoint;
        setup.SaveKey("test-key");
        setup.Save(new CaptionSettings { Engine = CaptionSettings.AssemblyAi, Mic = "Desk mic", Language = "en-US", KeyTerms = ["RedGear", "Cuetra", " ", "redgear"], ObsText = "Captions" });

        var seen = new ConcurrentQueue<string>();
        Assert.True(host.SpeechToText.StartCaptions(""));
        await Until(() => host.SpeechToText.Partial == "gg red" || ((dynamic)host.SpeechToText.CaptionsPayload()).lines.Count > 0);
        await Until(() => ((IList<string>)((dynamic)host.SpeechToText.CaptionsPayload()).lines).Contains("GG, RedGear!"));

        Assert.Equal("test-key", ai.Key);   // the key goes in the Authorization header, as is
        var query = Uri.UnescapeDataString(ai.Query!);
        Assert.Contains("speech_model=assemblyai-stt-3-7-realtime-agent", query);
        Assert.Contains("sample_rate=16000", query);
        Assert.Contains("language_codes=[\"en\"]", query);
        Assert.Contains("keyterms_prompt=[\"RedGear\",\"Cuetra\"]", query);   // trimmed, empty and repeated ones dropped
        Assert.All(ai.FrameSizes, n => Assert.Equal(1600, n));               // 50 ms of 16 kHz 16-bit mono
        Assert.Equal("Desk mic", mic.Opened);
        await Until(() => host.SpeechToText.Last == "GG, RedGear!");   // a finished line is also what was heard: Speech heard fires, just after the line shows
        Assert.Equal("", host.SpeechToText.Partial);
        Assert.Equal("GG, RedGear!", File.ReadAllText(Path.Combine(data.Paths.Overlays, "Text", SpeechToText.CaptionsText)));
        await Until(() => obs.Any(o => o == ("Captions", "GG, RedGear!")));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("with AssemblyAI"));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("test-key"));

        // Turned off: AssemblyAI is asked to finish, and everything clears.
        Assert.True(host.SpeechToText.StopCaptions());
        await Until(() => ai.Terminated);
        Assert.Equal("", File.ReadAllText(Path.Combine(data.Paths.Overlays, "Text", SpeechToText.CaptionsText)));
        Assert.False(host.SpeechToText.CaptionsOn);
    }

    [Fact]
    public async Task A_wrong_key_stops_captions_with_what_to_do_and_does_not_keep_trying()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var ai = new PretendAssemblyAi
        {
            Script = async (send, ws) =>
            {
                await send(new { type = "Error", error_code = 1008, error = "Unauthorized Connection: Invalid API key" });
                await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "See Error message for details", CancellationToken.None);
            },
        };
        host.PngTubers.Mic = new PretendMic();
        var setup = host.SpeechToText.Setup!;
        setup.AssemblyAiEndpoint = ai.Endpoint;
        setup.SaveKey("wrong");
        setup.Save(new CaptionSettings { Engine = CaptionSettings.AssemblyAi });

        Assert.True(host.SpeechToText.StartCaptions(""));
        await Until(() => !host.SpeechToText.CaptionsOn);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("AssemblyAI says the key is wrong"));
    }

    [Fact]
    public async Task Captions_without_a_key_or_a_mic_say_so_and_do_not_start()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        var setup = host.SpeechToText.Setup!;
        setup.Save(new CaptionSettings { Engine = CaptionSettings.AssemblyAi });
        Assert.False(host.SpeechToText.StartCaptions(""));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("there is no AssemblyAI key yet"));

        setup.SaveKey("k");
        host.PngTubers.Mic = null;
        Assert.False(host.SpeechToText.StartCaptions(""));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("need a microphone"));
        Assert.False(File.ReadAllText(Path.Combine(data.Paths.Connections, CaptionSettings.FileName)).Contains("\"k\""));   // the key is never in the settings file
    }

    [Theory]
    [InlineData(1008, "Unauthorized Connection: Insufficient funds", "out of credit", false)]
    [InlineData(1008, "Unauthorized Connection: Too many concurrent sessions", "try again", true)]
    [InlineData(3008, "Session Expired: Maximum session duration exceeded", "3 hours", true)]
    [InlineData(1011, "Error authenticating connection", "AssemblyAI stopped captions", true)]
    public void Each_way_AssemblyAI_can_stop_says_what_to_do(int code, string why, string said, bool again)
    {
        var e = AssemblyAiCaptions.Explain((WebSocketCloseStatus)code, why);
        Assert.Contains(said, e.Message);
        Assert.Equal(again, e.TryAgain);
    }

    [Fact]
    public void The_captions_browser_source_shows_the_line_being_said()
    {
        var page = new Core.Recipes.Steps.AlertOverlay(0);
        using (page)
        {
            var html = Encoding.UTF8.GetString(page.Route("GET /captions HTTP/1.1").Body);
            Assert.Contains("s.partial", html);
        }
    }
}

public class CaptionsPageTests
{
    [Fact]
    public async Task The_captions_page_saves_the_key_apart_and_keeps_the_settings()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Assert.IsType<Cuetra.Presentation.CaptionsPage>(shell.Canvases.Editors["captions"]);
            Assert.True(page.UseWindows);
            Assert.False(page.HasKey);

            page.Secret = "  my-assemblyai-key ";
            Assert.True(page.SaveKey.CanExecute(null));
            page.SaveKey.Execute(null);
            Assert.True(page.HasKey);
            Assert.True(page.UseAssemblyAi);   // a saved key picks AssemblyAI
            Assert.False(page.SaveKey.CanExecute(null));

            page.Cheaper = true;
            page.KeyTerms = "RedGear\nCuetra, Gearworks\n\nredgear";
            page.ObsText = " Captions ";
            Assert.Equal("3 of 100", page.KeyTermsCount);

            var file = File.ReadAllText(Path.Combine(session.Host.Paths.Connections, CaptionSettings.FileName));
            Assert.DoesNotContain("my-assemblyai-key", file);
            var saved = session.Host.SpeechToText.Setup!.Load();
            Assert.Equal(CaptionSettings.Cheaper, saved.Model);
            Assert.Equal(["RedGear", "Cuetra", "Gearworks"], saved.KeyTerms);
            Assert.Equal("Captions", saved.ObsText);
            Assert.EndsWith("/captions", page.Url);

            page.ForgetKey.Execute(null);
            Assert.False(page.HasKey);
            // No key and no mic: turning it on says why instead of pretending.
            page.On = true;
            Assert.False(page.On);
            Assert.Contains("no AssemblyAI key", page.Note.Text);
        }
    }
}
