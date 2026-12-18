using System.Globalization;

namespace Latchkey;

/// <summary>What one look at the place of the create-character button says.</summary>
public sealed class Sight
{
    /// <summary>The picture is completely black: the game is in a display mode that cannot be captured, or is loading.</summary>
    public bool Black { get; init; }
    /// <summary>How alike that place is to the button's remembered look, -1..1: the lower of its likeness as a whole and the likeness of its least alike part.</summary>
    public double Score { get; init; }
    /// <summary>Its likeness as a whole, -1..1. A button with the mouse on it still scores high here.</summary>
    public double Whole { get; init; }
    public double Part { get; init; }
    /// <summary>The character list is showing: the create-character button is there, in its normal look.</summary>
    public bool ListShowing => !Black && Score >= Tuning.ListMin;
    /// <summary>The button is there in some look (normal, or with the mouse on it).</summary>
    public bool ButtonThere => !Black && Whole >= Tuning.SameButtonMin;

    public override string ToString() => Black
        ? "the picture is completely black"
        : string.Create(CultureInfo.InvariantCulture, $"create-character button {Score:F2} (as a whole {Whole:F2}, least alike part {Part:F2}; the character list needs {Tuning.ListMin:F2}, gone is below {Tuning.SameButtonMin:F2} as a whole)");
}

/// <summary>One screen rectangle the tool looks at or clicks in while running.</summary>
public sealed class WatchedArea
{
    public string What { get; init; } = "";
    public Rectangle Rect { get; init; }
}

/// <summary>
/// Looks at pictures. Clicks nothing. The only thing it ever recognises is
/// the character list, by the button that opens character creation.
/// </summary>
public static class Eyes
{
    /// <summary>Is the character list showing in this picture?</summary>
    public static Sight Look(SavedSetup setup, Frame picture)
    {
        if (Px.IsBlack(picture)) return new Sight { Black = true, Score = -1, Whole = -1, Part = -1 };
        Look look = setup.CreateLook!;
        return Compare(look.Bytes, look, picture);
    }

    /// <summary>Compares a remembered picture of the create-character button with its place in a picture, allowing a shift of a few cells.</summary>
    internal static Sight Compare(byte[] remembered, Look place, Frame f)
    {
        int m = Tuning.Shift, w = place.W, h = place.H, ww = w + 2 * m;
        byte[] win = Px.Extract(f, place.X - w / 2 - m, place.Y - h / 2 - m, ww, h + 2 * m);
        double best = -2, bestPart = -1, mostWhole = -1;
        for (int dy = 0; dy <= 2 * m; dy++)
        {
            for (int dx = 0; dx <= 2 * m; dx++)
            {
                double whole = Px.Likeness(remembered, w, h, win, ww, dx, dy);
                if (whole > mostWhole) mostWhole = whole;
                if (whole <= best) continue; // the score can only be lower than the likeness as a whole
                double part = Px.WeakestPart(remembered, w, h, win, ww, dx, dy);
                double score = Math.Min(whole, part);
                if (score > best) { best = score; bestPart = part; }
            }
        }
        return new Sight { Score = best, Whole = mostWhole, Part = bestPart };
    }

    /// <summary>The grid cell a click spot falls in.</summary>
    internal static (int X, int Y) Cell(Frame f, double fx, double fy) =>
        ((int)Math.Round(fx * Px.WidthUnits(f)), (int)Math.Round(fy * Tuning.Grid));

    /// <summary>The list area of a picture.</summary>
    internal static byte[] ListPixels(SavedSetup setup, Frame f)
    {
        Area a = setup.List!;
        return Px.Extract(f, a.X, a.Y, a.W, a.H);
    }

    /// <summary>The small box around a click spot (see Tuning.SpotW).</summary>
    internal static byte[] SpotPixels(Frame f, Spot at)
    {
        (int cx, int cy) = Cell(f, at.X, at.Y);
        return Px.Patch(f, cx, cy, Tuning.SpotW, Tuning.SpotH);
    }

    // ---- where the tool looks and clicks -----------------------------------

    /// <summary>
    /// The screen rectangles the tool looks at or clicks in while running,
    /// given where the game's picture area is on the screen. Keep other
    /// windows (such as a floating bar) and the resting mouse off all of them.
    /// </summary>
    public static IReadOnlyList<WatchedArea> Watched(SavedSetup setup, Rectangle gameArea)
    {
        var areas = new List<WatchedArea>();
        if (gameArea.Width <= 0 || gameArea.Height <= 0 || !setup.IsComplete) return areas;
        double scale = gameArea.Height / (double)Tuning.Grid; // screen pixels per grid cell

        void Add(string what, double left, double top, double w, double h)
        {
            int x0 = gameArea.Left + (int)Math.Floor(left * scale), y0 = gameArea.Top + (int)Math.Floor(top * scale);
            int x1 = gameArea.Left + (int)Math.Ceiling((left + w) * scale), y1 = gameArea.Top + (int)Math.Ceiling((top + h) * scale);
            var r = Rectangle.Intersect(Rectangle.FromLTRB(x0, y0, x1, y1), gameArea);
            if (r.Width > 0 && r.Height > 0) areas.Add(new WatchedArea { What = what, Rect = r });
        }

        Look look = setup.CreateLook!;
        int m = Tuning.Shift + 1;
        Add("the create-character button", look.X - look.W / 2 - m, look.Y - look.H / 2 - m, look.W + 2 * m, look.H + 2 * m);
        Area list = setup.List!;
        Add("the character list", list.X, list.Y, list.W, list.H);
        // every place that gets clicked, with room around it for the button it belongs to
        double wu = gameArea.Width / scale;
        foreach (Spot at in setup.Clicks())
            Add("a place that is clicked", at.X * wu - Tuning.LookW / 2.0, at.Y * Tuning.Grid - Tuning.LookH / 2.0, Tuning.LookW, Tuning.LookH);
        return areas;
    }
}
