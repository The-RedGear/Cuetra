# AI assistants

Connections > AI assistants lets an AI app on your PC (Claude Code, Claude Desktop, Cursor, VS Code and other apps that speak MCP, the Model Context Protocol) work with Cuetra: read your recipes, build new ones, write and check C# and Python code, and simulate. It uses the same code the Recipes page uses, so whatever the AI makes is an ordinary recipe you can open and change.

## Turning it on

1. Open Connections > AI assistants and turn on **Allow AI assistants**. Cuetra starts listening at `http://127.0.0.1:7474/mcp` (change the port on the page if 7474 is taken).
2. Under **Connect your AI app**, Cuetra lists Claude Code, Cursor and VS Code if they are on this PC. Press **Connect** beside one and it is set up, nothing to copy:
   - Claude Code: Cuetra runs `claude mcp add --scope user` for you (an older Cuetra entry is removed first). Start a new Claude Code session to use it.
   - Cursor: Cuetra adds itself to `.cursor\mcp.json` in your user folder. VS Code: to `%APPDATA%\Code\User\mcp.json`. Everything else in the file stays. A file with comments or broken JSON is left alone, with a message saying so. Restart the app if it was open.
   The row says Connected once the app has Cuetra with your current key; after **New key**, press **Connect again**.
   Or press **Copy setup for Claude Code** and paste the line into a terminal (it adds Cuetra for every folder), or **Copy JSON setup** and paste it into the MCP settings of Cursor, VS Code or another app.
   Claude Code asks before every Cuetra tool until you trust Cuetra once: type `/permissions` in Claude Code, pick Allow, and add `mcp__cuetra`. The switches on Cuetra's page still decide what it may do. In Claude Desktop, pick Always allow when it asks.
3. Ask your AI app something like "List my Cuetra recipes" or "Make a !wheel command in Cuetra that picks a random prize in C#".

Claude Desktop and ChatGPT's own app only connect to MCP servers on the internet, not on your PC. For Claude Desktop, run the JSON setup through `npx mcp-remote` (its readme shows how). Cuetra does not open itself to the internet.

## What keeps it safe

- Off until you turn it on. Turning it off closes the door at once.
- Only apps on this PC can reach it (127.0.0.1). Web pages in a browser are turned away, even on this PC.
- Apps need your key. It is kept in UserData/Secrets, never in the settings file or the logs, and only leaves when you press a Copy button or Connect. **New key** locks out every app set up with the old one.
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
| save_recipe, set_recipe_enabled | Create and edit | Creates or replaces a recipe; turns one on or off |
| test_code | Test code | Runs C# or Python once, like the editor's Test button |
| run_recipe | Run for real | Runs a recipe the way a trigger would |
| send_chat | Send chat | Sends a message to your chat |
| set_variable | Change variables | Sets a global variable |

The server speaks MCP over Streamable HTTP with JSON replies (protocol versions 2024-11-05 to 2025-11-25). Code: `src/Cuetra.Mcp` (the server) and `src/Cuetra.Core/Ai` (the tools and switches). Tests: `AiAssistantsTests`.

## AI replies

The same page has an AI replies section for the steps under Add > AI (AI reply, Ask AI, Summarize chat and If AI flags a message). Those steps are the other way round from the assistants above: Cuetra asks Claude or ChatGPT, and it only answers when a recipe reaches the step, like on a `!ask` command. Plain chat messages never reach either, so they cost nothing.

- **AI service:** Claude, ChatGPT or OpenRouter answers AI steps that do not pick one. Every AI step has an AI service setting (Default, Claude, ChatGPT or OpenRouter, or a `%variable%`), so one recipe can use ChatGPT while another stays on Claude.
- **OpenRouter (easiest):** press Sign in with OpenRouter. Your browser opens OpenRouter's page; sign in or make a free account and press Authorize. That's it: there is no key to copy. OpenRouter sends a key straight back to Cuetra on this PC (PKCE, so nothing else can catch it), and the Model list loads with a Claude Sonnet picked. Answers are paid from the credits on your OpenRouter account, so add some at openrouter.ai first. If nothing else is set up, OpenRouter becomes the AI service. Sign out deletes the key from this PC; you can also remove it at openrouter.ai under Keys, where it is named Cuetra.
- **Claude:** press Paste key and paste a key from console.anthropic.com (API keys). Model: Claude Opus 5.5 by default; Sonnet 5.5 and Haiku 5.5 cost less per reply.
- **ChatGPT:** press Paste key and paste a key from platform.openai.com (API keys). Answers are billed to that OpenAI API account; a ChatGPT Plus plan does not cover them. Once a key is saved, the Model list loads the chat models that key may use, newest first (the refresh button loads it again), and starts on the newest. Cuetra asks OpenAI's Chat Completions API.
- **Get a key (Claude and ChatGPT):** opens the key page (console.anthropic.com or platform.openai.com) and watches for 10 minutes. Make a key there and press its Copy button: Cuetra spots it on the clipboard by its shape (sk-ant-api for Claude, sk- for OpenAI), checks it by listing the models it can use (free), and saves it. A key the service turns down is not saved. A key copied for the other service goes under that service. Only a new copy counts, the clipboard is only looked at while watching, and its text is never logged. Stop ends the watch; Paste key still works too.
- All three keys are saved in SecretStore, encrypted on this PC, never in a file under Connections.
- **Personalities:** saved personalities, one of them the default. New personality or Edit opens a big window to name it and write who the AI is and how it talks. Click a variable on the right to put it where the cursor is: `%user%`, `%game%`, your global variables and the rest are filled in each time it answers. Try it asks Claude once, with Tester as `%user%`. Right-click one to duplicate or delete it.
- **Longest reply:** 50 to 500 characters.

AI reply, Ask AI and Summarize chat pick a personality by name (or a `%variable%` with one). A step can add a line for itself and set its own Longest reply (a `%variable%` works). Replies are told the limit and are also cut to it at the last full sentence, so nothing goes past Twitch's 500 characters. Activity shows what was asked, what came back, and the tokens used. A simulated run never calls Claude.

## Triggers for what AI apps do

Add trigger > AI has three triggers, so a recipe can react when an AI app works in Cuetra:

| Trigger | Fires when | Variables |
|---|---|---|
| AI app did something | an AI app used any tool and it worked | `%aiApp%`, `%aiTool%`, `%aiAction%` |
| AI app was turned away | it asked for something switched off on this page | `%aiApp%`, `%aiTool%`, `%aiAction%`, `%aiSwitch%` |
| AI app saved a recipe | it created or changed a recipe | `%aiApp%`, `%aiRecipeId%`, `%aiRecipeName%`, `%isNew%` |
