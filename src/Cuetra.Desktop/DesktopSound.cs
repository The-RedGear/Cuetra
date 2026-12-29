using System.IO;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cuetra.Desktop;

internal sealed class DesktopSound(Dispatcher dispatcher, Action<string> report)
{
    Action? stop;
    public void Stop() => stop?.Invoke();

    public async Task ExecuteAsync(string? path, int volume, bool wait, CancellationToken token)
    {
        // Windows Media cannot read Ogg by itself, so an .ogg is turned into a WAV first, off the UI thread.
        if (path is not null && path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
            path = await Task.Run(() => OggAsWav(path), token).ConfigureAwait(false);
        // MediaPlayer.Volume cannot go above 1, so a boost over 100% is written into the audio first.
        if (path is not null && volume > 100)
        {
            path = await Task.Run(() => BoostedAsWav(path, volume), token).ConfigureAwait(false);
            volume = 100;
        }
        await dispatcher.InvokeAsync(() => Start(path, volume, wait, token), DispatcherPriority.Normal, token).Task.Unwrap().ConfigureAwait(false);
    }

    /// <summary>The file at a volume over 100%, as a WAV in Windows' temp folder. The limiter keeps it from clipping.</summary>
    internal static string BoostedAsWav(string path, int volume)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidOperationException($"Cannot play {path}: the file is not there.");
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{info.FullName}|{info.LastWriteTimeUtc.Ticks}|{info.Length}|{volume}")))[..20];
        var folder = Path.Combine(Path.GetTempPath(), "Cuetra", "boost");
        var wav = Path.Combine(folder, id + ".wav");
        if (File.Exists(wav)) return wav;
        Directory.CreateDirectory(folder);
        var data = File.ReadAllBytes(path);
        var decoder = Core.Voice.AudioFormats.IsWav(data) || Core.Voice.AudioFormats.IsOggVorbis(data) ? null : new MediaFoundationDecoder();
        var part = wav + ".part";
        File.WriteAllBytes(part, Core.Voice.AudioLevel.BoostedWav(data, volume, decoder, $"the sound {info.Name}"));   // a cache copy in temp, not a show file
        File.Move(part, wav, overwrite: true);
        return wav;
    }

    /// <summary>The .ogg as a WAV in Windows' temp folder, made once per file and change time.</summary>
    internal static string OggAsWav(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidOperationException($"Cannot play {path}: the file is not there.");
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{info.FullName}|{info.LastWriteTimeUtc.Ticks}|{info.Length}")))[..20];
        var folder = Path.Combine(Path.GetTempPath(), "Cuetra", "ogg");
        var wav = Path.Combine(folder, id + ".wav");
        if (File.Exists(wav)) return wav;
        Directory.CreateDirectory(folder);
        var audio = Core.Voice.AudioFormats.Read(File.ReadAllBytes(path), null, $"the sound {info.Name}");
        var part = wav + ".part";
        File.WriteAllBytes(part, audio.ToWav());   // a cache copy in temp, not a show file
        File.Move(part, wav, overwrite: true);
        return wav;
    }

    Task Start(string? path, int volume, bool wait, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Stop();
        if (path == null) return Task.CompletedTask;
        var player = new MediaPlayer { Volume = volume / 100d };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;
        bool closed = false;
        void Finish(Exception? failure = null)
        {
            if (closed) return;
            closed = true;
            stop = null;
            registration.Dispose();
            player.Close();
            if (token.IsCancellationRequested) done.TrySetCanceled(token);
            else if (failure != null)
            {
                var message = $"Cannot play {path}. Check the file format and audio device. {failure.Message}";
                if (!done.TrySetException(new InvalidOperationException(message, failure))) report(message);
            }
            else done.TrySetResult();
        }
        stop = () => Finish();
        registration = token.Register(() => dispatcher.InvokeAsync(() => Finish()));
        player.MediaEnded += (_, _) => Finish();
        player.MediaFailed += (_, e) => Finish(e.ErrorException);
        player.MediaOpened += (_, _) =>
        {
            if (closed) return;
            if (!player.HasAudio) { Finish(new InvalidOperationException("No audio track found.")); return; }
            try
            {
                player.Play();
                if (!wait) done.TrySetResult();
            }
            catch (Exception ex) { Finish(ex); }
        };
        try { player.Open(new Uri(path)); }
        catch (Exception ex) { Finish(ex); }
        return done.Task;
    }
}
