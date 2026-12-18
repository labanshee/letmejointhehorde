# Latchkey

## Before you use it

**Automating input is against Blizzard's Terms of Use, and they can action accounts for it.** Latchkey doesn't try to hide what it's doing. Whether that risk is worth it is your call, on your account. I'm not responsible for what happens to it.

Also know what a successful run leaves you with: a character on the locked faction with whatever name the game's own Randomize button picked. That's the point, but don't be surprised by it.

## Download and run

1. Double-click **RUNME.bat** (or `LatchkeyApp\Latchkey.exe`).

The first time, Windows may show a blue "Windows protected your PC" window, because the program isn't signed. Click **More info**, then **Run anyway**. If Windows says .NET is missing, let it take you to the download and install the **.NET Desktop Runtime 10** (x64), then start Latchkey again.

## Requirements

- Windows 10 or 11, 64-bit
- The [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) to run it (the [.NET 10 SDK](https://dotnet.microsoft.com/download) only if you want to build it yourself)
- WoW in **windowed** or **borderless** mode, at least 640×720. Exclusive fullscreen can't be captured (you get a black picture, and Latchkey will say so)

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

Press **Start setup**. The main window gets out of the way and a bar appears over the game telling you what to click, ten steps in all:

1. the top-left corner of your character list,
2. its bottom-right corner,
3. the button that opens character creation,
4. the race you want, on the locked faction,
5. the class you want,
6. **Customize**
7. the game's Randomize button
8. **Finish**
9. OK on the "faction unavailable" message,
10. **Back**, until the character list is showing again.

Setup ends by itself as soon as it sees the character list again.

Click with the real mouse and don't rush; let the cursor rest for a moment before each click. There are also **Undo last step** and **Start over**.

Your race and your class must not be selected already when you click them, because Latchkey learns what "selected" looks like by watching them change. If the game opens character creation with yours already selected, press **Other click first** on the bar, click a different one, then click yours. The same button is for any other click your game needs that isn't in the list.

### 3. Check view

Before the first real run, press **Check view**. A small bar over the game shows live what Latchkey thinks it's looking at and whether your race and your class show as selected.

Walk through the screens by hand and make sure each one is recognised. If something isn't, redo setup.

## Settings

| Setting | What it does |
| --- | --- |
| Speed | Wait between attempts: slow (60–120 s), normal (20–40 s), fast (6–12 s). Hammering the server is unlikely to help and is easier to notice, so I'd leave it on normal. |
| Wait until idle | Only start an attempt once you've left the mouse and keyboard alone for a few seconds. |

## Files

Everything it writes lives in `%APPDATA%\Latchkey`:

| File | What it is |
| --- | --- |
| `setup.json` | What you showed it during setup (small crops of the things you clicked) and your settings. |
| `game.json` | Which window is the game. |
| `log.txt` | One detailed line for everything a run saw and did, with the match scores. This is what to look at when something goes wrong. Rolls over at 5 MB. |
| `pictures\` | Screenshots of the game window it chose to keep, such as an unexpected message or an unknown screen. Capped at 200. |

## Source layout

- `Core/` does the looking and deciding: picture matching, setup, the retry loop. No windows, no input.
- `App/` is the Windows side: the game window, the floating bars, the main window.
- `LatchkeyApp/` is the ready-to-run copy built from the two, and `RUNME.bat` starts it.

## Licence

MIT, see [LICENSE](LICENSE).

Not affiliated with or endorsed by Blizzard Entertainment. World of Warcraft is a trademark of Blizzard Entertainment, Inc.
