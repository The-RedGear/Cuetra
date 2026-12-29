using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace Cuetra.Core.Tests;

/// <summary>
/// A local fake of a busy OBS (WebSocket 5 over a real socket): many scenes, some nested, many audio
/// inputs plus inputs without audio, and a way to push events fast. It answers the requests Cuetra
/// sends the way OBS does, keeps the state they change, and writes every request it gets to Requests.
/// </summary>
internal sealed class BusyObs : IAsyncDisposable
{
    readonly HttpListener _listener = new();
    readonly CancellationTokenSource _stop = new(60000);
    readonly SemaphoreSlim _sending = new(1);
    readonly Task _serving;
    WebSocket? _server;

    /// <summary>Set before connecting: the stream is live and has been for this long.</summary>
    public TimeSpan? StreamFor { get; set; }

    public int Port { get; } = TestPorts.Free();
    public List<string> Scenes { get; }
    public List<string> AudioInputs { get; }
    public List<string> OtherInputs { get; }
    public string Current;
    public readonly ConcurrentDictionary<string, bool> Muted = new();
    public readonly ConcurrentDictionary<string, double> VolumeDb = new();
    public readonly ConcurrentDictionary<string, string> Monitor = new();
    public readonly ConcurrentDictionary<string, bool> Active = new();
    /// <summary>Every request and Reidentify Cuetra sent, in order, except the ones it sends on its own to fill the Live room.</summary>
    public Channel<JsonElement> Requests { get; } = Channel.CreateUnbounded<JsonElement>();
    /// <summary>The event subscription bits from the last Identify or Reidentify.</summary>
    public volatile int Subscriptions;
    public int Reidentifies;
    /// <summary>How many times Cuetra asked for a scene's sources.</summary>
    public int SceneItemListAsks;
    public readonly TaskCompletionSource Connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public BusyObs(int scenes = 60, int audio = 40, int other = 20)
    {
        Scenes = Enumerable.Range(1, scenes).Select(i => $"Scene {i:00}").ToList();
        AudioInputs = Enumerable.Range(1, audio).Select(i => $"Audio {i:00}").ToList();
        OtherInputs = Enumerable.Range(1, other).Select(i => $"Image {i:00}").ToList();
        Current = Scenes[0];
        for (var i = 0; i < AudioInputs.Count; i++)
        {
            Muted[AudioInputs[i]] = i % 7 == 0;
            VolumeDb[AudioInputs[i]] = -i * 0.5;
            Monitor[AudioInputs[i]] = i % 5 == 0 ? "OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT" : "OBS_MONITORING_TYPE_NONE";
            Active[AudioInputs[i]] = i % 3 != 0;
        }
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _listener.Start();
        _serving = Task.Run(ServeAsync);
    }

    CancellationToken Ct => _stop.Token;

    /// <summary>Scene 02 holds Scene 01 as a source, so Scene 01 is nested.</summary>
    object SceneItems(string scene) => scene == Scenes[1] && Scenes.Count > 1
        ? new[] { new { sceneItemId = 1, sourceName = Scenes[0], sourceType = "OBS_SOURCE_TYPE_SCENE", isGroup = false } }
        : new[] { new { sceneItemId = 1, sourceName = AudioInputs.FirstOrDefault() ?? "x", sourceType = "OBS_SOURCE_TYPE_INPUT", isGroup = false } };

