# How popups look and take keys

The owner picked the New recipe window as the model for every popup in Cuetra (1 January 2027): adding a trigger, adding a step, the trigger and step editors, settings windows and pickers. `NewRecipeDialog` (Cuetra.Presentation) and its template in `Views/Pages.xaml` are the working example. Follow this page when you make a new popup or rework an old one, and say in `docs/STATUS.md` which popups still use the older layout.

## The layout

1. **One box on top that keeps the cursor.** The thing you type first (a name, or what you are looking for) is large and has the cursor when the window opens. A quiet line under it says which keys do what.
2. **Choices on the left, one line each.** Every choice is a row with its icon, its name and a short line on what it does. All of them show at once, so people learn what exists instead of finding it in a dropdown. The picked row is highlighted.
3. **The picked choice explained on the right.** Its name and short line again, the full explanation, how one use goes as a few words in a row, and what streamers make with it.
4. **A quiet footer line** says where the thing will go and what can be changed later, so nobody worries about picking wrong.
5. **One main button that names the action**, like Make counter, not OK or Save. Cancel beside it.

## The keys

- The cursor stays in the top box. Up and Down move the picked choice there, stopping at the first and last, so you can keep typing.
- Enter does the main button. Esc cancels.
- The choice rows are not Tab stops: Tab goes from the box straight to the buttons. A click on a row picks it.

## Writing

Say what it does for a streamer, in short plain words, with capital letters on choice names. No em dashes or en dashes. Examples come from real shows: raid thanks, a death counter, !lurk.

## Checking

Give each new popup a test of its keys and its main button in `tests/Cuetra.Core.Tests`, like `NewRecipeDialogTests`, and look at it in both themes on Windows. `--ui-audit-new-recipe` shows how to press keys in a window and save its picture.
