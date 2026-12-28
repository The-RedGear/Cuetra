using System.Collections.Concurrent;
using System.Globalization;
using System.Security;
using Cuetra.Core.Voice;

namespace Cuetra.Desktop;

/// <summary>
/// The voices installed in Windows (SAPI, through COM: no extra packages). Each clip is spoken into
/// memory as 22 kHz 16-bit mono audio, so the speech queue can pause it, replay it and play it on
/// any output device. One worker thread owns the COM objects.
/// </summary>
internal sealed class WindowsVoices : ISpeechEngine, IDisposable
{
    const int SpeakIsXml = 8;
    const int Format22kHz16BitMono = 22;

    readonly BlockingCollection<Action> _work = new();
    readonly Thread _worker;

    public WindowsVoices()
    {
        _worker = new Thread(() => { foreach (var job in _work.GetConsumingEnumerable()) job(); }) { IsBackground = true, Name = "Cuetra voices" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public string Id => VoiceAlias.WindowsEngineId;
    public string Title => "Windows";

    IReadOnlyList<EngineVoice>? _cache;
    DateTime _cachedAt;

    /// <summary>The installed voices. Kept for a minute, so lists do not wait on a clip being made.</summary>
    public IReadOnlyList<EngineVoice> Voices()
    {
        if (_cache is { } c && DateTime.UtcNow - _cachedAt < TimeSpan.FromMinutes(1)) return c;
        _cache = Load();
        _cachedAt = DateTime.UtcNow;
        return _cache;
    }

    public void ReloadVoices() => _cache = null;

    IReadOnlyList<EngineVoice> Load() => Run(() =>
    {
        dynamic voice = NewVoice();
        dynamic tokens = voice.GetVoices();
        var list = new List<EngineVoice>();
        for (var i = 0; i < (int)tokens.Count; i++)
        {
            dynamic t = tokens.Item(i);
            list.Add(new EngineVoice((string)t.Id, Short((string)t.GetDescription()), Language(t)));
        }
        return (IReadOnlyList<EngineVoice>)list;
    }).GetAwaiter().GetResult();

    public Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias alias, CancellationToken ct) => Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        dynamic voice = NewVoice();
        voice.Voice = Find(voice, alias.EngineVoice);
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
        dynamic format = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpAudioFormat")!)!;
        format.Type = Format22kHz16BitMono;
        stream.Format = format;
        voice.AudioOutputStream = stream;
        voice.Rate = Math.Clamp(alias.Speed, -10, 10);
        voice.Volume = 100;   // volume is set when it plays
        var pitch = Math.Clamp(alias.Pitch, -10, 10);
        voice.Speak($"<pitch absmiddle=\"{pitch.ToString(CultureInfo.InvariantCulture)}\">{SecurityElement.Escape(text)}</pitch>", SpeakIsXml);
        var pcm = (byte[])stream.GetData();
        ct.ThrowIfCancellationRequested();
        if (pcm.Length == 0) throw new InvalidOperationException($"Windows made no sound for {alias.Name}. Try another voice on Voice > Voices.");
        return new SpeechAudio(pcm, 22050, 1, 16);
    });

    /// <summary>"Microsoft David Desktop - English (United States)" is shown as "David".</summary>
    internal static string Short(string description)
    {
        var name = description.Split(" - ")[0].Trim();
        if (name.StartsWith("Microsoft ", StringComparison.Ordinal)) name = name["Microsoft ".Length..];
        if (name.EndsWith(" Desktop", StringComparison.Ordinal)) name = name[..^" Desktop".Length];
        return name.Length > 0 ? name : description;
    }

    static dynamic NewVoice()
    {
        var type = Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new InvalidOperationException("Windows speech is not available on this PC.");
        return Activator.CreateInstance(type)!;
    }

    static dynamic Find(dynamic voice, string id)
    {
        dynamic tokens = voice.GetVoices();
        var names = new List<string>();
        for (var i = 0; i < (int)tokens.Count; i++)
        {
            dynamic t = tokens.Item(i);
            var desc = (string)t.GetDescription();
            if (string.Equals((string)t.Id, id, StringComparison.OrdinalIgnoreCase) || string.Equals(desc, id, StringComparison.OrdinalIgnoreCase) || string.Equals(Short(desc), id, StringComparison.OrdinalIgnoreCase)) return t;
            names.Add(Short(desc));
        }
        throw new InvalidOperationException($"The Windows voice it uses is not installed on this PC any more. Installed: {string.Join(", ", names)}. Pick one on Voice > Voices, or add voices in Windows Settings > Time and language > Speech.");
    }

    static string Language(dynamic token)
    {
        try
        {
            var lcid = ((string)token.GetAttribute("Language")).Split(';')[0];
            return CultureInfo.GetCultureInfo(int.Parse(lcid, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).DisplayName;
        }
        catch (Exception) { return ""; }
    }

    Task<T> Run<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _work.Add(() =>
            {
                try { done.TrySetResult(job()); }
                catch (OperationCanceledException ex) { done.TrySetCanceled(ex.CancellationToken); }
                catch (InvalidOperationException ex) { done.TrySetException(ex); }
                catch (Exception ex) { done.TrySetException(new InvalidOperationException($"Windows could not say it ({ex.Message}).", ex)); }
            });
        }
        catch (InvalidOperationException) { done.TrySetException(new InvalidOperationException("Cuetra is closing.")); }
        return done.Task;
    }

    public void Dispose() => _work.CompleteAdding();
}