    public async Task Send(object frame)
    {
        await _sending.WaitAsync(Ct);
        try { await _server!.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, Ct); }
        finally { _sending.Release(); }
    }

    public Task Event(string type, object data) => Send(new { op = 5, d = new { eventType = type, eventIntent = 1, eventData = data } });

    /// <summary>One InputVolumeMeters event, the way OBS sends it about every 50 ms: levels per channel as [magnitude, peak, input peak].</summary>
    public Task Meters(Func<string, double> level) => Event("InputVolumeMeters", new
    {
        inputs = AudioInputs.Select(name => new { inputName = name, inputLevelsMul = new[] { new[] { level(name) * 0.7, level(name), level(name) }, new[] { level(name) * 0.6, level(name) * 0.9, level(name) } } }).ToArray(),
    });

    async Task ServeAsync()
    {
        var context = await _listener.GetContextAsync().WaitAsync(Ct);
        _server = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var buffer = new byte[1 << 16];
        async Task<JsonElement> Read()
        {
            using var bytes = new MemoryStream();
            while (true)
            {
                var part = await _server.ReceiveAsync(buffer.AsMemory(), Ct);
                bytes.Write(buffer, 0, part.Count);
                if (part.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(bytes.ToArray());
            }
        }
        await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5", obsStudioVersion = "31", rpcVersion = 1 } });
        var identify = await Read();
        Subscriptions = identify.GetProperty("d").TryGetProperty("eventSubscriptions", out var subs) ? subs.GetInt32() : 0;
        await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } });
        Connected.TrySetResult();
        try
        {
            while (!Ct.IsCancellationRequested)
            {
                var frame = await Read();
                var op = frame.GetProperty("op").GetInt32();
                var d = frame.GetProperty("d");
                if (op == 3)
                {
                    Subscriptions = d.GetProperty("eventSubscriptions").GetInt32();
                    Interlocked.Increment(ref Reidentifies);
                    await Requests.Writer.WriteAsync(frame.Clone(), Ct);
                    await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } });
                    continue;
                }
                if (op != 6) continue;
                await Answer(d);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
    }

    static readonly HashSet<string> Filling = new()
    {
        "GetCurrentProgramScene", "GetStreamStatus", "GetRecordStatus", "GetSceneList", "GetInputList", "GetInputMute",
        "GetSceneItemList", "GetInputVolume", "GetInputAudioMonitorType", "GetSourceActive",
    };

    async Task Answer(JsonElement d)
    {
        var type = d.GetProperty("requestType").GetString()!;
        var data = d.TryGetProperty("requestData", out var rd) ? rd : default;
        string? Str(string key) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var v) ? v.GetString() : null;
        var input = Str("inputName") ?? Str("sourceName");
        var hasAudio = input is not null && Muted.ContainsKey(input);
        var ok = true;
        object answer = new { };
        switch (type)
        {
            case "GetCurrentProgramScene": answer = new { currentProgramSceneName = Current }; break;
            case "GetStreamStatus": answer = StreamFor is { } ran ? new { outputActive = true, outputDuration = ran.TotalMilliseconds } : new { outputActive = false, outputDuration = 0.0 }; break;
            case "GetRecordStatus": answer = new { outputActive = false, outputDuration = 0.0 }; break;
            case "GetSceneList": answer = new { scenes = Scenes.Select((s, i) => new { sceneName = s, sceneIndex = Scenes.Count - 1 - i }).ToArray() }; break;
            case "GetInputList": answer = new { inputs = AudioInputs.Concat(OtherInputs).Select(n => new { inputName = n }).ToArray() }; break;
            case "GetSceneItemList": Interlocked.Increment(ref SceneItemListAsks); answer = new { sceneItems = SceneItems(Str("sceneName") ?? "") }; break;
            case "GetInputMute": ok = hasAudio; if (ok) answer = new { inputMuted = Muted[input!] }; break;
            case "GetInputVolume": ok = hasAudio; if (ok) answer = new { inputVolumeDb = VolumeDb[input!], inputVolumeMul = Math.Pow(10, VolumeDb[input!] / 20) }; break;
            case "GetInputAudioMonitorType": ok = hasAudio; if (ok) answer = new { monitorType = Monitor[input!] }; break;
            case "GetSourceActive": answer = new { videoActive = input is not null && Active.GetValueOrDefault(input), videoShowing = input is not null && Active.GetValueOrDefault(input) }; break;
            case "SetInputAudioMonitorType":
                ok = hasAudio;
                if (ok)
                {
                    Monitor[input!] = Str("monitorType")!;
                    _ = Event("InputAudioMonitorTypeChanged", new { inputName = input, monitorType = Monitor[input!] });
                }
                break;
            case "SetInputVolume":
                ok = hasAudio;
                if (ok)
                {
                    VolumeDb[input!] = data.GetProperty("inputVolumeDb").GetDouble();
                    _ = Event("InputVolumeChanged", new { inputName = input, inputVolumeDb = VolumeDb[input!], inputVolumeMul = Math.Pow(10, VolumeDb[input!] / 20) });
                }
                break;
            case "SetInputMute" or "ToggleInputMute":
                ok = hasAudio;
                if (ok)
                {
                    Muted[input!] = type == "ToggleInputMute" ? !Muted[input!] : data.GetProperty("inputMuted").GetBoolean();
                    _ = Event("InputMuteStateChanged", new { inputName = input, inputMuted = Muted[input!] });
                }
                break;
            case "SetCurrentProgramScene":
                Current = Str("sceneName")!;
                _ = Event("CurrentProgramSceneChanged", new { sceneName = Current });
                break;
        }
        if (!Filling.Contains(type)) await Requests.Writer.WriteAsync(d.Clone(), Ct);
        await Send(new { op = 7, d = new { requestType = type, requestId = d.GetProperty("requestId").GetString(), requestStatus = new { result = ok, code = ok ? 100 : 604 }, responseData = answer } });
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { await _serving; } catch { }
        _listener.Close();
        _stop.Dispose();
    }
}
