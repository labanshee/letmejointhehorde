namespace Latchkey.App;

/// <summary>
/// Arithmetic between screen pixels and the fractions of the game's picture
/// that the core library works in. No windows, no input: plain numbers.
/// </summary>
public static class Geometry
{
    /// <summary>Extra pixels added around the tool's own windows when reporting what they cover.</summary>
    public const int CoverMargin = 2;

    /// <summary>A screen pixel as fractions (0..1) of the game's picture area; outside the area the result is outside 0..1.</summary>
    public static (double Fx, double Fy) ToFractions(Rectangle client, Point screen) =>
        ((screen.X - client.Left + 0.5) / client.Width, (screen.Y - client.Top + 0.5) / client.Height);

    /// <summary>The screen pixel at the given fractions of the game's picture area, always inside it.</summary>
    public static Point FromFractions(Rectangle client, double fx, double fy) => new(
        client.Left + Math.Clamp((int)Math.Floor(fx * client.Width), 0, Math.Max(0, client.Width - 1)),
        client.Top + Math.Clamp((int)Math.Floor(fy * client.Height), 0, Math.Max(0, client.Height - 1)));

    /// <summary>The parts of the game's picture hidden by the given windows (screen pixels), as fractions.</summary>
    public static List<RectangleF> Covered(Rectangle client, IEnumerable<Rectangle> windows)
    {
        var covered = new List<RectangleF>();
        if (client.Width <= 0 || client.Height <= 0) return covered;
        foreach (Rectangle window in windows)
        {
            if (window.Width <= 0 || window.Height <= 0) continue;
            Rectangle hidden = Rectangle.Intersect(Rectangle.Inflate(window, CoverMargin, CoverMargin), client);
            if (hidden.Width <= 0 || hidden.Height <= 0) continue;
            covered.Add(RectangleF.FromLTRB(
                (hidden.Left - client.Left) / (float)client.Width, (hidden.Top - client.Top) / (float)client.Height,
                (hidden.Right - client.Left) / (float)client.Width, (hidden.Bottom - client.Top) / (float)client.Height));
        }
        return covered;
    }
}

/// <summary>Where to put the tool's own things so they stay off what the tool reads.</summary>
public static class Placement
{
    /// <summary>
    /// A place for a floating bar on the game's picture area that touches none
    /// of the rectangles to avoid. Tried in this order: along the top edge,
    /// along the bottom edge, then rows further in (each from the middle
    /// outwards); then just outside the picture area if that is still on the
    /// screen; and if nothing is free, the place that overlaps least
    /// ('clear' is then false).
    /// </summary>
    public static Rectangle PlaceBar(Rectangle area, Size bar, IReadOnlyList<Rectangle> avoid, Rectangle screen, out bool clear)
    {
        clear = true;
        int w = Math.Min(bar.Width, area.Width), h = Math.Min(bar.Height, area.Height);
        if (w <= 0 || h <= 0) { clear = false; return new Rectangle(area.Location, new Size(Math.Max(0, w), Math.Max(0, h))); }
        int step = Math.Max(4, area.Height / 135);

        var ys = new List<int> { area.Top, area.Bottom - h };
        for (int k = 1; area.Top + k * step < area.Bottom - h - k * step; k++)
        {
            ys.Add(area.Top + k * step);
            ys.Add(area.Bottom - h - k * step);
        }
        int middle = area.Left + (area.Width - w) / 2;
        var xs = new List<int> { middle };
        for (int k = 1; middle - k * step >= area.Left || middle + k * step <= area.Right - w; k++)
        {
            if (middle - k * step >= area.Left) xs.Add(middle - k * step);
            if (middle + k * step <= area.Right - w) xs.Add(middle + k * step);
        }
        xs.Add(area.Left);
        xs.Add(area.Right - w);

        long least = long.MaxValue;
        var leastAt = new Rectangle(middle, area.Top, w, h);
        foreach (int y in ys)
        {
            foreach (int x in xs)
            {
                var spot = new Rectangle(x, y, w, h);
                long overlap = 0;
                foreach (Rectangle a in avoid)
                {
                    Rectangle both = Rectangle.Intersect(spot, a);
                    if (both.Width > 0 && both.Height > 0) overlap += (long)both.Width * both.Height;
                }
                if (overlap == 0) return spot;
                if (overlap < least) { least = overlap; leastAt = spot; }
            }
        }

        // nothing free on the picture: next to it, if the screen has room there
        Rectangle[] outside =
        {
            new(middle, area.Top - h, w, h), new(middle, area.Bottom, w, h),
            new(area.Left - w, area.Top, w, h), new(area.Right, area.Top, w, h),
        };
        foreach (Rectangle spot in outside)
            if (screen.Contains(spot)) return spot;

        clear = false;
        return leastAt;
    }

