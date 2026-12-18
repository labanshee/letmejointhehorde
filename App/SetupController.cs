using System.Runtime.InteropServices;

namespace Latchkey.App;

/// <summary>
/// Hears the person's left-clicks anywhere on the screen while it exists.
/// It lives on a thread of its own that does nothing else, so the mouse never
/// has to wait for the rest of the program. Clicks made by software (the
/// tool's own included) are not reported.
/// </summary>
internal sealed class MouseWatch : IDisposable
{
    private readonly Action<Point> leftDown;
    private readonly Native.HookProc callback;   // kept in a field: Windows calls it for as long as the hook exists
    private readonly Thread thread;
    private readonly ManualResetEventSlim started = new();
    private IntPtr hook;
    private uint threadId;

    /// <summary>False if Windows would not install the listener.</summary>
    public bool Listening { get; private set; }

    /// <param name="leftDown">Called on the listener's own thread at the moment of each click, before the click reaches any window. Must return at once.</param>
    public MouseWatch(Action<Point> leftDown)
    {
        this.leftDown = leftDown;
        callback = OnMouse;
        thread = new Thread(Run) { IsBackground = true, Name = "Latchkey mouse listener" };
        thread.Start();
        started.Wait(3000);
    }

    private void Run()
    {
        threadId = Native.GetCurrentThreadId();
        hook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, callback, Native.GetModuleHandleW(null), 0);
        Listening = hook != IntPtr.Zero;
        started.Set();
        if (!Listening) return;
        try
        {
            // the listener is called from inside this loop; it ends when Dispose posts WM_QUIT
            while (Native.GetMessageW(out _, IntPtr.Zero, 0, 0) > 0) { }
        }
        finally
        {
            Native.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }

