using Cuetra.Core.Voice;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Plays and stops the file sounds of Keyword sounds, through the desktop app.</summary>
public sealed class SoundControl
{
    public Func<string?, int, bool, CancellationToken, Task>? Execute { get; set; }
}

/// <summary>
/// Play sound: one of your sounds from Voice > Sounds, a file or a folder, right now or after the
/// speech queue, on any device. Stop sound stops it. Play sound from folder and Play voice sound
/// were steps of their own; recipes that have them open as Play sound (see Upgrade).
/// </summary>
internal sealed class SoundStep(StepInfo info, SoundControl? control, SpeechQueue? speech = null, VoiceStore? voices = null) : IStepHandler
{
    public const string YourSound = "your sound", AFile = "a file", AFolder = "a folder";
    public static readonly string[] Sources = [YourSound, AFile, AFolder];
    public const string RightNow = "right now", AfterQueue = "after the speech queue";
    public static readonly string[] When = [RightNow, AfterQueue];
    /// <summary>Old kinds that open as Play sound.</summary>
    public const string OldFolder = "sound.folder", OldVoiceSound = "tts.sound";

    public static readonly StepInfo[] Definitions =
    [
        new("sound.play", "Sound", "Play sound", "Play one of your sounds from Voice > Sounds, a sound file, or one sound from a folder. Right now takes over from the last sound a recipe played; after the speech queue waits its turn behind what is being read. When it waits and the next step reads text aloud, that voice is made while the sound plays and starts as soon as the sound ends. Fires Sound played. Sets %soundName%, %soundFile% (the file name), %soundPath%, %soundPitch% and %soundSpeed%, and %speechId% when it waits in the queue.", [
            new("source", "Play", ArgKind.Choice, Default: YourSound, Choices: Sources) { Segmented = true },
            new("sound", "Sound", ArgKind.Sound, Help: "From Voice > Sounds.") { ShownWhen = "source=" + YourSound },
            new("path", "File", ArgKind.Text, Help: "WAV, MP3, FLAC, OGG, M4A or WMA on this PC.") { ShownWhen = "source=" + AFile, Browse = "file" },
            new("folder", "Folder", ArgKind.Text, Help: "A folder on this PC. It is read again each time it plays.") { ShownWhen = "source=" + AFolder, Browse = "folder" },
            new("order", "Pick", ArgKind.Choice, Default: "shuffle", Choices: SoundFile.Orders) { Segmented = true, ShownWhen = "source=" + AFolder },
            new("subfolders", "Include subfolders", ArgKind.Bool, Default: "false") { ShownWhen = "source=" + AFolder },
            new("folderSounds", "Sounds in the folder", ArgKind.FolderSounds, Help: "Each sound's volume and weight. Weight 0 never plays; with Random, weight 2 plays twice as often as 1. Files added later play at 100% and weight 1.") { ShownWhen = "source=" + AFolder },
            new("when", "When", ArgKind.Choice, Default: RightNow, Choices: When) { Segmented = true },
            new("volume", "Volume", ArgKind.Number, Default: "100", Help: "0 to 200. Over 100 makes a quiet sound louder, without clipping.") { Min = 0, Max = VoiceAlias.MaxVolume },
            new("filters", "Filters", ArgKind.Filters, Help: "Run after the sound's own filters. A Pitch or Speed here takes the place of the sound's."),
            new("playOn", "Plays on", ArgKind.AudioDevice, Default: SpeechFrom.StreamOutput, Help: "A sound with its own device on Voice > Sounds always plays there."),
            new("wait", "Wait until it ends", ArgKind.Bool, Default: "false")]),
        new("sound.stop", "Sound", "Stop sound", "Stop the sound a recipe is playing right now. Speech and the speech queue go on.", [])
    ];

    /// <summary>
    /// Turns the old sound steps into Play sound, keeping every setting, and fills in Play for Play sound
    /// steps saved before it had one. Changes the steps in place; true when anything changed.
    /// </summary>
    public static bool Upgrade(Step step) => UpgradeVary(step) | UpgradeKind(step) | UpgradeFilters(step);

    /// <summary>Only the pitch and speed part of Upgrade, for the step window.</summary>
    internal static bool UpgradePitchAndSpeed(Step step) => UpgradeVary(step) | UpgradeFilters(step);