    /// <summary>
    /// Where the mouse is left after a click: the spot on the game's picture
    /// that is furthest from everything the tool reads and from the picture's
    /// edges. It is the same spot every time, so whatever the game shows under
    /// a resting mouse there is always the same.
    /// </summary>
    public static Point RestPoint(Rectangle area, IReadOnlyList<Rectangle> avoid)
    {
        var centre = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
        if (area.Width < 8 || area.Height < 8) return centre;
        const int columns = 48;
        int rows = Math.Clamp(columns * area.Height / area.Width, 8, 96);
        double best = -1, bestFromCentre = double.MaxValue;
        Point bestAt = centre;
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                var p = new Point(area.Left + (int)((column + 0.5) * area.Width / columns), area.Top + (int)((row + 0.5) * area.Height / rows));
                double room = Math.Min(Math.Min(p.X - area.Left, area.Right - p.X), Math.Min(p.Y - area.Top, area.Bottom - p.Y));
                foreach (Rectangle a in avoid)
                {
                    double dx = Math.Max(Math.Max(a.Left - p.X, p.X - a.Right), 0), dy = Math.Max(Math.Max(a.Top - p.Y, p.Y - a.Bottom), 0);
                    room = Math.Min(room, Math.Sqrt(dx * dx + dy * dy));
                    if (room <= 0) break;
                }
                double fromCentre = Math.Abs(p.X - centre.X) + Math.Abs(p.Y - centre.Y);
                if (room > best + 0.5 || (Math.Abs(room - best) <= 0.5 && fromCentre < bestFromCentre))
                {
                    best = room;
                    bestFromCentre = fromCentre;
                    bestAt = p;
                }
            }
        }
        return bestAt;
    }
}

/// <summary>The path the mouse takes to a target: a slightly curved line, slow at both ends.</summary>
public static class HumanPath
{
    public const int StepMs = 16, MinMs = 130, MaxMs = 650;

    /// <summary>Points to visit in order, each with the wait after it. The last point is exactly the target.</summary>
    public static List<(Point At, int WaitMs)> Points(Point from, Point to, Random random)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, distance = Math.Sqrt(dx * dx + dy * dy);
        var path = new List<(Point, int)>();
        if (distance < 2)
        {
            path.Add((to, StepMs));
            return path;
        }
        int duration = (int)Math.Clamp(150 + distance * 0.4 + random.Next(-30, 61), MinMs, MaxMs);
        int steps = Math.Clamp(duration / StepMs, 6, 40);
        double bend = (random.NextDouble() * 2 - 1) * 0.12 * distance;       // how far the middle of the path swings sideways
        double mx = (from.X + to.X) / 2.0 - dy / distance * bend, my = (from.Y + to.Y) / 2.0 + dx / distance * bend;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            double e = t * t * (3 - 2 * t);                                   // slow start, slow finish
            double x = (1 - e) * (1 - e) * from.X + 2 * (1 - e) * e * mx + e * e * to.X;
            double y = (1 - e) * (1 - e) * from.Y + 2 * (1 - e) * e * my + e * e * to.Y;
            path.Add((i == steps ? to : new Point((int)Math.Round(x), (int)Math.Round(y)), StepMs));
        }
        return path;
    }
}

/// <summary>
/// Works out how long the person has left mouse and keyboard alone. Windows
/// only reports the time of the last input of any kind, and the tool's own
/// clicks and keys count as input there; so the tool says when it sent
/// something, and input seen at that time is not taken to be the person's.
/// Times are Windows ticks (32-bit milliseconds, which wrap around).
/// </summary>
public sealed class IdleTracker
{
    /// <summary>Input reported up to this long after the tool's own is taken to be the tool's.</summary>
    public const int SlackMs = 60;

    private readonly object gate = new();
    private bool started, sentAny;
    private uint personLast, ownLast;

    /// <summary>Call just before sending input, with the last-input tick Windows reports at that moment.</summary>
    public void BeforeOwnInput(uint lastInputTick)
    {
        lock (gate) Observe(lastInputTick);
    }

    /// <summary>Call right after sending input, with the current tick.</summary>
    public void AfterOwnInput(uint nowTick)
    {
        lock (gate) { ownLast = nowTick; sentAny = true; }
    }

    /// <summary>Milliseconds since the person's last input, as far as can be told.</summary>
    public int IdleMs(uint nowTick, uint lastInputTick)
    {
        lock (gate)
        {
            Observe(lastInputTick);
            int idle = unchecked((int)(nowTick - personLast));
            return idle < 0 ? 0 : idle;
        }
    }

    private void Observe(uint lastInputTick)
    {
        if (!started)
        {
            started = true;
            personLast = lastInputTick;
            return;
        }
        bool own = sentAny && unchecked((int)(lastInputTick - ownLast)) <= SlackMs;
        if (!own && unchecked((int)(lastInputTick - personLast)) > 0) personLast = lastInputTick;
    }
}

