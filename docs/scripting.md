# Running code in recipes

When the built-in steps cannot do what you need, a recipe can run code: **Run Python**, **Run C#** or **Run JavaScript** (Add > Code). All three follow the same rules and open the same code editor, so what you learn for one carries over.

## Your code as files

Every Run C#, Run Python and Run JavaScript step is also saved as a real file: `UserData/Scripts/<recipe id>/<step name>.cs` (or `.py` or `.js`; `code.cs` or `script.py` when the step has no name). Press **Edit in VS Code** in the code editor to save and open it there (or in the app Windows uses for the file when VS Code is not installed). When you save in VS Code, Cuetra picks up the change within a second and Activity says so; close Cuetra's code editor first, so its copy does not overwrite yours. Edits made while Cuetra is closed are picked up when it starts.

The recipe keeps a copy of the code too, so exports, packages and backups still carry it. When the file and the recipe disagree, the file wins. Deleting a recipe leaves its Scripts folder alone.

## Run Python

You need Python 3 from python.org. While installing, tick "Add python.exe to PATH". Cuetra finds it by itself: first the `CUETRA_PYTHON` environment variable (set it to a python.exe to pick one), then the `py` launcher, then python.exe on PATH. If none is found, the run fails with a message that says where to get Python. Installing Python needs no restart of Cuetra.

The step has two settings:

| Setting | What it does |
|---|---|
| Python code | The code. It runs as written: `%variables%` are not filled in. Read variables from `args` |
| Stop after (seconds) | The code is stopped if it runs longer. Default 10, up to 600 |

### The code editor

Run Python and Run C# open a full-size code editor, laid out like Streamer.bot's: the code on top, tabs below (Log, References, Settings, Editor Settings), and Format Document, Check, Test, Save, Ok and Cancel along the bottom.

- Line numbers, Python colors, undo, and Ctrl+F to find. Tab indents with 4 spaces, and the line after one ending in `:` starts one level in.
- The **code overview** on the right shows the script in miniature, one soft block per word in its color, with a shade over the part on screen. Long scripts scroll in it rather than squeezing. Click or drag it to move through the code. Turn it off under Editor Settings.
- **Autocomplete** suggests as you type: after `cuetra.` its commands, inside `args["` your recipe's variables, after `random.` or `Console.` their common parts, and keywords and names you already used. Ctrl+Space asks for suggestions at once; Tab or Enter picks one.
- **Format** (Ctrl+Shift+F) tidies indentation and spacing without changing what the code does. C# uses the same rules as Visual Studio. Ctrl+Z puts it back.
- The panel on the right lists this recipe's variables (from its triggers) and Cuetra's helpers. Click one to put it in your code at the cursor. It starts closed: **Show variables** (top right) opens it, Hide variables closes it, and Cuetra remembers which.
- **Log** shows what Check and Test found. Mistakes are also found as you type, without running anything, and the line is tinted red. Click the problem to jump to it.
- **Test** (F5) runs the code as it is in the editor, before saving. Every variable the recipe's triggers give gets a sample value (user is `tester`), like Simulate. Log shows what the code printed. Every Cuetra step it calls is simulated, and nothing is saved to Run History.
- **References** lists what the code can use: for C#, the namespaces every script has; for Python, which Python runs it.
- **Settings** has the step's Name and Description (the step list shows the name and the line count, never the code), turns the step on or off and sets Stop after. **Editor Settings** sets the font and size, and Cuetra remembers them.
- **Save** (Ctrl+S) puts the code in the recipe and keeps the editor open. **Ok** saves and closes. Cancel closes without saving anything since the last Save.

### What your code can use

```python
# args: the recipe's variables, like a dict. Changing it changes the recipe's variables.
name = args["user"]
args["total"] = args.get("total", 0) + 5      # later steps can use %total%
del args["temp"]                               # removes a variable

print("Checked", name)                         # print() writes to Activity
cuetra.log("Same as print")

cuetra.say("Thanks " + name + "!")             # sends chat, like the Send message step
cuetra.step("twitch.marker", description="Big moment")   # runs any step by its kind
cuetra.step("set", name="label", value="hello")          # settings are the step's args

if cuetra.simulated:                           # True in a test run
    print("Test run: not touching the real world")

cuetra.stop()                                  # ends the recipe here, like the Stop step
```

