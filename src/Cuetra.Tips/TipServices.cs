using Cuetra.Core.Hosting;

namespace Cuetra.Tips;

/// <summary>The tip services a show can connect to. The desktop app and the headless runner both use this.</summary>
public sealed class TipServices : IAsyncDisposable
{
    public TipServices(ShowHost host, Uri? streamElements = null, Uri? streamlabs = null)
    {
        StreamElements = new StreamElementsTips(host, streamElements);
        Streamlabs = new StreamlabsTips(host, streamlabs);
        All = new TipConnection[] { StreamElements, Streamlabs };
        foreach (var service in All)
        {
            host.Goals.AddSource(new TipGoalSource(service));
            service.Changed += host.Goals.SourcesChanged;
        }
    }

    public StreamElementsTips StreamElements { get; }
    public StreamlabsTips Streamlabs { get; }
    public IReadOnlyList<TipConnection> All { get; }

    /// <summary>Connects the ones that were connected the last time.</summary>
    public async Task StartAsync()
    {
        foreach (var service in All) await service.StartSavedAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in All) await service.DisposeAsync().ConfigureAwait(false);
    }
}
