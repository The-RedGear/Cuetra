using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.PngTuber;

/// <summary>
/// The PNG Tuber: the avatar in UserData/PngTuber/default, the mic, and whether you are talking.
/// The mic is only open while the PNG Tuber page is on screen or a browser source is showing the
/// avatar. Browser sources ask /pngtuber/live and get an answer the moment talking starts or stops.
/// </summary>
public sealed class PngTuberService : IDisposable
{
    public const string Category = "pngtuber";
    public const string Quiet = "quiet", Talking = "talking";
    public static readonly string[] PictureTypes = [".png", ".apng", ".gif", ".webp", ".jpg", ".jpeg"];
    /// <summary>The biggest picture Cuetra copies in.</summary>
    public const long MostBytes = 50L * 1024 * 1024;
    /// <summary>A browser source that asked within this long still counts as showing the avatar.</summary>
    const long SourceGoneMs = 4000;
    const long TestTalkMs = 1500;

    readonly ActivityLog _activity;
    readonly Func<long> _now;
    readonly object _gate = new();
    readonly TalkDetector _talk = new();
    readonly Timer? _watch;
    PngAvatar _avatar;
    long _v;
    int _rev = 1;
    TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    IDisposable? _listening;
    string? _listeningTo;
    string? _failedMic;
    int _waiting;
    long _lastAsk = long.MinValue;
    long _testUntil;
    volatile bool _pageOpen;
    double _level = MicLevel.Silence;
    bool _disposed;

    /// <param name="watch">False in tests: call <see cref="CheckMic"/> yourself.</param>
    public PngTuberService(string folder, ActivityLog activity, Func<long>? now = null, bool watch = true)
    {
        Root = folder;
        AvatarFolder = Path.Combine(folder, "default");
        _activity = activity;
        _now = now ?? (() => Environment.TickCount64);
        _avatar = Load();
        Apply();
        if (watch) _watch = new Timer(_ => CheckMic(), null, 500, 500);
    }

    /// <summary>UserData/PngTuber.</summary>
    public string Root { get; }
    /// <summary>Where the avatar's file and pictures are.</summary>
    public string AvatarFolder { get; }
    public string AvatarFile => Path.Combine(AvatarFolder, "avatar.json");

    /// <summary>The desktop app's mic. Null: the avatar only talks from Test talk.</summary>
    public IMicInput? Mic { get; set; }

    /// <summary>The avatar. Change it, then call <see cref="Save"/>.</summary>
    public PngAvatar Avatar => _avatar;

    /// <summary>The avatar changed, or talking started or stopped. Any thread.</summary>
    public event Action? Changed;

    /// <summary>Each mic level in dB, about 50 times a second while the mic is open. Any thread.</summary>
    public event Action<double>? Heard;

    /// <summary>The newest mic level in dB.</summary>
    public double Level { get { lock (_gate) return _level; } }

    /// <summary>True while you are talking, or while Test talk runs.</summary>
    public bool IsTalking { get { lock (_gate) return _talk.Talking || _now() < _testUntil; } }

    /// <summary>Changes each time the avatar is saved, so browser sources read it again.</summary>
    public int Rev { get { lock (_gate) return _rev; } }

    /// <summary>True while the mic is open.</summary>
    public bool Listening { get { lock (_gate) return _listening is not null; } }

    /// <summary>How many browser sources are waiting on /pngtuber/live now.</summary>
    public int Sources => Volatile.Read(ref _waiting);

    /// <summary>The PNG Tuber page is on screen: listen even with no browser source open.</summary>
    public bool PageOpen
    {
        get => _pageOpen;
        set { _pageOpen = value; CheckMic(); }
    }

    PngAvatar Load()
    {
        PngAvatar? avatar = null;
        try { avatar = AtomicFile.ReadJson<PngAvatar>(AvatarFile); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            var kept = AvatarFile + ".bad";
            try { File.Copy(AvatarFile, kept, overwrite: true); } catch (IOException) { }
            _activity.Error(Category, $"PNG Tuber: avatar.json in UserData/PngTuber/default could not be read ({e.Message}). Cuetra started a fresh avatar and kept the old file as avatar.json.bad.");
        }
        avatar ??= new PngAvatar();
        avatar.Main();
        foreach (var v in avatar.Main().Variants.Where(v => v.File.Length > 0 && !File.Exists(Path.Combine(AvatarFolder, v.File))))
            _activity.Warn(Category, $"PNG Tuber: the {v.When} picture {v.File} is missing from UserData/PngTuber/default. Add it again on the PNG Tuber page.");
        return avatar;
    }

