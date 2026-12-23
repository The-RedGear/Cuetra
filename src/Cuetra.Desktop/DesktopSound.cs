using System.Windows.Media;
using System.Windows.Threading;

namespace Cuetra.Desktop;

internal sealed class DesktopSound(Dispatcher dispatcher, Action<string> report)
{
    Action? stop;
    public void Stop() => stop?.Invoke();

    public Task ExecuteAsync(string? path, int volume, bool wait, CancellationToken token) =>
        dispatcher.InvokeAsync(() => Start(path, volume, wait, token), DispatcherPriority.Normal, token).Task.Unwrap();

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
