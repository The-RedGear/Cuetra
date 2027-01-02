# Working on Cuetra (humans and AI agents)

These rules exist because the first version of this repo was generated breadth-first: every feature in the plan got a file, almost none of them worked, and every todo was marked completed. Do not repeat that.

## 1. One real slice at a time

Build thin end-to-end slices that actually run: event in, recipe, effect out, visible in Activity. A slice is done when a streamer could use it on a live show. Finish and test one slice before starting the next. Do not create placeholder projects, folders, docs or classes for future features.

## 2. Nothing is "done" unless it works

- Never mark a task, todo or plan item complete when the code is a stub, a log line, or a `Task.CompletedTask`.
- If you must leave something unfinished, it fails loudly (`throw` or an Activity error with a clear message), it is listed under "Not built yet" in `docs/STATUS.md`, and nothing in the UI suggests it works.
- `docs/STATUS.md` is the only status document. Update it in the same change as the code.
- `CHANGELOG.md` is the record of updates. Every change a streamer would notice adds a line under the next version's section (the one that says "Not released yet.") in the same change. `tools\release.ps1` uses that section as the release notes.
- `docs/PARITY.md` is the checklist against everything Streamer.bot documents. When a change adds or finishes a Streamer.bot feature, update its line and the totals in the same change.

## 3. Tests ship with the feature

- Every behavior change gets a test in `tests/Cuetra.Core.Tests`. Bugs get a test that fails before the fix.
- Platform adapters are tested against a local fake of the platform (see `TwitchConnectionTests`), not only with parsing tests.
- `tools\build.ps1` must pass before you call anything finished.

## 4. Architecture boundaries

- `Cuetra.Core` has no UI and no platform code. Platforms plug in through `IChatConnection` and by publishing `ShowEvent`s.
- `Cuetra.Presentation` has no WPF types. `Cuetra.Desktop` holds XAML and thin glue only. Business rules never live in views.
- All show data lives under UserData, written with `AtomicFile` (or appended to a ledger). Never `File.WriteAllText` over a user file.
- Secrets go through `SecretStore`, never into `Connections/` or logs.
- Nothing fails silently. A bad recipe file, an unknown step, a missing variable, a rejected send: each produces a readable Activity entry that names the file or recipe.

## 5. No generated code dumps

Do not write scripts that generate source files. Write the source. Do not add NuGet packages without a reason written in the PR.

## 6. Product writing

Zero em dashes and zero en dashes in anything a user or contributor reads: UI text, docs, comments, commit messages, Activity messages. Use commas, colons, periods or a plain hyphen. Write for a streamer, not for an engineer: say what happened and what to do next.

## 7. Where things are

New to the project, or taking over from another AI? Read `docs/HANDOFF.md` first. See the layout table in `README.md`, the design in `docs/ARCHITECTURE.md`, the recipe format in `docs/recipes.md`, how Cuetra moves in `docs/design/motion.md` (read it before touching any animation), and how popups look and take keys in `docs/design/popups.md` (read it before making or changing a dialog).