    void Apply()
    {
        lock (_gate)
        {
            _talk.TalkAtDb = _avatar.Voice.TalkAtDb;
            _talk.StayOpenMs = Math.Max(0, _avatar.Voice.StayOpenMs);
        }
    }

    /// <summary>Writes avatar.json and tells every browser source to read it again.</summary>
    public void Save()
    {
        Directory.CreateDirectory(AvatarFolder);
        AtomicFile.WriteJson(AvatarFile, _avatar);
        Apply();
        lock (_gate) { _rev++; _failedMic = null; }
        Bump();
    }

    /// <summary>
    /// Copies a picture into the avatar's folder as its Quiet or Talking picture and saves. The first
    /// picture is centered and sized to fit the canvas. Returns what to tell the streamer.
    /// </summary>
    public string AddPicture(string when, string source)
    {
        if (when is not (Quiet or Talking)) throw new ArgumentException($"A picture is {Quiet} or {Talking}, not {when}.", nameof(when));
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (!PictureTypes.Contains(ext)) return $"Cuetra can not use {Path.GetFileName(source)}. Pick a PNG, GIF, WebP or JPEG picture.";
        var info = new FileInfo(source);
        if (!info.Exists) return $"{Path.GetFileName(source)} is not there any more. Pick it again.";
        if (info.Length > MostBytes) return $"{Path.GetFileName(source)} is over 50 MB. Pick a smaller picture.";
        var bytes = File.ReadAllBytes(source);
        var size = ImageSize.Read(bytes);
        if (size is null && ext != ".gif") return $"{Path.GetFileName(source)} does not look like a picture Cuetra can read. Save it again as a PNG.";

        var part = _avatar.Main();
        var first = part.Variants.Count == 0;
        var file = when + ext;
        Directory.CreateDirectory(AvatarFolder);
        var target = Path.Combine(AvatarFolder, file);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            AtomicFile.WriteAllBytes(target, bytes);
        var variant = part.For(when);
        if (variant is null) part.Variants.Add(variant = new PngVariant { Id = when, When = when });
        else if (!string.Equals(variant.File, file, StringComparison.OrdinalIgnoreCase)) TryDelete(variant.File);
        variant.File = file;
        (variant.Width, variant.Height) = size ?? (0, 0);
        if (first && size is { } s)
        {
            part.X = _avatar.Width / 2.0;
            part.Y = _avatar.Height / 2.0;
            part.Scale = Math.Round(Math.Min(1, 0.9 * Math.Min(_avatar.Width / (double)s.Width, _avatar.Height / (double)s.Height)), 3);
        }
        Save();
        _activity.Info(Category, $"PNG Tuber: added {Path.GetFileName(source)} as the {Word(when)} picture.");
        return $"Added as the {Word(when)} picture.";
    }

    /// <summary>Takes the Quiet or Talking picture away and saves.</summary>
    public void RemovePicture(string when)
    {
        var part = _avatar.Main();
        if (part.For(when) is not { } v) return;
        part.Variants.Remove(v);
        TryDelete(v.File);
        Save();
        _activity.Info(Category, $"PNG Tuber: removed the {Word(when)} picture.");
    }

    static string Word(string when) => when == Talking ? "Talking" : "Quiet";

