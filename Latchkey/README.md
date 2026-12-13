# Latchkey

Some online games answer an action with an "unavailable right now" message box, and the only way through is to keep trying until the answer changes. Latchkey does the trying for you.

You show it once, by hand, how you create a character in your game. It then repeats exactly those steps, over and over, with pauses in between, until the game stops answering with its "unavailable" message. Then it stops and sounds an alarm.

It works only by looking at the picture of the game window and by using the real mouse and keyboard, the way a person would. It is a general tool: it knows nothing about any particular game, and learns everything it needs from what you show it.

## Before anything else: the risk is yours

**Automating mouse and keyboard input may break a game's terms of service. It can lead to action against your account, including suspension or a permanent ban.** Latchkey makes no attempt to hide what it does. Whether to use it with a particular game is your decision, and you use it at your own risk.

## What it does not do

- It never reads the game's memory and never opens the game's process. It knows the game only by its program name and its window.
- It never reads or changes the game's files.
- It has no network code of any kind. Nothing is sent anywhere. Everything it writes stays on your PC, in one folder (see below).

## Status: honest version

- The **core library** (the part that looks at pictures and decides what to do) passes all its checks against a drawn **simulator** of a game.
- The **application** (the windows, the real mouse and keyboard, the screen capture) has **only been compiled. It has never been run.** Some of its arithmetic is checked in the simulator test, but no window of it has ever been opened and no real click has ever been sent by it.
- **Nothing has been tried against a real game.**
- **Every threshold and every timing in it is an untested starting value.** Expect to have to tune them. The log (see below) records the numbers the tool saw, so that they can be tuned from what really happens.

Treat it as a first draft that needs trying out carefully, not as a finished product.

## Building and running

You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

In a terminal, in this folder:

```
dotnet build App\Latchkey.csproj -c Release
App\bin\Release\net10.0-windows\Latchkey.exe
```

Only one copy of Latchkey can run at a time.

If the game runs with administrator rights, Windows throws away mouse and keyboard input sent by programs that do not, and does not let them hear your clicks on the game. In that case start Latchkey with "Run as administrator" as well. (Latchkey can only notice this some of the time; Windows does not report it reliably.)

## Using it, step by step

The game must run in **windowed** or **borderless** mode. In exclusive full-screen mode its picture cannot be seen (it comes out black), and Latchkey will tell you so.

The game's picture must be at least 640 pixels wide and 720 pixels tall. Latchkey refuses to work with a smaller one and says so.

### 1. Choose the game

Start the game. In Latchkey, press **Refresh the list**, select the line with the game's program and window, and press **This is the game**. Latchkey remembers the choice for next time. Until you have chosen, it does nothing to any window.

If the program has several windows open, Latchkey does not guess which one is meant: select the right one in the list and choose it again.

### 2. Setup: show it the steps once

Do this while what you want is still unavailable, because Latchkey has to see the game's "unavailable" message once.

Bring the game to its character list and press **Start setup**. Latchkey's main window gets out of the way and a bar appears over the game. The bar tells you what to click next:

1. the two corners of the area where your characters are listed,
2. the button that opens character creation,
3. the option you want (the one the game currently refuses),
4. the box where the name is typed,
5. the button that creates the character,
6. the OK button of the "unavailable" message,
7. the way back to the character list.

Click each thing with the real mouse, unhurriedly: rest the mouse for a moment before each click. If you need to click something in between (a Next button, a tab), press **Other click first** on the bar before you do. If there is a surname box, the bar has a button for that too. **Undo last step** and **Start over** are there if something goes wrong.

If the bar covers something you have to click, press **Move this bar to the other edge**. Pressing buttons on the bar does not take the game out of the foreground.

Do not resize the game window during setup. When setup is finished it is saved, and Latchkey's main window comes back.

### 3. Check view: confirm that it recognises the screens

Before the first run, press **Check view**. This mode clicks nothing. A small bar over the game shows, live, what Latchkey believes it is looking at: "Character list", "Creation page 1", "the 'unavailable' message", "Unknown screen", and how well it sees each thing you recorded.

Walk through the game's screens by hand and see that each is named correctly, and that your option is shown as SELECTED when it is and "not selected" when it is not. If something is not recognised, redo the setup.

### 4. Settings

- **Speed**: how long it waits between attempts (slow, normal, fast).
- **Wait until idle**: only start an attempt when you have left mouse and keyboard alone for a few seconds.
- **Fixed name / fixed surname**: leave empty to have a new random name typed on each attempt, or give one (2 to 12 letters).
- **Typing**: names are normally typed with real key presses. If the game does not take them, try "as text characters".

### 5. Start

Bring the game to its character list and press **Start**. A small bar over the game shows what is happening and has a **Stop** button. While it runs, Windows is asked not to sleep or turn the display off.

The mouse and keyboard are in use while an attempt is in progress, and the game has to be the window in front. Between attempts you can use the PC, but Latchkey will bring the game back to the front for the next attempt if Windows lets it.

When the game no longer answers "unavailable" and a new character appears, Latchkey stops, brings its window forward and sounds a repeating alarm until you silence it. It does the same if it cannot tell what happened after submitting ("probably created - please check"); in that case it presses nothing more.

If it stops for any other reason (for example the game keeps answering with a different message), it says why in its window.

### Stopping: Ctrl+Alt+F9

**Ctrl+Alt+F9** stops everything at once: a run, setup, the check view and the alarm. It works from anywhere, also while the game has the keyboard. The Stop buttons in the main window and on the bars do the same.

## Where its files are

Everything Latchkey writes is in `%APPDATA%\Latchkey` (paste that into the address bar of File Explorer, or press **Open the folder with the log and pictures**):

| File | What it is |
| --- | --- |
| `setup.json` | What you showed it in setup (small pictures of the things you clicked) and your settings. |
| `game.json` | Which program is the game, and the typing choice. |
| `log.txt` | A detailed line for everything a run did and saw, with the numbers behind each decision. This is what to read when something does not work, and what the thresholds and timings should be tuned from. When it passes 5 MB it becomes `log.previous.txt` and a new one starts. |
| `pictures\` | Pictures of the game that a run chose to keep, for example an unexpected message box or an unknown screen, so you can see what it saw. At most 200 are kept; the oldest are deleted. |

The pictures are screenshots of the game window and may show character names. Nothing is uploaded; delete the folder whenever you like.

## The simulator test

`SimTest` is a console program with a drawn stand-in for a game: a character list, a two-page character creation, message boxes and a loading screen. It runs setup and many runs against that stand-in on a clock that only moves when the tool waits, and checks the outcomes. It also checks some of the application's arithmetic (where the bars go, how clicks are converted, and so on). It opens no window and touches no real mouse, keyboard or screen.

```
dotnet build SimTest\SimTest.csproj
SimTest\bin\Debug\net10.0-windows\SimTest.exe
```

It takes a couple of minutes and ends with a line beginning `OVERALL:`. Add `-v` to see the detailed lines.

A simulator is not a game. Passing these checks shows that the logic hangs together; it does not show that the tool works with any real game.

## Layout of the source

- `Core\` - the library that looks and decides. No windows, no input.
- `App\` - the Windows application: the real game window, the bars, the main window.
- `SimTest\` - the simulator and its checks.

## Licence

MIT. See the `LICENSE` file one folder above this one.