    /// <summary>
    /// Change pitch and Change speed from before filters become a Pitch and a Speed filter in Filters,
    /// with the same values (a %variable% switch stays the filter's on switch).
    /// </summary>
    static bool UpgradeFilters(Step step)
    {
        if (!step.Kind.Equals("sound.play", StringComparison.OrdinalIgnoreCase)) return false;
        string[] old = ["varyPitch", "pitch", "varySpeed", "speed"];
        if (!old.Any(step.Args.ContainsKey)) return false;
        List<AudioFilter> filters;
        try { filters = AudioFilter.Parse(step.Arg("filters"), "Play sound"); }
        catch (InvalidOperationException) { filters = new(); }
        void Move(string flag, string value, string type, string key)
        {
            var on = step.Arg(flag)?.Trim() ?? "";
            var v = step.Arg(value)?.Trim() ?? "";
            var isOn = bool.TryParse(on, out var b) ? b : on.Contains('%');
            if (isOn && v.Length > 0 && !filters.Any(f => f.Type == type))
                filters.Add(new AudioFilter { Type = type, On = bool.TryParse(on, out _) ? "true" : on, Settings = new(StringComparer.OrdinalIgnoreCase) { [key] = v } });
        }
        Move("varyPitch", "pitch", AudioFilterKinds.PitchId, "semitones");
        Move("varySpeed", "speed", AudioFilterKinds.SpeedId, "percent");
        foreach (var name in old) step.Args.Remove(name);
        var json = AudioFilter.ToJson(filters);
        if (json.Length > 0) step.Args["filters"] = json; else step.Args.Remove("filters");
        return true;
    }

    /// <summary>
    /// Steps saved with one Change pitch and speed switch get a switch for each: Change pitch when it
    /// had a pitch, Change speed when it had a speed.
    /// </summary>
    static bool UpgradeVary(Step step)
    {
        if (!step.Args.TryGetValue("vary", out var vary)) return false;
        step.Args.Remove("vary");
        var on = vary?.Trim();
        bool Has(string name) => !string.IsNullOrWhiteSpace(step.Arg(name));
        if (string.Equals(on, "true", StringComparison.OrdinalIgnoreCase))
        {
            if (Has("pitch")) step.Args["varyPitch"] = "true";
            if (Has("speed")) step.Args["varySpeed"] = "true";
        }
        else if (on?.Contains('%') == true)
        {
            // A variable switch keeps its variable on both.
            if (Has("pitch")) step.Args["varyPitch"] = on;
            if (Has("speed")) step.Args["varySpeed"] = on;
        }
        return true;
    }

    static bool UpgradeKind(Step step)
    {
        switch (step.Kind.ToLowerInvariant())
        {
            case OldFolder:
                step.Kind = "sound.play";
                step.Args["source"] = AFolder;
                return true;
            case OldVoiceSound:
                step.Kind = "sound.play";
                step.Args["source"] = YourSound;
                // It waited in the queue unless set to right now.
                step.Args["when"] = string.Equals(step.Arg("when")?.Trim(), RightNow, StringComparison.OrdinalIgnoreCase) ? RightNow : AfterQueue;
                return true;
            case "sound.play" when string.IsNullOrWhiteSpace(step.Arg("source")):
                step.Args["source"] = !string.IsNullOrWhiteSpace(step.Arg("folder")) ? AFolder : !string.IsNullOrWhiteSpace(step.Arg("sound")) ? YourSound : AFile;
                return true;
            default: return false;
        }
    }

    /// <summary>Upgrades a whole tree of steps.</summary>
    public static bool UpgradeAll(IEnumerable<Step>? steps)
    {
        var changed = false;
        foreach (var s in steps ?? Enumerable.Empty<Step>())
        {
            changed |= Upgrade(s);
            changed |= UpgradeAll(s.Then);
            changed |= UpgradeAll(s.Else);
            changed |= UpgradeAll(s.Steps);
        }
        return changed;
    }

    /// <summary>Keyword sounds play through Windows Media (OGG is turned into WAV first): a fixed local file, no variables.</summary>
    static readonly string[] MediaAudio = [".wav", ".mp3", ".ogg", ".wma", ".m4a"];
    public static bool IsKeywordSoundFile(string path) =>
        SoundFolders.IsLocalPath(path) && path.Length >= 4 && MediaAudio.Contains(Path.GetExtension(path).ToLowerInvariant());

    public string Kind => info.Kind;
    public string Summary => info.Description;

    /// <summary>The step as Play sound, for one saved under an old kind or before Play existed.</summary>
    static Step Current(Step step)
    {
        var copy = new Step { Kind = step.Kind, Args = new(step.Args, StringComparer.OrdinalIgnoreCase) };
        return Upgrade(copy) ? copy : step;
    }

    static bool HasVar(string? v) => v?.Contains('%') == true;

