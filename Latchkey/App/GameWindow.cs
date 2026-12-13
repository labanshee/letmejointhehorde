using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Latchkey.App;

/// <summary>One open window of some program, as shown in the list the person chooses the game from.</summary>
internal sealed record OpenWindow(IntPtr Handle, string ProcessName, string Title)
{
    public override string ToString() => $"{ProcessName}  -  {Title}";
}

/// <summary>Lists the programs that currently have a window.</summary>
internal static class WindowList
{
    /// <summary>
    /// Every ordinary visible top-level window with a title, except the
    /// tool's own. Program names come from a system-wide snapshot of the
    /// process list; no process is opened.
    /// </summary>
    public static List<OpenWindow> All()
    {
        Dictionary<uint, string> names = ProcessNames();
        var found = new List<OpenWindow>();
        uint own = (uint)Environment.ProcessId;
        var title = new char[512];
        Native.EnumWindowsProc each = (window, _) =>
        {
            if (!Native.IsWindowVisible(window)) return true;
            if (Native.GetWindow(window, Native.GW_OWNER) != IntPtr.Zero) return true;
            if ((Native.GetWindowLong(window, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if (Native.DwmGetWindowAttribute(window, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            Native.GetWindowThreadProcessId(window, out uint pid);
            if (pid == 0 || pid == own) return true;
            int length = Native.GetWindowTextW(window, title, title.Length);
            if (length <= 0) return true;
            if (!names.TryGetValue(pid, out string? name)) return true;
            found.Add(new OpenWindow(window, name, new string(title, 0, length)));
            return true;
        };
        Native.EnumWindows(each, IntPtr.Zero);
        GC.KeepAlive(each);
        return found;
    }

    private static Dictionary<uint, string> ProcessNames()
    {
        var names = new Dictionary<uint, string>();
        IntPtr snapshot = Native.CreateToolhelp32Snapshot(Native.TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return names;
        try
        {
            var entry = new Native.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<Native.PROCESSENTRY32W>() };
            for (bool more = Native.Process32FirstW(snapshot, ref entry); more; more = Native.Process32NextW(snapshot, ref entry))
            {
                string name = entry.szExeFile ?? "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                if (name.Length > 0) names[entry.th32ProcessID] = name;
            }
        }
        finally
        {
            Native.CloseHandle(snapshot);
        }
        return names;
    }
}

/// <summary>
/// The real game window: looks at it by copying its picture area from the
/// screen, and acts on it with the real mouse and keyboard. It never opens the
/// game's process; the game is known only by its program name and its window.
/// Until a game has been chosen it does nothing at all.
/// </summary>
internal sealed class GameWindow : IGameSurface
{
    // ---- numbers chosen for this class (all untested against a real game) ----
    /// <summary>Smallest picture area the tool will work with. The height is the core's grid: below it there is less than one pixel per grid cell.</summary>
    public const int MinWidth = 640, MinHeight = Tuning.Grid;
    /// <summary>How long to wait for Windows to put the game in front, and how often to look.</summary>
    private const int FrontWaitMs = 600, FrontPollMs = 30, AfterRestoreMs = 300;
    /// <summary>The mouse counts as "at the target" within this many pixels.</summary>
    private const int ArriveTolerance = 4;
    /// <summary>Pauses around a click, in ms (a random value in each range).</summary>
    private const int SettleMinMs = 40, SettleMaxMs = 90, HoldMinMs = 45, HoldMaxMs = 95, AfterClickMinMs = 70, AfterClickMaxMs = 140;
    /// <summary>How long a key is held, and the pause between two letters, in ms.</summary>
    private const int KeyHoldMinMs = 25, KeyHoldMaxMs = 55, LetterGapMinMs = 35, LetterGapMaxMs = 90, ShiftGapMs = 15;
    /// <summary>The resting mouse is put within this many pixels of the same spot.</summary>
    private const int RestJitter = 3;

    private const int VkShift = 0x10, VkCapsLock = 0x14;
    private const ushort ScanLeftShift = 0x2A;

    private readonly IClock clock;
    private readonly Random random = new();
    private readonly IdleTracker idle = new();
    private readonly object gate = new();

    private IntPtr window;
    private string processName = "", windowTitle = "", problem = "No game has been chosen yet.";
    private SavedSetup? layout;
    private Rectangle bar, restFor;
    private Point rest;
    private bool restKnown;
    private volatile bool halted, refused, everRefused, typeAsCharacters;

    public GameWindow(IClock clock) => this.clock = clock;

    // ---- choosing the game --------------------------------------------------

    public string ProcessName { get { lock (gate) return processName; } }
    public IntPtr Handle { get { lock (gate) return window; } }
    /// <summary>Why Attach last failed, in plain words; "" when it succeeded.</summary>
    public string Problem { get { lock (gate) return problem; } }
    /// <summary>True once Windows has refused or lost input since the last ClearHalt.</summary>
    public bool EverRefused => everRefused;

    /// <summary>Sets which program is the game. 'chosen' is the window the person pointed at, or zero when only the remembered name is known.</summary>
    public void Choose(string name, string title, IntPtr chosen)
    {
        lock (gate)
        {
            processName = name ?? "";
            windowTitle = title ?? "";
            window = chosen;
            restKnown = false;
        }
    }

    public void TypeAsCharacters(bool on) => typeAsCharacters = on;

    /// <summary>The saved setup whose read areas the resting mouse must keep off (null = none).</summary>
    public void SetLayout(SavedSetup? setup)
    {
        lock (gate) { layout = setup; restKnown = false; }
    }

    /// <summary>Where the tool's floating bar is (screen pixels), so the resting mouse keeps off it too.</summary>
    public void SetBar(Rectangle bounds)
    {
        lock (gate) { if (bar != bounds) { bar = bounds; restKnown = false; } }
    }

    /// <summary>Makes every action in progress stop at its next safe point and refuses new ones until ClearHalt.</summary>
    public void Halt() => halted = true;

    public void ClearHalt()
    {
        halted = false;
        refused = false;
        everRefused = false;
    }

    // ---- IGameSurface -------------------------------------------------------

    public bool Attach()
    {
        string name, title;
        IntPtr current;
        lock (gate) { name = processName; title = windowTitle; current = window; }
        if (name.Length == 0)
        {
            lock (gate) { problem = "No game has been chosen yet."; window = IntPtr.Zero; }
            return false;
        }
        List<GamePick.Candidate> open = WindowList.All().Select(w => new GamePick.Candidate((long)w.Handle, w.ProcessName, w.Title)).ToList();
        long pick = GamePick.Choose(open, name, title, (long)current, out string why);
        lock (gate)
        {
            if (processName != name) return false; // the choice changed meanwhile
            window = new IntPtr(pick);
            problem = why;
            return pick != 0;
        }
    }

    public bool InFront => IsFront(Handle);

    private static bool IsFront(IntPtr w) => w != IntPtr.Zero && Native.GetForegroundWindow() == w && !Native.IsIconic(w);

    /// <summary>The game's picture area in screen pixels; empty when there is no window.</summary>
    public Rectangle Client()
    {
        IntPtr w = Handle;
        return w == IntPtr.Zero || !Native.IsWindow(w) ? Rectangle.Empty : Native.ClientOnScreen(w);
    }

    public bool Minimised
    {
        get { IntPtr w = Handle; return w != IntPtr.Zero && Native.IsIconic(w); }
    }

    /// <summary>True if the window on top at this screen position is the game's.</summary>
    public bool IsAt(Point screen)
    {
        IntPtr w = Handle;
        if (w == IntPtr.Zero) return false;
        IntPtr under = Native.WindowFromPoint(new Native.POINT { X = screen.X, Y = screen.Y });
        return under != IntPtr.Zero && Native.GetAncestor(under, Native.GA_ROOT) == w;
    }

    public bool Ready(out string why)
    {
        why = "";
        IntPtr w = Handle;
        if (w == IntPtr.Zero || !Native.IsWindow(w))
        {
            why = "The game window was not found.";
            return false;
        }
        if (halted)
        {
            why = "Stopping.";
            return false;
        }
        if (Native.IsIconic(w))
        {
            Native.ShowWindow(w, Native.SW_RESTORE);
            Thread.Sleep(AfterRestoreMs);
        }
        if (!IsFront(w))
        {
            // Windows only lets a program put another window in front under certain
            // conditions (roughly: when it was the last one the person used). When it
            // refuses, nothing more is tried; the person has to click on the game.
            Native.SetForegroundWindow(w);
            for (int waited = 0; waited < FrontWaitMs && !IsFront(w); waited += FrontPollMs) Thread.Sleep(FrontPollMs);
            if (!IsFront(w))
            {
                why = Native.IsIconic(w)
                    ? "The game window is minimised and could not be restored. Open it yourself."
                    : "Windows did not let Latchkey bring the game to the front. Click on the game window once.";
                return false;
            }
        }
        Rectangle client = Native.ClientOnScreen(w);
        if (client.Width < MinWidth || client.Height < MinHeight)
        {
            why = $"The game window is too small to read ({client.Width} x {client.Height} pixels). Its picture must be at least {MinWidth} x {MinHeight}.";
            return false;
        }
        if (!Native.VirtualScreen().Contains(client))
        {
            why = "Part of the game's picture is off the screen. Move the game window completely onto the screen.";
            return false;
        }
        if (refused)
        {
            // Best effort only. When the game runs with administrator rights and
            // Latchkey does not, Windows throws the tool's mouse and keyboard input
            // away - and does not reliably say so: SendInput may still report
            // success. What is noticed here is (a) SendInput reporting that it
            // inserted nothing, and (b) the mouse not moving at all when told to.
            // Blocked key presses alone cannot be noticed. The warning is given
            // once and then cleared so that the next attempt can show whether it
            // still happens.
            refused = false;
            why = "Windows did not accept Latchkey's mouse or keyboard input. This happens when the game runs with administrator rights and Latchkey does not: close Latchkey and start it with \"Run as administrator\".";
            return false;
        }
        return true;
    }

    public Frame? Capture()
    {
        IntPtr w = Handle;
        if (!IsFront(w)) return null;
        Rectangle client = Native.ClientOnScreen(w);
        if (client.Width < 16 || client.Height < 16) return null;
        try
        {
            using var picture = new Bitmap(client.Width, client.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(picture))
                g.CopyFromScreen(client.Location, Point.Empty, client.Size);
            long taken = clock.NowMs; // after the copy: a picture is never stamped earlier than it was finished
            // if the game left the front or moved while it was being copied, the picture may show something else
            if (!IsFront(w) || Native.ClientOnScreen(w) != client) return null;
            return Frame.FromBitmap(picture, taken);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or ArgumentException or OutOfMemoryException)
        {
            return null; // e.g. the screen is locked or showing a Windows permission prompt
        }
    }

    public void Click(double fx, double fy)
    {
        IntPtr w = Handle;
        if (halted || !IsFront(w)) return;
        Rectangle client = Native.ClientOnScreen(w);
        if (client.Width <= 0 || client.Height <= 0) return;
        Point target = Geometry.FromFractions(client, fx, fy);
        Point start = Native.CursorPosition();

        if (!Travel(target, w)) return;
        Thread.Sleep(random.Next(SettleMinMs, SettleMaxMs + 1));

        // last look before pressing: still in front, not stopped, and the mouse really is on the target
        if (halted || !IsFront(w)) return;
        Point now = Native.CursorPosition();
        if (Far(now, target, ArriveTolerance))
        {
            // Not there: either the person moved the mouse, or Windows ignored the
            // movement. Either way nothing is pressed. If the mouse did not move at
            // all it was Windows.
            if (Far(start, target, 2 * ArriveTolerance) && !Far(now, start, 1)) NoteRefused();
            return;
        }

        // down and up always go together: nothing is checked between them
        bool down = Send(Mouse(Native.MOUSEEVENTF_LEFTDOWN));
        Thread.Sleep(random.Next(HoldMinMs, HoldMaxMs + 1));
        bool up = Send(Mouse(Native.MOUSEEVENTF_LEFTUP));
        if (!down || !up) NoteRefused();

        // move away so the clicked button is not left with the mouse over it
        Thread.Sleep(random.Next(AfterClickMinMs, AfterClickMaxMs + 1));
        if (halted || !IsFront(w)) return;
        Point away = RestPoint(client);
        away.Offset(random.Next(-RestJitter, RestJitter + 1), random.Next(-RestJitter, RestJitter + 1));
        Travel(away, w);
    }

    public void Key(int virtualKey)
    {
        if (halted || !IsFront(Handle)) return;
        // Both the key's name and its position on the keyboard (scan code) are
        // sent, so games that read either see it. Delete and the other keys of
        // the middle block need the "extended" mark, or a game reading
        // positions takes them for keys on the number pad.
        ushort scan = (ushort)Native.MapVirtualKeyW((uint)virtualKey, 0);
        uint extended = virtualKey is 0x2E or 0x2D or 0x24 or 0x23 or 0x21 or 0x22 or 0x25 or 0x26 or 0x27 or 0x28 ? Native.KEYEVENTF_EXTENDEDKEY : 0;
        bool down = Send(Keyboard((ushort)virtualKey, scan, extended));
        Thread.Sleep(random.Next(KeyHoldMinMs, KeyHoldMaxMs + 1));
        bool up = Send(Keyboard((ushort)virtualKey, scan, extended | Native.KEYEVENTF_KEYUP));
        if (!down || !up) NoteRefused();
    }

    public void Text(string text)
    {
        IntPtr w = Handle;
        if (w == IntPtr.Zero) return;
        IntPtr keyboardLayout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(w, out _));
        foreach (char letter in text)
        {
            // before every letter: text must never spill into another window
            if (halted || !IsFront(w)) return;
            if (!Type(letter, keyboardLayout)) { NoteRefused(); return; }
            Thread.Sleep(random.Next(LetterGapMinMs, LetterGapMaxMs + 1));
        }
    }

    public int IdleMs => idle.IdleMs((uint)Environment.TickCount, Native.LastInputTick());

    // ---- input --------------------------------------------------------------

    private void NoteRefused()
    {
        refused = true;
        everRefused = true;
    }

    private static bool Far(Point a, Point b, int by) => Math.Abs(a.X - b.X) > by || Math.Abs(a.Y - b.Y) > by;

    private bool Send(Native.INPUT input)
    {
        idle.BeforeOwnInput(Native.LastInputTick());
        uint sent = Native.SendInput(1, new[] { input }, Marshal.SizeOf<Native.INPUT>());
        idle.AfterOwnInput((uint)Environment.TickCount);
        return sent == 1;
    }

    private static Native.INPUT Mouse(uint flags, int dx = 0, int dy = 0) => new()
    {
        type = 0,
        u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dx = dx, dy = dy, dwFlags = flags } },
    };

    private static Native.INPUT Keyboard(ushort virtualKey, ushort scan, uint flags) => new()
    {
        type = 1,
        u = new Native.InputUnion { ki = new Native.KEYBDINPUT { wVk = virtualKey, wScan = scan, dwFlags = flags } },
    };

    /// <summary>Moves the mouse to a screen pixel along a hand-like path. False if it was stopped or Windows refused.</summary>
    private bool Travel(Point target, IntPtr w)
    {
        Rectangle screen = Native.VirtualScreen();
        if (screen.Width < 2 || screen.Height < 2) return false;
        foreach ((Point at, int waitMs) in HumanPath.Points(Native.CursorPosition(), target, random))
        {
            if (halted || !IsFront(w)) return false;
            // absolute positions are given to Windows on a 0..65535 scale across all monitors together
            int nx = (int)Math.Round((at.X - screen.Left) * 65535.0 / (screen.Width - 1));
            int ny = (int)Math.Round((at.Y - screen.Top) * 65535.0 / (screen.Height - 1));
            if (!Send(Mouse(Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK, nx, ny)))
            {
                NoteRefused();
                return false;
            }
            Thread.Sleep(waitMs);
        }
        return true;
    }

    /// <summary>
    /// Types one letter. Normally as a real key press (with Shift for a
    /// capital), which every kind of game input sees; if the game's keyboard
    /// layout has no key for the letter, or the person chose "as characters",
    /// as a character packet, which is independent of layout but which some
    /// games ignore. Once started, a letter is always finished.
    /// </summary>
    private bool Type(char letter, IntPtr keyboardLayout)
    {
        short mapped = typeAsCharacters ? (short)-1 : Native.VkKeyScanExW(letter, keyboardLayout);
        int virtualKey = mapped & 0xFF, shiftState = (mapped >> 8) & 0xFF;
        if (mapped == -1 || shiftState > 1)
        {
            bool sentDown = Send(Keyboard(0, letter, Native.KEYEVENTF_UNICODE));
            Thread.Sleep(random.Next(KeyHoldMinMs, KeyHoldMaxMs + 1));
            bool sentUp = Send(Keyboard(0, letter, Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP));
            return sentDown && sentUp;
        }
        bool shift = shiftState == 1;
        // with Caps Lock on, Shift has the opposite effect on letters
        if (char.IsLetter(letter) && (Native.GetKeyState(VkCapsLock) & 1) != 0) shift = !shift;
        ushort scan = (ushort)Native.MapVirtualKeyW((uint)virtualKey, 0);
        bool ok = true;
        if (shift)
        {
            ok &= Send(Keyboard(VkShift, ScanLeftShift, 0));
            Thread.Sleep(ShiftGapMs);
        }
        ok &= Send(Keyboard((ushort)virtualKey, scan, 0));
        Thread.Sleep(random.Next(KeyHoldMinMs, KeyHoldMaxMs + 1));
        ok &= Send(Keyboard((ushort)virtualKey, scan, Native.KEYEVENTF_KEYUP));
        if (shift)
        {
            Thread.Sleep(ShiftGapMs);
            ok &= Send(Keyboard(VkShift, ScanLeftShift, Native.KEYEVENTF_KEYUP));
        }
        return ok;
    }

    /// <summary>Where the mouse rests after a click, for the current place of the game's picture.</summary>
    private Point RestPoint(Rectangle client)
    {
        lock (gate)
        {
            if (restKnown && restFor == client) return rest;
            var avoid = new List<Rectangle>();
            if (layout != null && layout.IsComplete)
                avoid.AddRange(Eyes.ReadAreas(layout, client).Select(a => a.Rect));
            if (bar.Width > 0 && bar.Height > 0) avoid.Add(bar);
            rest = Placement.RestPoint(client, avoid);
            restFor = client;
            restKnown = true;
            return rest;
        }
    }
}
