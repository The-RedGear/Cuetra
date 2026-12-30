using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using Newtonsoft.Json;

namespace Cuetra.Scripting;

/// <summary>
/// What a Streamer.bot style script gets: its class CPHInline is given this as its base class, so
/// the CPH and args it uses are in reach. Only the parts listed in docs/scripting.md are built;
/// any other CPH method stops the code from compiling with a message that names it.
/// </summary>
public abstract class InlineScript
{
    /// <summary>The run's variables when the code started. Changes go back only through CPH.SetArgument.</summary>
    public Dictionary<string, object> args = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The methods a CPHInline script calls, like CPH.SetArgument and CPH.LogInfo.</summary>
    public CphMethods CPH = null!;
}

/// <summary>
/// The CPH methods Cuetra runs. Names, parameters and defaults follow Streamer.bot's public C#
/// method reference, so scripts written for it compile unchanged. Each one does its work through
/// a real Cuetra feature: a step, a global variable, Activity or a recipe run.
/// </summary>
public sealed class CphMethods
{
    readonly Dictionary<string, object> _args;
    readonly Args _vars;
    readonly CuetraApi _cuetra;
    readonly Protocol _protocol;
    readonly bool _simulated;
    int _nextId = 1_000_000;

    // A test run sets no globals for real, so what it set is kept here for the rest of the run.
    readonly Dictionary<string, string?> _simulatedGlobals = new(StringComparer.OrdinalIgnoreCase);

    internal CphMethods(Dictionary<string, object> args, Args vars, CuetraApi cuetra, Protocol protocol, bool simulated)
    {
        _args = args;
        _vars = vars;
        _cuetra = cuetra;
        _protocol = protocol;
        _simulated = simulated;
    }

    // ------------------------------------------------------------------ arguments

    /// <summary>Sets a variable for the steps after this one, like %name%.</summary>
    public void SetArgument(string variableName, object value)
    {
        _args[variableName] = value;
        _vars[variableName] = value;
    }

    /// <summary>Reads a variable as T. False when it is missing or does not fit T.</summary>
    public bool TryGetArg<T>(string argName, out T value)
    {
        value = default!;
        if (argName is null || !_args.TryGetValue(argName, out var raw) || raw is null) return false;
        if (raw is T t) { value = t; return true; }
        return Values.TryConvert(raw, out value);
    }

    // ------------------------------------------------------------------ globals

    /// <summary>A global variable as T, or T's default when it is not set or does not fit.</summary>
    public T GetGlobalVar<T>(string varName, bool persisted = true)
    {
        var raw = _simulatedGlobals.TryGetValue(varName, out var set) ? set
            : (string?)Call("global.get", new JsonObject { ["name"] = varName });
        if (raw is null) return default!;
        if (typeof(T) == typeof(string) || typeof(T) == typeof(object)) return (T)(object)raw;
        return Values.TryConvert(raw, out T value) ? value : default!;
    }

    /// <summary>Sets a global variable. Persisted ones are remembered after Cuetra restarts.</summary>
    public void SetGlobalVar(string varName, object value, bool persisted = true)
    {
        var text = Values.ToText(value);
        if (_simulated) _simulatedGlobals[varName] = text;
        Call("global.set", new JsonObject { ["name"] = varName, ["value"] = text, ["persisted"] = persisted });
    }

    /// <summary>Removes a global variable.</summary>
    public void UnsetGlobalVar(string varName, bool persisted = true)
    {
        if (_simulated) _simulatedGlobals[varName] = null;
        Call("global.unset", new JsonObject { ["name"] = varName });
    }

    // ------------------------------------------------------------------ logging (to Activity)

    public void LogInfo(string logLine) => Log("info", logLine);
    public void LogWarn(string logLine) => Log("warn", logLine);
    public void LogError(string logLine) => Log("error", logLine);
    public void LogDebug(string logLine) => Log("debug", logLine);
    public void LogVerbose(string logLine) => Log("verbose", logLine);

    void Log(string level, string? text) => Call("log", new JsonObject { ["level"] = level, ["text"] = text ?? "" });

    // ------------------------------------------------------------------ chat, recipes, timing

    /// <summary>
    /// Sends a Twitch chat message, exactly as written (no %variables% filled in). Cuetra sends as
    /// your bot when one is signed in, otherwise as you, whatever useBot and fallback say.
    /// </summary>
    public void SendMessage(string message, bool useBot = true, bool fallback = true) =>
        Call("chat.send", new JsonObject { ["text"] = message ?? "", ["useBot"] = useBot, ["fallback"] = fallback });

    /// <summary>
    /// Runs a recipe by its name. runImmediately true runs it right here and waits, with the same
    /// variables; false starts it on its own queue and carries on. False when there is no such recipe.
    /// </summary>
    public bool RunAction(string actionName, bool runImmediately = true) =>
        (bool?)Call("recipe.run", new JsonObject { ["name"] = actionName, ["wait"] = runImmediately }) == true;

    /// <summary>Like RunAction, by the recipe's id.</summary>
    public bool RunActionById(string actionId, bool runImmediately = true) =>
        (bool?)Call("recipe.run", new JsonObject { ["id"] = actionId, ["wait"] = runImmediately }) == true;

    /// <summary>Pauses the code.</summary>
    public void Wait(int milliseconds)
    {
        if (milliseconds > 0) Thread.Sleep(milliseconds);
    }

