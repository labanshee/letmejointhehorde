using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Latchkey.SimTest;

/// <summary>Time that only moves when someone sleeps, so tests run instantly and repeatably.</summary>
public sealed class SimClock : IClock
{
    private readonly CancellationTokenSource stopper = new();

    public long NowMs { get; private set; } = 1_000_000;
    public long DeadlineMs { get; set; } = long.MaxValue;
    public CancellationToken Token => stopper.Token;

    public void Sleep(int ms)
    {
        NowMs += ms;
        if (NowMs > DeadlineMs) stopper.Cancel();
    }
}

/// <summary>
/// A drawn stand-in for the game: character list, a two-page character
/// creation, message boxes and a loading screen. It reacts to clicks and keys
/// the way the real screens would, so the retry loop can be exercised without
/// the game and without touching the real mouse.
/// </summary>
public sealed class FakeGame : IGameSurface
{
    private enum Page { List, Races, Naming, Loading }

    public const string LockText = "That choice is not open to new characters at the moment. Please try again later.";
    public const string TakenText = "That name is already in use.";

    private readonly SimClock clock;
    private Page page = Page.List;
    private string? message;
    private Action? pending;
    private long pendingAt;
    private (double X, double Y)? hover;
    private bool nameFocused;

    public int W { get; }
    public int H { get; }

    /// <summary>Answers to Finish, in order: "locked", "taken", "silent", "open". Runs out = "locked".</summary>
    public Queue<string> Replies { get; } = new();

    public int Characters { get; private set; } = 2;
    public List<string> Created { get; } = new();
    public string Camp { get; private set; } = "other";
    public string Name { get; private set; } = "";
    public int FinishClicks { get; private set; }
    public int Clicks { get; private set; }

    /// <summary>The Wanted button ignores clicks (to test the safety stop).</summary>
    public bool WantedStuck { get; set; }

    /// <summary>The capture comes back black (to test "not on the character list").</summary>
    public bool Black { get; set; }

    /// <summary>Wanted silently falls back to Other when moving to the naming page.</summary>
    public bool WantedDrops { get; set; }

    /// <summary>Something in the character-list area changes on every picture, like an animated background.</summary>
    public bool Flicker { get; set; }

    /// <summary>After this many clicks another window takes the foreground, until the runner asks for the game back.</summary>
    public int LoseFocusAfterClicks { get; set; } = -1;

    private bool focusLost;
    private bool flickerPhase;

    public bool InFront => !focusLost;

    public FakeGame(SimClock clock, int width, int height)
    {
        this.clock = clock;
        W = width;
        H = height;
    }

    // ---- layout, in pixels -------------------------------------------------

    private RectangleF Centered(float cx, float cy, float w, float h) => new(cx - w / 2, cy - h / 2, w, h);

    private RectangleF Box(string name)
    {
        float u = H;
        return name switch
        {
            "create" => Centered(W - 0.20f * u, 0.90f * u, 0.26f * u, 0.05f * u),
            "other" => Centered(0.10f * u, 0.25f * u, 0.09f * u, 0.09f * u),
            "wanted" => Centered(0.10f * u, 0.40f * u, 0.09f * u, 0.09f * u),
            "next" => Centered(W / 2f, 0.92f * u, 0.20f * u, 0.05f * u),
            "back" => Centered(0.14f * u, 0.92f * u, 0.18f * u, 0.05f * u),
            "name" => Centered(W / 2f, 0.86f * u, 0.30f * u, 0.045f * u),
            "finish" => Centered(W - 0.16f * u, 0.92f * u, 0.20f * u, 0.05f * u),
            "ok" => Centered(W / 2f, 0.555f * u, 0.16f * u, 0.045f * u),
            "message" => Centered(W / 2f, 0.50f * u, 0.70f * u, 0.22f * u),
            _ => throw new ArgumentException(name),
        };
    }

    /// <summary>Centre of a named control as fractions of the window, for scripted clicks.</summary>
    public (double Fx, double Fy) Spot(string name)
    {
        RectangleF r = Box(name);
        return ((r.X + r.Width / 2) / W, (r.Y + r.Height / 2) / H);
    }

    public void Hover(double fx, double fy) => hover = (fx, fy);

    public void StartOn(string where)
    {
        page = where switch { "naming" => Page.Naming, "races" => Page.Races, _ => Page.List };
        message = where == "message" ? LockText : null;
        if (where == "message") page = Page.Naming;
    }

    // ---- behaviour ---------------------------------------------------------

