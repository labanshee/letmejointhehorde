using System.Globalization;

namespace Latchkey;

public enum ScreenKind
{
    /// <summary>The picture is completely black: the game is in a display mode that cannot be captured.</summary>
    Black,
    CharacterList,
    /// <summary>A character creation page; Sight.Page says which.</summary>
    Creation,
    /// <summary>A message box showing the "unavailable" message recorded in setup.</summary>
    MessageUnavailable,
    /// <summary>A message box showing something else.</summary>
    MessageOther,
    /// <summary>None of the recorded things is on screen.</summary>
    Unknown,
}

/// <summary>How well one recorded element was found in a picture.</summary>
public sealed class MarkScore
{
    public string Role { get; init; } = "";
    public string Label { get; init; } = "";
    /// <summary>Likeness found, -1..1.</summary>
    public double Score { get; init; }
    /// <summary>Likeness needed to count as on screen.</summary>
    public double Needed { get; init; }
    public bool Visible { get; init; }
    /// <summary>Where it was found (or looked for), as fractions of the picture.</summary>
    public double Fx { get; init; }
    public double Fy { get; init; }
}

/// <summary>What the tool sees in one picture.</summary>
public sealed class Sight
{
    public ScreenKind Screen { get; init; }
    /// <summary>For Creation: the page number (1, 2, ...). Otherwise 0.</summary>
    public int Page { get; init; }
    public IReadOnlyList<MarkScore> Scores { get; init; } = Array.Empty<MarkScore>();
    /// <summary>The race button is on screen.</summary>
    public bool ChoiceVisible { get; init; }
    /// <summary>Only meaningful when ChoiceVisible.</summary>
    public bool ChoiceSelected { get; init; }
    /// <summary>0 = exactly the selected look, 1 = exactly the unselected look. Only meaningful when ChoiceVisible.</summary>
    public double ChoiceRatio { get; init; }
    /// <summary>The class button is on screen.</summary>
    public bool ClassVisible { get; init; }
    /// <summary>Only meaningful when ClassVisible.</summary>
    public bool ClassSelected { get; init; }
    /// <summary>As ChoiceRatio, for the class. Only meaningful when ClassVisible.</summary>
    public double ClassRatio { get; init; }
    /// <summary>For message boxes: likeness of the text to the recorded "unavailable" message.</summary>
    public double MessageLikeness { get; init; }
    /// <summary>One line with the screen and all numbers, for logs and displays.</summary>
    public string Summary { get; init; } = "";
    public override string ToString() => Summary;
}

/// <summary>One screen rectangle the tool reads while running.</summary>
public sealed class ReadArea
{
    /// <summary>Label of the recorded element, "message" or "character list".</summary>
    public string Element { get; init; } = "";
    public Rectangle Rect { get; init; }
}

internal struct Hit
{
    public double Score;   // what counts: the lower of Whole and Part
    public double Whole, Part;
    public int Cx, Cy;     // grid position of the centre where it matched best
    public char Anchor;    // 'L', 'C' or 'R'
    public double Wu;      // picture width in grid cells
    public double Fx => (Cx + 0.5) / Wu;
    public double Fy => (Cy + 0.5) / Tuning.Grid;
}

internal struct ChoiceRead
{
    public Hit Hit;
    public bool Visible, Selected, Unselected;
    public double Ratio, DistSelected, DistUnselected;
    public string Numbers => string.Create(CultureInfo.InvariantCulture,
        $"likeness {Hit.Score:F2} (needs {Tuning.ChoiceVisibleMin:F2} to be visible), ratio {Ratio:F2} (selected <= {Tuning.ChoiceSelectedMax:F2}, unselected >= {Tuning.ChoiceUnselectedMin:F2}), distance to selected look {DistSelected:F1}, to unselected look {DistUnselected:F1}");
}

/// <summary>Looks at pictures. Clicks nothing.</summary>
public static class Eyes
{
    /// <summary>Says what the tool sees in one picture of the game.</summary>
    public static Sight Look(SavedSetup setup, Frame picture) => LookInside(setup, picture).Sight;

