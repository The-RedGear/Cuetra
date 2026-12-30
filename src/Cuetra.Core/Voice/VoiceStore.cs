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
        _file.Viewers ??= new();
        _file.Sounds ??= new();
        _file.Pronunciations ??= new();
        foreach (var s in _file.Sounds.Where(s => string.Equals(s.Color, VoiceSound.OldDefaultColor, StringComparison.OrdinalIgnoreCase))) s.Color = null;
        // Vary pitch and Vary speed from before filters open as Pitch and Speed filters.
        foreach (var s in _file.Sounds)
        {
            AudioFilterChain.UpgradeSound(s);
            foreach (var f in s.Filters) f.Settings = new(f.Settings ?? new(), StringComparer.OrdinalIgnoreCase);
            foreach (var file in s.Files) file.Sounds ??= new();
        }
        foreach (var v in _file.Voices)
        {
            v.Filters ??= new();
            foreach (var f in v.Filters) f.Settings = new(f.Settings ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        _file.RoleVoices = new Dictionary<string, string>(_file.RoleVoices ?? new(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The roles that can have a voice, strongest first: the first a viewer has wins.</summary>
    public static readonly string[] VoiceRoles = [Events.Roles.Broadcaster, Events.Roles.Moderator, Events.Roles.Vip, Events.Roles.Subscriber];

    public IReadOnlyList<ViewerVoice> ViewerVoices { get { lock (_gate) return _file.Viewers.Select(v => v.Copy()).OrderBy(v => v.Viewer, StringComparer.OrdinalIgnoreCase).ToList(); } }

    /// <summary>The voices viewers can pick in chat: on, and allowed on the Viewer voices page.</summary>
    public IReadOnlyList<VoiceAlias> ForViewers { get { lock (_gate) return _file.Voices.Where(CanPick).Select(v => v.Copy()).ToList(); } }

    public static bool CanPick(VoiceAlias v) => v.Enabled && v.ViewersCanPick;

    /// <summary>Lets viewers pick these voices in chat, or not. Saves once.</summary>
    public void SetViewersCanPick(IEnumerable<string> voiceIds, bool allowed)
    {
        var ids = voiceIds.ToHashSet();
        lock (_gate)
        {
            NotBroken();
            foreach (var v in _file.Voices.Where(v => ids.Contains(v.Id))) v.ViewersCanPick = allowed;
            Write();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// The voice a viewer always talks in, by any of their names (login, display name). One they picked
    /// themselves counts only while viewers can pick it; it comes back when you allow it again.
    /// </summary>
    public VoiceAlias? ViewerVoiceFor(params string?[] names)
    {
        lock (_gate)
            foreach (var name in names)
                if (Key(name) is { } key && _file.Viewers.FirstOrDefault(v => string.Equals(v.Viewer, key, StringComparison.OrdinalIgnoreCase)) is { } hit
                    && _file.Voices.FirstOrDefault(v => v.Id == hit.VoiceId) is { } voice && (hit.Picked != true || CanPick(voice)))
                    return voice.Copy();
        return null;
    }

    /// <summary>Gives a viewer their own voice, or takes it away with null. Picked: they chose it in chat. Returns the voice they had.</summary>
    public VoiceAlias? SetViewerVoice(string viewer, string? voiceId, DateTimeOffset now, bool picked = false)
    {
        var key = Key(viewer) ?? throw new InvalidOperationException("Say which viewer, by their name in chat.");
        if (key.Length > 60) throw new InvalidOperationException("That viewer name is too long.");
        VoiceAlias? before;
        lock (_gate)
        {
            NotBroken();
            var old = _file.Viewers.FirstOrDefault(v => string.Equals(v.Viewer, key, StringComparison.OrdinalIgnoreCase));
            before = old is null ? null : _file.Voices.FirstOrDefault(v => v.Id == old.VoiceId)?.Copy();
            if (voiceId is null)
            {
                if (old is null) return null;
                _file.Viewers.Remove(old);
            }
            else
            {
                if (_file.Voices.All(v => v.Id != voiceId)) throw new InvalidOperationException("That voice is gone. Pick another.");
                if (old is null) _file.Viewers.Add(new ViewerVoice { Viewer = key, VoiceId = voiceId, Set = now, Picked = picked });
                else { old.VoiceId = voiceId; old.Set = now; old.Picked = picked; }
            }
            Write();
        }
        Changed?.Invoke();
        return before;
    }

    /// <summary>Role voices by role name; roles without one are left out.</summary>
    public IReadOnlyDictionary<string, string> RoleVoices { get { lock (_gate) return new Dictionary<string, string>(_file.RoleVoices, StringComparer.OrdinalIgnoreCase); } }

    /// <summary>The voice for the strongest of these roles that has one.</summary>
    public VoiceAlias? RoleVoiceFor(IEnumerable<string>? roles)
    {
        if (roles is null) return null;
        var have = roles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
            foreach (var role in VoiceRoles)
                if (have.Contains(role) && _file.RoleVoices.TryGetValue(role, out var id) && _file.Voices.FirstOrDefault(v => v.Id == id) is { } voice)
                    return voice.Copy();
        return null;
    }

    public void SetRoleVoice(string role, string? voiceId)
    {
        if (!VoiceRoles.Contains(role, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException($"Roles with a voice are {string.Join(", ", VoiceRoles)}.");
        lock (_gate)
        {
            NotBroken();
            if (voiceId is null) _file.RoleVoices.Remove(role);
            else
            {
                if (_file.Voices.All(v => v.Id != voiceId)) throw new InvalidOperationException("That voice is gone. Pick another.");
                _file.RoleVoices[role] = voiceId;
            }
            Write();
        }
        Changed?.Invoke();
    }

    static string? Key(string? name) => name?.Trim().TrimStart('@') is { Length: > 0 } k ? k : null;

    readonly bool _broken;

    /// <summary>Raised after any change.</summary>
    public event Action? Changed;

    /// <summary>A sound or voice got a new name: the old name, then the new one. Recipes that named it follow.</summary>
    public event Action<Recipes.NamedThing, string, string>? Renamed;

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
        if (v.Volume is < 0 or > VoiceAlias.MaxVolume) return $"Volume goes from 0 to {VoiceAlias.MaxVolume}%.";
        if (!string.IsNullOrEmpty(v.Color) && !Colors.IsMatch(v.Color)) return "The color must look like #3FA36B, or be empty for no color.";
        if ((v.Group?.Length ?? 0) > 60 || (v.Folder?.Length ?? 0) > 60) return "Keep category and folder names to 60 characters or fewer.";
        if (AudioFilterChain.Check(v.Filters, null, "Filters").FirstOrDefault() is { } badFilter) return badFilter;
        lock (_gate)
        {
            if (_file.Voices.FirstOrDefault(o => o.Id != v.Id && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is { } taken)
                return $"There is already a voice called {taken.Name}. Each needs its own name, so its [tag] is clear.";
            if (_file.Sounds.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is { } sound)
                return $"There is a sound called {sound.Name}, and [{sound.Name}] can only mean one thing. Pick another name.";
        }
        return null;
    }

    // ---- Sound effects

    public IReadOnlyList<VoiceSound> Sounds { get { lock (_gate) return _file.Sounds.Select(s => s.Copy()).ToList(); } }

    public VoiceSound? FindSound(string? idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        var key = idOrName.Trim().Trim('[', ']');
        lock (_gate)
            return (_file.Sounds.FirstOrDefault(s => s.Id == key) ?? _file.Sounds.FirstOrDefault(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase)))?.Copy();
    }

    /// <summary>Why this sound cannot be saved, or null.</summary>
    public string? Problem(VoiceSound s)
    {
        var name = (s.Name ?? "").Trim();
        if (name.Length == 0) return "Give the sound a name. Chat types it in brackets, like [boom].";
        if (name.Length > 40) return "Keep the name to 40 characters or fewer.";
        if (name.IndexOfAny(new[] { '[', ']', '%' }) >= 0) return "A name cannot have [, ] or % in it.";
        if (s.Volume is < 0 or > VoiceAlias.MaxVolume) return $"Volume goes from 0 to {VoiceAlias.MaxVolume}%.";
        if (s.Color is { Length: > 0 } color && !Colors.IsMatch(color)) return "The color must look like #3FA36B.";
        if ((s.Group?.Length ?? 0) > 60 || (s.Folder?.Length ?? 0) > 60) return "Keep category and folder names to 60 characters or fewer.";
        if (s.Files.Count > 200) return "Use at most 200 files for one sound.";
        if (s.Files.FirstOrDefault(f => !f.Folder && !VoiceSound.Extensions.Contains(Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase)) is { } odd)
            return $"{Path.GetFileName(odd.Path)} is not a sound Cuetra can play. Use WAV, MP3, FLAC, OGG, M4A or WMA.";
        if (s.Files.FirstOrDefault(f => f.Folder && !SoundFolders.IsLocalPath(f.Path)) is { } far)
            return $"{far.Name}: use a folder on this PC, like C:\\Sounds\\Hype.";
        if (s.Files.FirstOrDefault(f => f.Folder && !SoundFile.Orders.Contains(f.Order)) is { } mixed) return $"{mixed.Name}: pick shuffle, random or in order.";
        if (s.Files.FirstOrDefault(f => f.Volume is < 0 or > VoiceAlias.MaxVolume) is { } loud) return $"{Path.GetFileName(loud.Path)}: volume goes from 0 to {VoiceAlias.MaxVolume}%.";
        if (s.Files.FirstOrDefault(f => f.Weight is < 1 or > 100) is { } heavy) return $"{Path.GetFileName(heavy.Path)}: how often goes from 1 to 100.";
        if (!double.IsFinite(s.PauseSeconds) || s.PauseSeconds < 0.1 || s.PauseSeconds > 60) return "A pause goes from 0.1 to 60 seconds.";
        if (!Enum.IsDefined(s.Mode)) return "Pick what the sound does.";
        if (!double.IsFinite(s.PitchLow) || !double.IsFinite(s.PitchHigh) || Math.Min(s.PitchLow, s.PitchHigh) < -Varispeed.Limit || Math.Max(s.PitchLow, s.PitchHigh) > Varispeed.Limit)
            return "Pitch goes from -12 to +12 semitones.";
        if (s.PitchLow > s.PitchHigh) return "Pitch: put the lower number first, like -3 to 3.";
        if (!double.IsFinite(s.SpeedLow) || !double.IsFinite(s.SpeedHigh) || Math.Min(s.SpeedLow, s.SpeedHigh) < Varispeed.SlowestSpeed || Math.Max(s.SpeedLow, s.SpeedHigh) > Varispeed.FastestSpeed)
            return "Speed goes from 50% to 200%.";
        if (s.SpeedLow > s.SpeedHigh) return "Speed: put the slower number first, like 90% to 110%.";
        if (s.Mode != SoundMode.Pause && s.Files.Count > 0 && !s.Files.Any(f => f.Enabled)) return "Turn on at least one file, or the sound has nothing to play.";
        if (AudioFilterChain.Check(s.Filters, null, "Filters").FirstOrDefault() is { } badFilter) return badFilter;
        foreach (var folder in s.Files.Where(f => f.Folder))
            if (FolderSounds.Check(folder.Sounds, folder.Name).FirstOrDefault() is { } badSound) return badSound;
        if (s.CensorWords.Count > 100) return "Use at most 100 words to replace.";
        if (s.CensorWords.FirstOrDefault(w => w.Length > 60 || w.IndexOfAny(new[] { '[', ']' }) >= 0) is { } badWord) return $"\"{badWord}\" cannot be replaced: keep words under 60 characters, without [ or ].";
        lock (_gate)
        {
            foreach (var word in s.CensorWords)
                if (_file.Sounds.FirstOrDefault(o => o.Id != s.Id && o.CensorWords.Contains(word, StringComparer.OrdinalIgnoreCase)) is { } other)
                    return $"The sound {other.Name} already replaces \"{word}\". A word can play only one sound.";
            if (_file.Sounds.FirstOrDefault(o => o.Id != s.Id && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is { } taken)
                return $"There is already a sound called {taken.Name}.";
            if (_file.Voices.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) is { } voice)
                return $"There is a voice called {voice.Name}, and [{voice.Name}] can only mean one thing. Pick another name.";
        }
        return null;
    }

    public VoiceSound SaveSound(VoiceSound sound)
    {
        var s = sound.Copy();
        s.Name = (s.Name ?? "").Trim();
        s.Files = s.Files.Where(f => !string.IsNullOrWhiteSpace(f.Path)).Select(f => { f.Path = f.Path.Trim(); return f; })
            .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        s.CensorWords = s.CensorWords.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.Device = string.IsNullOrWhiteSpace(s.Device) ? null : s.Device.Trim();
        s.Color = string.IsNullOrWhiteSpace(s.Color) ? null : s.Color.Trim();
        s.Icon = string.IsNullOrWhiteSpace(s.Icon) ? null : s.Icon.Trim();
        s.Group = string.IsNullOrWhiteSpace(s.Group) ? null : s.Group.Trim();
        // A folder belongs to a category: no category, no folder.
        s.Folder = s.Group is null || string.IsNullOrWhiteSpace(s.Folder) ? null : s.Folder.Trim();
        if (Problem(s) is { } problem)
        {
            _activity.Error("voice", $"The sound {(s.Name.Length > 0 ? s.Name : "(no name)")} was not saved. {problem}");
            throw new InvalidOperationException(problem);
        }
        string? oldName;
        lock (_gate)
        {
            NotBroken();
            var i = _file.Sounds.FindIndex(o => o.Id == s.Id);
            oldName = i >= 0 ? _file.Sounds[i].Name : null;
            if (i >= 0) _file.Sounds[i] = s; else _file.Sounds.Add(s);
            Write();
        }
        Changed?.Invoke();
        if (oldName is not null && !oldName.Equals(s.Name, StringComparison.Ordinal)) Renamed?.Invoke(Recipes.NamedThing.Sound, oldName, s.Name);
        return s.Copy();
    }

    /// <summary>
    /// Drag to reorder on Voice > Sounds: puts a sound just before or after another one, in that
    /// sound's category and folder. Saves once. False when either sound is gone.
    /// </summary>
    public bool MoveSound(string id, string nextTo, bool after)
    {
        lock (_gate)
        {
            NotBroken();
            var s = _file.Sounds.FirstOrDefault(o => o.Id == id);
            var target = _file.Sounds.FirstOrDefault(o => o.Id == nextTo);
            if (s is null || target is null) return false;
            if (ReferenceEquals(s, target)) return true;
            (s.Group, s.Folder) = (target.Group, target.Folder);
            _file.Sounds.Remove(s);
            var at = _file.Sounds.IndexOf(target);
            _file.Sounds.Insert(after ? at + 1 : at, s);
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    public bool DeleteSound(string id)
    {
        lock (_gate)
        {
            NotBroken();
            if (_file.Sounds.RemoveAll(s => s.Id == id) == 0) return false;
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Adds or updates a voice. Throws with the reason when it cannot be saved.</summary>
    public VoiceAlias Save(VoiceAlias voice)
    {
        var v = voice.Copy();
        v.Name = (v.Name ?? "").Trim();
        v.Output = string.IsNullOrWhiteSpace(v.Output) ? null : v.Output.Trim();
        v.Group = string.IsNullOrWhiteSpace(v.Group) ? null : v.Group.Trim();
        // A folder belongs to a category: no category, no folder.
        v.Folder = v.Group is null || string.IsNullOrWhiteSpace(v.Folder) ? null : v.Folder.Trim();
        if (Problem(v) is { } problem) throw new InvalidOperationException(problem);
        string? oldName;
        lock (_gate)
        {
            NotBroken();
            var i = _file.Voices.FindIndex(o => o.Id == v.Id);
            oldName = i >= 0 ? _file.Voices[i].Name : null;
            if (i >= 0) _file.Voices[i] = v; else _file.Voices.Add(v);
            if (_file.Settings.DefaultVoiceId is null) _file.Settings.DefaultVoiceId = v.Id;
            Write();
        }
        Changed?.Invoke();
        if (oldName is not null && !oldName.Equals(v.Name, StringComparison.Ordinal)) Renamed?.Invoke(Recipes.NamedThing.Voice, oldName, v.Name);
        return v.Copy();
    }

    /// <summary>
    /// Drag to reorder on Voice > Voices: puts a voice just before or after another one, in that
    /// voice's category and folder. Saves once. False when either voice is gone.
    /// </summary>
    public bool MoveVoice(string id, string nextTo, bool after)
    {
        lock (_gate)
        {
            NotBroken();
            var v = _file.Voices.FirstOrDefault(o => o.Id == id);
            var target = _file.Voices.FirstOrDefault(o => o.Id == nextTo);
            if (v is null || target is null) return false;
            if (ReferenceEquals(v, target)) return true;
            (v.Group, v.Folder) = (target.Group, target.Folder);
            _file.Voices.Remove(v);
            var at = _file.Voices.IndexOf(target);
            _file.Voices.Insert(after ? at + 1 : at, v);
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    // ---- Pronunciation

    /// <summary>A rule for one voice wins over one for all voices, and a longer word over a shorter one.</summary>
    public IReadOnlyList<Pronunciation> Pronunciations { get { lock (_gate) return _file.Pronunciations.Select(p => p.Copy()).ToList(); } }

    /// <summary>Why this rule cannot be saved, or null.</summary>
    public string? Problem(Pronunciation p)
    {
        var written = (p.Written ?? "").Trim();
        if (written.Length == 0) return "Type the word as it is written.";
        if (written.Length > 60) return "Keep the written word to 60 characters or fewer.";
        if (written.IndexOfAny(new[] { '[', ']' }) >= 0) return "A word cannot have [ or ] in it: those are voice and sound tags.";
        if (p.Choices.Count == 0) return "Type how to say it. Separate choices with commas to pick one at random.";
        if ((p.Spoken ?? "").Length > 200) return "Keep how to say it to 200 characters or fewer.";
        if ((p.Spoken ?? "").IndexOfAny(new[] { '[', ']' }) >= 0) return "How to say it cannot have [ or ] in it.";
        lock (_gate)
        {
            if (_file.Pronunciations.Count >= 1000 && _file.Pronunciations.All(o => o.Id != p.Id)) return "Use at most 1000 pronunciations.";
            if (p.VoiceId is { } id && _file.Voices.All(v => v.Id != id)) return "That voice is gone. Pick another, or All voices.";
            if (_file.Pronunciations.FirstOrDefault(o => o.Id != p.Id && o.VoiceId == p.VoiceId && string.Equals(o.Written.Trim(), written, StringComparison.OrdinalIgnoreCase)) is { } taken)
                return $"There is already a rule for \"{(taken.Hidden ? "that word" : taken.Written)}\" {(p.VoiceId is null ? "for all voices" : "for that voice")}. Edit it instead.";
        }
        return null;
    }

    public Pronunciation SavePronunciation(Pronunciation rule)
    {
        var p = rule.Copy();
        p.Written = (p.Written ?? "").Trim();
        p.Spoken = string.Join(", ", p.Choices);
        p.VoiceId = string.IsNullOrWhiteSpace(p.VoiceId) ? null : p.VoiceId.Trim();
        if (Problem(p) is { } problem) throw new InvalidOperationException(problem);
        lock (_gate)
        {
            NotBroken();
            var i = _file.Pronunciations.FindIndex(o => o.Id == p.Id);
            if (i >= 0) _file.Pronunciations[i] = p; else _file.Pronunciations.Add(p);
            Write();
        }
        Changed?.Invoke();
        return p.Copy();
    }

    public bool DeletePronunciation(string id)
    {
        lock (_gate)
        {
            NotBroken();
            if (_file.Pronunciations.RemoveAll(p => p.Id == id) == 0) return false;
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            NotBroken();
            if (_file.Voices.RemoveAll(v => v.Id == id) == 0) return false;
            // Pronunciations for it alone go with it.
            _file.Pronunciations.RemoveAll(p => p.VoiceId == id);
            // Viewers and roles that used it go back to the usual voice.
            _file.Viewers.RemoveAll(v => v.VoiceId == id);
            foreach (var role in _file.RoleVoices.Where(r => r.Value == id).Select(r => r.Key).ToList()) _file.RoleVoices.Remove(role);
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
            _file.Settings.SoundDevice = Blank(settings.SoundDevice);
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
        DefaultVoiceId = s.DefaultVoiceId, OutputDevice = s.OutputDevice, PreviewDevice = s.PreviewDevice, SoundDevice = s.SoundDevice, Volume = s.Volume, WriteTextFiles = s.WriteTextFiles,
        ViewerFilterTags = s.ViewerFilterTags,
    };
}