| Name | What it is |
|---|---|
| `args` | The run's variables. Text, whole numbers, decimals, true/false. Anything else is stored as text |
| `cuetra.get(name, default)`, `cuetra.set(name, value)` | The same as reading and writing `args` |
| `cuetra.say(text)` | Sends a chat message as your bot (or your account) |
| `cuetra.step(kind, **settings)` | Runs one Cuetra step, with the same settings as in its recipe file (see recipes.md). Variables the step sets show up in `args` right away |
| `cuetra.log(text)` | Writes a line to Activity |
| `cuetra.stop()` | Ends the recipe, not as an error |
| `cuetra.simulated` | True when the recipe is a test run |
| `cuetra.recipe` | The recipe's name |
| `cuetra.version` | The version of these rules (1) |
| `StepFailed` | Raised when a step called with `cuetra.step` fails. Catch it to carry on: `except StepFailed as e:` |

### Test runs

In a test run (Simulate, or Test on a recipe) your code runs for real, but every Cuetra step it calls is simulated: `cuetra.say` sends nothing to chat, Twitch steps change nothing. Code that does things outside Cuetra by itself (writing files, calling a website) should check `cuetra.simulated` first.

### When something goes wrong

Nothing your code does can take down Cuetra or your show. It runs in its own Python process, which is stopped when the time is up or the run is cancelled.

| What happened | What Activity shows |
|---|---|
| A typo in the code | `Python error on line 2: SyntaxError: ...` |
| The code crashed | `Python error on line 3: NameError: name 'x' is not defined` |
| It ran too long | `Run Python: the code ran longer than 10 seconds and was stopped.` |
| A step it called failed | Your code gets `StepFailed`; if it does not catch it, the recipe fails with the step's message |
| Python is missing | Where to get it |

Only the recipe that ran the code fails. Lines your code printed before the error are still in Activity. Activity keeps the first 200 lines a run prints.

### Safety

Code runs on your PC with your rights, like any program you start. So:

- A recipe imported from a package that contains code arrives **turned off**, with a note on the import. Read its code steps and turn it on only if you trust them.
- Code cannot start another code step.
- Cuetra's isolation protects your show from a crash or a stuck loop. It is not a sandbox: code you run can read and write your files. Only run code you understand or trust.

## Run JavaScript

You need Node.js 18 or later (the LTS version from nodejs.org). Cuetra finds it by itself: first the `CUETRA_NODE` environment variable (set it to a node.exe to pick one), then node.exe on PATH, then the usual install folder. If none is found, the run fails with a message that says where to get it.

It works like Run Python, with the same settings, editor, test runs, safety rules and time limit. Your code runs inside an async function, so `await` works, for example with `fetch`.

| Use | What it does |
|---|---|
| `args.user`, `args.total = 5`, `delete args.x` | The run's variables. Names ignore capitals |
| `cuetra.say(text)` | Sends a chat message |
| `cuetra.step(kind, { settings })` | Runs any Cuetra step, like `cuetra.step("twitch.marker", { description: "clip this" })`. Waits for it; throws `StepFailed` when it fails |
| `cuetra.log(text)`, `console.log(...)` | Writes to Activity. `console.warn` and `console.error` write warnings |
| `cuetra.stop()` | Ends the recipe here, like the Stop step |
| `cuetra.get(name, fallback)`, `cuetra.set(name, value)`, `cuetra.simulated`, `cuetra.recipe` | The same as in Python |

Errors name the line, like "JavaScript error on line 2: ReferenceError: x is not defined". `process.exit(0)` ends the code normally; any other exit code fails the run. Cuetra starts Node without `NODE_OPTIONS`, so nothing in your environment changes how it runs.

