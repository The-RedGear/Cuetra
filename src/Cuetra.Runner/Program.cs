using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Obs;
using Cuetra.Twitch;

// Cuetra headless runner: the same host as the desktop app, driven from a terminal.
// Good for checking that recipes work, for a second PC, or for running without the UI.

string? userData = null, channel = null;
var connect = true;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--userdata" when i + 1 < args.Length: userData = args[++i]; break;
        case "--channel" when i + 1 < args.Length: channel = args[++i]; break;
        case "--offline": connect = false; break;
        case "-h" or "--help":
            Console.WriteLine("cuetra-runner [--channel name] [--userdata path] [--offline]\nType help once it is running.");
            return 0;
    }
}

ShowLocation show;
try { show = ShowLocation.Open(userData); }
catch (IOException ex) { Console.WriteLine(ex.Message); return 1; }
await using var host = new ShowHost(show.Paths);
show.Report(host.Activity);
host.VoiceControl.MicsReady();   // the runner has no mics: a picked one says so in Activity
host.Activity.Added += Print;
foreach (var e in host.Activity.Snapshot()) Print(e);

await using var twitch = new TwitchIntegration(host);
if (channel is not null)
{
    var s = twitch.Settings;
    twitch.SaveSettings(new TwitchSettings { Channel = channel, ClientId = s.ClientId, AutoConnect = s.AutoConnect, BotLogins = s.BotLogins, CatchUpMissed = s.CatchUpMissed, CatchUpLimit = s.CatchUpLimit });
}

host.Chat.MessageReceived += m =>
{
    Console.ForegroundColor = m.IsSelf ? ConsoleColor.Cyan : ConsoleColor.White;
    Console.WriteLine($"{m.At.ToLocalTime():HH:mm:ss} {m.Author.DisplayName}{(m.Simulated ? " [sim]" : "")}: {m.Text}");
    Console.ResetColor();
};

var commands = new ConsoleCommands(host);
commands.Add("login", "login", "Sign in your Twitch account.", _ => SignIn(TwitchRole.Streamer));
commands.Add("loginbot", "loginbot", "Sign in a second account that sends recipe messages.", _ => SignIn(TwitchRole.Bot));
commands.Add("logout", "logout [bot]", "Sign out (add 'bot' for the bot account).", async a =>
{
    await twitch.SignOutAsync(a.Trim() == "bot" ? TwitchRole.Bot : TwitchRole.Streamer);
    return new[] { "Signed out." };
});

if (connect && twitch.EffectiveChannel.Length > 0)
{
    try { await twitch.ConnectAsync(); }
    catch (Exception ex) { Console.WriteLine(ex.Message); }
}
else if (connect)
    Console.WriteLine("No Twitch channel yet. Type login, start with --channel <name>, or use sim to test recipes offline.");

// YouTube: uses the sign-in made on Connections > YouTube in the desktop app.
await using var youtube = new Cuetra.YouTube.YouTubeIntegration(host);
if (connect && youtube.Settings.AutoConnect && youtube.HasApp && youtube.Account is not null)
{
    try { await youtube.ConnectAsync(); }
    catch (Exception ex) { Console.WriteLine(ex.Message); }
}

// Kick: reads the channel saved on Connections > Kick; sends when signed in there.
await using var kick = new Cuetra.Kick.KickIntegration(host);
if (connect && kick.Settings.AutoConnect && kick.HasChannel)
{
    try { await kick.ConnectAsync(); }
    catch (Exception ex) { Console.WriteLine(ex.Message); }
}

// Tips: StreamElements and Streamlabs, with the tokens saved on their pages in the desktop app.
await using var tips = new Cuetra.Tips.TipServices(host);
if (connect) await tips.StartAsync();

// OBS: the default connection from Connections > OBS Studio, the same one the desktop app uses.
await using var obs = connect ? ObsClient.FromSaved(host) : null;
if (obs is not null)
{
    Console.WriteLine($"Connecting to OBS: {obs.Profile.Name} at {obs.Profile.Host}:{obs.Profile.Port}.");
    obs.Start();
}

// Streamlabs Desktop and Meld Studio: the default connections from the desktop app's Connections pages.
await using var streamlabs = connect ? StreamAppClient.StreamlabsFromSaved(host) : null;
await using var meld = connect ? StreamAppClient.MeldFromSaved(host) : null;
foreach (var app in new[] { streamlabs, meld })
{
    if (app is null) continue;
    Console.WriteLine($"Connecting to {app.Profile.Name}.");
    app.Start();
}

Console.WriteLine("Type help for commands.");
while (Console.ReadLine() is { } line)
{
    if (line.Trim() is "quit" or "exit") return 0;
    foreach (var output in await commands.ExecuteAsync(line)) Console.WriteLine(output);
}
return 0;

async Task<IReadOnlyList<string>> SignIn(TwitchRole role)
{
    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
    var code = await twitch.BeginSignInAsync(role, cts.Token);
    Console.WriteLine(role == TwitchRole.Bot
        ? $"Open this link in a browser where the BOT account is logged in (a private window works): {code.VerificationUri}"
        : $"Open {code.VerificationUri} and approve code {code.UserCode}.");
    var acct = await twitch.CompleteSignInAsync(code, role, cts.Token);
    return new[] { $"Signed in as {acct.Login}." };
}

static void Print(ActivityEntry e)
{
    Console.ForegroundColor = e.Level switch
    {
        ActivityLevel.Error => ConsoleColor.Red,
        ActivityLevel.Warning => ConsoleColor.Yellow,
        _ => ConsoleColor.DarkGray,
    };
    var run = e.RunId is null ? "" : $" [{e.RunId[..6]}]";
    Console.WriteLine($"{e.At:HH:mm:ss} {e.Category}{run} {e.Message}");
    Console.ResetColor();
}