    private void Tick()
    {
        if (pending != null && clock.NowMs >= pendingAt)
        {
            Action run = pending;
            pending = null;
            run();
        }
    }

    private void After(int ms, Action action)
    {
        pending = action;
        pendingAt = clock.NowMs + ms;
    }

    public bool Attach() => true;

    public bool Ready(out string why)
    {
        why = "";
        focusLost = false; // like bringing the game window back to the front
        return true;
    }

    public int IdleMs => 60_000;

    public void Click(double fx, double fy)
    {
        Tick();
        if (focusLost) return; // the click lands on whatever window is in front instead
        Clicks++;
        if (Clicks == LoseFocusAfterClicks) focusLost = true; // this click still arrives; then the foreground is gone
        hover = null; // the runner puts the mouse back after each click
        var p = new PointF((float)(fx * W), (float)(fy * H));

        if (message != null)
        {
            if (Box("ok").Contains(p)) message = null;
            return;
        }
        if (pending != null) return; // mid-transition: the screen is not listening

        switch (page)
        {
            case Page.List:
                if (Box("create").Contains(p))
                    After(500, () => { page = Page.Races; Camp = "other"; Name = ""; nameFocused = false; });
                break;

            case Page.Races:
                if (Box("other").Contains(p)) Camp = "other";
                else if (Box("wanted").Contains(p)) { if (!WantedStuck) Camp = "wanted"; }
                else if (Box("next").Contains(p)) After(300, () => { page = Page.Naming; if (WantedDrops) Camp = "other"; });
                else if (Box("back").Contains(p)) After(300, () => page = Page.List);
                break;

            case Page.Naming:
                if (Box("name").Contains(p)) nameFocused = true;
                else if (Box("other").Contains(p)) Camp = "other";
                else if (Box("wanted").Contains(p)) { if (!WantedStuck && !WantedDrops) Camp = "wanted"; }
                else if (Box("back").Contains(p)) After(300, () => page = Page.List);
                else if (Box("finish").Contains(p)) Finish();
                break;
        }
    }

    private void Finish()
    {
        FinishClicks++;
        nameFocused = false;
        if (Name.Length < 2)
        {
            After(400, () => message = "Enter a name for your character.");
            return;
        }
        string reply = Replies.Count > 0 ? Replies.Dequeue() : "locked";
        if (Camp != "wanted") reply = "open"; // the lock only applies to Wanted
        switch (reply)
        {
            case "locked":
                After(600, () => message = LockText);
                break;
            case "taken":
                After(600, () => message = TakenText);
                break;
            case "silent": // loads, then drops back to the list without a new character
                page = Page.Loading;
                After(1500, () => page = Page.List);
                break;
            default:
                string made = $"{Camp}:{Name}";
                page = Page.Loading;
                After(1500, () => { page = Page.List; Characters++; Created.Add(made); });
                break;
        }
    }

    public void Key(int vk)
    {
        Tick();
        if (focusLost) return;
        switch (vk)
        {
            case 0x1B: // Escape
                if (message != null) message = null;
                else if (page is Page.Races or Page.Naming && pending == null) After(300, () => page = Page.List);
                break;
            case 0x0D: // Enter
                if (message != null) message = null;
                break;
            case 0x08: // Backspace
                if (page == Page.Naming && nameFocused && Name.Length > 0) Name = Name[..^1];
                break;
        }
    }

    public void Text(string text)
    {
        Tick();
        if (focusLost) return;
        if (page == Page.Naming && nameFocused && message == null) Name += text;
    }

    public Frame? Capture()
    {
        Tick();
        if (focusLost) return null; // the real window refuses to look when it isn't in front
        flickerPhase = !flickerPhase;
        using Bitmap picture = Render();
        return Frame.FromBitmap(picture, clock.NowMs);
    }

    // ---- drawing -----------------------------------------------------------

    private bool IsHot(RectangleF r) => hover is { } h && r.Contains((float)(h.X * W), (float)(h.Y * H));

    private Bitmap Render()
    {
        var picture = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        using Graphics g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        float u = H;

        if (Black) // a blocked capture (exclusive fullscreen) is pure black
        {
            g.Clear(Color.Black);
            return picture;
        }
        if (page == Page.Loading) // a loading screen is dark, but it is a real picture
        {
            g.Clear(Color.FromArgb(4, 4, 6));
            return picture;
        }

        using (var sky = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(30, 34, 48), Color.FromArgb(74, 52, 40), 90f))
            g.FillRectangle(sky, 0, 0, W, H);
        using (var figure = new SolidBrush(Color.FromArgb(96, 84, 72)))
            g.FillEllipse(figure, W / 2f - 0.16f * u, 0.22f * u, 0.32f * u, 0.50f * u);