## Run C#

Nothing to install: C# is compiled by Cuetra's own runner (Cuetra.CSharpWorker, which comes with Cuetra). Your code is the inside of a method, so write statements straight away. You can put `using` lines at the top, use `await`, and write small functions inside the code.

```csharp
var viewers = args.Get<int>("viewers");          // a variable as a number (0 if missing)
var name = args["user"];                          // any variable, or null if missing
args["total"] = viewers * 2;                      // later steps can use %total%
args.Remove("temp");                              // removes a variable

Console.WriteLine($"Raid from {name}");           // writes to Activity
cuetra.Say($"Welcome raiders from {name}!");      // sends chat
cuetra.Step("twitch.marker", new { description = "Raid" });   // any step, with its settings

try { cuetra.Step("twitch.clip"); }
catch (StepFailed e) { Console.WriteLine("No clip: " + e.Message); }

if (cuetra.Simulated) Console.WriteLine("Test run");
cuetra.Stop();                                    // ends the recipe here
```

| Name | What it is |
|---|---|
| `args["name"]` | A variable, or null. Setting it changes the recipe's variable |
| `args.Get<T>("name", fallback)` | A variable as `int`, `long`, `double`, `bool` or `string`, or the fallback when it is missing or does not fit |
| `args.ContainsKey`, `args.Remove`, `args.Keys` | Look for, remove and list variables |
| `cuetra.Say(text)`, `cuetra.Log(text)`, `cuetra.Stop()` | Chat, Activity, end the recipe |
| `cuetra.Step(kind, settings)` | Runs one step; settings as `new { name = value }` or a dictionary |
| `cuetra.Simulated`, `cuetra.Recipe`, `cuetra.Version` | Test run or not, the recipe's name, the rules' version |
| `StepFailed`, `StopRecipe` | Thrown when a called step fails, and by `cuetra.Stop()` |

Common namespaces are already there: System, System.Linq, System.IO, System.Net.Http, System.Text, System.Text.Json, System.Text.RegularExpressions, System.Threading.Tasks and more.

The first run of new or changed code takes about 2 seconds to compile (Stop after counts only once your code begins); after that, Cuetra keeps the compiled code and it starts at once. A compile error shows like `C# error on line 3: CS0029: Cannot implicitly convert type 'string' to 'int'`, and a crash like `C# error on line 5: NullReferenceException: ...`.

Newtonsoft.Json is always there too. To use your own DLLs, list them on the Settings tab under DLLs, one full path per line. Anything next to a listed DLL is found when it is needed.

### Scripts written for Streamer.bot

Paste a Streamer.bot script as it is. When the code declares `public class CPHInline` with a `bool Execute()` method, Cuetra runs it the way Streamer.bot does: `args` holds the run's variables, `CPH` has the methods below, and returning `false` from `Execute()` stops the recipe. `Init()` and `Dispose()` run when the script has them. Nothing is added to your `using` lines, so the script compiles exactly as written.