    // ---- where a recorded position may be in a window of another shape -----

    internal static List<(double X, char Anchor)> Places(double setupWidth, double width, double x)
    {
        var places = new List<(double, char)> { (x, 'L') };
        if (Math.Abs(width - setupWidth) >= 1.0)
        {
            places.Add((width - (setupWidth - x), 'R'));
            places.Add((width / 2 + (x - setupWidth / 2), 'C'));
        }
        return places;
    }

    internal static Hit Find(SavedSetup setup, Mark mark, Frame f) => Find(setup, mark, f, mark.PatchBytes, null);

    private static Hit Find(SavedSetup setup, Mark mark, Frame f, byte[] first, byte[]? second)
    {
        double wu = Px.WidthUnits(f);
        int m = Tuning.Shift, pw = mark.PatchW, ph = mark.PatchH;
        int cy = (int)Math.Round(mark.Y);
        var best = new Hit { Score = -2, Cx = (int)Math.Round(mark.X), Cy = cy, Anchor = 'L', Wu = wu };
        foreach ((double x, char anchor) in Places(setup.SetupWidth, wu, mark.X))
        {
            int cx = (int)Math.Round(x);
            if (cx + pw / 2 < 0 || cx - pw / 2 > wu) continue;
            int ww = pw + 2 * m;
            byte[] win = Px.Extract(f, cx - pw / 2 - m, cy - ph / 2 - m, ww, ph + 2 * m);
            for (int dy = 0; dy <= 2 * m; dy++)
            {
                for (int dx = 0; dx <= 2 * m; dx++)
                {
                    double whole = Px.Likeness(first, pw, ph, win, ww, dx, dy), part = 1, score = whole;
                    if (second != null) score = whole = Math.Max(whole, Px.Likeness(second, pw, ph, win, ww, dx, dy));
                    else if (whole > best.Score)
                    {
                        // a plain button must also agree in every part, not just as a whole
                        part = Px.WeakestPart(first, pw, ph, win, ww, dx, dy);
                        score = Math.Min(whole, part);
                    }
                    if (score > best.Score + 1e-9)
                        best = new Hit { Score = score, Whole = whole, Part = part, Cx = cx + dx - m, Cy = cy + dy - m, Anchor = anchor, Wu = wu };
                }
            }
        }
        if (best.Score < -1) best.Score = 0;
        return best;
    }

    /// <summary>Reads the race button: is it on screen, and is it selected?</summary>
    internal static ChoiceRead ReadChoice(SavedSetup setup, Frame f) => ReadChoice(setup, setup.ChoiceMark, f);

    /// <summary>Reads a button that has a selected and an unselected look (the race or the class).</summary>
    internal static ChoiceRead ReadChoice(SavedSetup setup, Mark choice, Frame f)
    {
        Hit hit = Find(setup, choice, f, choice.PatchBytes, choice.SelectedBytes);
        byte[] now = Px.Patch(f, hit.Cx, hit.Cy, choice.PatchW, choice.PatchH);
        double ds = Px.Difference(choice.SelectedBytes, choice.PatchW, choice.PatchH, now, choice.PatchW, 0, 0, choice.MaskBytes);
        double du = Px.Difference(choice.PatchBytes, choice.PatchW, choice.PatchH, now, choice.PatchW, 0, 0, choice.MaskBytes);
        double ratio = ds + du < 1e-6 ? 0.5 : ds / (ds + du);
        bool visible = hit.Score >= Tuning.ChoiceVisibleMin;
        return new ChoiceRead
        {
            Hit = hit,
            Visible = visible,
            Ratio = ratio,
            DistSelected = ds,
            DistUnselected = du,
            Selected = visible && ratio <= Tuning.ChoiceSelectedMax,
            Unselected = visible && ratio >= Tuning.ChoiceUnselectedMin,
        };
    }

