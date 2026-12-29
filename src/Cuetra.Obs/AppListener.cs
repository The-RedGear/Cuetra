namespace Cuetra.Obs;

/// <summary>
/// What a Streamlabs Desktop or Meld Studio session tells whoever runs it: the desktop page (which shows
/// it on Live) or the headless runner (which only routes steps and triggers). Called from the session's thread.
/// </summary>
public abstract class AppListener
{
    /// <summary>Ready: steps can run through execute until Ended. Detail says where, like "This PC".</summary>
    public abstract void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string detail);
    public virtual void Ended() { }
    public virtual void Scene(string name) { }
    /// <summary>Sources (Streamlabs) or layers (Meld) in the scene on air.</summary>
    public virtual void Items(IReadOnlyList<string> items) { }
    public virtual void Scenes(IReadOnlyList<string> scenes) { }
    /// <summary>
    /// Nested scenes the app reported: each parent scene, and the scenes used as sources inside it.
    /// Known is false when the app cannot tell nested scenes apart.
    /// </summary>
    public virtual void NestedScenes(IReadOnlyDictionary<string, IReadOnlyList<string>> children, bool known) { }
    public virtual void Audio(IReadOnlyList<(string Name, bool Muted)> audio) { }
    /// <summary>"Live", "Off", or the app's own word while it changes.</summary>
    public virtual void Streaming(string state) { }
    public virtual void Recording(string state) { }
    /// <summary>A trigger of this app: connected, scene-changed, streaming-started and so on.</summary>
    public abstract Task Emit(string type, Dictionary<string, object?> data);
    public abstract void Log(string text);
}
