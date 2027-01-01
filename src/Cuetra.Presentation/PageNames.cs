namespace Cuetra.Presentation;

/// <summary>
/// What else Ctrl+K finds a page by: names it had before (they count almost like its title), and words streamers
/// use for it, with the place it used to be in. Its title and its place are always searched too.
/// </summary>
public static class PageNames
{
    static readonly (string[] Was, string Words) Nothing = ([], "");

    static readonly Dictionary<string, (string[] Was, string Words)> ByTitle = new()
    {
        ["Home"] = ([], "dashboard landing start"),
        ["Live"] = ([], "scene mute record"),
        ["Goals"] = ([], "sub follower tips bar"),
        ["Ads"] = ([], "twitch commercial ad break snooze preroll pre-roll midroll"),
        ["Recipes"] = ([], "actions triggers steps"),
        ["Run History"] = ([], "log"),
        ["Queues"] = ([], "order wait"),
        ["Watchers"] = ([], "file program log"),
        ["Quotes"] = ([], "viewers"),
        ["Timers"] = ([], "subathon countdown stopwatch schedule hype train"),
        ["Stream Deck"] = ([], "connections integrations elgato buttons keys"),
        ["MIDI"] = ([], "connections integrations pad controller"),
        ["Voice control"] = ([], "speech dictation microphone"),
        ["Leaderboard"] = (["Viewers"], "top list profile"),
        ["Viewer Groups"] = ([], "automatic roles regulars"),
        ["Watch time"] = ([], "hours"),
        ["First Words"] = ([], "greeting welcome hello"),
        ["Polls"] = ([], "rewards vote voting predictions"),
        ["Predictions"] = ([], "rewards bet betting polls"),
        ["Rewards"] = ([], "channel points"),
        ["Modes"] = (["Stream modes", "Reward modes"], "shared chat sponsor sponsored turn off rewards commands"),
        ["Tags"] = (["Reward tags", "Command tags", "Labels"], "label spammy sound effect"),
        ["Scenes"] = ([], "game category"),
        ["Power Up Rewards"] = ([], "bits"),
        ["Redemptions"] = ([], "refund queue"),
        ["Redeem in chat"] = ([], "youtube kick"),
        ["Currencies"] = ([], "viewers points coins loyalty"),
        ["Spam filter"] = ([], "viewers links caps ban timeout"),
        ["Word filter"] = ([], "viewers spam swear bad words bleep slurs"),
        ["Canvas"] = (["Overlay editor", "Canvases"], "overlay editor layers scene browser source streamelements alerts pictures gif video"),
        ["Widgets"] = (["Workspace", "Themes"], "widget theme style skins html browser source png tuber chat overlay goal"),
        ["Speak"] = ([], "tts text to speech"),
        ["Queue"] = ([], "tts skip"),
        ["Voices"] = ([], "tts"),
        ["Viewer voices"] = ([], "tts viewers"),
        ["Sounds"] = ([], "effects"),
        ["Output"] = ([], "volume device captions"),
        ["Connections"] = (["Overview", "Integrations"], "sign in"),
        ["Twitch"] = ([], "sign in account bot"),
        ["YouTube"] = ([], "sign in"),
        ["Kick"] = ([], "sign in"),
        ["OBS Studio"] = ([], "scenes"),
        ["Streamlabs Desktop"] = ([], "scenes"),
        ["Meld Studio"] = ([], "scenes"),
        ["StreamElements"] = (["StreamElements tips"], "integrations tips donations"),
        ["Streamlabs tips"] = ([], "integrations donations"),
        ["Discord"] = ([], "integrations webhook"),
        ["VTube Studio"] = (["VTS"], "vtuber model avatar live2d hotkey expression"),
        ["Lumia and IFTTT"] = (["Lumia Stream", "IFTTT"], "lights smart lights hue integrations applet"),
        ["Voice services"] = ([], "integrations tts elevenlabs azure google polly watson"),
        ["AI services"] = ([], "integrations openrouter claude chatgpt personalities"),
        ["AI apps"] = ([], "integrations claude cursor mcp"),
        ["Webhooks"] = ([], "connections servers http tunnel"),
        ["WebSocket server"] = ([], "connections servers webhooks port"),
        ["HTTP server"] = ([], "connections servers webhooks port api"),
        ["UDP server"] = ([], "connections servers webhooks port"),
        ["Custom WebSockets"] = ([], "connections servers webhooks clients port"),
        ["Console"] = ([], "settings raw traffic debug log"),
        ["Settings"] = ([], "theme appearance dark light navigation updates"),
        ["Chat settings"] = ([], "emotes highlights dock header"),
        ["About"] = ([], "version licenses"),
    };

    /// <summary>The pages that have extra names, for the test that each one is a real page.</summary>
    public static IEnumerable<string> Titles => ByTitle.Keys;

    public static (string[] Was, string Words) For(string title) => ByTitle.GetValueOrDefault(title, WidgetSources.GetValueOrDefault(title, Nothing));

    /// <summary>Editors that used to be pages and now open in their widgets on Overlays > Canvas.</summary>
    static readonly Dictionary<string, (string[] Was, string Words)> WidgetSources = new()
    {
        ["Chat overlay"] = (["Chat overlay for OBS"], "settings chat browser source"),
        ["Credits"] = ([], "end ending"),
        ["Captions"] = ([], "subtitles speech to text transcribe controls"),
        ["PNG Tuber"] = ([], "avatar vtuber veadotube"),
    };
}