| CPH method | What Cuetra does |
|---|---|
| `SetArgument(name, value)` | Sets %name% for the steps after this one. Changing `args[...]` directly stays inside the script |
| `TryGetArg<T>(name, out value)` | Reads a variable as `string`, `int`, `long`, `double`, `bool` and so on |
| `GetGlobalVar<T>(name, persisted)`, `SetGlobalVar(name, value, persisted)`, `UnsetGlobalVar(name)` | Cuetra's global variables (the Variables window). Text and numbers are kept as they are; lists and objects as JSON, so `GetGlobalVar<List<string>>` works. Persisted false means not remembered after a restart. Names can use letters, numbers and `_ - . :` |
| `LogInfo`, `LogWarn`, `LogError`, `LogDebug`, `LogVerbose` | A line in Activity, as information, a warning or an error |
| `SendMessage(message, useBot, fallback)` | Sends to Twitch chat exactly as written (no %variables% filled in), as your bot when one is signed in, otherwise as you |
| `RunAction(name, runImmediately)`, `RunActionById(id, runImmediately)` | Runs a recipe by name or id: right here and waiting when runImmediately is true, on its own queue otherwise. False when there is no such recipe |
| `Wait(milliseconds)` | Pauses the code |
| `PlaySound(file, volume, finishBeforeContinuing)` | The Play Sound step. Volume is 0 to 1. Returns 0 for now |
| `WebsocketBroadcastJson(data)`, `WebsocketBroadcastString(data)` | Sends `data` to every app connected to Dev tools > WebSocket server: as a General.Custom event (JSON parsed into `data`) to apps subscribed to it, exactly as written to the rest (docs/websocket.md). The Json one fails when `data` is not valid JSON. With the server off, nothing is sent and Activity says so |
| `EnableAction(name)`, `DisableAction(name)`, `EnableActionById(id)`, `DisableActionById(id)` | The Turn recipe on or off step: Streamer.bot's actions are Cuetra's recipes |
| `EnableReward(id)`, `DisableReward(id)`, `UpdateRewardTitle(id, title)`, `UpdateRewardCost(id, cost, additive)`, `UpdateRewardBackgroundColor(id, color)` | The Change reward step. The id is Twitch's reward id (as Streamer.bot scripts have it), Cuetra's own id, or the reward's name on the Rewards page. Twitch follows when the reward is on Twitch. The two that return bool give false (and an Activity line) when the change is refused |
| `TwitchGetUserInfoByLogin(login)`, `TwitchGetUserInfoById(id)`, `TwitchGetExtendedUserInfoByLogin(login)`, `TwitchGetExtendedUserInfoById(id)`, `TwitchGetBroadcaster()` | The Get viewer info and Get broadcaster info steps. Filled in: UserName, UserLogin, UserId, IsSubscribed, SubscriptionTier, IsModerator, IsVip, and for the extended ones Description, ProfileImageUrl, UserType, IsPartner, IsAffiliate, IsFollowing, CreatedAt, AccountAge (seconds), Game, GameId, ChannelTitle and Tags. LastActive and PreviousActive are not filled in yet. Null when there is no such account. When your Twitch sign-in lacks a permission (like moderators), those read false and Activity says which |
| `ObsSendRaw(requestType, data)`, `ObsSetGdiText(scene, source, text)`, `ObsSetColorSourceColor(scene, source, hexColor)` or `(scene, source, a, r, g, b)` | The Send raw request, Set text and Set color source color steps. ObsSendRaw returns OBS's answer as JSON |
| `ObsSetSourceVisibility(scene, source, visible)`, `ObsSetFilterState(scene, [source,] filter, state)` | The OBS steps on your default OBS connection. State 0 shows the filter, 1 hides it, 2 toggles it. Connection numbers other than 0 are refused, because Cuetra names its connections |