    public IEnumerable<string> Validate(Step original)
    {
        if (Kind == "sound.stop") yield break;
        const string title = "Play sound";
        var step = Current(original);
        var source = step.Arg("source")!.Trim().ToLowerInvariant();
        if (!Sources.Contains(source)) { yield return $"{title}: Play is your sound, a file or a folder, not \"{source}\"."; yield break; }
        if (source == YourSound && string.IsNullOrWhiteSpace(step.Arg("sound"))) yield return $"{title}: pick one of your sounds.";
        if (source == AFile)
        {
            var path = step.Arg("path")?.Trim() ?? "";
            if (path.Length == 0) yield return $"{title}: pick a sound file.";
            else if (!HasVar(path) && (!SoundFolders.IsLocalPath(path) || !VoiceSound.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)))
                yield return $"{title}: use a WAV, MP3, FLAC, OGG, M4A or WMA file on this PC, like C:\\Sounds\\alert.wav.";
        }
        if (source == AFolder)
        {
            var folder = step.Arg("folder")?.Trim().TrimEnd('\\') ?? "";
            if (folder.Length == 0) yield return $"{title}: pick a folder.";
            else if (!HasVar(folder) && !SoundFolders.IsLocalPath(folder.Length == 2 ? folder + "\\" : folder))
                yield return $"{title}: use a folder on this PC, like C:\\Sounds\\Hype.";
            if (step.Arg("order") is { } order && !HasVar(order) && !SoundFile.Orders.Contains(order.Trim().ToLowerInvariant()))
                yield return $"{title}: Pick is shuffle, random or in order.";
            if (Problem(() => FolderSounds.Parse(step.Arg("folderSounds"), title)) is { } broken) yield return broken;
            else foreach (var problem in FolderSounds.Check(FolderSounds.Parse(step.Arg("folderSounds"), title), title)) yield return problem;
        }
        if (step.Arg("when") is { } when && !HasVar(when) && !When.Contains(when.Trim().ToLowerInvariant()))
            yield return $"{title}: When is right now or after the speech queue.";
        if (step.Arg("volume") is { } volume && !HasVar(volume) && !(int.TryParse(volume, out var v) && v is >= 0 and <= VoiceAlias.MaxVolume))
            yield return $"{title}: choose a whole volume from 0 to {VoiceAlias.MaxVolume}.";
        foreach (var problem in CheckFilters(step.Arg("filters"), speech?.FilterPresets, title)) yield return problem;
        foreach (var name in new[] { "wait", "subfolders" })
            if (step.Arg(name) is { } flag && !HasVar(flag) && !bool.TryParse(flag, out _))
                yield return $"{title}: set the switches to true or false.";
    }

    /// <summary>The Change pitch and speed, Pitch and Speed settings, shared by Play sound and Keyword sounds.</summary>
    /// <summary>Change pitch and Change speed, each with its box: shared by Play sound and Keyword sounds.</summary>
    internal static ArgSpec[] VaryArgs(string pitchOff, string speedOff) =>
    [
        new("varyPitch", "Change pitch", ArgKind.Bool, Default: "false", Help: pitchOff),
        new("pitch", "Pitch", ArgKind.Text, Help: "Semitones, like 2 or -3 to 3. The length stays. A range picks a new point each play.") { ShownWhen = "varyPitch" },
        new("varySpeed", "Change speed", ArgKind.Bool, Default: "false", Help: speedOff),
        new("speed", "Speed", ArgKind.Text, Help: "Percent, like 120 or 90 to 110. The pitch stays. A range picks a new point each play.") { ShownWhen = "varySpeed" },
    ];

    static bool IsOn(Step step, string name) => step.Arg(name) is { } v && bool.TryParse(v, out var on) && on;

    internal static IEnumerable<string> ValidateVary(Step step, string title)
    {
        var copy = new Step { Kind = step.Kind, Args = new(step.Args, StringComparer.OrdinalIgnoreCase) };
        UpgradeVary(copy);
        if (IsOn(copy, "varyPitch"))
        {
            var pitch = copy.Arg("pitch")?.Trim() ?? "";
            if (pitch.Length == 0) yield return $"{title}: type a pitch like 2 or -3 to 3, or turn off Change pitch.";
            else if (!HasVar(pitch) && Problem(() => Varispeed.Parse(pitch, title)) is { } bad) yield return bad;
        }
        if (IsOn(copy, "varySpeed"))
        {
            var speed = copy.Arg("speed")?.Trim() ?? "";
            if (speed.Length == 0) yield return $"{title}: type a speed like 120 or 90 to 110, or turn off Change speed.";
            else if (!HasVar(speed) && Problem(() => Varispeed.ParseSpeed(speed, title)) is { } slow) yield return slow;
        }
        foreach (var name in new[] { "varyPitch", "varySpeed" })
            if (copy.Arg(name) is { } flag && !HasVar(flag) && !bool.TryParse(flag, out _))
                yield return $"{title}: set the switches to true or false.";
    }

    /// <summary>
    /// Puts the step's pitch and speed on the sound for this play, each in place of the sound's own when
    /// its switch is on, and checks the rest. True when either switch was on.
    /// </summary>
    internal static bool ApplyVary(RunContext ctx, Step original, VoiceSound sound, string title)
    {
        var step = original;
        if (step.Args.ContainsKey("vary"))
        {
            step = new Step { Kind = original.Kind, Args = new(original.Args, StringComparer.OrdinalIgnoreCase) };
            UpgradeVary(step);
        }
        try
        {
            var pitchOn = Flag(ctx, step, "varyPitch", "Change pitch", title);
            var speedOn = Flag(ctx, step, "varySpeed", "Change speed", title);
            if (pitchOn)
                (sound.PitchLow, sound.PitchHigh) = Varispeed.Parse(ctx.OptionalArg(step, "pitch"), title)
                    ?? throw new StepException($"{title}: Change pitch is on but the pitch is empty. Type one like 2 or -3 to 3.");
            else Varispeed.Check(sound.PitchLow, sound.PitchHigh, $"The sound {sound.Name}");
            if (speedOn)
                (sound.SpeedLow, sound.SpeedHigh) = Varispeed.ParseSpeed(ctx.OptionalArg(step, "speed"), title)
                    ?? throw new StepException($"{title}: Change speed is on but the speed is empty. Type one like 120 or 90 to 110.");
            else Varispeed.CheckSpeed(sound.SpeedLow, sound.SpeedHigh, $"The sound {sound.Name}");
            return pitchOn || speedOn;
        }
        catch (InvalidOperationException ex) { throw new StepException(ex.Message); }
    }

    /// <summary>"-3 to +3 pitch, 90% to 110% speed" for a simulated play, or empty.</summary>
    internal static string Ranges(VoiceSound sound)
    {
        var ranges = new List<string>();
        if (Varispeed.Label(sound.PitchLow, sound.PitchHigh) is not "off" and var pitch) ranges.Add(pitch + " pitch");
        if (!(sound.SpeedLow == 100 && sound.SpeedHigh == 100)) ranges.Add(Varispeed.SpeedLabel(sound.SpeedLow, sound.SpeedHigh) + " speed");
        return ranges.Count == 0 ? "" : " at " + string.Join(", ", ranges);
    }

    /// <summary>Problems with a step's Filters setting as saved. %variables% are checked when it runs.</summary>
    internal static IEnumerable<string> CheckFilters(string? json, AudioFilterPresets? presets, string title)
    {
        List<AudioFilter> filters;
        try { filters = AudioFilter.Parse(json, title); }
        catch (InvalidOperationException ex) { return [ex.Message]; }
        return AudioFilterChain.Check(filters, presets, title).ToList();
    }

    /// <summary>A step's filters with every %variable% filled in, checked. Throws a readable StepException.</summary>
    internal static List<AudioFilter> RenderFilters(RunContext ctx, Step step, AudioFilterPresets? presets, string title)
    {
        List<AudioFilter> filters;
        try { filters = AudioFilter.Parse(step.Arg("filters"), title); }
        catch (InvalidOperationException ex) { throw new StepException(ex.Message); }
        foreach (var f in filters)
        {
            f.On = ctx.Render(f.On ?? "true");
            foreach (var key in f.Settings.Keys.ToList()) f.Settings[key] = ctx.Render(f.Settings[key]);
        }
        if (AudioFilterChain.Check(filters, presets, title).FirstOrDefault() is { } bad) throw new StepException(bad);
        return filters;
    }

    static string? Problem(Action check)
    {
        try { check(); return null; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    /// <summary>A path from a setting, with its variables filled in, checked again: on a drive of this PC, no links.</summary>
    static string LocalPath(string path, string what)
    {
        const string title = "Play sound";
        if (!SoundFolders.IsLocalPath(path)) throw new StepException($"{title}: {path} is not a {what} on this PC. Use one like C:\\Sounds.");
        var full = Path.GetFullPath(path);
        if (new DriveInfo(full[..1]).DriveType != DriveType.Fixed) throw new StepException($"{title}: use a {what} on a drive inside this PC.");
        for (string? item = full; item != null; item = Path.GetDirectoryName(item))
            if ((File.Exists(item) || Directory.Exists(item)) && File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
                throw new StepException($"{title}: use a {what} without links or junctions.");
        return full;
    }

    static bool Flag(RunContext ctx, Step step, string name, string label, string title = "Play sound")
    {
        var raw = ctx.OptionalArg(step, name)?.Trim();
        if (string.IsNullOrEmpty(raw)) return false;
        return bool.TryParse(raw, out var b) ? b : throw new StepException($"{title}: {label} should be true or false, not \"{raw}\".");
    }

    public async Task<StepOutcome> ExecuteAsync(Step original, RunContext ctx)
    {
        ctx.CancellationToken.ThrowIfCancellationRequested();
        if (Kind == "sound.stop")
        {
            if (ctx.Simulated) return StepOutcome.Continue;
            speech?.StopSoundNow();
            if (control?.Execute is { } stop) await stop(null, 0, false, ctx.CancellationToken);
            return StepOutcome.Continue;
        }
        const string title = "Play sound";
        var step = Current(original);
        if (Validate(step).FirstOrDefault() is string error) throw new StepException(error);
        var source = step.Arg("source")!.Trim().ToLowerInvariant();
        var when = ctx.OptionalArg(step, "when")?.Trim().ToLowerInvariant() is { Length: > 0 } w ? w : RightNow;
        if (!When.Contains(when)) throw new StepException($"{title}: When is right now or after the speech queue, not \"{when}\".");
        var volumeText = ctx.OptionalArg(step, "volume")?.Trim();
        var volume = string.IsNullOrEmpty(volumeText) ? 100 : int.TryParse(volumeText, out var vol) && vol is >= 0 and <= VoiceAlias.MaxVolume ? vol
            : throw new StepException($"{title}: Volume should be a whole number from 0 to {VoiceAlias.MaxVolume}, not \"{volumeText}\".");
        var wait = Flag(ctx, step, "wait", "Wait until it ends");
        var playOn = ctx.OptionalArg(step, "playOn")?.Trim();
        var device = string.IsNullOrEmpty(playOn) || playOn.Equals(SpeechFrom.StreamOutput, StringComparison.OrdinalIgnoreCase) ? null
            : playOn.Equals(SpeechFrom.PreviewOutput, StringComparison.OrdinalIgnoreCase) ? SpeechFrom.PreviewDevice : playOn;

        VoiceSound sound;
        switch (source)
        {
            case YourSound:
                var name = ctx.RequireArg(step, "sound").Trim().Trim('[', ']');
                var store = voices ?? throw new StepException($"{title}: your sounds are not available here.");
                var found = store.FindSound(name);
                if (found is null)
                {
                    var names = store.Sounds.Select(s => s.Name).ToList();
                    throw new StepException(names.Count == 0 ? $"{title}: there is no sound called {name}. Add sounds on Voice > Sounds."
                        : $"{title}: there is no sound called {name}. Your sounds: {string.Join(", ", names)}.");
                }
                if (!found.Enabled) throw new StepException($"{title}: the sound {found.Name} is turned off on Voice > Sounds.");
                sound = found.Copy();
                sound.Volume = sound.Volume * volume / 100;
                break;
            case AFile:
                var file = LocalPath(ctx.RequireArg(step, "path").Trim().Trim('"'), "file");
                if (!VoiceSound.Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    throw new StepException($"{title}: {Path.GetFileName(file)} is not a sound. Use WAV, MP3, FLAC, OGG, M4A or WMA.");
                if (!File.Exists(file)) throw new StepException($"{title}: cannot find {file}. It was moved or deleted.");
                sound = new VoiceSound { Name = Path.GetFileNameWithoutExtension(file), Files = [file], Volume = volume };
                break;
            default:
                var folder = LocalPath(ctx.RequireArg(step, "folder").Trim().Trim('"').TrimEnd('\\') + "\\", "folder");
                if (!Directory.Exists(folder)) throw new StepException($"{title}: cannot find the folder {folder}.");
                var order = ctx.OptionalArg(step, "order")?.Trim().ToLowerInvariant() is { Length: > 0 } o ? o : "shuffle";
                if (!SoundFile.Orders.Contains(order)) throw new StepException($"{title}: Pick is shuffle, random or in order, not \"{order}\".");
                var subfolders = Flag(ctx, step, "subfolders", "Include subfolders");
                sound = new VoiceSound
                {
                    Name = Path.GetFileName(folder.TrimEnd('\\')),
                    Files = [new SoundFile { Path = folder, Folder = true, Order = order, Subfolders = subfolders, Sounds = FolderList(ctx, step, folder, subfolders, title) }],
                    Volume = volume,
                };
                break;
        }
        // The step's filters run after the sound's own; a Pitch or Speed here takes the place of the sound's.
        var mine = RenderFilters(ctx, step, speech?.FilterPresets, title);
        if (mine.Count > 0)
        {
            sound.Filters = AudioFilterChain.Stack(AudioFilterChain.ForSound(sound), mine);
            (sound.PitchLow, sound.PitchHigh, sound.SpeedLow, sound.SpeedHigh) = (0, 0, 100, 100);
        }
        ctx.Vars["soundName"] = sound.Name;
        ctx.Vars["soundPitch"] = 0;
        ctx.Vars["soundSpeed"] = 100;
        if (ctx.Simulated)
        {
            var chain = AudioFilterChain.ForSound(sound);
            ctx.Activity.Info("sound", $"[simulated] would play {sound.Name} {when}{(chain.Count > 0 ? " with " + AudioFilterChain.Names(chain) : "")}", ctx.RunId, simulated: true);
            return StepOutcome.Continue;
        }
        var q = speech?.Output is not null ? speech : throw new StepException($"{title}: sounds play in Cuetra Desktop on Windows.");
        var who = SpeechStep.Var(ctx, "user") ?? SpeechStep.Var(ctx, "userName");
        void Picked(string? path)
        {
            ctx.Vars["soundFile"] = path is { Length: > 0 } ? Path.GetFileName(path) : "";
            ctx.Vars["soundPath"] = path ?? "";
        }

        if (when == AfterQueue)
        {
            SpeechMessage message;
            try { message = q.QueueSound(sound, who, SpeechStep.Var(ctx, "platform"), $"{title} in {ctx.Recipe.Name}", device); }
            catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
            ctx.Vars["speechId"] = message.Id;
            if (wait)
            {
                try
                {
                    await ctx.Runtime.PrepareNextVoiceAsync(ctx).ConfigureAwait(false);
                    await message.Spoken.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    DropQueuedVoice(ctx, q);
                    throw;
                }
                Picked(message.Parts.FirstOrDefault()?.SoundFile);
                ctx.Vars["soundPitch"] = message.Parts.FirstOrDefault()?.SoundPitch ?? 0;
                ctx.Vars["soundSpeed"] = message.Parts.FirstOrDefault()?.SoundSpeed ?? 100;
            }
            return StepOutcome.Continue;
        }

        SpeechQueue.SoundPick pick;
        try { pick = await Task.Run(() => q.LoadSound(sound, who is not null), ctx.CancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        Picked(pick.File);
        ctx.Vars["soundPitch"] = pick.Pitch;
        ctx.Vars["soundSpeed"] = pick.Speed;
        if (pick.Problem is null && Varispeed.Describe(pick.Pitch, pick.Speed) is { } how)
            ctx.Activity.Info("sound", $"Played {sound.Name} at {how}.", ctx.RunId);
        // Your sounds follow the speech volume on Voice > Output, like when chat plays them.
        var play = q.PlayPickedNowAsync(sound, pick, device, who, ctx.CancellationToken, speechVolume: source == YourSound);
        if (!wait)
        {
            var recipe = ctx.Recipe.Name;
            _ = play.ContinueWith(t => ctx.Activity.Warn("sound", $"{title} in {recipe}: {(t.Exception?.InnerException ?? t.Exception)?.Message}"), TaskContinuationOptions.OnlyOnFaulted);
            return StepOutcome.Continue;
        }
        // The voice that follows is made while this sound plays, and waits to speak until the sound ends.
        var hold = ctx.NextStep?.Kind is "tts.speak" or "tts.read-chat";
        if (hold) q.HoldSpeechPlayback();
        try
        {
            if (hold) await ctx.Runtime.PrepareNextVoiceAsync(ctx).ConfigureAwait(false);
            await play.ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            DropQueuedVoice(ctx, q);
            throw new StepException($"{title}: {ex.Message}");
        }
        catch
        {
            DropQueuedVoice(ctx, q);
            throw;
        }
        finally { if (hold) q.ReleaseSpeechPlayback(); }
        return StepOutcome.Continue;
    }

    /// <summary>Folders whose saved sounds went missing, already noted this session, so Activity says it once.</summary>
    static readonly HashSet<string> NotedGone = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The step's sounds in the folder, with %variables% filled in. Files that are gone are noted once in Activity and skipped.</summary>
    List<FolderSound> FolderList(RunContext ctx, Step step, string folder, bool subfolders, string title)
    {
        List<FolderSound> saved;
        try { saved = FolderSounds.Parse(step.Arg("folderSounds"), title); }
        catch (InvalidOperationException ex) { throw new StepException(ex.Message); }
        if (saved.Count == 0) return saved;
        try
        {
            var (_, _, gone) = FolderSounds.Sync(saved, folder, SoundFolders.Files(folder, subfolders));
            if (gone.Count > 0 && NotedGone.Add(ctx.Recipe.Name + "|" + folder))
                ctx.Activity.Info("sound", $"{title} in {ctx.Recipe.Name}: {string.Join(", ", gone)} {(gone.Count == 1 ? "is" : "are")} no longer in {Path.GetFileName(folder.TrimEnd('\\'))}, so {(gone.Count == 1 ? "it was" : "they were")} skipped. Open the step to tidy the list.", ctx.RunId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var list = new List<FolderSound>();
        foreach (var s in saved)
        {
            var filled = new FolderSound { File = s.File, Volume = ctx.Render(s.Volume ?? ""), Weight = ctx.Render(s.Weight ?? "") };
            try { FolderSounds.Read(filled, title); }
            catch (InvalidOperationException ex) { throw new StepException(ex.Message); }
            list.Add(filled);
        }
        return list;
    }

    static void DropQueuedVoice(RunContext ctx, SpeechQueue q)
    {
        if (ctx.QueuedSpeech is not { } ahead) return;
        ctx.QueuedSpeech = null;
        q.Remove(ahead.Id);
    }
}

/// <summary>What Play sound tells the editor.</summary>
public static class PlaySound
{
    /// <summary>Play: one of your sounds from Voice > Sounds.</summary>
    public const string YourSound = SoundStep.YourSound;

    /// <summary>The step as its window opens it: old pitch and speed switches as Pitch and Speed filters. Nothing else changes, and the step itself is left as it is.</summary>
    public static Step Upgraded(Step step)
    {
        var copy = new Step { Kind = step.Kind, Weight = step.Weight, Enabled = step.Enabled, Then = step.Then, Else = step.Else, Steps = step.Steps, Node = step.Node,
            Args = new(step.Args, StringComparer.OrdinalIgnoreCase) };
        return SoundStep.UpgradePitchAndSpeed(copy) ? copy : step;
    }

    /// <summary>The variables Play sound sets, for the line under its settings.</summary>
    public static string Sets(string? source, string? when)
    {
        var queued = string.Equals(when?.Trim(), SoundStep.AfterQueue, StringComparison.OrdinalIgnoreCase);
        var folder = string.Equals(source?.Trim(), SoundStep.AFolder, StringComparison.OrdinalIgnoreCase);
        return "Sets " + (folder ? "%soundFile% %soundPath%" : "%soundName% %soundFile%") + " %soundPitch% %soundSpeed%" + (queued ? " %speechId%" : "");
    }

    /// <summary>
    /// True for a Play sound step that plays a file or a folder written out in full, so it can become
    /// one of your sounds on Voice > Sounds. Not for one that already plays one of your sounds, or
    /// whose file or folder is a %variable%.
    /// </summary>
    public static bool CanBecomeSound(Step step)
    {
        if (!step.Kind.Equals("sound.play", StringComparison.OrdinalIgnoreCase) && !step.Kind.Equals(SoundStep.OldFolder, StringComparison.OrdinalIgnoreCase)) return false;
        var s = Copy(step);
        return s.Arg("source")?.Trim().ToLowerInvariant() switch
        {
            SoundStep.AFile => Fixed(s.Arg("path")) is { } path && SoundFolders.IsLocalPath(path) && VoiceSound.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase),
            SoundStep.AFolder => Fixed(s.Arg("folder")) is { } folder && SoundFolders.IsLocalPath(folder.Length == 2 ? folder + "\\" : folder),
            _ => false,
        };
    }

    /// <summary>The name a new sound from this step starts with: the file's name, or the folder's.</summary>
    public static string SuggestedName(Step step)
    {
        var s = Copy(step);
        var name = s.Arg("source")?.Trim().ToLowerInvariant() == SoundStep.AFolder
            ? Path.GetFileName((Fixed(s.Arg("folder")) ?? "").TrimEnd('\\'))
            : Path.GetFileNameWithoutExtension(Fixed(s.Arg("path")) ?? "");
        name = new string(name.Where(c => c is not ('[' or ']' or '%')).ToArray()).Trim();
        return name.Length > 40 ? name[..40].Trim() : name;
    }

    /// <summary>
    /// A new sound for Voice > Sounds that plays what this step plays: its file, or its folder picked
    /// the same way. Volume, pitch, speed and device stay on the step, so it sounds the same as before.
    /// </summary>
    public static VoiceSound ToSound(Step step, string name)
    {
        if (!CanBecomeSound(step)) throw new InvalidOperationException("Only a Play sound step that plays a file or a folder can become a sound.");
        var s = Copy(step);
        var file = s.Arg("source")!.Trim().ToLowerInvariant() == SoundStep.AFolder
            ? new SoundFile
            {
                Path = Fixed(s.Arg("folder"))!.TrimEnd('\\') is { Length: 2 } drive ? drive + "\\" : Fixed(s.Arg("folder"))!.TrimEnd('\\'),
                Folder = true,
                Order = SoundFile.Orders.Contains(s.Arg("order")?.Trim().ToLowerInvariant()) ? s.Arg("order")!.Trim().ToLowerInvariant() : "shuffle",
                Subfolders = bool.TryParse(s.Arg("subfolders"), out var sub) && sub,
                Sounds = FixedList(s),
            }
            : new SoundFile { Path = Fixed(s.Arg("path"))! };
        return new VoiceSound { Name = name.Trim(), Files = [file] };
    }

    /// <summary>Points the step at your sound instead of its file or folder. Every other setting stays.</summary>
    public static void UseSound(Step step, string name)
    {
        SoundStep.Upgrade(step);
        step.Args["source"] = SoundStep.YourSound;
        step.Args["sound"] = name;
        foreach (var gone in new[] { "path", "folder", "order", "subfolders", "folderSounds" }) step.Args.Remove(gone);
    }

    /// <summary>
    /// The sound this Play sound step would play, for Test sound in the editor. Throws a message a
    /// streamer can act on when the sound, file or folder is missing, or when a setting is still a %variable%.
    /// </summary>
    public static VoiceSound ForPreview(Step original, VoiceStore? voices)
    {
        const string title = "Play sound";
        var step = Copy(original);
        var source = (step.Arg("source") ?? SoundStep.YourSound).Trim().ToLowerInvariant();
        if (source.Length == 0) source = SoundStep.YourSound;
        var volumeText = step.Arg("volume")?.Trim();
        var volume = string.IsNullOrEmpty(volumeText) ? 100 : int.TryParse(volumeText, out var vol) && vol is >= 0 and <= VoiceAlias.MaxVolume ? vol
            : throw new InvalidOperationException($"{title}: Volume should be a whole number from 0 to {VoiceAlias.MaxVolume}, not \"{volumeText}\".");
        VoiceSound sound;
        switch (source)
        {
            case SoundStep.YourSound:
                var name = (step.Arg("sound") ?? "").Trim().Trim('[', ']');
                if (name.Length == 0) throw new InvalidOperationException($"{title}: pick one of your sounds.");
                if (name.Contains('%')) throw new InvalidOperationException($"{title}: this setting uses a %variable%. Type the real sound to test it.");
                var store = voices ?? throw new InvalidOperationException($"{title}: your sounds are not available here.");
                var found = store.FindSound(name);
                if (found is null)
                {
                    var names = store.Sounds.Select(s => s.Name).ToList();
                    throw new InvalidOperationException(names.Count == 0 ? $"{title}: there is no sound called {name}. Add sounds on Voice > Sounds."
                        : $"{title}: there is no sound called {name}. Your sounds: {string.Join(", ", names)}.");
                }
                if (!found.Enabled) throw new InvalidOperationException($"{title}: the sound {found.Name} is turned off on Voice > Sounds.");
                sound = found.Copy();
                break;
            case SoundStep.AFile:
                var path = (step.Arg("path") ?? "").Trim().Trim('"');
                if (path.Length == 0) throw new InvalidOperationException($"{title}: pick a sound file.");
                if (path.Contains('%')) throw new InvalidOperationException($"{title}: this setting uses a %variable%. Type the real file to test it.");
                if (!SoundFolders.IsLocalPath(path) || !VoiceSound.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"{title}: use a WAV, MP3, FLAC, OGG, M4A or WMA file on this PC, like C:\\Sounds\\alert.wav.");
                if (!File.Exists(path)) throw new InvalidOperationException($"{title}: cannot find {path}. It was moved or deleted.");
                sound = new VoiceSound { Name = Path.GetFileNameWithoutExtension(path), Files = [path] };
                break;
            case SoundStep.AFolder:
                var folder = (step.Arg("folder") ?? "").Trim().Trim('"').TrimEnd('\\');
                if (folder.Length == 0) throw new InvalidOperationException($"{title}: pick a folder.");
                if (folder.Contains('%')) throw new InvalidOperationException($"{title}: this setting uses a %variable%. Type the real folder to test it.");
                var check = folder.Length == 2 ? folder + "\\" : folder;
                if (!SoundFolders.IsLocalPath(check)) throw new InvalidOperationException($"{title}: use a folder on this PC, like C:\\Sounds\\Hype.");
                if (!Directory.Exists(folder)) throw new InvalidOperationException($"{title}: cannot find the folder {folder}.");
                var order = step.Arg("order")?.Trim().ToLowerInvariant() is { Length: > 0 } o ? o : "shuffle";
                var sub = bool.TryParse(step.Arg("subfolders"), out var s) && s;
                var listed = FolderSounds.Parse(step.Arg("folderSounds"), title);
                if (FolderSounds.Check(listed, title).FirstOrDefault() is { } badSound) throw new InvalidOperationException(badSound);
                if (listed.Any(FolderSounds.UsesVariable))
                    throw new InvalidOperationException($"{title}: a sound in the folder uses a %variable%. Type real numbers to test it.");
                sound = new VoiceSound
                {
                    Name = Path.GetFileName(folder),
                    Files = [new SoundFile { Path = folder, Folder = true, Order = order, Subfolders = sub, Sounds = listed }],
                };
                break;
            default:
                throw new InvalidOperationException($"{title}: Play is your sound, a file or a folder, not \"{source}\".");
        }
        sound.Volume = sound.Volume * volume / 100;
        var filters = AudioFilter.Parse(step.Arg("filters"), title);
        if (filters.Any(f => f.On.Contains('%') || f.Settings.Values.Any(v => v.Contains('%') && AudioFilterChain.ParseRange(v) is null)))
            throw new InvalidOperationException($"{title}: a filter uses a %variable%. Type real values to test it.");
        if (filters.Count > 0)
        {
            sound.Filters = AudioFilterChain.Stack(AudioFilterChain.ForSound(sound), filters);
            (sound.PitchLow, sound.PitchHigh, sound.SpeedLow, sound.SpeedHigh) = (0, 0, 100, 100);
        }
        return sound;
    }

    static Step Copy(Step step)
    {
        var copy = new Step { Kind = step.Kind, Args = new(step.Args, StringComparer.OrdinalIgnoreCase) };
        SoundStep.Upgrade(copy);
        return copy;
    }

    /// <summary>The step's sounds in the folder, when none uses a %variable%: those stay on the step.</summary>
    static List<FolderSound> FixedList(Step s)
    {
        try
        {
            var list = FolderSounds.Parse(s.Arg("folderSounds"), "Play sound");
            return list.Any(FolderSounds.UsesVariable) ? new() : list;
        }
        catch (InvalidOperationException) { return new(); }
    }

    static string? Fixed(string? value) => value?.Trim() is { Length: > 0 } v && !v.Contains('%') ? v : null;
}

/// <summary>Runs a step saved under an old kind (Play sound from folder, Play voice sound) as Play sound.</summary>
internal sealed class OldSoundStep(string kind, SoundStep play) : IStepHandler
{
    public string Kind => kind;
    public string Summary => play.Summary;
    public IEnumerable<string> Validate(Step step) => play.Validate(step);
    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => play.ExecuteAsync(step, ctx);
}