    /// <summary>
    /// Plays a local sound file with the Play Sound step. Volume is 0 to 1. Returns 0: Cuetra does
    /// not report how long the sound is yet.
    /// </summary>
    public double PlaySound(string fileName, float volume = 1, bool finishBeforeContinuing = false)
    {
        var percent = Math.Clamp((int)Math.Round(volume * 100), 0, 100);
        _cuetra.Step("sound.play", new Dictionary<string, object?>
        {
            ["path"] = fileName, ["volume"] = percent, ["wait"] = finishBeforeContinuing,
        });
        return 0;
    }

    // ------------------------------------------------------------------ WebSocket server

    /// <summary>
    /// Sends JSON to every app connected to Cuetra's WebSocket server: as a General.Custom event to
    /// apps subscribed to it (Streamer.bot pages), exactly as written to the rest. Fails
    /// when it is not valid JSON. Sends nothing (and says so in Activity) when the server is off.
    /// </summary>
    public void WebsocketBroadcastJson(string data) =>
        Call("websocket.broadcast", new JsonObject { ["text"] = data ?? "", ["json"] = true });

    /// <summary>Like WebsocketBroadcastJson, for any text.</summary>
    public void WebsocketBroadcastString(string data) =>
        Call("websocket.broadcast", new JsonObject { ["text"] = data ?? "", ["json"] = false });

    // ------------------------------------------------------------------ recipes (Streamer.bot's actions)

    /// <summary>Turns a recipe on, by its name, like the switch on the Recipes page.</summary>
    public void EnableAction(string actionName) => RecipeState(actionName, "on");
    /// <summary>Turns a recipe off, by its name.</summary>
    public void DisableAction(string actionName) => RecipeState(actionName, "off");
    /// <summary>Turns a recipe on, by its id.</summary>
    public void EnableActionById(string actionId) => RecipeState(actionId, "on");
    /// <summary>Turns a recipe off, by its id.</summary>
    public void DisableActionById(string actionId) => RecipeState(actionId, "off");

    void RecipeState(string recipe, string turn) =>
        _cuetra.Step("recipe.state", new Dictionary<string, object?> { ["recipe"] = recipe ?? "", ["turn"] = turn });

    // ------------------------------------------------------------------ channel point rewards

    /// <summary>Turns a reward on. The id is Twitch's reward id or Cuetra's; its name on the Rewards page works too.</summary>
    public void EnableReward(string rewardId) => Reward(rewardId, "turn on", null);
    /// <summary>Turns a reward off.</summary>
    public void DisableReward(string rewardId) => Reward(rewardId, "turn off", null);

    /// <summary>Renames a reward. False when it could not (the reason is in Activity).</summary>
    public bool UpdateRewardTitle(string rewardId, string title) => TryReward(nameof(UpdateRewardTitle), rewardId, "rename", title);

    /// <summary>Changes a reward's color, like #9146FF. False when it could not.</summary>
    public bool UpdateRewardBackgroundColor(string rewardId, string backgroundColor) => TryReward(nameof(UpdateRewardBackgroundColor), rewardId, "color", backgroundColor);

    /// <summary>Sets a reward's Twitch price, or with additive adds cost to it (a negative cost lowers it).</summary>
    public void UpdateRewardCost(string rewardId, int cost, bool additive = false)
    {
        var price = cost;
        if (additive)
        {
            _cuetra.Step("rewards.get", new Dictionary<string, object?> { ["reward"] = rewardId ?? "" });
            price = (int)_cuetra.Get<long>("rewardTwitchPrice", 0) + cost;
        }
        if (price < 1) throw new StepFailed($"CPH.UpdateRewardCost: a Twitch price is at least 1, and this would make it {price}.");
        Reward(rewardId, "Twitch price", price.ToString(CultureInfo.InvariantCulture));
    }

    void Reward(string rewardId, string change, string? value)
    {
        var settings = new Dictionary<string, object?> { ["reward"] = rewardId ?? "", ["change"] = change };
        if (value is not null) settings["value"] = value;
        _cuetra.Step("rewards.change", settings);
    }

    bool TryReward(string method, string rewardId, string change, string value)
    {
        try { Reward(rewardId, change, value); return true; }
        catch (StepFailed e) { Log("warn", $"CPH.{method}: {e.Message}"); return false; }
    }

    // ------------------------------------------------------------------ Twitch users

    /// <summary>A Twitch account by its login name, with how they stand in your channel. Null when there is no such account.</summary>
    public TwitchUserInfo? TwitchGetUserInfoByLogin(string userLogin) => LookUp<TwitchUserInfo>(nameof(TwitchGetUserInfoByLogin), userLogin, "name");
    /// <summary>A Twitch account by its id. Null when there is no such account.</summary>
    public TwitchUserInfo? TwitchGetUserInfoById(string userId) => LookUp<TwitchUserInfo>(nameof(TwitchGetUserInfoById), userId, "id");
    /// <summary>Like TwitchGetUserInfoByLogin, plus their profile, picture, account age and their own channel's game, title and tags.</summary>
    public TwitchUserInfoEx? TwitchGetExtendedUserInfoByLogin(string userLogin) => LookUp<TwitchUserInfoEx>(nameof(TwitchGetExtendedUserInfoByLogin), userLogin, "name");
    /// <summary>Like TwitchGetExtendedUserInfoByLogin, by id.</summary>
    public TwitchUserInfoEx? TwitchGetExtendedUserInfoById(string userId) => LookUp<TwitchUserInfoEx>(nameof(TwitchGetExtendedUserInfoById), userId, "id");