/// <summary>
/// The last few pictures of the game taken during setup, so that a click can
/// be handed to the setup session together with what the game looked like
/// shortly before it.
/// </summary>
public sealed class FrameShelf
{
    /// <summary>How many pictures are kept, and how old (before a click) one may be to still count as "shortly before".</summary>
    public const int Keep = 6, MaxAgeMs = 2500;

    private readonly object gate = new();
    private readonly List<Frame> frames = new();
    private int generation;

    /// <summary>Goes up every time Reset is called.</summary>
    public int Generation { get { lock (gate) return generation; } }

    public int Count { get { lock (gate) return frames.Count; } }

    public void Add(Frame frame)
    {
        lock (gate)
        {
            frames.Add(frame);
            while (frames.Count > Keep) frames.RemoveAt(0);
        }
    }

    /// <summary>Forgets the pictures (the game went out of sight).</summary>
    public void Clear()
    {
        lock (gate) frames.Clear();
    }

    /// <summary>Forgets the pictures because what covers the game has changed; older snapshots are then no longer valid either.</summary>
    public void Reset()
    {
        lock (gate) { frames.Clear(); generation++; }
    }

    /// <summary>
    /// The pictures finished strictly before the given moment and not more
    /// than MaxAgeMs before it, oldest first. "Strictly" because the clock
    /// moves in steps: a picture stamped with the same tick as a click could
    /// have been finished just after it.
    /// </summary>
    public List<Frame> Before(long timeMs, out int generationNow)
    {
        lock (gate)
        {
            generationNow = generation;
            return frames.Where(f => f.TakenMs < timeMs && f.TakenMs >= timeMs - MaxAgeMs).ToList();
        }
    }
}

/// <summary>Chooses the game's window among the open windows without guessing.</summary>
public static class GamePick
{
    public readonly record struct Candidate(long Window, string ProcessName, string Title);

    /// <summary>
    /// The window to use, or 0 with the reason in 'problem'. A window already
    /// in use is kept while it is still there. One matching window is taken.
    /// Of several, the one whose title is exactly the remembered one is taken
    /// if there is exactly one such; otherwise none.
    /// </summary>
    public static long Choose(IReadOnlyList<Candidate> open, string processName, string rememberedTitle, long current, out string problem)
    {
        problem = "";
        if (string.IsNullOrEmpty(processName))
        {
            problem = "No game has been chosen yet.";
            return 0;
        }
        List<Candidate> matches = open.Where(c => string.Equals(c.ProcessName, processName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            problem = $"The game is not running: no window of \"{processName}\" was found.";
            return 0;
        }
        if (current != 0 && matches.Any(c => c.Window == current)) return current;
        if (matches.Count == 1) return matches[0].Window;
        List<Candidate> sameTitle = matches.Where(c => rememberedTitle.Length > 0 && c.Title == rememberedTitle).ToList();
        if (sameTitle.Count == 1) return sameTitle[0].Window;
        problem = $"\"{processName}\" has {matches.Count} windows open and Latchkey will not guess. Select the right one in the list and choose it again.";
        return 0;
    }
}

/// <summary>The alarm sound, made from arithmetic so that no sound file has to be shipped.</summary>
public static class AlarmSound
{
    public const int SampleRate = 22050;
    /// <summary>One round of the alarm: beeps of BeepMs at alternating pitches with GapMs between, then RestMs of silence.</summary>
    public const int Beeps = 4, BeepMs = 170, GapMs = 60, RestMs = 420;
    public const double LowHz = 880, HighHz = 1320, Loudness = 0.92;

    /// <summary>A complete WAV file (16-bit, one channel) holding one round, made to be played in a loop.</summary>
    public static byte[] BuildWav()
    {
        int beep = SampleRate * BeepMs / 1000, gap = SampleRate * GapMs / 1000, rest = SampleRate * RestMs / 1000;
        int total = Beeps * (beep + gap) + rest, fade = SampleRate * 6 / 1000;
        var samples = new short[total];
        for (int b = 0; b < Beeps; b++)
        {
            double hz = b % 2 == 0 ? LowHz : HighHz;
            int start = b * (beep + gap);
            for (int i = 0; i < beep; i++)
            {
                double edge = Math.Min(1.0, Math.Min(i, beep - 1 - i) / (double)fade);   // no click at either end
                double wave = Math.Sin(2 * Math.PI * hz * i / SampleRate) + 0.35 * Math.Sin(2 * Math.PI * 3 * hz * i / SampleRate);
                samples[start + i] = (short)(Math.Clamp(wave, -1, 1) * edge * Loudness * short.MaxValue);
            }
        }
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            int dataBytes = total * 2;
            w.Write("RIFF"u8); w.Write(36 + dataBytes); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(SampleRate); w.Write(SampleRate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(dataBytes);
            foreach (short s in samples) w.Write(s);
        }
        return stream.ToArray();
    }
}