    /// <summary>Likeness of the message text at a found OK button to the remembered "unavailable" message.</summary>
    internal static double MessageLikeness(SavedSetup setup, Frame f, Hit ok)
    {
        Area area = setup.Message!;
        Mark okMark = setup.Ok!;
        // the OK button has already been lined up, so the text can only be off by a cell
        int w = area.W, h = area.H, m = Tuning.MessageShift;
        int x0 = ok.Cx + (int)Math.Round(area.X), y0 = ok.Cy + (int)Math.Round(area.Y);
        // leave out the frame of the box and the OK button: only the text should speak
        var skip = new byte[w * h];
        int inset = Math.Min(Tuning.MessageInset, Math.Min(w, h) / 4);
        int okLeft = -(int)Math.Round(area.X) - okMark.PatchW / 2 - 3, okTop = -(int)Math.Round(area.Y) - okMark.PatchH / 2 - 3;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool edge = x < inset || y < inset || x >= w - inset || y >= h - inset;
                bool button = x >= okLeft && x < okLeft + okMark.PatchW + 6 && y >= okTop && y < okTop + okMark.PatchH + 6;
                if (edge || button) skip[y * w + x] = 1;
            }
        int ww = w + 2 * m;
        byte[] win = Px.Extract(f, x0 - m, y0 - m, ww, h + 2 * m);
        double best = -1;
        for (int dy = 0; dy <= 2 * m; dy++)
            for (int dx = 0; dx <= 2 * m; dx++)
                best = Math.Max(best, Px.Likeness(area.Bytes, w, h, win, ww, dx, dy, skip));
        return best;
    }

    internal sealed class Inside
    {
        public Sight Sight = new();
        public Hit OkHit, OpenHit;
        public ChoiceRead Choice, Class;
        public Dictionary<Mark, Hit> Hits = new();
    }

    internal static Inside LookInside(SavedSetup setup, Frame f)
    {
        var inside = new Inside();
        if (Px.IsBlack(f))
        {
            inside.Sight = new Sight { Screen = ScreenKind.Black, Summary = "Black (the picture is completely black)" };
            return inside;
        }

        var scores = new List<MarkScore>();
        var text = new System.Text.StringBuilder();
        ChoiceRead choice = default, klass = default;
        foreach (Mark mark in setup.AllMarks())
        {
            Hit hit;
            double needed;
            if (mark.TwoLooks)
            {
                ChoiceRead read = ReadChoice(setup, mark, f);
                if (mark.Role == Role.Class) klass = read; else choice = read;
                hit = read.Hit;
                needed = Tuning.ChoiceVisibleMin;
            }
            else
            {
                hit = Find(setup, mark, f);
                needed = Tuning.ButtonMin;
            }
            inside.Hits[mark] = hit;
            scores.Add(new MarkScore { Role = mark.Role, Label = mark.Label, Score = hit.Score, Needed = needed, Visible = hit.Score >= needed, Fx = hit.Fx, Fy = hit.Fy });
            text.Append(CultureInfo.InvariantCulture, $"{(text.Length > 0 ? ", " : "")}{mark.Label} {hit.Score:F2}");
        }
        inside.Choice = choice;
        inside.Class = klass;
        if (choice.Visible) text.Append(CultureInfo.InvariantCulture, $"; race ratio {choice.Ratio:F2} = {(choice.Selected ? "selected" : choice.Unselected ? "not selected" : "unclear")}");
        if (klass.Visible) text.Append(CultureInfo.InvariantCulture, $"; class ratio {klass.Ratio:F2} = {(klass.Selected ? "selected" : klass.Unselected ? "not selected" : "unclear")}");

        bool Seen(Mark m) => inside.Hits[m].Score >= (m.TwoLooks ? Tuning.ChoiceVisibleMin : Tuning.ButtonMin);

        ScreenKind kind;
        int page = 0;
        double messageLikeness = 0;
        inside.OkHit = inside.Hits[setup.Ok!];
        inside.OpenHit = inside.Hits[setup.Open];
        if (Seen(setup.Ok!))
        {
            messageLikeness = MessageLikeness(setup, f, inside.OkHit);
            kind = messageLikeness >= Tuning.MessageSameMin ? ScreenKind.MessageUnavailable : ScreenKind.MessageOther;
            text.Append(CultureInfo.InvariantCulture, $"; message text likeness {messageLikeness:F2} (needs {Tuning.MessageSameMin:F2})");
        }
        else if (Seen(setup.Open))
        {
            kind = ScreenKind.CharacterList;
        }
        else
        {
            // a creation page is any picture showing something recorded on one;
            // the page is the one with most of its own buttons showing
            int bestCount = 0;
            bool any = false;
            foreach (Mark m in setup.Steps.Skip(1).Concat(setup.Back))
                if (Seen(m)) any = true;
            int pages = setup.Steps.Max(m => m.Page);
            for (int p = 1; p <= pages; p++)
            {
                int count = setup.Steps.Count(m => m.Page == p && !m.TwoLooks && Seen(m));
                if (count > 0 && count >= bestCount) { bestCount = count; page = p; }
            }
            if (page == 0 && any) page = choice.Visible ? setup.ChoiceMark.Page : Math.Max(1, pages);
            kind = any ? ScreenKind.Creation : ScreenKind.Unknown;
        }

        string name = kind == ScreenKind.Creation ? $"Creation page {page}" : kind.ToString();
        inside.Sight = new Sight
        {
            Screen = kind,
            Page = kind == ScreenKind.Creation ? page : 0,
            Scores = scores,
            ChoiceVisible = choice.Visible,
            ChoiceSelected = choice.Selected,
            ChoiceRatio = choice.Ratio,
            ClassVisible = klass.Visible,
            ClassSelected = klass.Selected,
            ClassRatio = klass.Ratio,
            MessageLikeness = messageLikeness,
            Summary = $"{name} ({text})",
        };
        return inside;
    }

    // ---- where the tool reads ---------------------------------------------

    /// <summary>
    /// The screen rectangles the tool reads from while running, given where
    /// the game's picture area is on the screen. When the window has another
    /// shape than at setup, each element is listed at every place it may have
    /// moved to. Keep other windows (such as a floating bar) off all of them.
    /// </summary>
    public static IReadOnlyList<ReadArea> ReadAreas(SavedSetup setup, Rectangle gameArea)
    {
        var areas = new List<ReadArea>();
        if (gameArea.Width <= 0 || gameArea.Height <= 0) return areas;
        double scale = gameArea.Height / (double)Tuning.Grid; // screen pixels per grid cell
        double wu = gameArea.Width / scale;
        int m = Tuning.Shift + 1;

        void Add(string element, double left, double top, double w, double h)
        {
            int x0 = gameArea.Left + (int)Math.Floor(left * scale), y0 = gameArea.Top + (int)Math.Floor(top * scale);
            int x1 = gameArea.Left + (int)Math.Ceiling((left + w) * scale), y1 = gameArea.Top + (int)Math.Ceiling((top + h) * scale);
            var r = Rectangle.Intersect(Rectangle.FromLTRB(x0, y0, x1, y1), gameArea);
            if (r.Width > 0 && r.Height > 0) areas.Add(new ReadArea { Element = element, Rect = r });
        }

        foreach (Mark mark in setup.AllMarks())
        {
            foreach ((double x, _) in Places(setup.SetupWidth, wu, mark.X))
            {
                double cx = Math.Round(x), cy = Math.Round(mark.Y);
                Add(mark.Label, cx - mark.PatchW / 2 - m, cy - mark.PatchH / 2 - m, mark.PatchW + 2 * m, mark.PatchH + 2 * m);
                if (mark == setup.Ok && setup.Message != null)
                    Add("message", cx + setup.Message.X - m, cy + setup.Message.Y - m, setup.Message.W + 2 * m, setup.Message.H + 2 * m);
            }
        }
        if (setup.List != null)
            foreach ((double x, _) in Places(setup.SetupWidth, wu, setup.List.X))
                Add("character list", Math.Round(x), Math.Round(setup.List.Y), setup.List.W, setup.List.H);
        return areas;
    }
}