    void TryDelete(string file)
    {
        if (file.Length == 0) return;
        try { File.Delete(Path.Combine(AvatarFolder, file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _activity.Warn(Category, $"PNG Tuber: could not delete the old picture {file} ({e.Message}). Delete it from UserData/PngTuber/default when OBS lets go of it.");
        }
    }

    // ------------------------------------------------------------------ hearing

    /// <summary>One block of mic samples.</summary>
    public void Hear(short[] samples, int count) => HearDb(MicLevel.Db(samples.AsSpan(0, Math.Clamp(count, 0, samples.Length))));

    /// <summary>One mic level in dB.</summary>
    public void HearDb(double db)
    {
        bool changed;
        lock (_gate) { _level = db; changed = _talk.Hear(db, _now()); }
        try { Heard?.Invoke(db); } catch { }
        if (changed) Bump();
    }

    /// <summary>Talks for a moment without the mic, to check the browser source.</summary>
    public void TestTalk()
    {
        lock (_gate) _testUntil = _now() + TestTalkMs;
        Bump();
        _ = Task.Delay(TimeSpan.FromMilliseconds(TestTalkMs + 20)).ContinueWith(_ => Bump(), TaskScheduler.Default);
    }

    /// <summary>Opens the mic when something shows the avatar, closes it when nothing does, and follows a mic change.</summary>
    public void CheckMic()
    {
        // The timer, a browser source and the page can all ask at once: one at a time, so the mic opens once.
        lock (_micGate) CheckMicNow();
    }

    readonly object _micGate = new();

    void CheckMicNow()
    {
        IDisposable? stop = null;
        string? open = null;
        bool quiet;
        lock (_gate)
        {
            if (_disposed) return;
            var now = _now();
            var wanted = Mic is not null && (_pageOpen || _waiting > 0 || (_lastAsk != long.MinValue && now - _lastAsk < SourceGoneMs));
            var device = _avatar.Voice.Mic ?? "";
            if (_listening is not null && (!wanted || _listeningTo != device)) { stop = _listening; _listening = null; _listeningTo = null; }
            if (wanted && _listening is null && _failedMic != device) open = device;
            quiet = stop is not null && _talk.Reset();
        }
        stop?.Dispose();
        if (quiet) Bump();
        if (open is null || Mic is not { } mic) return;
        try
        {
            var listening = mic.Listen(open.Length == 0 ? null : open, Hear);
            bool keep;
            lock (_gate)
            {
                keep = _listening is null && !_disposed;
                if (keep) { _listening = listening; _listeningTo = open; }
            }
            if (!keep) listening.Dispose();
        }
        catch (Exception e)
        {
            lock (_gate) _failedMic = open;
            _activity.Error(Category, $"PNG Tuber: could not open the mic {(open.Length == 0 ? "(Windows default)" : open)}: {e.Message} Pick another mic on the PNG Tuber page, or check Windows mic privacy settings.");
        }
    }

    // ------------------------------------------------------------------ browser sources

    void Bump()
    {
        TaskCompletionSource done;
        lock (_gate)
        {
            _v++;
            done = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        done.TrySetResult();
        try { Changed?.Invoke(); } catch { }
    }

    /// <summary>What /pngtuber/live answers: {"v":7,"talking":true,"rev":3}.</summary>
    public string LiveJson()
    {
        lock (_gate)
            return JsonSerializer.Serialize(new { v = _v, talking = _talk.Talking || _now() < _testUntil, rev = _rev });
    }

    /// <summary>
    /// Waits until something changes after <paramref name="after"/>, at most <paramref name="most"/>,
    /// then answers like <see cref="LiveJson"/>. A browser source that asks with -1 gets an answer at once.
    /// </summary>
    public async Task<string> WaitAsync(long after, TimeSpan most, CancellationToken ct)
    {
        Interlocked.Increment(ref _waiting);
        try
        {
            CheckMic();
            Task changed;
            lock (_gate)
            {
                if (after != _v) return LiveJson();
                changed = _changed.Task;
            }
            try { await changed.WaitAsync(most, ct).ConfigureAwait(false); }
            catch (TimeoutException) { }
            return LiveJson();
        }
        finally
        {
            lock (_gate) _lastAsk = _now();
            Interlocked.Decrement(ref _waiting);
        }
    }

    /// <summary>What /pngtuber.json answers: the canvas, the parts with their pictures' addresses, and the motion.</summary>
    public object Data()
    {
        var a = _avatar;
        var rev = Rev.ToString(CultureInfo.InvariantCulture);
        object PartData(PngPart p) => new
        {
            id = p.Id, x = p.X, y = p.Y, scale = p.Scale, rotation = p.Rotation,
            variants = p.Variants.Where(v => v.File.Length > 0).Select(v => new { id = v.Id, when = v.When, url = "/pngtuber/files/" + Uri.EscapeDataString(v.File) + "?r=" + rev, width = v.Width, height = v.Height }),
            parts = p.Parts.Select(PartData),
        };
        return new
        {
            rev = Rev, name = a.Name, width = a.Width, height = a.Height,
            motion = new { talkHop = a.Motion.TalkHop, hopPixels = a.Motion.HopPixels },
            parts = a.Parts.Select(PartData),
        };
    }

    public void Dispose()
    {
        IDisposable? stop;
        lock (_gate) { _disposed = true; stop = _listening; _listening = null; }
        _watch?.Dispose();
        stop?.Dispose();
    }
}
