using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Voice;

namespace Cuetra.Core.PngTuber;

/// <summary>One avatar's line in UserData/PngTuber/avatars.json: its folder, its hotkey and how it switches in.</summary>
public sealed class PngAvatarEntry
{
    /// <summary>The folder in UserData/PngTuber, like default or cozy.</summary>
    public string Folder { get; set; } = "";
    /// <summary>Switches to this avatar from anywhere, like Ctrl+Alt+1. Empty for none.</summary>
    public string Hotkey { get; set; } = "";
    /// <summary>cut or fade.</summary>
    public string Switch { get; set; } = PngTuberAvatars.Fade;
    public int SwitchMs { get; set; } = 300;
    /// <summary>Hidden on stream: its browser sources show nothing until it is shown again. Saved, so it stays hidden after a restart.</summary>
    public bool Hidden { get; set; }
    /// <summary>How it appeared and disappeared before pieces: pop, fade or cut. Read from older files only; <see cref="Show"/> takes over once set.</summary>
    public string ShowWith { get; set; } = PngTuberAvatars.Pop;
    public int ShowMs { get; set; } = 350;
    /// <summary>How it appears and disappears: pieces like slide and spin that play together. Null until set: then it is <see cref="ShowWith"/> as pieces.</summary>
    public PngShowAnimation? Show { get; set; }
    /// <summary>Shows or hides this avatar from anywhere, like Ctrl+Alt+H. Empty for none.</summary>
    public string ShowHotkey { get; set; } = "";
}

/// <summary>UserData/PngTuber/avatars.json: the avatars in page order and the one on show.</summary>
public sealed class PngAvatarsFile
{
    public int Version { get; set; } = 1;
    public string Shown { get; set; } = "";
    public List<PngAvatarEntry> Avatars { get; set; } = new();
}

/// <summary>
/// Every PNG Tuber avatar: each is its own folder in UserData/PngTuber with its own avatar.json and
/// pictures, run by its own <see cref="PngTuberService"/>. One is on show: the page edits it, the
/// /pngtuber browser source shows it, and steps with an empty Avatar box change it. A browser source
/// can pin another one with /pngtuber?avatar=Name, so two can be on screen at once.
/// </summary>
public sealed class PngTuberAvatars : IPlaybackWatcher, IDisposable
{
    public const string FileName = "avatars.json";
    public const string Cut = "cut", Fade = "fade", Pop = "pop";
    /// <summary>Trigger type, from source cuetra: an avatar was shown or hidden on stream.</summary>
    public const string VisibleType = "pngtuber.visible";
    /// <summary>Trigger type, from source cuetra.</summary>
    public const string SwitchedType = "pngtuber.avatar";
    public const int MostAvatars = 20, LongestName = 40, LongestSwitchMs = 5000;
    public static readonly string[] VariableNames = ["pngAvatar", "pngAvatars", "pngAvatarCount", "pngAvatarShown", "pngShowAnimation"];

    sealed class Slot(PngAvatarEntry entry, PngTuberService service)
    {
        public readonly PngAvatarEntry Entry = entry;
        public readonly PngTuberService Service = service;
        /// <summary>A step's one-off animation for the latest show or hide, until the next one.</summary>
        public PngShowAnimation? Once;
    }

    readonly ActivityLog _activity;
    readonly Func<long>? _now;
    readonly bool _watch;
    readonly string? _deleted;
    readonly object _gate = new();
    readonly List<Slot> _slots = new();
    Slot _shown;
    IMicInput? _mic;
    Func<string, Dictionary<string, object?>, Task>? _publish;
    bool _pageOpen;
    int _switchSeq;
    TaskCompletionSource _switched = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool _disposed;

