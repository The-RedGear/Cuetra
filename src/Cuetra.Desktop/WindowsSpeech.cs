using System.Collections.Concurrent;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Desktop;

/// <summary>
/// Speak text with the voices installed in Windows (SAPI, through COM: no extra packages). One
/// worker thread owns the voice and says one line at a time, so lines queue instead of overlapping.
/// </summary>
internal sealed class WindowsSpeech : IDisposable
{
    const int Async = 1, PurgeBeforeSpeak = 2, IsNotXml = 16;

    readonly BlockingCollection<(SpeechRequest Request, bool Wait, TaskCompletionSource Done)> _queue = new();
    readonly Thread _worker;
    readonly Action<string> _error;
    dynamic? _voice;
    volatile bool _stopping;

    public WindowsSpeech(Action<string> error)
    {
        _error = error;
        _worker = new Thread(Run) { IsBackground = true, Name = "Cuetra speech" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public Task SpeakAsync(SpeechRequest request, bool wait, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add((request, wait, done), ct);
        return wait ? done.Task.WaitAsync(ct) : Task.CompletedTask;
    }

    public void Stop()
    {
        _stopping = true;
        while (_queue.TryTake(out var item)) item.Done.TrySetResult();
        try { _voice?.Speak("", Async | PurgeBeforeSpeak); } catch { }
    }

    public IReadOnlyList<string> Voices()
    {
        dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new StepException("Windows speech is not available on this PC."))!;
        dynamic tokens = voice.GetVoices();
        var names = new List<string>();
        for (var i = 0; i < (int)tokens.Count; i++) names.Add((string)tokens.Item(i).GetDescription());
        return names;
    }

    void Run()
    {
        try { _voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!); }
        catch (Exception ex) { _error($"Windows speech could not start, so Speak text steps will not be heard: {ex.Message}"); }
        foreach (var (request, wait, done) in _queue.GetConsumingEnumerable())
        {
            _stopping = false;
            try
            {
                var voice = _voice ?? throw new StepException("Windows speech is not available on this PC.");
                voice.Voice = Pick(voice, request.Voice);
                voice.Rate = request.Rate;
                voice.Volume = request.Volume;
                voice.Speak(request.Text, Async | IsNotXml);
                while (!_stopping && !(bool)voice.WaitUntilDone(200)) { }
                done.TrySetResult();
            }
            catch (StepException ex) { if (!wait) _error(ex.Message); done.TrySetException(ex); }   // a waiting step reports it itself
            catch (Exception ex)
            {
                var problem = new StepException($"Speak text: Windows could not say it ({ex.Message}).");
                if (!wait) _error(problem.Message);
                done.TrySetException(problem);
            }
        }
    }

    /// <summary>The first installed voice whose name contains the text, or the default voice when none was asked for.</summary>
    static dynamic Pick(dynamic voice, string? name)
    {
        dynamic tokens = voice.GetVoices();
        if (name is null) return tokens.Item(0);
        var names = new List<string>();
        for (var i = 0; i < (int)tokens.Count; i++)
        {
            var description = (string)tokens.Item(i).GetDescription();
            if (description.Contains(name, StringComparison.OrdinalIgnoreCase)) return tokens.Item(i);
            names.Add(description);
        }
        throw new StepException($"Speak text: no voice called {name} is installed. Installed: {string.Join(", ", names)}. More voices: Windows Settings > Time and language > Speech.");
    }

    public void Dispose() { Stop(); _queue.CompleteAdding(); }
}