    private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (int)wParam == Native.WM_LBUTTONDOWN)
        {
            try
            {
                Native.MSLLHOOKSTRUCT info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                bool bySoftware = (info.flags & (Native.LLMHF_INJECTED | Native.LLMHF_LOWER_IL_INJECTED)) != 0;
                if (!bySoftware) leftDown(new Point(info.pt.X, info.pt.Y));
            }
            catch (Exception)
            {
                // nothing may escape into Windows from here
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (Listening) Native.PostThreadMessageW(threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        if (thread.IsAlive) thread.Join(1500);
    }
}

/// <summary>
/// Runs one setup: keeps taking pictures of the game, hears the person's
/// clicks, and feeds both to the core's SetupSession the way it asks for.
/// The session itself is only ever touched on the user-interface thread.
/// </summary>
internal sealed class SetupController : IDisposable
{
    /// <summary>A picture of the game is taken this often during setup (four times a second).</summary>
    public const int PictureEveryMs = 250;

    private readonly GameWindow game;
    private readonly IClock clock;
    private readonly Control ui;
    private readonly Func<IReadOnlyList<Rectangle>> ownWindows;
    private readonly FrameShelf shelf = new();
    private readonly MouseWatch watch;
    private readonly Thread camera;
    private volatile bool active = true;
    private volatile bool awaitingList; // the session's last step: each new picture is shown to it until the character list is back
    private Rectangle barBounds;
    private string remark = "";

    public SetupSession Session { get; } = new();

    /// <summary>Raised on the user-interface thread when what should be shown may have changed.</summary>
    public event Action? Changed;
    /// <summary>Raised on the user-interface thread when the session has produced a finished setup.</summary>
    public event Action<SavedSetup>? Finished;

    /// <summary>False if the person's clicks cannot be heard (Windows refused the listener).</summary>
    public bool Listening => watch.Listening;

    /// <summary>The session's notice, or the controller's own remark when it has one.</summary>
    public string Notice => remark.Length > 0 ? remark : Session.Notice;

    /// <param name="ui">Any control of the user-interface thread; work is passed to that thread through it.</param>
    /// <param name="ownWindows">Asked on the user-interface thread: the screen rectangles of the tool's own visible windows.</param>
    public SetupController(GameWindow game, IClock clock, Control ui, Settings settings, Func<IReadOnlyList<Rectangle>> ownWindows)
    {
        this.game = game;
        this.clock = clock;
        this.ui = ui;
        this.ownWindows = ownWindows;
        Session.Settings = settings;
        Session.Changed += () =>
        {
            awaitingList = Session.AwaitingList;
            Changed?.Invoke();
        };
        camera = new Thread(TakePictures) { IsBackground = true, Name = "Latchkey setup pictures" };
        camera.Start();
        watch = new MouseWatch(OnLeftDown);
    }

    /// <summary>Tells the controller where the floating bar now is. Pictures taken with the bar elsewhere are dropped.</summary>
    public void BarMovedTo(Rectangle bounds)
    {
        if (bounds == barBounds) return;
        barBounds = bounds;
        shelf.Reset();
    }

    private void TakePictures()
    {
        while (active)
        {
            long began = clock.NowMs;
            Rectangle client = game.Client();
            Point mouse = Native.CursorPosition();
            Frame? picture = game.Capture();
            if (picture != null)
            {
                shelf.Add(picture);
                if (awaitingList) LookForList(picture, client, mouse, shelf.Generation);
            }
            else shelf.Clear(); // out of sight: what was seen before may no longer be what is there
            int left = PictureEveryMs - (int)(clock.NowMs - began);
            Thread.Sleep(Math.Clamp(left, 20, PictureEveryMs));
        }
    }

    /// <summary>
    /// The person is on the way back to the character list: lets the session
    /// see this picture (on the user-interface thread), together with where
    /// the mouse was when it was taken, so that setup ends by itself as soon
    /// as the list is showing again.
    /// </summary>
    private void LookForList(Frame picture, Rectangle client, Point mouse, int generation)
    {
        if (client.Width <= 0 || client.Height <= 0) return;
        try
        {
            ui.BeginInvoke(() =>
            {
                if (!active || Session.Finished) return;
                if (generation != shelf.Generation) return; // the bar has moved since: the picture may show it elsewhere
                (double mx, double my) = Geometry.ToFractions(client, mouse);
                List<RectangleF> covered = Geometry.Covered(client, ownWindows());
                if (Session.Arrived(picture, mx, my, covered) && Session.Result != null) Finished?.Invoke(Session.Result);
            });
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    /// <summary>
    /// On the listener's thread, at the moment of a click and before the game
    /// has received it: note the time and take the pictures that exist now.
    /// None of them can show anything the click caused.
    /// </summary>
    private void OnLeftDown(Point at)
    {
        if (!active) return;
        long time = clock.NowMs;
        List<Frame> before = shelf.Before(time, out int generation);
        Rectangle client = game.Client();
        try
        {
            ui.BeginInvoke(() => HandleClick(at, time, before, generation, client));
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    private void HandleClick(Point at, long time, List<Frame> before, int generation, Rectangle client)
    {
        if (!active || Session.Finished) return;
        if (client.Width <= 0 || client.Height <= 0 || !client.Contains(at)) return; // not on the game's picture
        if (!game.IsAt(at)) return;                                                  // another window (or the tool's bar) is on top there
        if (generation != shelf.Generation) before = new List<Frame>();               // the bar moved between the click and now
        (double fx, double fy) = Geometry.ToFractions(client, at);
        List<RectangleF> covered = Geometry.Covered(client, ownWindows());
        remark = "";
        // the session wants what the game looked like just before the click: the latest of those pictures
        Session.Click(fx, fy, time, before.Count > 0 ? before[^1] : null, covered);
    }

    /// <summary>Runs one of the session's commands (from a button on the bar).</summary>
    public void Command(string id)
    {
        if (!active) return;
        remark = "";
        if (id != SetupSession.CmdDone)
        {
            Session.Command(id);
            return;
        }
        // "I am back on the character list": the session checks that against what the game shows right now
        Rectangle client = game.Client();
        Point mouse = Native.CursorPosition();
        Frame? now = game.Capture();
        if (now == null || client.Width <= 0 || client.Height <= 0)
        {
            remark = "The game is not the window in front, so I cannot check that the character list is showing. Click on the game and press this again.";
            Changed?.Invoke();
            return;
        }
        (double mx, double my) = Geometry.ToFractions(client, mouse);
        Session.Command(id, now, mx, my, Geometry.Covered(client, ownWindows()));
        if (Session.Finished && Session.Result != null) Finished?.Invoke(Session.Result);
    }

    public void Dispose()
    {
        if (!active) return;
        active = false;
        watch.Dispose();
        shelf.Clear();
    }
}
