# Trigger and step editors: audit

31 December 2026. Every trigger editor (516) and step editor (416) opened by `Cuetra.exe --ui-audit-editors folder`, which checks each for overlaps, cut-off text and scroll boxes inside scroll boxes, and saves one picture per layout. Triggers come in 43 layouts, steps in about 300. The automatic checks found little (rounding and a few overlaps); the problems below come from reading the pictures and the owner's screenshots.

The rule for the redesign, from the owner: **an editor is only for setting how this trigger or step works.** Everything else (what it gives your steps, where it comes from, how to connect it) is kept but tucked away.

## 1. Triggers: one layout for 201 of them, and it is mostly noise

Ad Run, Follow, Stream Online and 198 more open the same window, top to bottom:

1. A yellow note on how the event arrives ("Arrives through Twitch EventSub while you are signed in...").
2. **Variables it gives your steps**: raw `%tokens%` in a box, broken across lines (`%` on one line, `adEndsAt%` on the next).
3. **Event**: a dropdown to turn this trigger into a different one. The trigger was already picked in Add trigger.
4. **Platform**: `twitch`, `cuetra`, `mod.spotify` in code form, for a trigger that only one platform sends.
5. **Who can use it** and **Ignore bots**, on events no viewer sets off (Ad Run, Stream Online, Song changed, Global Variable Updated).

So for most triggers the window has nothing to set at all. Fix:

- Drop Event. Drop Platform when the trigger has one source; where there are several (Any event, Chat message), show them by name with their logos.
- Show Who can use it and Ignore bots only on triggers a viewer sets off.
- The connection note becomes one quiet line with a link (Connections > Twitch), shown only when that connection is off.
- Variables move to a folded **What it gives your steps** section: chips with a plain name ("Ad length in seconds") that copy on click, never broken across lines.
- A trigger with nothing to set is added straight away, no window (Add already does this for some); Edit opens a short window with the name, its icon, Enabled and the folded sections.

## 2. Command trigger: broken layout and the wrong model

From the Command picture (the owner's "egads"):

- Switches crash into the next label: "Moderators ⬤VIPs", "Persist %counter% ⬤Persist %userCounter%".
- "Deny instead of Allow (empty lists apply to everyone except" is cut off and its switch is missing.
- Ignore bots is clipped inside a box that scrolls inside a window that scrolls.
- The Command box is red before anything is typed.
- The alias help sits under Mode, away from Also answers to.
- An unlabeled empty dropdown next to Viewer groups.
- Reset buttons look turned off.

The bigger problem: **a command cannot be picked, only typed.** Each Command trigger is its own command, so `!hug` on two recipes is two commands with separate cooldowns, aliases and permissions. Fix: the Command box picks from your commands (Commands page) with **New command...** first. Aliases, cooldown, who can use it and counters belong to the command and show read-only here with an Edit command button.

Sections for the Command window: **Command** (pick or new, aliases), **Who can use it** (roles, groups, users, allow or deny as one segmented choice), **Counters** (folded), **Only when** (message contains, platform; folded).

## 3. Names that read like code

- Platform values: `twitch`, `cuetra`, `mod.spotify`. Show "Twitch", "Cuetra", "Spotify" with logos.
- Lowercase internal choices in steps: Write file's How is "add a line", Get viewer info's Look up by is "name". Choices start with a capital and say what happens: "Add it as a new line".
- "Persist %counter%". Say "Keep the count after Cuetra restarts".
- Labels with the whole manual in them: "Which audio input, by its name in OBS's audio mixer (empty for any)". The label is "Audio input"; "Any input" is the first choice in the list; the rest goes in the ? help.

## 4. Pick, do not type

Boxes that take a name should offer the names. Found:

| Editor | Box | Offer |
|---|---|---|
| Command trigger | Command | your commands, New command... |
| Global variable triggers | Which variable | your variables (added 31 December) |
| Audio level | Audio input | OBS inputs (there is a list, but empty until OBS connects; say so in the list) |
| Give points and other viewer steps | Viewer | "The viewer who set it off" first, then recent viewers, then type a name |
| Send message | Channel | your connected channels by name, "This show" first |
| Write file, Read file | File | a Browse button and the folder of text files Cuetra already writes |
| OBS steps | Source, Filter, Connection | already lists; the empty state says "Connect OBS Studio to pick", fine |

Every box still takes a %variable%.

## 5. Steps: closer, but busy

Steps already use the newer pieces (? help, {x} per setting, pill switches). Problems:

- Every switch is a big pill with its own {x}: Send message shows five pills in a ragged wrap. Use plain switch rows in a list, with {x} only on hover or in the row's menu.
- The {x} button sits in a different place per setting kind (right of a label, inside a pill, far right of a dropdown).
- Required settings show a star and a red box on open. Show the problem after Save is pressed.
- Blank boxes do not say what blank means. Viewer empty means the viewer who set it off: write that in the box.
- **What the step gives your next steps** (Get viewer info sets a dozen variables) is not shown at all. Same folded chips as triggers.
- Advanced settings (Keep going if sending fails, Connection) sit next to the main one. Put them in a folded **More options**.

## 6. Icons, colors and logos

- The window header shows the trigger or step name only. Show its icon tile in its area color, or the service or mod logo (Twitch, OBS, Spotify).
- Mod logos now show in the Add menus (31 December); the editor header should use the same.
- Platform and connection choices show logos, not words alone.

## 7. The Add menus

- Common things are 3 to 4 levels deep. Top level gets: **Favorites**, **Recent**, then the most-used steps by name (Send message, Wait, If, Set variable, Run another recipe, Group), then the areas.
- **Favorites**: a star on every line, and Ctrl+click a line to add it to Favorites without closing the menu.
- Groups, Wait and If are building blocks: they belong at the top, not inside Core.
- Simulate-only triggers are hidden now (31 December).

## 8. Ten steps ahead: what streamers will reach for next

For the mockup and later slices. Each is a setting where it belongs, not a new page.

- **Every trigger**: "Only during stream" or "only when this scene is on", a per-trigger cooldown (Command has one, events do not), and Test this trigger with sample values.
- **Viewer triggers**: first time only, minimum amount (bits, tip, months), and pick a viewer group to include or skip.
- **Command**: pick existing, share settings, see which recipes use it (Commands page already lists them).
- **Variable triggers**: pick the variable, "only when it goes above or below", "only when it becomes" a value.
- **Mod triggers**: the mod's own filters (Spotify: "only songs from this playlist"), declared in mod.json like step settings.
- **Steps that name a viewer**: pick from recent chatters; "everyone in a group" where it makes sense (Give points to a group).
- **Steps that make text**: a preview with sample values, so %vars% can be checked without running.
- **Steps that write files**: Browse, and "open the folder".

## Next

1. A mockup of one trigger window (Command) and one step window (Send message) in the new layout, with the folded sections, chips and the header icon. To approve before building.
2. Then the build, in this order: shared editor frame and folded sections; trigger window rules (no Event, platform and roles only when they apply); Command picks commands; step switches and {x}; Add menu Favorites and top level.
