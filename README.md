# Latchkey

A character creation automator for World of Warcraft.

When a realm's factions get too lopsided, WoW stops letting you create new characters on the bigger side. You click through character creation, hit the button, and get a message that the faction is unavailable because of the population imbalance. The lock does lift now and then, but usually only for a short window, and the only way to find out is to go through the whole creation screen again and see what the game says.

Latchkey does that checking for you. You show it once how you create a character, and it repeats those steps on a timer. As long as the game answers with the lock message, it closes the message, goes back to the character list and waits for the next try. The moment a character actually gets created, it stops and sounds an alarm.

No more sitting at the character screen clicking the same six buttons every few minutes.

## How it works

It's deliberately dumb about the game. It takes screenshots of the WoW window, compares them with what it saw during setup, and drives the real mouse and keyboard. That's all.

- It does not read the game's memory and never opens the game's process.
- It does not touch the game's files, and it isn't an addon.
- It has no network code. Nothing leaves your PC.

Because it only knows what you show it, it isn't tied to a particular client version, resolution or UI layout. If the creation screen changes, run setup again.

## Before you use it

**Automating input is against Blizzard's Terms of Use, and they can action accounts for it.** Latchkey doesn't try to hide what it's doing. Whether that risk is worth it is your call, on your account. I'm not responsible for what happens to it.

Also know what a successful run leaves you with: a character on the locked faction with a randomly generated name (or a name you set). That's the point, but don't be surprised by it.

## Status

Early. Read this bit.

- The matching and retry logic was written and tested against a mock of the character screens, covering the lock message, other error messages, a successful creation, the game doing nothing, the window losing focus mid-attempt, and so on.
- The Windows app around it compiles cleanly but **has not been run against the live game yet**.
- Every threshold and timing in `Core/Px.cs` is a starting value. Expect to tune them. The log records the numbers behind every decision for exactly that reason.

If you try it, use the check view first (below), watch the first few attempts yourself, and open an issue with your `log.txt` if it misreads something.

## Requirements

- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- WoW in **windowed** or **borderless** mode, at least 640×720. Exclusive fullscreen can't be captured (you get a black picture, and Latchkey will say so).

## Build

```
dotnet build App\Latchkey.csproj -c Release
App\bin\Release\net10.0-windows\Latchkey.exe
```

If you run WoW as administrator, run Latchkey as administrator too. Otherwise Windows silently drops the clicks it sends.

## Usage

### 1. Pick the game window

Start WoW and log in as far as the character list. In Latchkey, hit **Refresh the list**, select the WoW window and press **This is the game**. It remembers the choice.

### 2. Setup

Do this while the faction is locked. Latchkey needs to see the lock message once so it can recognise it later.

Press **Start setup**. The main window gets out of the way and a bar appears over the game telling you what to click:

1. the two corners of your character list,
2. the button that opens character creation,
3. the race you want, on the locked faction,
4. the name box,
5. the button that creates the character,
6. OK on the "faction unavailable" message,
7. your way back to the character list.

Click with the real mouse and don't rush; let the cursor rest for a moment before each click. If you need an extra click along the way (a Next button, a tab), press **Other click first** on the bar before you make it. There's a button for a surname box if your client has one, plus **Undo last step** and **Start over**.

If the bar is sitting on top of something you need to click, **Move this bar to the other edge**. Don't resize the game window during setup.

### 3. Check view

Before the first real run, press **Check view**. It clicks nothing. A small bar over the game shows live what Latchkey thinks it's looking at (character list, creation page, the lock message, unknown) and whether your race shows as selected.

Walk through the screens by hand and make sure each one is recognised. If something isn't, redo setup. This is the one step I wouldn't skip.

### 4. Run

Go to the character list and press **Start**. A small bar over the game shows what it's doing and has a Stop button. While it's running, Windows is asked not to sleep or turn the display off.

Each attempt takes over the mouse and keyboard for a few seconds, and WoW has to be the window in front. Between attempts the PC is yours.

When a character is created, Latchkey stops, brings its window forward and sounds an alarm until you dismiss it. If it can't tell what happened after pressing create, it stops and asks you to check, and it won't press anything else.

**Ctrl+Alt+F9** stops everything from anywhere, including while WoW has focus.

## Settings

| Setting | What it does |
| --- | --- |
| Speed | Wait between attempts: slow (60–120 s), normal (20–40 s), fast (6–12 s). Hammering the server is unlikely to help and is easier to notice, so I'd leave it on normal. |
| Wait until idle | Only start an attempt once you've left the mouse and keyboard alone for a few seconds. |
| Fixed name / surname | Leave empty for a new random name on every attempt, or set your own (2–12 letters). |
| Typing | Names are typed with real key presses. If WoW ignores them, switch to "as text characters". |

## Safety checks

Creating a character on the wrong faction would be worse than not creating one, so it's cautious:

- After clicking your race it confirms from the picture that the race is selected. If not, it backs out without pressing create.
- If a button it expects doesn't appear, it backs out.
- It never clicks on a screen it doesn't recognise. It waits and looks again.
- It gives up, and tells you why, after repeated unexpected messages, repeated silence from the game, or repeated abandoned attempts.
- If another window steals focus mid-attempt it pauses, and when it gets the game back it first checks whether the last attempt went through, so you don't end up with two characters.

## Files

Everything it writes lives in `%APPDATA%\Latchkey`:

| File | What it is |
| --- | --- |
| `setup.json` | What you showed it during setup (small crops of the things you clicked) and your settings. |
| `game.json` | Which window is the game, and the typing mode. |
| `log.txt` | One detailed line for everything a run saw and did, with the match scores. This is what to look at when something goes wrong. Rolls over at 5 MB. |
| `pictures\` | Screenshots of the game window it chose to keep, such as an unexpected message or an unknown screen. Capped at 200. |

The screenshots can show character names. Nothing is uploaded; delete the folder whenever you like.

## Source layout

- `Core/` does the looking and deciding: picture matching, setup, the retry loop. No windows, no input.
- `App/` is the Windows side: the game window, the floating bars, the main window.

## Licence

MIT, see [LICENSE](LICENSE).

Not affiliated with or endorsed by Blizzard Entertainment. World of Warcraft is a trademark of Blizzard Entertainment, Inc.