    /// <summary>Your own Twitch account (the one signed in as the streamer).</summary>
    public TwitchUserInfo TwitchGetBroadcaster()
    {
        _cuetra.Step("twitch.broadcaster");
        return new TwitchUserInfo
        {
            UserName = _cuetra.Get("broadcastUser", ""), UserLogin = _cuetra.Get("broadcastUserName", ""), UserId = _cuetra.Get("broadcastUserId", ""),
        };
    }

    T? LookUp<T>(string method, string who, string by) where T : TwitchUserInfo, new()
    {
        try { _cuetra.Step("twitch.user-info", new Dictionary<string, object?> { ["user"] = who ?? "", ["by"] = by }); }
        catch (StepFailed e) { Log("warn", $"CPH.{method}: {e.Message}"); return null; }
        string S(string key) => _cuetra.Get(key, "");
        bool B(string key) => S(key) == "true";
        if (S("targetNotChecked") is { Length: > 0 } missing)
            Log("warn", $"CPH.{method}: your Twitch sign-in cannot check {missing}, so those read false. Sign in again on Connections > Twitch to allow them.");
        var tier = S("targetSubscriptionTier");
        var info = new T
        {
            UserName = S("targetUser"), UserLogin = S("targetUserName"), UserId = S("targetUserId"),
            IsModerator = B("targetIsModerator"), IsVip = B("targetIsVip"), IsSubscribed = B("targetIsSubscribed"),
            SubscriptionTier = tier,
        };
        if (info is TwitchUserInfoEx ex)
        {
            ex.Description = S("targetDescription");
            ex.ProfileImageUrl = S("targetProfileImage");
            ex.UserType = S("targetType");
            ex.IsFollowing = B("targetIsFollowing");
            ex.Game = S("targetGame");
            ex.GameId = S("targetGameId");
            ex.ChannelTitle = S("targetTitle");
            ex.Tags = S("targetTags").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (DateTime.TryParse(S("targetCreatedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var created))
            {
                ex.CreatedAt = created;
                ex.AccountAge = (DateTime.UtcNow - created).TotalSeconds;
            }
        }
        return info;
    }

    // ------------------------------------------------------------------ OBS Studio

    /// <summary>Sends any OBS WebSocket request, with its data as JSON. Returns OBS's answer as JSON.</summary>
    public string ObsSendRaw(string requestType, string data, int connection = 0)
    {
        Obs("obs.raw", connection, nameof(ObsSendRaw), new() { ["request"] = requestType, ["data"] = data });
        return _cuetra.Get("obsResponse", "");
    }

    /// <summary>Changes what a Text source shows.</summary>
    public void ObsSetGdiText(string scene, string source, string text, int connection = 0) =>
        Obs("obs.text", connection, nameof(ObsSetGdiText), new() { ["source"] = source, ["text"] = text ?? "" });

    /// <summary>Changes a Color source's color, like #FF6A3D (or #80FF6A3D with see-through first).</summary>
    public void ObsSetColorSourceColor(string scene, string source, string hexColor, int connection = 0) =>
        Obs("obs.color", connection, nameof(ObsSetColorSourceColor), new() { ["source"] = source, ["color"] = hexColor });

    /// <summary>Changes a Color source's color from alpha, red, green and blue, each 0 to 255.</summary>
    public void ObsSetColorSourceColor(string scene, string source, int a, int r, int g, int b, int connection = 0) =>
        ObsSetColorSourceColor(scene, source, $"#{Math.Clamp(a, 0, 255):X2}{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}", connection);

    // ------------------------------------------------------------------ OBS Studio (visibility and filters)

    /// <summary>Shows or hides a source in a scene.</summary>
    public void ObsSetSourceVisibility(string scene, string source, bool visible, int connection = 0) =>
        Obs("obs.source", connection, nameof(ObsSetSourceVisibility), new() { ["scene"] = scene, ["source"] = source, ["action"] = visible ? "show" : "hide" });

    /// <summary>A filter on a scene. State 0 shows it, 1 hides it, 2 toggles it.</summary>
    public void ObsSetFilterState(string scene, string filterName, int state, int connection = 0) =>
        ObsSetFilterState(scene, scene, filterName, state, connection);

    /// <summary>A filter on a source. State 0 shows it, 1 hides it, 2 toggles it.</summary>
    public void ObsSetFilterState(string scene, string source, string filterName, int state, int connection = 0)
    {
        var action = state switch
        {
            0 => "enable",
            1 => "disable",
            2 => "toggle",
            _ => throw new StepFailed($"CPH.ObsSetFilterState: state must be 0 (show), 1 (hide) or 2 (toggle), not {state}."),
        };
        Obs("obs.filter", connection, nameof(ObsSetFilterState), new() { ["source"] = source, ["filter"] = filterName, ["action"] = action });
    }

    /// <summary>Switches OBS to a scene.</summary>
    public void ObsSetScene(string sceneName, int connection = 0) => Obs("obs.scene", connection, nameof(ObsSetScene), new() { ["scene"] = sceneName ?? "" });

    /// <summary>The scene that is live in OBS.</summary>
    public string ObsGetCurrentScene(int connection = 0)
    {
        Obs("obs.get-scene", connection, nameof(ObsGetCurrentScene), new());
        return _cuetra.Get("obsScene", "");
    }

    /// <summary>True while OBS is streaming.</summary>
    public bool ObsIsStreaming(int connection = 0) { Obs("obs.status", connection, nameof(ObsIsStreaming), new()); return _cuetra.Get("obsStreaming", false); }
    /// <summary>True while OBS is recording.</summary>
    public bool ObsIsRecording(int connection = 0) { Obs("obs.status", connection, nameof(ObsIsRecording), new()); return _cuetra.Get("obsRecording", false); }
    public void ObsStartRecording(int connection = 0) => Obs("obs.record", connection, nameof(ObsStartRecording), new() { ["action"] = "start" });
    public void ObsStopRecording(int connection = 0) => Obs("obs.record", connection, nameof(ObsStopRecording), new() { ["action"] = "stop" });
    public void ObsStartStreaming(int connection = 0) => Obs("obs.stream", connection, nameof(ObsStartStreaming), new() { ["action"] = "start" });
    public void ObsStopStreaming(int connection = 0) => Obs("obs.stream", connection, nameof(ObsStopStreaming), new() { ["action"] = "stop" });
    /// <summary>Shows a source in a scene.</summary>
    public void ObsShowSource(string scene, string source, int connection = 0) => ObsSetSourceVisibility(scene, source, true, connection);
    /// <summary>Hides a source in a scene.</summary>
    public void ObsHideSource(string scene, string source, int connection = 0) => ObsSetSourceVisibility(scene, source, false, connection);

    void Obs(string kind, int connection, string method, Dictionary<string, object?> settings)
    {
        if (connection != 0)
            throw new StepFailed($"CPH.{method}: Cuetra picks OBS connections by name, not number. Leave connection at 0 to use your default OBS connection.");
        _cuetra.Step(kind, settings);
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Turns a command on. The id is the command's Streamer.bot id (kept when you import) or the command as typed, like !hello.</summary>
    public void EnableCommand(string id) => CommandState(id, "on");
    /// <summary>Turns a command off.</summary>
    public void DisableCommand(string id) => CommandState(id, "off");

    void CommandState(string id, string turn) =>
        _cuetra.Step("command.state", new Dictionary<string, object?> { ["command"] = id ?? "", ["turn"] = turn });

    /// <summary>How many times a command has been used (its %counter%).</summary>
    public int CommandGetCounter(string commandId)
    {
        var n = (long?)Call("command.counter", new JsonObject { ["command"] = commandId ?? "", ["action"] = "get" }) ?? 0;
        return (int)Math.Min(int.MaxValue, n);
    }

    /// <summary>Starts a command's use count over from zero.</summary>
    public void CommandResetCounter(string commandId) =>
        Call("command.counter", new JsonObject { ["command"] = commandId ?? "", ["action"] = "reset" });

    /// <summary>Starts every viewer's own count for a command (%userCounter%) over from zero.</summary>
    public void CommandResetAllUserCounters(string commandId) =>
        Call("command.counter", new JsonObject { ["command"] = commandId ?? "", ["action"] = "reset-users" });

    // ------------------------------------------------------------------ timers

    /// <summary>Starts a timer, by the name on the Timers page. A schedule is switched on.</summary>
    public void EnableTimer(string timerName) => Timer("timer.start", timerName);
    /// <summary>Pauses a timer, by its name. A schedule is switched off. EnableTimer carries on from where it paused.</summary>
    public void DisableTimer(string timerName) => Timer("timer.pause", timerName);
    /// <summary>Like EnableTimer, by the timer's id.</summary>
    public void EnableTimerById(string timerId) => Timer("timer.start", timerId);
    /// <summary>Like DisableTimer, by the timer's id.</summary>
    public void DisableTimerById(string timerId) => Timer("timer.pause", timerId);

    void Timer(string kind, string timer) => _cuetra.Step(kind, new Dictionary<string, object?> { ["timer"] = timer ?? "" });

    // ------------------------------------------------------------------ lists

    /// <summary>Every recipe, sorted by name. Id is a Guid made from the recipe's id; RunActionById and EnableActionById take it back.</summary>
    public List<ActionData> GetActions() =>
        (Call("recipe.list", new JsonObject()) as JsonArray ?? new()).OfType<JsonObject>().Select(r => new ActionData
        {
            Id = Guid.TryParse((string?)r["guid"], out var g) ? g : Guid.Empty,
            Name = (string?)r["name"] ?? "",
            Enabled = (bool?)r["enabled"] ?? false,
            Group = (string?)r["group"] ?? "",
            Queue = (string?)r["queue"] ?? "",
        }).ToList();

    /// <summary>Your channel point rewards on Twitch: the ones Cuetra made (IsOurs) and the ones made on Twitch's own page.</summary>
    public List<TwitchReward> TwitchGetRewards() =>
        (Call("rewards.list", new JsonObject()) as JsonArray ?? new()).OfType<JsonObject>().Select(r => new TwitchReward
        {
            Id = (string?)r["id"] ?? "",
            Title = (string?)r["title"] ?? "",
            Group = (string?)r["group"] ?? "",
            Prompt = (string?)r["prompt"] ?? "",
            Cost = (int)Math.Min(int.MaxValue, (long?)r["cost"] ?? 0),
            InputRequired = (bool?)r["inputRequired"] ?? false,
            BackgroundColor = (string?)r["color"] ?? "",
            Paused = (bool?)r["paused"] ?? false,
            Enabled = (bool?)r["enabled"] ?? false,
            IsOurs = (bool?)r["ours"] ?? false,
        }).ToList();

    /// <summary>The people in one of your viewer groups (from the Viewer Groups page).</summary>
    public List<GroupUser> UsersInGroup(string groupName) =>
        (Call("group.members", new JsonObject { ["name"] = groupName ?? "" }) as JsonArray ?? new()).OfType<JsonObject>().Select(m => new GroupUser
        {
            Id = (string?)m["id"] ?? "",
            Type = (string?)m["type"] ?? "",
            Login = (string?)m["login"] ?? "",
            Username = (string?)m["name"] ?? "",
        }).ToList();

    // ------------------------------------------------------------------ viewer variables

    /// <summary>
    /// Sets a variable for one Twitch viewer, by their user id, like the Set viewer variable step.
    /// Cuetra remembers viewer variables after a restart whatever persisted says.
    /// </summary>
    public void SetTwitchUserVarById(string userId, string varName, object value, bool persisted = true) =>
        Call("viewer.set", new JsonObject { ["userId"] = userId ?? "", ["name"] = varName ?? "", ["value"] = Values.ToText(value) });

    /// <summary>Sets a variable for one Twitch viewer by their login. Fails if Cuetra has not seen them yet: use SetTwitchUserVarById then.</summary>
    public void SetTwitchUserVar(string userLogin, string varName, object value, bool persisted = true) =>
        Call("viewer.set", new JsonObject { ["login"] = userLogin ?? "", ["name"] = varName ?? "", ["value"] = Values.ToText(value), ["method"] = nameof(SetTwitchUserVar) });

    /// <summary>A Twitch viewer's variable as T, by login. T's default when it is not set.</summary>
    public T GetTwitchUserVar<T>(string userLogin, string varName, bool persisted = true) =>
        UserVar<T>(new JsonObject { ["login"] = userLogin ?? "", ["name"] = varName ?? "", ["method"] = nameof(GetTwitchUserVar) });

    /// <summary>A Twitch viewer's variable as T, by user id. T's default when it is not set.</summary>
    public T GetTwitchUserVarById<T>(string userId, string varName, bool persisted = true) =>
        UserVar<T>(new JsonObject { ["userId"] = userId ?? "", ["name"] = varName ?? "", ["method"] = nameof(GetTwitchUserVarById) });

    /// <summary>Removes a Twitch viewer's variable, by login.</summary>
    public void UnsetTwitchUserVar(string userLogin, string varName, bool persisted = true) =>
        Call("viewer.unset", new JsonObject { ["login"] = userLogin ?? "", ["name"] = varName ?? "", ["method"] = nameof(UnsetTwitchUserVar) });

    /// <summary>Removes a Twitch viewer's variable, by user id.</summary>
    public void UnsetTwitchUserVarById(string userId, string varName, bool persisted = true) =>
        Call("viewer.unset", new JsonObject { ["userId"] = userId ?? "", ["name"] = varName ?? "", ["method"] = nameof(UnsetTwitchUserVarById) });

    T UserVar<T>(JsonObject ask)
    {
        var raw = (string?)Call("viewer.get", ask);
        if (raw is null) return default!;
        if (typeof(T) == typeof(string) || typeof(T) == typeof(object)) return (T)(object)raw;
        return Values.TryConvert(raw, out T value) ? value : default!;
    }

    // ------------------------------------------------------------------ chat and moderation

    /// <summary>Sends a /me message: the same as SendMessage on Cuetra, which shows it as a normal message.</summary>
    public void SendAction(string action, bool useBot = true, bool fallback = true) => SendMessage(action, useBot, fallback);

    /// <summary>Replies to a chat message by its id, like %msgId%.</summary>
    public void TwitchReplyToMessage(string message, string replyId, bool useBot = true, bool fallback = true) =>
        Call("chat.reply", new JsonObject { ["text"] = message ?? "", ["replyTo"] = replyId ?? "", ["useBot"] = useBot, ["fallback"] = fallback });

    /// <summary>Posts a highlighted announcement. Color is blue, green, orange, purple or empty for your main color.</summary>
    public void TwitchAnnounce(string message, bool bot = false, string? color = null, bool fallback = false) =>
        TryStep(nameof(TwitchAnnounce), "twitch.announce", new() { ["message"] = message ?? "", ["color"] = string.IsNullOrWhiteSpace(color) ? "primary" : color.Trim().ToLowerInvariant() });

    /// <summary>Times a viewer out for duration seconds. False when Twitch said no.</summary>
    public bool TwitchTimeoutUser(string username, int duration, string? reason = null, bool useBot = false) =>
        TryStep(nameof(TwitchTimeoutUser), "twitch.timeout", new() { ["user"] = username ?? "", ["seconds"] = duration, ["reason"] = reason ?? "" });

    /// <summary>Bans a viewer. False when Twitch said no.</summary>
    public bool TwitchBanUser(string username, string? reason = null, bool useBot = false) =>
        TryStep(nameof(TwitchBanUser), "twitch.ban", new() { ["user"] = username ?? "", ["reason"] = reason ?? "" });

    /// <summary>Lifts a ban or timeout. False when Twitch said no.</summary>
    public bool TwitchUnbanUser(string username, bool useBot = false) =>
        TryStep(nameof(TwitchUnbanUser), "twitch.unban", new() { ["user"] = username ?? "" });

    // ------------------------------------------------------------------ handy

    /// <summary>A random whole number from min to max, both included.</summary>
    public int Between(int min, int max) => min >= max ? min : Random.Shared.Next(min, max + 1);

    // ------------------------------------------------------------------ Twitch

    /// <summary>Makes a viewer a VIP. False when Twitch said no (the reason is in Activity).</summary>
    public bool TwitchAddVip(string userName) => TryStep(nameof(TwitchAddVip), "twitch.vip", new() { ["user"] = userName ?? "", ["action"] = "add" });
    /// <summary>Takes VIP away. False when Twitch said no.</summary>
    public bool TwitchRemoveVip(string userName) => TryStep(nameof(TwitchRemoveVip), "twitch.vip", new() { ["user"] = userName ?? "", ["action"] = "remove" });

    /// <summary>Changes your stream title. False when Twitch said no.</summary>
    public bool SetChannelTitle(string title) => TryStep(nameof(SetChannelTitle), "twitch.title", new() { ["title"] = title ?? "" });

    /// <summary>Starts a poll, open for duration seconds. channelPointsPerVote above 0 lets viewers buy extra votes. False when it could not.</summary>
    public bool TwitchPollCreate(string title, List<string> choices, int duration, int channelPointsPerVote = 0)
    {
        var settings = new Dictionary<string, object?> { ["title"] = title ?? "", ["choices"] = string.Join("\n", choices ?? new()), ["seconds"] = duration };
        if (channelPointsPerVote > 0) settings["points"] = channelPointsPerVote;
        return TryStep(nameof(TwitchPollCreate), "twitch.poll-create", settings);
    }

    /// <summary>Ends a poll and keeps its results on screen.</summary>
    public void TwitchPollTerminate(string pollId) => _cuetra.Step("twitch.poll-end", new Dictionary<string, object?> { ["show"] = "show", ["id"] = pollId ?? "" });
    /// <summary>Ends a poll and removes it from view.</summary>
    public void TwitchPollArchive(string pollId) => _cuetra.Step("twitch.poll-end", new Dictionary<string, object?> { ["show"] = "hide", ["id"] = pollId ?? "" });

    /// <summary>Starts a prediction with 2 to 10 outcomes, open for bets for duration seconds. Returns its id, or empty when it could not.</summary>
    public string TwitchPredictionCreate(string title, List<string> options, int duration)
    {
        var settings = new Dictionary<string, object?> { ["title"] = title ?? "", ["outcomes"] = string.Join("\n", options ?? new()), ["seconds"] = duration };
        if (!TryStep(nameof(TwitchPredictionCreate), "twitch.prediction-create", settings)) return "";
        return _cuetra.Get("predictionId", "");
    }

    /// <summary>Like TwitchPredictionCreate with two outcomes.</summary>
    public string TwitchPredictionCreate(string title, string firstOption, string secondOption, int duration) =>
        TwitchPredictionCreate(title, new List<string> { firstOption, secondOption }, duration);

    /// <summary>Stops new bets on a prediction.</summary>
    public void TwitchPredictionLock(string predictionId) => _cuetra.Step("twitch.prediction-lock", new Dictionary<string, object?> { ["id"] = predictionId ?? "" });
    /// <summary>Cancels a prediction and gives everyone their Channel Points back.</summary>
    public void TwitchPredictionCancel(string predictionId) => _cuetra.Step("twitch.prediction-cancel", new Dictionary<string, object?> { ["id"] = predictionId ?? "" });
    /// <summary>Pays out a prediction. winningId is the outcome's Twitch id (its name or number works too).</summary>
    public void TwitchPredictionResolve(string predictionId, string winningId) =>
        _cuetra.Step("twitch.prediction-resolve", new Dictionary<string, object?> { ["id"] = predictionId ?? "", ["winner"] = winningId ?? "" });

    bool TryStep(string method, string kind, Dictionary<string, object?> settings)
    {
        try { _cuetra.Step(kind, settings); return true; }
        catch (StepFailed e) { Log("warn", $"CPH.{method}: {e.Message}"); return false; }
    }

    // ------------------------------------------------------------------ Discord

    /// <summary>
    /// Posts to a Discord webhook address. Pings stay plain text. Returns the message id, or null
    /// when Discord said no (the reason is in Activity).
    /// </summary>
    public string DiscordPostTextToWebhook(string webhookUrl, string content, string username, string avatarUrl, bool textToSpeech = false) =>
        (string?)Call("discord.webhook", new JsonObject
        {
            ["url"] = webhookUrl ?? "", ["content"] = content ?? "", ["username"] = username, ["avatar"] = avatarUrl, ["tts"] = textToSpeech,
        })!;

    // ------------------------------------------------------------------ Speech

    /// <summary>
    /// Reads a message aloud in the speech queue on the Voice page. voiceAlias is a voice's name
    /// from Voice > Voices (empty uses the default voice). Returns 0 when queued, 1 when not (the
    /// reason is in Activity). Rules for Voice in Moderation always apply; badWordFilter
    /// true also refuses to speak when none of them is a word rule that is on.
    /// </summary>
    public int TtsSpeak(string voiceAlias, string message, bool badWordFilter = false) =>
        (int)Call("tts.speak", new JsonObject { ["voice"] = voiceAlias ?? "", ["message"] = message ?? "", ["filter"] = badWordFilter })!;

    // ------------------------------------------------------------------ viewer stats (Cuetra names: Streamer.bot has no CPH for the Leaderboard history)

    /// <summary>
    /// What the Leaderboard knows about a viewer, the same numbers Get viewer stats sets. Empty
    /// userName is the viewer who started the recipe. period is All time, This stream, Today, This
    /// week, This month or This year. usesName is an optional command, reward or recipe for Count.
    /// </summary>
    public ViewerStatsInfo GetViewerStats(string userName = "", string period = "All time", string usesName = "")
    {
        _cuetra.Step("viewer.stats", new Dictionary<string, object?>
        {
            ["user"] = userName ?? "", ["period"] = string.IsNullOrWhiteSpace(period) ? "All time" : period, ["name"] = usesName ?? "",
        });
        long N(string key) => _cuetra.Get(key, 0L);
        return new ViewerStatsInfo
        {
            Found = _cuetra.Get("statsFound", false),
            User = _cuetra.Get("statsUser", ""),
            Messages = N("statsMessages"), Words = N("statsWords"), Commands = N("statsCommands"), Rewards = N("statsRewards"),
            Recipes = N("statsRecipes"), Bits = N("statsBits"), Cheers = N("statsCheers"), Subs = N("statsSubs"),
            SubMonths = N("statsSubMonths"), GiftedSubs = N("statsGiftedSubs"), Raids = N("statsRaids"),
            RaidViewers = N("statsRaidViewers"), ChannelPoints = N("statsChannelPoints"),
            PointsEarned = N("statsPointsEarned"), PointsSpent = N("statsPointsSpent"), DaysActive = N("statsDaysActive"),
            FirstSeen = _cuetra.Get("statsFirstSeen", ""), FirstSeenAgo = _cuetra.Get("statsFirstSeenAgo", ""),
            LastSeen = _cuetra.Get("statsLastSeen", ""), LastSeenAgo = _cuetra.Get("statsLastSeenAgo", ""),
            Followed = _cuetra.Get("statsFollowed", ""),
            TopCommand = _cuetra.Get("statsTopCommand", ""), TopReward = _cuetra.Get("statsTopReward", ""),
            TopRecipe = _cuetra.Get("statsTopRecipe", ""), Count = N("statsCount"),
        };
    }

    /// <summary>
    /// Top viewers by a Leaderboard stat, the same ranking Top viewers by a stat sets. stat is
    /// Messages, Bits, Watch time, and so on (the step's Rank by names, or their keys). count is 1
    /// to 25. presentOnly keeps who is in chat now. usesName is required when ranking by uses of one
    /// command, reward or recipe.
    /// </summary>
    public List<ViewerRankInfo> GetTopViewers(string stat, int count = 5, string period = "All time", bool presentOnly = false, string usesName = "")
    {
        _cuetra.Step("viewer.top", new Dictionary<string, object?>
        {
            ["stat"] = stat ?? "", ["count"] = count, ["period"] = string.IsNullOrWhiteSpace(period) ? "All time" : period,
            ["present"] = presentOnly, ["name"] = usesName ?? "", ["into"] = "top",
        });
        var n = (int)Math.Min(int.MaxValue, _cuetra.Get("topCount", 0L));
        var list = new List<ViewerRankInfo>(n);
        for (var i = 1; i <= n; i++)
        {
            var value = _cuetra.Get($"top{i}Value", "");
            long.TryParse(value.Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount);
            list.Add(new ViewerRankInfo { Rank = i, User = _cuetra.Get($"top{i}User", ""), Value = value, Amount = amount });
        }
        return list;
    }

    // ------------------------------------------------------------------ talking to Cuetra

    /// <summary>Asks Cuetra for something that gives an answer back, like a global variable.</summary>
    JsonNode? Call(string fn, JsonObject args)
    {
        var id = ++_nextId;
        _protocol.Send(new JsonObject { ["op"] = "call", ["id"] = id, ["fn"] = fn, ["args"] = args, ["vars"] = _vars.TakeChanges() });
        var reply = _protocol.Receive() ?? throw new StepFailed($"CPH: Cuetra stopped answering.");
        _vars.Absorb(reply["vars"] as JsonObject);
        if (reply["ok"]?.GetValue<bool>() != true) throw new StepFailed((string?)reply["error"] ?? $"CPH: {fn} failed.");
        return reply["value"];
    }
}

/// <summary>Turning variables and globals into the types scripts ask for.</summary>
internal static class Values
{
    public static bool TryConvert<T>(object raw, out T value)
    {
        value = default!;
        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        try
        {
            if (target == typeof(string)) { value = (T)(object)(raw is string s0 ? s0 : ToText(raw)!); return true; }
            if (target == typeof(object)) { value = (T)raw; return true; }
            if (target == typeof(bool))
            {
                switch (raw)
                {
                    case bool b: value = (T)(object)b; return true;
                    case string s when bool.TryParse(s.Trim(), out var parsed): value = (T)(object)parsed; return true;
                    case string s when s.Trim() is "0" or "1": value = (T)(object)(s.Trim() == "1"); return true;
                    case long or int: value = (T)(object)(Convert.ToInt64(raw, CultureInfo.InvariantCulture) != 0); return true;
                    default: return false;
                }
            }
            if (target == typeof(DateTime) && raw is string d)
            {
                if (!DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)) return false;
                value = (T)(object)when;
                return true;
            }
            if (target.IsEnum && raw is string e)
            {
                if (!Enum.TryParse(target, e, true, out var parsed)) return false;
                value = (T)parsed!;
                return true;
            }
            if (raw is IConvertible && (target.IsPrimitive || target == typeof(decimal)))
            {
                value = (T)Convert.ChangeType(raw, target, CultureInfo.InvariantCulture);
                return true;
            }
            // Lists, dictionaries and your own classes are kept as JSON.
            if (raw is string json)
            {
                value = JsonConvert.DeserializeObject<T>(json)!;
                return value is not null;
            }
            return false;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or JsonException or ArgumentException)
        {
            value = default!;
            return false;
        }
    }

    /// <summary>How a value is stored in a global: text and numbers as they are, everything else as JSON.</summary>
    public static string? ToText(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "True" : "False",
        DateTime d => d.ToString("o", CultureInfo.InvariantCulture),
        IFormattable f when value.GetType().IsPrimitive || value is decimal => f.ToString(null, CultureInfo.InvariantCulture),
        Enum e => e.ToString(),
        IEnumerable or not IConvertible => JsonConvert.SerializeObject(value),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };
}

/// <summary>A Twitch account, as CPH.TwitchGetUserInfoByLogin returns it. Property names follow Streamer.bot's public reference.</summary>
public class TwitchUserInfo
{
    public string UserName { get; set; } = "";
    public string UserLogin { get; set; } = "";
    public string UserId { get; set; } = "";
    public bool IsSubscribed { get; set; }
    public string SubscriptionTier { get; set; } = "";
    public bool IsModerator { get; set; }
    public bool IsVip { get; set; }
    /// <summary>Cuetra does not track this for scripts yet: always the default.</summary>
    public DateTime LastActive { get; set; }
    /// <summary>Cuetra does not track this for scripts yet: always the default.</summary>
    public DateTime PreviousActive { get; set; }
}

/// <summary>A Twitch account with its profile and its own channel, as CPH.TwitchGetExtendedUserInfoByLogin returns it.</summary>
public class TwitchUserInfoEx : TwitchUserInfo
{
    public string Description { get; set; } = "";
    public string ProfileImageUrl { get; set; } = "";
    /// <summary>partner, affiliate or empty.</summary>
    public string UserType { get; set; } = "";
    public bool IsPartner => UserType == "partner";
    public bool IsAffiliate => UserType == "affiliate";
    public bool IsFollowing { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Seconds since the account was made.</summary>
    public double AccountAge { get; set; }
    public string Game { get; set; } = "";
    public string GameId { get; set; } = "";
    public string ChannelTitle { get; set; } = "";
    public List<string> Tags { get; set; } = new();
}

/// <summary>A recipe, as CPH.GetActions lists it. Property names follow Streamer.bot's ActionData.</summary>
public class ActionData
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public string Group { get; set; } = "";
    public string Queue { get; set; } = "";
    /// <summary>Cuetra names its queues instead of giving them ids: always Guid.Empty.</summary>
    public Guid QueueId { get; set; }
}

/// <summary>A channel point reward, as CPH.TwitchGetRewards lists it. Property names follow Streamer.bot's TwitchReward.</summary>
public class TwitchReward
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Group { get; set; } = "";
    public string Prompt { get; set; } = "";
    public int Cost { get; set; }
    public bool InputRequired { get; set; }
    public string BackgroundColor { get; set; } = "";
    public bool Paused { get; set; }
    public bool Enabled { get; set; }
    /// <summary>True when Cuetra made it, so it can change it.</summary>
    public bool IsOurs { get; set; }
}

/// <summary>Someone in a viewer group, as CPH.UsersInGroup lists them. Property names follow Streamer.bot's GroupUser.</summary>
public class GroupUser
{
    public string Id { get; set; } = "";
    /// <summary>The platform, like twitch.</summary>
    public string Type { get; set; } = "";
    public string Login { get; set; } = "";
    public string Username { get; set; } = "";
}

/// <summary>One viewer's Leaderboard totals, as CPH.GetViewerStats returns them. Cuetra's own: Streamer.bot has no CPH for this.</summary>
public class ViewerStatsInfo
{
    public bool Found { get; set; }
    public string User { get; set; } = "";
    public long Messages { get; set; }
    public long Words { get; set; }
    public long Commands { get; set; }
    public long Rewards { get; set; }
    public long Recipes { get; set; }
    public long Bits { get; set; }
    public long Cheers { get; set; }
    public long Subs { get; set; }
    public long SubMonths { get; set; }
    public long GiftedSubs { get; set; }
    public long Raids { get; set; }
    public long RaidViewers { get; set; }
    public long ChannelPoints { get; set; }
    public long PointsEarned { get; set; }
    public long PointsSpent { get; set; }
    public long DaysActive { get; set; }
    public string FirstSeen { get; set; } = "";
    public string FirstSeenAgo { get; set; } = "";
    public string LastSeen { get; set; } = "";
    public string LastSeenAgo { get; set; } = "";
    public string Followed { get; set; } = "";
    public string TopCommand { get; set; } = "";
    public string TopReward { get; set; } = "";
    public string TopRecipe { get; set; } = "";
    /// <summary>How many times they used the command, reward or recipe passed as usesName.</summary>
    public long Count { get; set; }
}

/// <summary>One place on a ranked list, as CPH.GetTopViewers returns it. Cuetra's own.</summary>
public class ViewerRankInfo
{
    public int Rank { get; set; }
    public string User { get; set; } = "";
    /// <summary>The value as the Top viewers step shows it, like 1,200 or 1h 2m.</summary>
    public string Value { get; set; } = "";
    /// <summary>The raw number when Value is a whole number. 0 for watch time (use Value).</summary>
    public long Amount { get; set; }
}