        switch (page)
        {
            case Page.List:
                using (var panel = new SolidBrush(Color.FromArgb(22, 22, 28)))
                    g.FillRectangle(panel, W - 0.36f * u, 0.10f * u, 0.32f * u, 0.74f * u);
                for (int i = 0; i < Characters; i++)
                {
                    var row = new RectangleF(W - 0.35f * u, (0.115f + i * 0.08f) * u, 0.30f * u, 0.065f * u);
                    using var fill = new SolidBrush(i == Characters - 1 ? Color.FromArgb(110, 90, 40) : Color.FromArgb(52, 52, 64));
                    g.FillRectangle(fill, row);
                    DrawText(g, $"Character {i + 1}", row, Color.White, 0.022f * u);
                }
                if (Flicker) // a torch inside the list area that is different on every picture
                {
                    using var torch = new SolidBrush(flickerPhase ? Color.FromArgb(250, 190, 70) : Color.FromArgb(90, 40, 20));
                    g.FillRectangle(torch, W - 0.33f * u, 0.70f * u, 0.06f * u, 0.04f * u);
                }
                DrawButton(g, Box("create"), "Create New Character");
                break;

            case Page.Races:
                DrawRace(g, Box("other"), "O", Color.FromArgb(40, 60, 130), Camp == "other");
                DrawRace(g, Box("wanted"), "W", Color.FromArgb(120, 34, 30), Camp == "wanted");
                DrawButton(g, Box("next"), "Next");
                DrawButton(g, Box("back"), "Back");
                break;

            case Page.Naming:
                // the race buttons stay on screen while naming, as in a one-page creation screen
                DrawRace(g, Box("other"), "O", Color.FromArgb(40, 60, 130), Camp == "other");
                DrawRace(g, Box("wanted"), "W", Color.FromArgb(120, 34, 30), Camp == "wanted");
                RectangleF box = Box("name");
                using (var field = new SolidBrush(Color.FromArgb(12, 12, 16)))
                    g.FillRectangle(field, box);
                using (var edge = new Pen(Color.FromArgb(150, 150, 160), 0.003f * u))
                    g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
                DrawText(g, Name, box, Color.White, 0.024f * u);
                DrawButton(g, Box("finish"), "Finish");
                DrawButton(g, Box("back"), "Back");
                break;
        }

        if (message != null)
        {
            RectangleF frame = Box("message");
            using (var fill = new SolidBrush(Color.FromArgb(16, 14, 14)))
                g.FillRectangle(fill, frame);
            using (var edge = new Pen(Color.FromArgb(170, 150, 90), 0.004f * u))
                g.DrawRectangle(edge, frame.X, frame.Y, frame.Width, frame.Height);
            var textArea = new RectangleF(frame.X + 0.02f * u, 0.41f * u, frame.Width - 0.04f * u, 0.11f * u);
            DrawText(g, message, textArea, Color.FromArgb(255, 210, 60), 0.021f * u);
            DrawButton(g, Box("ok"), "Okay");
        }
        return picture;
    }

    private void DrawButton(Graphics g, RectangleF r, string text)
    {
        float u = H;
        using (var fill = new SolidBrush(IsHot(r) ? Color.FromArgb(118, 44, 38) : Color.FromArgb(78, 22, 20)))
            g.FillRectangle(fill, r);
        using (var edge = new Pen(Color.FromArgb(200, 170, 60), 0.004f * u))
            g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
        DrawText(g, text, r, Color.FromArgb(255, 210, 60), 0.022f * u);
    }

    private void DrawRace(Graphics g, RectangleF r, string letter, Color colour, bool chosen)
    {
        float u = H;
        Color shade = chosen ? ControlPaint.Light(colour, 0.9f) : colour;
        if (IsHot(r)) shade = ControlPaint.Light(shade, 0.3f);
        using (var fill = new SolidBrush(shade))
            g.FillRectangle(fill, r);
        using (var edge = new Pen(chosen ? Color.Gold : Color.FromArgb(60, 60, 60), (chosen ? 0.008f : 0.004f) * u))
            g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
        DrawText(g, letter, r, Color.White, 0.05f * u);
    }

    private static void DrawText(Graphics g, string text, RectangleF area, Color colour, float pixelSize)
    {
        using var font = new Font("Segoe UI", Math.Max(6f, pixelSize), FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(colour);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, brush, area, format);
    }
}