| `EnableCommand(id)`, `DisableCommand(id)` | The Turn command on or off step. The id is the command's Streamer.bot id (kept when you import) or the command as typed, like `!hello` |
| `CommandGetCounter(id)`, `CommandResetCounter(id)`, `CommandResetAllUserCounters(id)` | How many times the command was used (its %counter%), start it over, or start every viewer's %userCounter% over |
| `EnableTimer(name)`, `DisableTimer(name)`, `EnableTimerById(id)`, `DisableTimerById(id)` | The Start and Pause timer steps, by the name on the Timers page or its id. Disable pauses, so Enable carries on from there. A schedule is switched on or off |
| `GetActions()` | Every recipe as `ActionData` (Id, Name, Enabled, Group, Queue). Id is a Guid made from the recipe's id, and RunActionById and EnableActionById take it back. QueueId is always empty: Cuetra names its queues |
| `TwitchGetRewards()` | Your channel point rewards on Twitch as `TwitchReward`. IsOurs is true for the ones Cuetra made, which it can change |
| `UsersInGroup(name)` | The people in one of your groups from the Viewer Groups page, as `GroupUser`. Broadcaster, Moderators and VIPs list who Twitch says has the role. Subscribers and Everyone are worked out as viewers chat, so they have no list: Activity says so |
| `SetTwitchUserVarById(userId, name, value, persisted)` | Sets a viewer variable for that Twitch viewer. Viewer variables are always remembered after a restart |
| `TwitchAddVip(login)`, `TwitchRemoveVip(login)`, `SetChannelTitle(title)` | The Add or remove VIP and Set stream title steps. False when Twitch said no, with the reason in Activity |
| `TwitchPollCreate(title, choices, duration, pointsPerVote)`, `TwitchPollTerminate(id)`, `TwitchPollArchive(id)` | The Start poll and End poll steps. Terminate keeps the results on screen, Archive removes the poll |
| `TwitchPredictionCreate(title, options, duration)` or `(title, first, second, duration)`, `TwitchPredictionLock(id)`, `TwitchPredictionCancel(id)`, `TwitchPredictionResolve(id, winningId)` | The prediction steps. Create returns the prediction's id. The winner can be Twitch's outcome id, its name or its number |
| `DiscordPostTextToWebhook(url, content, username, avatarUrl, tts)` | Posts to that Discord webhook address and returns the message id. Pings like @everyone stay plain text. The address never shows in Activity. To keep the address out of your script, save it on Connections > Discord and use the Post to Discord step |
| `TtsSpeak(voiceAlias, message, badWordFilter)` | Reads the message aloud in the speech queue on the Voice page, in that voice from Voice > Voices (empty uses the default). Returns 0 when queued and 1 when not, with the reason in Activity. Rules for Voice in Moderation apply either way. Pass true to speak only while one of them is a word rule that is on: without one, or when a rule skips the message, it returns 1 |
| `GetViewerStats(userName, period, usesName)` | What the Leaderboard knows about a viewer, the same numbers the Get viewer stats step sets. Empty userName is the viewer who started the recipe. period is All time, This stream, Today, This week, This month or This year. usesName is an optional command, reward or recipe counted in Count. Returns `ViewerStatsInfo` (Found, User, Messages, Words, Commands, Rewards, Recipes, Bits, Cheers, Subs, SubMonths, GiftedSubs, Raids, RaidViewers, ChannelPoints, PointsEarned, PointsSpent, DaysActive, FirstSeen, FirstSeenAgo, LastSeen, LastSeenAgo, Followed, TopCommand, TopReward, TopRecipe, Count). Streamer.bot has no CPH for this; the name is Cuetra's |
| `GetTopViewers(stat, count, period, presentOnly, usesName)` | Top viewers by a Leaderboard stat, the same ranking the Top viewers by a stat step sets. stat is Messages, Bits, Watch time and the other Rank by names (or their keys, like bits). count is 1 to 25 (5 if left out). presentOnly keeps who is in chat now. usesName is required when ranking by uses of one command. Returns `List<ViewerRankInfo>` (Rank, User, Value, Amount). Streamer.bot has no CPH for this; the name is Cuetra's |
| `SetTwitchUserVar(userLogin, varName, value, persisted)` | Sets a viewer variable by login. Cuetra must have seen the viewer before; otherwise it stops and says to use SetTwitchUserVarById |
| `GetTwitchUserVar<T>(userLogin, varName, persisted)`, `GetTwitchUserVarById<T>(userId, varName, persisted)` | A viewer variable as T, or T's default when it is not set or the viewer is unknown |
| `UnsetTwitchUserVar(userLogin, varName, persisted)`, `UnsetTwitchUserVarById(userId, varName, persisted)` | Removes a viewer variable |
| `SendAction(action, useBot, fallback)` | The same as SendMessage |
| `TwitchReplyToMessage(message, replyId, useBot, fallback)` | Replies to a chat message by its id, like %msgId% |
| `TwitchAnnounce(message, bot, color, fallback)` | Posts an announcement through the Send announcement step |
| `TwitchTimeoutUser(username, duration, reason, useBot)`, `TwitchBanUser(username, reason, useBot)`, `TwitchUnbanUser(username, useBot)` | Moderation through the Timeout, Ban and Unban steps. False when Twitch said no, with the reason in Activity |
| `Between(min, max)` | A random whole number from min to max, both included |
| `ObsSetScene(scene)`, `ObsGetCurrentScene()`, `ObsIsStreaming()`, `ObsIsRecording()`, `ObsStartRecording()`, `ObsStopRecording()`, `ObsStartStreaming()`, `ObsStopStreaming()`, `ObsShowSource(scene, source)`, `ObsHideSource(scene, source)` | Your default OBS connection, through the OBS steps |

