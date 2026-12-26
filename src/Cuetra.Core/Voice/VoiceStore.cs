using System.Text.Json;
using System.Text.RegularExpressions;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

/// <summary>The voices on the Voice page and the Output tab, saved in Voice/voices.json.</summary>
public sealed class VoiceStore
{
    public const string FileName = "voices.json";
    static readonly Regex Colors = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    VoiceFile _file = new();

    public VoiceStore(string folder, ActivityLog activity)
    {
        _activity = activity;
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, FileName);
        if (!File.Exists(_path)) return;
        try { _file = AtomicFile.ReadJson<VoiceFile>(_path) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _activity.Error("voice", $"Voice/{FileName} could not be read ({ex.Message}). Your voices are not loaded; fix the file or restore it from Backups, then restart Cuetra.");
            _broken = true;
        }
        _file.Voices ??= new();
        _file.Settings ??= new();
    }

    readonly bool _broken;

    /// <summary>Raised after any change.</summary>
    public event Action? Changed;

    public IReadOnlyList<VoiceAlias> All { get { lock (_gate) return _file.Voices.Select(v => v.Copy()).ToList(); } }

    public VoiceSettings Settings
    {
        get { lock (_gate) return Clone(_file.Settings); }
    }

    public VoiceAlias? Find(string? idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        var key = idOrName.Trim();
        lock (_gate)
            return (_file.Voices.FirstOrDefault(v => v.Id == key)
                    ?? _file.Voices.FirstOrDefault(v => string.Equals(v.Name, key, StringComparison.OrdinalIgnoreCase)))?.Copy();
    }

    /// <summary>The default voice: the one picked as default, else the first that is on, else the first.</summary>
    public VoiceAlias? Default
    {
        get
        {
            lock (_gate)
                return (_file.Voices.FirstOrDefault(v => v.Id == _file.Settings.DefaultVoiceId)
                        ?? _file.Voices.FirstOrDefault(v => v.Enabled) ?? _file.Voices.FirstOrDefault())?.Copy();
        }
    }

    /// <summary>Why this voice cannot be saved, or null.</summary>
    public string? Problem(VoiceAlias v)
    {
        var name = (v.Name ?? "").Trim();
        if (name.Length == 0) return "Give the voice a name. It is also the [tag] chat types to use it.";
        if (name.Length > 40) return "Keep the name to 40 characters or fewer.";
        if (name.IndexOfAny(new[] { '[', ']' }) >= 0) return "A name cannot have [ or ] in it, because chat types it inside brackets.";
        if (string.IsNullOrWhiteSpace(v.EngineVoice)) return "Pick which voice it uses.";
        if (v.Speed is < -10 or > 10) return "Speed goes from -10 to 10.";
        if (v.Pitch is < -10 or > 10) return "Pitch goes from -10 to 10.";
        if (v.Volume is < 0 or > 100) return "Volume goes from 0 to 100.";
        if (!Colors.IsMatch(v.Color ?? "")) return "The color must look like #3FA36B.";
        lock (_gate)
            if (_file.Voices.FirstOrDefault(o => o.Id != v.Id && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is { } taken)
                return $"There is already a voice called {taken.Name}. Each needs its own name, so its [tag] is clear.";
        return null;
    }

    /// <summary>Adds or updates a voice. Throws with the reason when it cannot be saved.</summary>
    public VoiceAlias Save(VoiceAlias voice)
    {
        var v = voice.Copy();
        v.Name = (v.Name ?? "").Trim();
        v.Output = string.IsNullOrWhiteSpace(v.Output) ? null : v.Output.Trim();
        if (Problem(v) is { } problem) throw new InvalidOperationException(problem);
        lock (_gate)
        {
            NotBroken();
            var i = _file.Voices.FindIndex(o => o.Id == v.Id);
            if (i >= 0) _file.Voices[i] = v; else _file.Voices.Add(v);
            if (_file.Settings.DefaultVoiceId is null) _file.Settings.DefaultVoiceId = v.Id;
            Write();
        }
        Changed?.Invoke();
        return v.Copy();
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            NotBroken();
            if (_file.Voices.RemoveAll(v => v.Id == id) == 0) return false;
            if (_file.Settings.DefaultVoiceId == id) _file.Settings.DefaultVoiceId = _file.Voices.FirstOrDefault()?.Id;
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    public void SetDefault(string id)
    {
        lock (_gate)
        {
            NotBroken();
            if (_file.Voices.All(v => v.Id != id)) throw new InvalidOperationException("That voice is gone. Pick another.");
            _file.Settings.DefaultVoiceId = id;
            Write();
        }
        Changed?.Invoke();
    }

    public void SaveSettings(VoiceSettings settings)
    {
        if (settings.Volume is < 0 or > 100) throw new InvalidOperationException("Volume goes from 0 to 100.");
        lock (_gate)
        {
            NotBroken();
            var keep = _file.Settings.DefaultVoiceId;
            _file.Settings = Clone(settings);
            _file.Settings.DefaultVoiceId = keep;
            _file.Settings.OutputDevice = Blank(settings.OutputDevice);
            _file.Settings.PreviewDevice = Blank(settings.PreviewDevice);
            Write();
        }
        Changed?.Invoke();
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    void NotBroken()
    {
        if (_broken) throw new InvalidOperationException($"Voice/{FileName} could not be read when Cuetra started, so changes are not saved over it. Fix or restore the file, then restart Cuetra.");
    }

    void Write() => AtomicFile.WriteJson(_path, _file);

    static VoiceSettings Clone(VoiceSettings s) => new()
    {
        DefaultVoiceId = s.DefaultVoiceId, OutputDevice = s.OutputDevice, PreviewDevice = s.PreviewDevice, Volume = s.Volume, WriteTextFiles = s.WriteTextFiles,
    };
}
