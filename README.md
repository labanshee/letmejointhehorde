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

Also know what a successful run leaves you with: a character on the locked faction with whatever name the game's own Randomize button picked. That's the point, but don't be surprised by it.

## Status

Early. Read this bit.

- The matching and retry logic was written and tested against a mock of the character screens, covering the lock message, other error messages, a successful creation, the game doing nothing, the window losing focus mid-attempt, and so on.
- The Windows app around it compiles cleanly but **has not been run against the live game yet**.
- Every threshold and timing in `Core/Px.cs` is a starting value. Expect to tune them. The log records the numbers behind every decision for exactly that reason.

If you try it, use the check view first (below), watch the first few attempts yourself, and open an issue with your `log.txt` if it misreads something.

## Download and run

You don't need to build anything. A ready-to-run copy is in this repository.

1. On the GitHub page press the green **Code** button, then **Download ZIP**.
2. Unpack the whole ZIP into a folder. Don't run it from inside the ZIP.
3. Double-click **RUNME.bat** (or `LatchkeyApp\Latchkey.exe`).

The first time, Windows may show a blue "Windows protected your PC" window, because the program isn't signed. Click **More info**, then **Run anyway**. If Windows says .NET is missing, let it take you to the download and install the **.NET Desktop Runtime 10** (x64), then start Latchkey again.

To update, download the ZIP again and replace the folder. If the setup steps changed between versions, Latchkey tells you the saved setup can't be used; run setup again.

## Requirements

- Windows 10 or 11, 64-bit
- The [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) to run it (the [.NET 10 SDK](https://dotnet.microsoft.com/download) only if you want to build it yourself)
- WoW in **windowed** or **borderless** mode, at least 640×720. Exclusive fullscreen can't be captured (you get a black picture, and Latchkey will say so).

If you run WoW as administrator, run Latchkey as administrator too. Otherwise Windows silently drops the clicks it sends.

## Build it yourself

```
dotnet build App\Latchkey.csproj -c Release
App\bin\Release\net10.0-windows\Latchkey.exe
```

The `LatchkeyApp` folder is made with `dotnet publish App\Latchkey.csproj -c Release -o LatchkeyApp -p:DebugType=None`.

## Usage

### 1. Pick the game window

Start WoW and log in as far as the character list. In Latchkey, hit **Refresh the list**, select the WoW window and press **This is the game**. It remembers the choice.

### 2. Setup

Do this while the faction is locked. Latchkey needs to see the lock message once so it can recognise it later.

Press **Start setup**. The main window gets out of the way and a bar appears over the game telling you what to click, ten steps in all:

1. the top-left corner of your character list,
2. its bottom-right corner,
3. the button that opens character creation,
4. the race you want, on the locked faction,
5. the class you want,
6. **Customize**, which takes you on to the page with the name,
7. the game's Randomize button, the one that fills in a random name,
8. **Finish**, the button that creates the character,
9. OK on the "faction unavailable" message,
10. **Back**, usually twice (once for each page), until the character list is showing again.

Setup ends by itself as soon as it sees the character list again. If it doesn't, press **I am back on the character list** on the bar.

Click with the real mouse and don't rush; let the cursor rest for a moment before each click. There are also **Undo last step** and **Start over**.

Your race and your class must not be selected already when you click them, because Latchkey learns what "selected" looks like by watching them change. If the game opens character creation with yours already selected, press **Other click first** on the bar, click a different one, then click yours. The same button is for any other click your game needs that isn't in the list.

Latchkey never types a name. On every attempt it clicks Randomize and takes whatever the game fills in, so don't type one during setup either.

If the bar is sitting on top of something you need to click, **Move this bar to the other edge**. Don't resize the game window during setup.

### 3. Check view

Before the first real run, press **Check view**. It clicks nothing. A small bar over the game shows live what Latchkey thinks it's looking at (character list, creation page, the lock message, unknown) and whether your race and your class show as selected.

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

## Safety checks

Creating a character on the wrong faction would be worse than not creating one, so it's cautious:

- After clicking your race, and again after clicking your class, it confirms from the picture that it is selected. If not, it backs out without pressing Finish. If one of them is already selected, it leaves it alone.
- If a button it expects doesn't appear, it backs out.
- It never clicks on a screen it doesn't recognise. It waits and looks again.
- It gives up, and tells you why, after repeated unexpected messages, repeated silence from the game, or repeated abandoned attempts.
- If another window steals focus mid-attempt it pauses, and when it gets the game back it first checks whether the last attempt went through, so you don't end up with two characters.

## Files

Everything it writes lives in `%APPDATA%\Latchkey`:

| File | What it is |
| --- | --- |
| `setup.json` | What you showed it during setup (small crops of the things you clicked) and your settings. |
| `game.json` | Which window is the game. |
| `log.txt` | One detailed line for everything a run saw and did, with the match scores. This is what to look at when something goes wrong. Rolls over at 5 MB. |
| `pictures\` | Screenshots of the game window it chose to keep, such as an unexpected message or an unknown screen. Capped at 200. |

The screenshots can show character names. Nothing is uploaded; delete the folder whenever you like.

## Source layout

- `Core/` does the looking and deciding: picture matching, setup, the retry loop. No windows, no input.
- `App/` is the Windows side: the game window, the floating bars, the main window.
- `LatchkeyApp/` is the ready-to-run copy built from the two, and `RUNME.bat` starts it.

## Licence

MIT, see [LICENSE](LICENSE).

Not affiliated with or endorsed by Blizzard Entertainment. World of Warcraft is a trademark of Blizzard Entertainment, Inc.