Python and JavaScript read the same stats with `cuetra.step("viewer.stats", user="ava")` and `cuetra.step("viewer.top", stat="Bits", count="2")`, which fill `%statsMessages%`, `%top1User%` and the rest.

Any other CPH method stops the script from compiling with a clear message, like `C# error on line 6: CPH.ObsSetScene is not in Cuetra yet`. The References tab lists the methods above.

Differences to know about:
- CPH methods that work through a step (all but SendMessage, globals, logs and the WebSocket ones) fill in %variables% in the text you pass, the way steps do.
- Each run is its own process, so `Init()` runs before every run, not once, and `static` fields start fresh each time. Keep anything that must last in a global variable.
- Streamer.bot runs on .NET Framework and Cuetra on .NET 8. Most code is the same; WPF windows (`System.Windows`) and a few old .NET Framework parts are not available.
- A test run (Test, or Simulate) changes no global variables and sends nothing. The script still sees what it set, so it behaves as it would live.
- Save result as (on Run C#) works like Streamer.bot's Save Result to Variable: the true or false Execute gives back goes in that variable, and false no longer stops the recipe.

### Run C# method

Like Streamer.bot's Execute C# Method: give a Run C# step a Name, then a Run C# method step anywhere (this recipe or another) runs one of that script's methods by name, like `SpinWheel`, with its own recipe's variables. The method takes nothing and gives back `bool` (false stops the recipe, unless Save result as is set) or nothing (counts as true). `Init()` and `Dispose()` run around it as they do for `Execute()`. A name that is not there, or a method that is missing or takes parameters, fails with a message saying so.

## For contributors: the contract

Cuetra and the Python runner talk in JSON lines over standard input and output (`src/Cuetra.Core/Recipes/Scripting/cuetra_runner.py` and `PythonStep.cs`). Version 1:

1. Cuetra starts the runner (`python -I -X utf8 -u -c <runner>`, or `Cuetra.CSharpWorker run`) and writes one line: `{"v": 1, "code", "vars", "simulated", "recipe"}`, plus `cache` (where compiled code is kept) for C#.
2. The runner writes messages, one per line: `start` (once, when the code has compiled and begins: Stop after counts from here; until then the runner has 60 seconds to start and compile), `print` (`stream`, `text`), `log` (`text`), `step` (`id`, `kind`, `args`, `vars` changed so far), `call` (`id`, `fn`, `args`, `vars` changed so far), then exactly one `done` (`vars` changed, `stop`) or `error` (`line`, `message`).
3. Each `step` gets one reply line: `{"id", "ok", "error", "stop", "vars" changed by the step}`. Each `call` gets `{"id", "ok", "error", "value", "vars"}`. Calls are things with an answer or that must not fill in %variables%: `global.get`, `global.set`, `global.unset`, `log` (with a `level`), `chat.send`, `recipe.run`, `recipe.list`, `rewards.list`, `viewer.set`, `group.members`, `command.counter` and `discord.webhook` (`ScriptCalls.cs`). The C# runner uses them for CPH; the Python runner does not need them.

Steps called from code run inside the same recipe run, through the step engine, so simulation, cooldowns and Activity work exactly as for a step in the recipe. A new language implements the same messages. Changing a message means a new contract version, and the runner says which version it speaks in `cuetra.version`.
