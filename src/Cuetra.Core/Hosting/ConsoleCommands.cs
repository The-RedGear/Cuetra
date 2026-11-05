namespace Cuetra.Core.Hosting;

/// <summary>
/// Typed commands for the Console page and the headless runner. Each command returns the lines
/// to print. Platforms add their own (for example Twitch adds login and logout).
/// </summary>
public sealed class ConsoleCommands
{
    readonly ShowHost _host;
    readonly Dictionary<string, (string Usage, string Help, Func<string, Task<IReadOnlyList<string>>> Run)> _commands = new(StringComparer.OrdinalIgnoreCase);

    public ConsoleCommands(ShowHost host)
    {
        _host = host;
        Add("help", "help", "List commands.", _ => Lines(_commands.OrderBy(c => c.Key).Select(c => $"  {c.Value.Usage,-34} {c.Value.Help}")));
        Add("sim", "sim <user> <message>", "Send a simulated chat message through your recipes.", SimAsync);
        Add("say", "say <message>", "Send a real message to the joined channel.", SayAsync);
        Add("run", "run <recipeId>", "Run a recipe now, simulated.", RunAsync);
        Add("reload", "reload", "Re-read recipes, timers and currencies from UserData.", _ => Lines(_host.ReloadAll()));
        Add("recipes", "recipes", "List loaded recipes and problems.", _ => Lines(
            _host.Runtime.Recipes.OrderBy(r => r.Id).Select(r => $"  {(r.Enabled ? " " : "x")} {r.Id,-26} {string.Join(", ", r.Triggers.Select(t => t.Command ?? t.Timer ?? $"{t.Source ?? "*"}/{t.Type}"))}")
                .Concat(_host.LastLoad.Problems.Select(p => $"  ! {p.File}: {p.Message}"))));
        Add("timers", "timers", "List timers and their state.", _ => Lines(
            _host.Timers.All().Select(t => $"  {t.Id,-22} {t.Mode,-10} {t.State,-9} {t.Display}{(t.When.Length > 0 ? "  " + t.When : "")}")));
        Add("timer", "timer start|pause|reset <id>", "Control a timer.", TimerAsync);
        Add("top", "top [currency]", "Show the leaderboard (default cogCoins).", arg => Lines(
            _host.Points.Leaderboard(string.IsNullOrWhiteSpace(arg) ? "cogCoins" : arg.Trim(), 10).Select(r => $"  {r.Rank}. {r.Login ?? r.Viewer.UserId} {r.Balance}")));
        Add("status", "status", "Connection status.", _ => Lines(
            _host.Chat.Connections.Count == 0 ? new[] { "  No platforms set up." } : _host.Chat.Connections.Select(s => $"  {s.Platform}: {s.State}. {s.Detail}")));
    }

    public IEnumerable<string> Names => _commands.Keys.OrderBy(k => k);

    public void Add(string name, string usage, string help, Func<string, Task<IReadOnlyList<string>>> run) => _commands[name] = (usage, help, run);

    /// <summary>Runs one line. Unknown commands and errors come back as readable lines, never exceptions.</summary>
    public async Task<IReadOnlyList<string>> ExecuteAsync(string line)
    {
        var text = (line ?? "").Trim();
        if (text.Length == 0) return Array.Empty<string>();
        var space = text.IndexOf(' ');
        var name = space < 0 ? text : text[..space];
        var rest = space < 0 ? "" : text[(space + 1)..].Trim();
        if (!_commands.TryGetValue(name, out var cmd)) return new[] { $"Unknown command '{name}'. Type help." };
        try
        {
            return await cmd.Run(rest).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new[] { "Error: " + ex.Message };
        }
    }

    async Task<IReadOnlyList<string>> SimAsync(string rest)
    {
        var parts = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return Usage("sim");
        await _host.SimulateChatAsync(parts[0], parts[1]).ConfigureAwait(false);
        await _host.Runtime.DrainAsync().ConfigureAwait(false);
        return new[] { $"Simulated {parts[0]}: {parts[1]}" };
    }

    async Task<IReadOnlyList<string>> SayAsync(string rest)
    {
        if (rest.Length == 0) return Usage("say");
        var target = _host.Chat.DefaultTarget;
        if (target is null) return new[] { "Not connected to a channel." };
        var r = await _host.Chat.SendAsync(target.Value.Platform, target.Value.Channel, rest).ConfigureAwait(false);
        return new[] { r.Ok ? $"Sent to #{target.Value.Channel}" : $"Not sent: {r.Error}" };
    }

    async Task<IReadOnlyList<string>> RunAsync(string rest)
    {
        if (rest.Length == 0) return Usage("run");
        var r = await _host.Runtime.RunAsync(rest.Trim(), simulated: true).ConfigureAwait(false);
        return new[] { r.Success ? $"{rest}: OK in {r.Duration.TotalMilliseconds:0} ms ({r.StepsRun} steps)" : $"{rest}: failed, {r.Error}" };
    }

    Task<IReadOnlyList<string>> TimerAsync(string rest)
    {
        var parts = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return Task.FromResult(Usage("timer"));
        var snap = parts[0].ToLowerInvariant() switch
        {
            "start" => _host.Timers.Start(parts[1]),
            "pause" or "stop" => _host.Timers.Pause(parts[1]),
            "reset" => _host.Timers.Reset(parts[1]),
            _ => null,
        };
        return Task.FromResult<IReadOnlyList<string>>(snap is null ? Usage("timer") : new[] { $"{snap.Name}: {snap.State} {snap.Display}" });
    }

    IReadOnlyList<string> Usage(string name) => new[] { "Usage: " + _commands[name].Usage };

    static Task<IReadOnlyList<string>> Lines(IEnumerable<string> lines) => Task.FromResult<IReadOnlyList<string>>(lines.ToArray());
    static Task<IReadOnlyList<string>> Lines(string line) => Task.FromResult<IReadOnlyList<string>>(new[] { line });
}