    /// <param name="root">UserData/PngTuber.</param>
    /// <param name="deleted">Where a deleted avatar's folder goes, like UserData/Backups/Deleted. Null deletes it for good.</param>
    /// <param name="watch">False in tests: no timers.</param>
    public PngTuberAvatars(string root, ActivityLog activity, Func<long>? now = null, bool watch = true, string? deleted = null)
    {
        Root = root;
        _activity = activity;
        _now = now;
        _watch = watch;
        _deleted = deleted;
        var file = Read();
        var entries = new List<PngAvatarEntry>();
        foreach (var e in file.Avatars)
        {
            var folder = (e.Folder ?? "").Trim();
            if (!SafeFolder(folder) || entries.Any(x => string.Equals(x.Folder, folder, StringComparison.OrdinalIgnoreCase))) continue;
            if (!File.Exists(Path.Combine(root, folder, "avatar.json")))
            {
                _activity.Warn(PngTuberService.Category, $"PNG Tuber: the avatar folder UserData/PngTuber/{folder} has no avatar.json any more, so Cuetra left it out.");
                continue;
            }
            e.Folder = folder;
            entries.Add(e);
        }
        // Folders added by hand, and today's single avatar in default: each folder with an avatar.json is an avatar.
        if (Directory.Exists(root))
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(dir);
                if (!SafeFolder(name) || !File.Exists(Path.Combine(dir, "avatar.json"))) continue;
                if (entries.Any(x => string.Equals(x.Folder, name, StringComparison.OrdinalIgnoreCase))) continue;
                entries.Add(new PngAvatarEntry { Folder = name });
            }
        // It starts with one empty avatar, like before there were several.
        if (entries.Count == 0) entries.Add(new PngAvatarEntry { Folder = "default" });
        foreach (var e in entries.Take(MostAvatars)) _slots.Add(Make(e));
        _shown = _slots.FirstOrDefault(s => string.Equals(s.Entry.Folder, file.Shown, StringComparison.OrdinalIgnoreCase)) ?? _slots[0];
    }

    /// <summary>UserData/PngTuber.</summary>
    public string Root { get; }
    string ListFile => Path.Combine(Root, FileName);

    PngAvatarsFile Read()
    {
        try { return AtomicFile.ReadJson<PngAvatarsFile>(ListFile) ?? new PngAvatarsFile(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            try { File.Copy(ListFile, ListFile + ".bad", overwrite: true); } catch (IOException) { }
            _activity.Error(PngTuberService.Category, $"PNG Tuber: {FileName} in UserData/PngTuber could not be read ({e.Message}). Cuetra found your avatars by their folders and kept the old file as {FileName}.bad. Set their hotkeys again.");
            return new PngAvatarsFile();
        }
    }

    /// <summary>Writes avatars.json.</summary>
    void WriteList()
    {
        PngAvatarsFile file;
        lock (_gate) file = new PngAvatarsFile { Shown = _shown.Entry.Folder, Avatars = _slots.Select(s => s.Entry).ToList() };
        Directory.CreateDirectory(Root);
        AtomicFile.WriteJson(ListFile, file);
    }

    /// <summary>A folder name Cuetra makes or accepts: letters, digits, - and _, nothing that could reach outside UserData/PngTuber.</summary>
    static bool SafeFolder(string name) =>
        name.Length is > 0 and <= 60 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    Slot Make(PngAvatarEntry entry)
    {
        var service = new PngTuberService(Root, Path.Combine(Root, entry.Folder), _activity, _now, _watch) { Mic = _mic };
        var slot = new Slot(entry, service);
        service.OtherHotkeys = chord => AvatarUsing(chord, null) is { } other ? $"{chord} already switches to {other.Service.Avatar.Name}." : null;
        service.Changed += () =>
        {
            if (Volatile.Read(ref _shown) == slot) try { Changed?.Invoke(); } catch { }
        };
        service.Heard += db =>
        {
            if (Volatile.Read(ref _shown) == slot) try { Heard?.Invoke(db); } catch { }
        };
        service.HotkeysChanged += () => { if (Volatile.Read(ref _shown) == slot) RaiseHotkeys(); };
        service.Publish = (type, data) =>
        {
            if (_publish is not { } publish) return Task.CompletedTask;
            // Talking follows the one mic for every avatar: only the one on show says so, once.
            if (type is PngTuberService.StartedTalkingType or PngTuberService.StoppedTalkingType && Volatile.Read(ref _shown) != slot) return Task.CompletedTask;
            data["pngAvatar"] = service.Avatar.Name;
            return publish(type, data);
        };
        return slot;
    }

    // ------------------------------------------------------------------ the avatars

    /// <summary>The avatar on show: the page edits it, /pngtuber shows it.</summary>
    public PngTuberService Shown { get { lock (_gate) return _shown.Service; } }

    /// <summary>Every avatar, in page order.</summary>
    public IReadOnlyList<PngTuberService> All { get { lock (_gate) return _slots.Select(s => s.Service).ToList(); } }

    public int Count { get { lock (_gate) return _slots.Count; } }

    /// <summary>The avatar on show changed, an avatar was added, copied, renamed or deleted, or the shown avatar changed. Any thread.</summary>
    public event Action? Changed;

    /// <summary>The avatar on show heard the mic, in dB. Any thread.</summary>
    public event Action<double>? Heard;

    /// <summary>A shortcut was added, changed or taken away, or another avatar came on show: Windows shortcuts need setting again.</summary>
    public event Action? HotkeysChanged;

    void RaiseHotkeys() { try { HotkeysChanged?.Invoke(); } catch { } }
    void RaiseChanged() { try { Changed?.Invoke(); } catch { } }

    /// <summary>An avatar by its name, then its folder, any case. Empty or null: the one on show. Null when there is no such avatar.</summary>
    public PngTuberService? Find(string? nameOrFolder)
    {
        var key = (nameOrFolder ?? "").Trim();
        lock (_gate)
        {
            if (key.Length == 0) return _shown.Service;
            // The folder first: copied links name it, and it never changes when the avatar is renamed.
            return (_slots.FirstOrDefault(s => string.Equals(s.Entry.Folder, key, StringComparison.OrdinalIgnoreCase))
                ?? _slots.FirstOrDefault(s => string.Equals(s.Service.Avatar.Name, key, StringComparison.OrdinalIgnoreCase)))?.Service;
        }
    }

    Slot SlotOf(PngTuberService avatar)
    {
        lock (_gate) return _slots.FirstOrDefault(s => s.Service == avatar) ?? throw new ArgumentException("That avatar is not one of these.", nameof(avatar));
    }

    /// <summary>An avatar's folder name in UserData/PngTuber, which a pinned browser source can use too.</summary>
    public string FolderOf(PngTuberService avatar) => SlotOf(avatar).Entry.Folder;

    public string HotkeyOf(PngTuberService avatar) => SlotOf(avatar).Entry.Hotkey;

    /// <summary>How an avatar comes on show: cut or fade, and how long a fade takes.</summary>
    public (string How, int Ms) SwitchOf(PngTuberService avatar)
    {
        var e = SlotOf(avatar).Entry;
        return (e.Switch == Cut ? Cut : Fade, Math.Clamp(e.SwitchMs, 0, LongestSwitchMs));
    }

    /// <summary>The names of the avatars that are not this one, for "there is no avatar called X" lines.</summary>
    public string Names() => string.Join(", ", All.Select(a => a.Avatar.Name));

    /// <summary>
    /// Puts an avatar on show, on stream too: the page edits it and /pngtuber fades or cuts to it.
    /// Fires PNG Tuber avatar switched. False when it was already on show.
    /// </summary>
    public bool Switch(PngTuberService avatar, string by = "")
    {
        Slot before, slot = SlotOf(avatar);
        int seq;
        TaskCompletionSource done;
        lock (_gate)
        {
            if (_shown == slot) return false;
            before = _shown;
            Volatile.Write(ref _shown, slot);
            seq = ++_switchSeq;
            done = _switched;
            _switched = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        before.Service.PageOpen = false;
        slot.Service.PageOpen = _pageOpen;
        done.TrySetResult();
        try { WriteList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Warn(PngTuberService.Category, $"PNG Tuber: switched to {avatar.Avatar.Name}, but could not save that in UserData/PngTuber/{FileName} ({e.Message}). Cuetra opens on {before.Service.Avatar.Name} next time.");
        }
        _activity.Info(PngTuberService.Category, $"PNG Tuber: {avatar.Avatar.Name} is on show now{(by.Length > 0 ? $" ({by})" : "")}.");
        RaiseChanged();
        RaiseHotkeys();   // each avatar has its own expression and move hotkeys
        if (_publish is { } publish)
            Fire(publish, SwitchedType, new()
            {
                ["pngAvatar"] = avatar.Avatar.Name, ["pngAvatarFolder"] = slot.Entry.Folder, ["pngAvatarBefore"] = before.Service.Avatar.Name,
                ["pngAvatarBy"] = by, ["pngAvatarCount"] = Count,
            });
        return true;
    }

    /// <summary>The next avatar in page order, or the one before (<paramref name="step"/> -1), round again.</summary>
    public PngTuberService Next(int step = 1)
    {
        lock (_gate)
        {
            var at = _slots.IndexOf(_shown);
            return _slots[((at + step) % _slots.Count + _slots.Count) % _slots.Count].Service;
        }
    }

    void Fire(Func<string, Dictionary<string, object?>, Task> publish, string type, Dictionary<string, object?> data)
    {
        try
        {
            _ = publish(type, data).ContinueWith(t => _activity.Error(PngTuberService.Category, $"PNG Tuber: a recipe for {type} failed: {t.Exception?.GetBaseException().Message}"),
                TaskContinuationOptions.OnlyOnFaulted);
        }
        catch (Exception e) { _activity.Error(PngTuberService.Category, $"PNG Tuber: could not fire {type}: {e.Message}"); }
    }

    /// <summary>A name no avatar has, from <paramref name="wanted"/>: "Me", then "Me 2".</summary>
    string FreeName(string wanted)
    {
        var baseName = string.IsNullOrWhiteSpace(wanted) ? "Avatar" : wanted.Trim();
        if (baseName.Length > LongestName) baseName = baseName[..LongestName].Trim();
        var name = baseName;
        for (var n = 2; Find(name) is { } other && string.Equals(other.Avatar.Name, name, StringComparison.OrdinalIgnoreCase); n++) name = $"{baseName} {n}";
        return name;
    }

    /// <summary>A new folder name in UserData/PngTuber, from the avatar's name: "Me, cozy" is me-cozy.</summary>
    string FreeFolder(string name)
    {
        var chars = name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var baseName = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (baseName.Length > 40) baseName = baseName[..40].Trim('-');
        if (baseName.Length == 0) baseName = "avatar";
        var folder = baseName;
        for (var n = 2; Directory.Exists(Path.Combine(Root, folder)) || _slots.Any(s => string.Equals(s.Entry.Folder, folder, StringComparison.OrdinalIgnoreCase)); n++)
            folder = $"{baseName}-{n}";
        return folder;
    }

    /// <summary>Saves avatars that have never been saved, so their folder counts as an avatar after a restart.</summary>
    void SaveUnsaved()
    {
        foreach (var a in All.Where(a => !File.Exists(a.AvatarFile))) a.Save();
    }

    /// <summary>Makes a new empty avatar after the others and saves. Returns it, or null with what is wrong.</summary>
    public (PngTuberService? Avatar, string Said) Add(string? name = null)
    {
        if (Count >= MostAvatars) return (null, $"That is {MostAvatars} avatars, the most there can be. Delete one first.");
        SaveUnsaved();
        var title = FreeName(name ?? "Avatar");
        string folder;
        lock (_gate) folder = FreeFolder(title);
        Directory.CreateDirectory(Path.Combine(Root, folder));
        AtomicFile.WriteJson(Path.Combine(Root, folder, "avatar.json"), new PngAvatar { Name = title });
        var slot = Make(new PngAvatarEntry { Folder = folder });
        lock (_gate) _slots.Add(slot);
        WriteList();
        _activity.Info(PngTuberService.Category, $"PNG Tuber: added the avatar {title}, in UserData/PngTuber/{folder}.");
        RaiseChanged();
        return (slot.Service, $"Added {title}. Give it pictures, then switch to it from the row under the title.");
    }

    /// <summary>Copies an avatar with its pictures, expressions and moves, right after it, and saves. Returns the copy, or null with what is wrong.</summary>
    public (PngTuberService? Avatar, string Said) Copy(PngTuberService avatar)
    {
        if (Count >= MostAvatars) return (null, $"That is {MostAvatars} avatars, the most there can be. Delete one first.");
        var from = SlotOf(avatar);
        SaveUnsaved();
        avatar.Save();
        var title = FreeName(avatar.Avatar.Name + " copy");
        string folder;
        lock (_gate) folder = FreeFolder(title);
        var to = Path.Combine(Root, folder);
        Directory.CreateDirectory(to);
        try
        {
            foreach (var file in Directory.GetFiles(avatar.AvatarFolder))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".bad", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                AtomicFile.WriteAllBytes(Path.Combine(to, name), File.ReadAllBytes(file));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Error(PngTuberService.Category, $"PNG Tuber: could not copy {avatar.Avatar.Name} ({e.Message}). The half made copy is in UserData/PngTuber/{folder}; delete that folder.");
            return (null, $"Could not copy {avatar.Avatar.Name}: {e.Message}");
        }
        var slot = Make(new PngAvatarEntry { Folder = folder, Switch = from.Entry.Switch, SwitchMs = from.Entry.SwitchMs });
        // Expression and move hotkeys stay: only the avatar on show listens for them.
        slot.Service.Avatar.Name = title;
        slot.Service.Save();
        lock (_gate) _slots.Insert(_slots.IndexOf(from) + 1, slot);
        WriteList();
        _activity.Info(PngTuberService.Category, $"PNG Tuber: copied {avatar.Avatar.Name} as {title}.");
        RaiseChanged();
        return (slot.Service, $"Copied as {title}.");
    }

    /// <summary>
    /// Deletes an avatar: its folder goes to UserData/Backups/Deleted, so it can be put back by hand.
    /// The last avatar stays. Returns what is wrong, or null.
    /// </summary>
    public string? Delete(PngTuberService avatar)
    {
        var slot = SlotOf(avatar);
        lock (_gate) if (_slots.Count == 1) return $"{avatar.Avatar.Name} is your only avatar, so it stays. Add another first.";
        if (Shown == avatar) Switch(Next(), "deleted the one on show");
        lock (_gate) _slots.Remove(slot);
        WriteList();
        var hadHotkey = slot.Entry.Hotkey.Length > 0;
        avatar.Dispose();
        var where = "";
        if (Directory.Exists(avatar.AvatarFolder))
        {
            try
            {
                if (_deleted is not null)
                {
                    var into = Path.Combine(_deleted, $"PngTuber-{slot.Entry.Folder}-{DateTime.Now:yyyyMMdd-HHmmss}");
                    Directory.CreateDirectory(_deleted);
                    Directory.Move(avatar.AvatarFolder, into);
                    where = $" Its folder is in {into} if you want it back.";
                }
                else Directory.Delete(avatar.AvatarFolder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                where = $" Its folder UserData/PngTuber/{slot.Entry.Folder} could not be moved ({e.Message}), so it is still there; it comes back after a restart until you delete it.";
                _activity.Warn(PngTuberService.Category, $"PNG Tuber: deleted {avatar.Avatar.Name}, but{where}");
                where = "";
            }
        }
        _activity.Info(PngTuberService.Category, $"PNG Tuber: deleted the avatar {avatar.Avatar.Name}.{where}");
        RaiseChanged();
        if (hadHotkey) RaiseHotkeys();
        return null;
    }

    /// <summary>Renames an avatar and saves. Returns what is wrong, or null.</summary>
    public string? Rename(PngTuberService avatar, string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "An avatar needs a name.";
        if (n.Length > LongestName) return $"Keep the name to {LongestName} letters.";
        if (Find(n) is { } other && other != avatar && string.Equals(other.Avatar.Name, n, StringComparison.OrdinalIgnoreCase)) return $"There is already an avatar called {other.Avatar.Name}.";
        if (avatar.Avatar.Name == n) return null;
        var was = avatar.Avatar.Name;
        avatar.Avatar.Name = n;
        avatar.Save();
        _activity.Info(PngTuberService.Category, $"PNG Tuber: renamed the avatar {was} to {n}. A browser source pinned to {was} needs the new name.");
        RaiseChanged();
        return null;
    }

    /// <summary>Moves an avatar one place left or right in the row, and saves.</summary>
    public void Nudge(PngTuberService avatar, int step)
    {
        var slot = SlotOf(avatar);
        lock (_gate)
        {
            var i = _slots.IndexOf(slot);
            var to = i + step;
            if (to < 0 || to >= _slots.Count) return;
            (_slots[i], _slots[to]) = (_slots[to], _slots[i]);
        }
        WriteList();
        RaiseChanged();
    }

    /// <summary>Sets how an avatar comes on show: cut or fade, and how many milliseconds a fade takes. Returns what is wrong, or null.</summary>
    public string? SetSwitch(PngTuberService avatar, string? how, int? ms = null)
    {
        var e = SlotOf(avatar).Entry;
        var h = (how ?? "").Trim().ToLowerInvariant();
        if (h.Length > 0)
        {
            if (h is not (Cut or Fade)) return $"Switch with takes cut or fade, not \"{how}\".";
            e.Switch = h;
        }
        if (ms is { } m)
        {
            if (m < 0 || m > LongestSwitchMs) return $"A fade takes 0 to {LongestSwitchMs} ms, not {m}.";
            e.SwitchMs = m;
        }
        WriteList();
        RaiseChanged();
        return null;
    }

    // ------------------------------------------------------------------ shown or hidden on stream

    /// <summary>True while an avatar shows on stream; false while it is hidden.</summary>
    public bool IsVisible(PngTuberService avatar) => !SlotOf(avatar).Entry.Hidden;

    public string ShowHotkeyOf(PngTuberService avatar) => SlotOf(avatar).Entry.ShowHotkey;

    /// <summary>How an avatar appears and disappears: its pieces, time and feel. A copy: change it with <see cref="SetShowAnimation"/>.</summary>
    public PngShowAnimation ShowAnimationOf(PngTuberService avatar) => AnimationOf(SlotOf(avatar).Entry);

    static PngShowAnimation AnimationOf(PngAvatarEntry e) => (e.Show ?? PngShowAnimation.FromOld(e.ShowWith, e.ShowMs)).Cleaned();

    /// <summary>
    /// Shows or hides an avatar on stream: its browser sources play its show or hide animation, or
    /// <paramref name="once"/> for this time only. Saved. Fires PNG Tuber shown or hidden. False when it already was.
    /// </summary>
    public bool SetVisible(PngTuberService avatar, bool visible, string by = "", PngShowAnimation? once = null)
    {
        var slot = SlotOf(avatar);
        if (slot.Entry.Hidden == !visible) return false;
        slot.Entry.Hidden = !visible;
        slot.Once = once?.Cleaned();
        try { WriteList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Warn(PngTuberService.Category, $"PNG Tuber: {avatar.Avatar.Name} is {(visible ? "shown" : "hidden")}, but could not save that in UserData/PngTuber/{FileName} ({e.Message}).");
        }
        avatar.Refresh();
        _activity.Info(PngTuberService.Category, $"PNG Tuber: {avatar.Avatar.Name} is {(visible ? "shown" : "hidden")} on stream{(by.Length > 0 ? $" ({by})" : "")}.");
        RaiseChanged();
        if (_publish is { } publish)
            Fire(publish, VisibleType, new()
            {
                ["pngAvatar"] = avatar.Avatar.Name, ["pngAvatarFolder"] = slot.Entry.Folder, ["pngAvatarShown"] = visible, ["pngAvatarBy"] = by,
            });
        return true;
    }

    /// <summary>Sets how an avatar appears and disappears, and saves. Pieces out of range are brought in range.</summary>
    public void SetShowAnimation(PngTuberService avatar, PngShowAnimation animation)
    {
        SlotOf(avatar).Entry.Show = animation.Cleaned();
        WriteList();
        avatar.Refresh();
        RaiseChanged();
    }

    // ------------------------------------------------------------------ hotkeys

    Slot? AvatarUsing(Hotkey chord, Slot? except)
    {
        lock (_gate) return _slots.FirstOrDefault(s => s != except && Hotkey.Parse(s.Entry.Hotkey) == chord);
    }

    Slot? ShowUsing(Hotkey chord, Slot? except)
    {
        lock (_gate) return _slots.FirstOrDefault(s => s != except && Hotkey.Parse(s.Entry.ShowHotkey) == chord);
    }

    /// <summary>What already uses a shortcut, other than <paramref name="slot"/>'s own (switch or show) hotkey, or null.</summary>
    string? Taken(Hotkey chord, Slot slot, bool forShow)
    {
        if (AvatarUsing(chord, forShow ? null : slot) is { } other) return $"{chord} already switches to {other.Service.Avatar.Name}.";
        if (ShowUsing(chord, forShow ? slot : null) is { } shower) return $"{chord} already shows and hides {shower.Service.Avatar.Name}.";
        foreach (var a in All)
        {
            var of = a == slot.Service ? "" : $" on {a.Avatar.Name}";
            if (a.Hotkeys().FirstOrDefault(h => h.Chord == chord).Expression is { } e) return $"{chord} already picks {e.Name}{of}.";
            if (a.MoveHotkeys().FirstOrDefault(h => h.Chord == chord).Move is { } m) return $"{chord} already plays {m.Name}{of}.";
        }
        return null;
    }

    /// <summary>Gives an avatar a hotkey that shows or hides it on stream, or none for empty text. Returns what is wrong, or null.</summary>
    public string? SetShowHotkey(PngTuberService avatar, string? text)
    {
        var slot = SlotOf(avatar);
        var t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            if (slot.Entry.ShowHotkey.Length == 0) return null;
            slot.Entry.ShowHotkey = "";
        }
        else
        {
            if (Hotkey.Parse(t) is not { } chord) return $"{t} is not a shortcut Cuetra can use. {Hotkey.Hint}";
            if (Taken(chord, slot, forShow: true) is { } why) return why;
            slot.Entry.ShowHotkey = chord.ToString();
        }
        WriteList();
        RaiseHotkeys();
        RaiseChanged();
        return null;
    }

    /// <summary>
    /// Gives an avatar a hotkey that switches to it, or none for empty text. Checked against every other
    /// avatar's hotkey and every expression and move hotkey of every avatar. Returns what is wrong, or null.
    /// </summary>
    public string? SetHotkey(PngTuberService avatar, string? text)
    {
        var slot = SlotOf(avatar);
        var t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            if (slot.Entry.Hotkey.Length == 0) return null;
            slot.Entry.Hotkey = "";
            WriteList();
            RaiseHotkeys();
            RaiseChanged();
            return null;
        }
        if (Hotkey.Parse(t) is not { } chord) return $"{t} is not a shortcut Cuetra can use. {Hotkey.Hint}";
        if (Taken(chord, slot, forShow: false) is { } why) return why;
        slot.Entry.Hotkey = chord.ToString();
        WriteList();
        RaiseHotkeys();
        RaiseChanged();
        return null;
    }

    /// <summary>Every shortcut Windows should reserve: each avatar's switch hotkey, then the expressions and moves of the one on show.</summary>
    public IReadOnlyList<(Hotkey Chord, string Owner)> Hotkeys()
    {
        var list = new List<(Hotkey, string)>();
        List<Slot> slots;
        lock (_gate) slots = _slots.ToList();
        foreach (var s in slots)
        {
            if (Hotkey.Parse(s.Entry.Hotkey) is { } chord) list.Add((chord, $"PNG Tuber avatar {s.Service.Avatar.Name}"));
            if (Hotkey.Parse(s.Entry.ShowHotkey) is { } show) list.Add((show, $"PNG Tuber show or hide {s.Service.Avatar.Name}"));
        }
        var shown = Shown;
        list.AddRange(shown.Hotkeys().Select(h => (h.Chord, $"PNG Tuber expression {h.Expression.Name}")));
        list.AddRange(shown.MoveHotkeys().Select(h => (h.Chord, $"PNG Tuber move {h.Move.Name}")));
        return list;
    }

    /// <summary>A hotkey was pressed: switches to the avatar that has it, or hands it to the one on show. False when nothing has it.</summary>
    public bool Pressed(string? hotkey)
    {
        if (Hotkey.Parse(hotkey) is not { } chord) return false;
        if (AvatarUsing(chord, null) is { } slot)
        {
            Switch(slot.Service, "hotkey");
            return true;
        }
        if (ShowUsing(chord, null) is { } shower)
        {
            SetVisible(shower.Service, shower.Entry.Hidden, "hotkey");
            return true;
        }
        return Shown.Pressed(hotkey);
    }

    // ------------------------------------------------------------------ shared by every avatar

    /// <summary>The desktop app's mic, for every avatar.</summary>
    public IMicInput? Mic
    {
        get => _mic;
        set { _mic = value; foreach (var a in All) a.Mic = value; }
    }

    /// <summary>Fires the PNG Tuber triggers. ShowHost hands it the event bus.</summary>
    public Func<string, Dictionary<string, object?>, Task>? Publish { get => _publish; set => _publish = value; }

    /// <summary>The PNG Tuber page is on screen: the avatar on show listens even with no browser source open.</summary>
    public bool PageOpen
    {
        get => _pageOpen;
        set { _pageOpen = value; Shown.PageOpen = value; }
    }

    /// <summary>Cuetra's voices and sounds move the mouth of the avatar on show and of any avatar a browser source shows.</summary>
    public IPlayback Watch(IPlayback playback, SpeechAudio audio, bool sound, string? who)
    {
        var shown = Shown;
        foreach (var a in All.Where(a => a == shown || a.Sources > 0))
            playback = a.Watch(playback, audio, sound, who);
        return playback;
    }

    /// <summary>%pngAvatar% and the others, then the variables of the avatar on show.</summary>
    public object? Variable(string name)
    {
        if (name.Equals("pngAvatar", StringComparison.OrdinalIgnoreCase)) return Shown.Avatar.Name;
        if (name.Equals("pngAvatars", StringComparison.OrdinalIgnoreCase)) return Names();
        if (name.Equals("pngAvatarCount", StringComparison.OrdinalIgnoreCase)) return Count;
        if (name.Equals("pngAvatarShown", StringComparison.OrdinalIgnoreCase)) return IsVisible(Shown);
        if (name.Equals("pngShowAnimation", StringComparison.OrdinalIgnoreCase)) return ShowAnimationOf(Shown).Text();
        return Shown.Variable(name);
    }

    // ------------------------------------------------------------------ browser sources

    JsonObject Stamp(JsonObject o, PngTuberService a, Slot slot)
    {
        var (how, ms) = (slot.Entry.Switch == Cut ? Cut : Fade, Math.Clamp(slot.Entry.SwitchMs, 0, LongestSwitchMs));
        o["avatar"] = slot.Entry.Folder;
        o["avatarName"] = a.Avatar.Name;
        o["switch"] = how;
        o["switchMs"] = ms;
        o["visible"] = !slot.Entry.Hidden;
        var show = slot.Once ?? AnimationOf(slot.Entry);
        static JsonArray Pieces(IEnumerable<PngShowPiece> list) => new(list.Select(p => (JsonNode)new JsonObject
        {
            ["kind"] = p.Kind, ["from"] = p.From, ["amount"] = p.Amount, ["when"] = p.When, ["ms"] = p.Ms, ["hideMs"] = p.HideMs, ["delay"] = p.Delay,
        }).ToArray());
        o["show"] = new JsonObject
        {
            ["pieces"] = Pieces(show.Pieces), ["ms"] = show.Ms, ["hideMs"] = show.HideTime, ["feel"] = show.Feel,
            ["hide"] = show.HideBackwards ? null : Pieces(show.HidePieces),
        };
        return o;
    }

    /// <summary>Which avatar a browser source asked for: avatar=Name pins one, nothing means the one on show. Null when there is no such avatar.</summary>
    Slot? Asked(string? avatar)
    {
        var a = Find(avatar);
        if (a is null) return null;
        lock (_gate) return _slots.FirstOrDefault(s => s.Service == a);
    }

    /// <summary>What /pngtuber.json answers: the avatar's data, plus which avatar it is and how it switches in. Null when there is no such avatar.</summary>
    public string? DataJson(string? avatar)
    {
        if (Asked(avatar) is not { } slot) return null;
        var o = JsonSerializer.SerializeToNode(slot.Service.Data()) as JsonObject ?? new JsonObject();
        return Stamp(o, slot.Service, slot).ToJsonString();
    }

    /// <summary>The folder to serve an avatar's pictures from. Null when there is no such avatar.</summary>
    public string? FolderFor(string? avatar) => Asked(avatar)?.Service.AvatarFolder;

    /// <summary>
    /// What /pngtuber/live answers. A pinned source (avatar=Name) waits on that avatar. The plain
    /// source waits on the avatar on show and answers at once when another comes on show, or when it
    /// still shows <paramref name="seen"/>, an avatar that is not on show any more.
    /// </summary>
    public async Task<string> WaitAsync(string? avatar, long after, string? seen, TimeSpan most, CancellationToken ct)
    {
        var pinned = !string.IsNullOrWhiteSpace(avatar);
        if (pinned)
        {
            if (Asked(avatar) is not { } slot)
            {
                // No such avatar: wait a while so the page does not ask again at once, then say so.
                try { await Task.Delay(most, ct).ConfigureAwait(false); } catch (TaskCanceledException) { }
                return JsonSerializer.Serialize(new { missing = avatar!.Trim(), avatars = All.Select(a => a.Avatar.Name) });
            }
            var json = await slot.Service.WaitAsync(after, most, ct).ConfigureAwait(false);
            return Stamp(JsonNode.Parse(json)!.AsObject(), slot.Service, slot).ToJsonString();
        }
        Slot shown;
        Task switched;
        lock (_gate) { shown = _shown; switched = _switched.Task; }
        if (!string.Equals(seen ?? "", shown.Entry.Folder, StringComparison.OrdinalIgnoreCase)) after = -1;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var wait = shown.Service.WaitAsync(after, most, stop.Token);
        var first = await Task.WhenAny(wait, switched).ConfigureAwait(false);
        if (first != wait)
        {
            stop.Cancel();
            try { await wait.ConfigureAwait(false); } catch (OperationCanceledException) { }
            lock (_gate) shown = _shown;
            return Stamp(JsonNode.Parse(shown.Service.LiveJson())!.AsObject(), shown.Service, shown).ToJsonString();
        }
        return Stamp(JsonNode.Parse(await wait.ConfigureAwait(false))!.AsObject(), shown.Service, shown).ToJsonString();
    }

    /// <summary>How many browser sources are showing avatars now, pinned ones too.</summary>
    public int Sources => All.Sum(a => a.Sources);

    // ------------------------------------------------------------------ packs

    /// <summary>Writes one avatar to a .cuetrapng pack file. Returns what to tell the streamer.</summary>
    public string ExportPack(PngTuberService avatar, string file)
    {
        try
        {
            avatar.Save();
            var bytes = PngPack.Write(avatar.Avatar, avatar.AvatarFolder, out var pictures);
            AtomicFile.WriteAllBytes(file, bytes);
            _activity.Info(PngTuberService.Category, $"PNG Tuber: exported {avatar.Avatar.Name} as {Path.GetFileName(file)}, with {pictures} pictures.");
            return $"Saved {Path.GetFileName(file)}. Share that one file: anyone with Cuetra can open it as a new avatar.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PngPackProblem)
        {
            _activity.Error(PngTuberService.Category, $"PNG Tuber: could not export {avatar.Avatar.Name} as {Path.GetFileName(file)}: {e.Message}");
            return $"Could not save {Path.GetFileName(file)}: {e.Message}";
        }
    }

    /// <summary>Reads a pack without adding it, for the page to show what is in it. Null with what is wrong; a bad pack also gets an Activity line.</summary>
    public (PngPackSummary? Pack, string Said) ReadPack(string file)
    {
        try
        {
            var pack = PngPack.Read(file);
            return (pack.Summary, $"{pack.Summary.Name}: {pack.Summary.Text}. Press Add to make it a new avatar.");
        }
        catch (PngPackProblem e)
        {
            _activity.Error(PngTuberService.Category, $"PNG Tuber: the pack {Path.GetFileName(file)} was not added: {e.Message}");
            return (null, $"{Path.GetFileName(file)} was not added: {e.Message}");
        }
    }

    /// <summary>
    /// Adds a pack as a new avatar, never over one you have: it gets its own folder and, when the name is
    /// taken, a name like "Pixel cat 2". Every entry is checked again first. Returns the new avatar, or null with what is wrong.
    /// </summary>
    public (PngTuberService? Avatar, string Said) AddPack(string file)
    {
        if (Count >= MostAvatars) return (null, $"That is {MostAvatars} avatars, the most there can be. Delete one first.");
        PngPack.Contents pack;
        try { pack = PngPack.Read(file); }
        catch (PngPackProblem e)
        {
            _activity.Error(PngTuberService.Category, $"PNG Tuber: the pack {Path.GetFileName(file)} was not added: {e.Message}");
            return (null, $"{Path.GetFileName(file)} was not added: {e.Message}");
        }
        SaveUnsaved();
        var a = pack.Avatar;
        a.Name = FreeName(a.Name);
        // A pack comes from someone else's PC: their mic and their voices mean nothing here.
        a.Voice.Mic = "";
        a.Voice.Looks.Clear();
        var cleared = new List<string>();
        foreach (var e in a.Expressions.Where(e => Hotkey.Parse(e.Hotkey) is { } c && AvatarUsing(c, null) is not null)) { cleared.Add(e.Hotkey); e.Hotkey = ""; }
        foreach (var m in a.Moves.Where(m => Hotkey.Parse(m.Hotkey) is { } c && AvatarUsing(c, null) is not null)) { cleared.Add(m.Hotkey); m.Hotkey = ""; }
        string folder;
        lock (_gate) folder = FreeFolder(a.Name);
        var to = Path.Combine(Root, folder);
        try
        {
            Directory.CreateDirectory(to);
            foreach (var (name, bytes) in pack.Pictures) AtomicFile.WriteAllBytes(Path.Combine(to, name), bytes);
            AtomicFile.WriteJson(Path.Combine(to, "avatar.json"), a);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Error(PngTuberService.Category, $"PNG Tuber: could not add the pack {Path.GetFileName(file)} ({e.Message}). Delete the folder UserData/PngTuber/{folder} if it is there.");
            return (null, $"Could not add {Path.GetFileName(file)}: {e.Message}");
        }
        var slot = Make(new PngAvatarEntry { Folder = folder });
        lock (_gate) _slots.Add(slot);
        WriteList();
        var note = cleared.Count > 0 ? $" Its hotkeys {string.Join(", ", cleared)} switch avatars here, so they were taken off." : "";
        _activity.Info(PngTuberService.Category, $"PNG Tuber: added the pack {Path.GetFileName(file)} as the avatar {a.Name}, in UserData/PngTuber/{folder}.{note}");
        RaiseChanged();
        return (slot.Service, $"Added {a.Name}: {pack.Summary.Text}.{note}");
    }

    public void Dispose()
    {
        List<Slot> slots;
        lock (_gate) { if (_disposed) return; _disposed = true; slots = _slots.ToList(); }
        foreach (var s in slots) s.Service.Dispose();
    }
}
