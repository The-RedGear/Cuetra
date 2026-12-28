# AI apps and AI services

Cuetra works with AI in two directions, each with one page under Connections:

- **AI services**: the AI that answers your AI steps (AI reply, Ask AI, Summarize chat, If AI flags a message). Claude, ChatGPT or OpenRouter. Every AI key lives here and only here.
- **AI apps**: an AI app on your PC (Claude Code, Claude Desktop, Cursor, VS Code or any app that speaks MCP, the Model Context Protocol) works in Cuetra: reads your recipes, builds new ones, writes and checks C# and Python code, and simulates. Whatever it makes is an ordinary recipe you can open and change.

## Connect an AI app

Open Connections > AI apps. Every app Cuetra knows is listed, with whether it is on this PC.

1. Press **Connect** beside your app. That is the only step on Cuetra's side: Connect turns AI apps on (at `http://127.0.0.1:7474/mcp`) and sets the app up with the address and key, nothing to copy.
   - Claude Code: Cuetra runs `claude mcp add --scope user` for you (an older Cuetra entry is removed first). Start a new Claude Code session.
   - Claude Desktop: Cuetra adds itself to `claude_desktop_config.json` (the Microsoft Store version's file too), through `npx mcp-remote`, because Claude Desktop only starts programs on your PC. The key goes in through a variable, never on the command line. Needs Node.js; Connect says so when it is missing. Quit Claude Desktop from the tray and open it again.
   - Cursor: `.cursor\mcp.json` in your user folder. VS Code: `%APPDATA%\Code\User\mcp.json`. Everything else in the file stays. A file with comments or broken JSON is left alone, with a message saying so. Restart the app if it was open.
2. The row says **Set up** until the app reaches Cuetra, then **Connected at** the time it did, and Activity says "Cursor is connected to Cuetra."
3. Ask your AI app something like "List my Cuetra recipes" or "Make a !wheel command in Cuetra that picks a random prize in C#".

**Other app:** press **Copy setup** (the JSON most MCP apps read) or **Copy command** (a terminal line for Claude Code) and paste it into the app. Apps Cuetra has no row for show under Other app once they connect.

Claude Code asks before every Cuetra tool until you trust Cuetra once: type `/permissions` in Claude Code, pick Allow, and add `mcp__cuetra` (the ? beside What AI apps may do says the same). ChatGPT's own app only connects to MCP servers on the internet, not on your PC; Cuetra does not open itself to the internet.

Under **More**: the Allow AI apps switch (off closes the door at once), the port (change it if 7474 is taken), and **Disconnect every app**, which makes a new key so every app set up before needs Connect again.

## What keeps it safe

- Off until you turn it on. Turning it off closes the door at once.
- Only apps on this PC can reach it (127.0.0.1). Web pages in a browser are turned away, even on this PC.
- Apps need your key. It is kept in UserData/Secrets, never in the settings file or the logs, and only leaves when you press Connect or a Copy button. **Disconnect every app** locks out every app set up with the old key.
- Each kind of action has its own switch. Read, Simulate and check code, and Create and edit recipes start on. Test code (it runs code on this PC), Run recipes for real, Send chat messages and Change variables start off.
- New recipes an AI makes start turned off. Turning one on is its own step that you can see.
- Every call shows in Activity under the AI tab, with the app's name: "Claude created the recipe "Wheel spin" with 1 code step(s). It starts turned off." Refused calls show too, with the switch that refused them.
- An AI can not delete recipes.

## Tools

| Tool | Switch | What it does |
|---|---|---|
| list_recipes, get_recipe | Read | Recipes as JSON, exactly as Cuetra saves them |
| find_steps, find_triggers | Read | The step kinds and triggers there are, with their args |
| read_activity, list_variables | Read | Recent Activity lines, global variables |
| simulate_recipe | Simulate | Runs a recipe as a simulation and reports what it did |
| check_code | Simulate | Finds mistakes in C# or Python without running it, with the line |
| save_recipe, set_recipe_enabled | Create and edit | Creates or replaces a recipe; turns one on or off. A step kind Cuetra does not know is refused, and the AI app gets the list of kinds it can use |
| test_code | Test code | Runs C# or Python once, like the editor's Test button |
| run_recipe | Run for real | Runs a recipe the way a trigger would |
| send_chat | Send chat | Sends a message to your chat |
| set_variable | Change variables | Sets a global variable |

The server speaks MCP over Streamable HTTP with JSON replies (protocol versions 2024-11-05 to 2025-11-25). Code: `src/Cuetra.Mcp` (the server and one-click setup) and `src/Cuetra.Core/Ai` (the tools, switches and the one AI key store). Tests: `AiAssistantsTests`, `AiAppsTests`, `AiServiceTests`, `OpenRouterTests`.

## AI services

Connections > AI services is the one place to add the AI that answers AI steps. It only answers when a recipe reaches an AI step, like on a `!ask` command, so plain chat costs nothing.

Press **Add AI service**. One panel, three ways in:

- **Sign in with OpenRouter (easiest):** your browser opens OpenRouter's page; sign in or make a free account and press Authorize. No key to copy: OpenRouter sends a key straight back to Cuetra on this PC (PKCE, so nothing else can catch it), and a Claude Sonnet model is picked. Answers are paid from your OpenRouter credits, so add some at openrouter.ai first. You can remove the key at openrouter.ai under Keys, where it is named Cuetra.
- **Paste a key:** paste a Claude key (console.anthropic.com), a ChatGPT key (platform.openai.com; billed to that API account, not a ChatGPT Plus plan) or an OpenRouter key. Cuetra knows whose key it is by its shape (sk-ant-api, sk-or-, other sk-), checks it with that service for free, and adds it the moment it lands. A key the service turns down is not saved.
- **Get a Claude key / Get a ChatGPT key:** opens the key page and watches the clipboard for 10 minutes. Make a key there and press its Copy button: Cuetra picks it up, checks it and adds it. Only a new copy counts, the clipboard is only looked at while watching, and its text is never logged. Stop watching ends it.

Each added service is one row: its name, **Default** on the one AI steps ask, and its model (ChatGPT and OpenRouter load the models your account offers, newest first; the refresh button loads them again). The first service you add becomes the default. **Use for AI steps** makes another one the default. Right-click a row to change its key, sign in again or remove it; removing the default hands AI steps to the next one added.

Every AI step also has an AI service setting (Default, Claude, ChatGPT or OpenRouter, or a `%variable%`), so one recipe can use ChatGPT while another stays on Claude. All keys are saved in SecretStore under `ai-service-<name>`, encrypted on this PC, never in a file under Connections. Keys saved by older Cuetra versions (claude-api-key, openai-api-key, openrouter-api-key) move there on the first start, with nothing to redo; Activity says which moved. An older copy that differs from the one in use is kept, never deleted, and Activity names it.

- **Personalities:** saved personalities, one of them the default. New personality or Edit opens a big window to name it and write who the AI is and how it talks. Click a variable on the right to put it where the cursor is: `%user%`, `%game%`, your global variables and the rest are filled in each time it answers. Try it asks Claude once, with Tester as `%user%`. Right-click one to duplicate or delete it.
- **Longest reply:** 50 to 500 characters.

AI reply, Ask AI and Summarize chat pick a personality by name (or a `%variable%` with one). A step can add a line for itself and set its own Longest reply (a `%variable%` works). Replies are told the limit and are also cut to it at the last full sentence, so nothing goes past Twitch's 500 characters. Activity shows what was asked, what came back, and the tokens used. A simulated run never calls Claude.

## Triggers for what AI apps do

Add trigger > AI has three triggers, so a recipe can react when an AI app works in Cuetra:

| Trigger | Fires when | Variables |
|---|---|---|
| AI app did something | an AI app used any tool and it worked | `%aiApp%`, `%aiTool%`, `%aiAction%` |
| AI app was turned away | it asked for something switched off on Connections > AI apps | `%aiApp%`, `%aiTool%`, `%aiAction%`, `%aiSwitch%` |
| AI app saved a recipe | it created or changed a recipe | `%aiApp%`, `%aiRecipeId%`, `%aiRecipeName%`, `%isNew%` |
