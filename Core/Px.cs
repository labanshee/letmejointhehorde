namespace Latchkey;

/// <summary>
/// Every number that was chosen rather than derived. None of these has been
/// tried against the real game.
/// </summary>
public static class Tuning
{
    // ---- looking -----------------------------------------------------------
    /// <summary>
    /// All pictures are compared on a grid this many cells tall, whatever the
    /// window size. Every size below that is given in grid cells or counted in
    /// grid pixels is derived from it, so it can be changed in this one place.
    ///
    /// Chosen by measurement among heights from 576 to 720 (against a mock of
    /// the game screens; setup at 1600x900, every mock screen at six window
    /// sizes; debug build, ButtonMin lowered to 0.50 while measuring so that
    /// no candidate was cut short). "Genuine" is the lowest score of a button
    /// that really is on screen, "look-alike" the highest score of a recorded
    /// button laid over a different button of the same style, "look" the time
    /// for one full look at a 3840x2160 picture showing a message box (the
    /// most work):
    ///
    ///   grid  genuine  look-alike   gap   same message  other message  look
    ///    576   0.572     0.388     0.18      0.952          0.143      67 ms
    ///    600   0.615     0.368     0.25      0.929          0.144      72 ms
    ///    648   0.565     0.385     0.18      0.967          0.145      79 ms
    ///    720   0.800     0.343     0.46      0.953          0.146      91 ms
    ///
    /// The gap is what keeps one button from being taken for another. 720 has
    /// by far the widest - about twice that of 600 and two and a half times
    /// that of 576 and 648 - because the common window heights reduce to it
    /// by simple ratios (2160:3, 1080:1.5, 900:1.25, 720:1), so lettering
    /// lands on the cells the same way at every size. It costs 24 ms more per
    /// look than 576 and still uses under half of the fifth-of-a-second limit
    /// in an unoptimised build. The message text reads equally well at all
    /// four. So: 720.
    /// </summary>
    public const int Grid = 720;
    /// <summary>A picture counts as black when no colour value anywhere is above this.</summary>
    public const int BlackMax = 1;
    /// <summary>Size, in grid cells, of the patch remembered around an ordinary click.</summary>
    public const int PatchW = Grid * 16 / 135, PatchH = Grid * 8 / 135;
    /// <summary>Size, in grid cells, of the patch remembered around the choice button.</summary>
    public const int ChoicePatch = Grid * 19 / 135;
    /// <summary>How far (grid cells, each way) a patch may be shifted to line up.</summary>
    public const int Shift = Grid / 270;
    /// <summary>
    /// Score (-1..1) a button needs to count as "on screen". The score is the
    /// lower of its likeness as a whole and the likeness of its least alike
    /// part (see Px.WeakestPart).
    ///
    /// Derived from the mock-screen measurements at Grid 720:
    ///   lowest genuine score           0.800  (a real button, window of another size)
    ///   highest look-alike score       0.343  (another button of the same style in the same place)
    ///   highest score of anything else 0.000
    /// The two mistakes are not equally bad. Taking a look-alike for the real
    /// button can end in pressing the wrong button; missing a real button only
    /// abandons the attempt without submitting and logs the score. So the
    /// value is set two thirds of the way up the gap, leaving twice as much
    /// room below it as above: 0.343 + (0.800 - 0.343) * 2 / 3 = 0.65.
    /// In the real game both ends will move; the detailed log gives every
    /// score, so this can be re-placed in the real gap the same way.
    /// </summary>
    public const double ButtonMin = 0.65;
    /// <summary>Likeness the choice patch needs, to either of its two looks, to count as visible.</summary>
    public const double ChoiceVisibleMin = 0.55;
    /// <summary>
    /// Choice ratio (0 = exactly the selected look, 1 = exactly the unselected look) at or below which it is selected.
    /// Measured at Grid 720: selected reads at most 0.041, unselected at least 0.975, at every window size.
    /// </summary>
    public const double ChoiceSelectedMax = 0.30;
    /// <summary>Choice ratio at or above which it is clearly unselected.</summary>
    public const double ChoiceUnselectedMin = 0.70;
    /// <summary>
    /// Likeness of the message text needed to call it the recorded
    /// "unavailable" message. Measured at Grid 720: the same message scores at
    /// least 0.953 at every window size, any other message at most 0.146.
    /// Neither mistake is clearly the worse one (a wrong "unavailable" only
    /// retries; a wrong "other" is counted and kept as a picture), so the
    /// value is the middle of the gap: (0.953 + 0.146) / 2 = 0.55.
    /// </summary>
    public const double MessageSameMin = 0.55;
    /// <summary>How far (grid cells, each way) the message text may be shifted relative to the found OK button to line up.</summary>
    public const int MessageShift = 1;
    /// <summary>Grid cells trimmed off each side of the message area before comparing its text.</summary>
    public const int MessageInset = Grid / 60;
    /// <summary>
    /// A button must also match part by part: its patch is cut into windows of a
    /// quarter of its width and a third of its height (overlapping by half) and
    /// the least alike window counts. PartQuietStd (colour steps) is the amount
    /// of texture below which a window stops mattering.
    /// </summary>
    public const int PartsAcross = 4, PartsDown = 3;
    public const double PartQuietStd = 6.0;
    /// <summary>A texture this flat (standard deviation in colour steps) cannot be matched by shape.</summary>
    public const double FlatStd = 3.0;

    // ---- new-character check ----------------------------------------------
    /// <summary>The list area is compared in blocks of this many grid cells.</summary>
    public const int ListBlock = Grid / 90;
    /// <summary>How far outside everything seen before a block must be to count as changed.</summary>
    public const int ListMargin = 10;
    /// <summary>How many changed blocks mean "a new character is there".</summary>
    public const int ListChangedMin = 6;
    /// <summary>Pictures taken of the list before an attempt and again afterwards.</summary>
    public const int ListSamples = 3;
    public const int ListSampleGapMs = 130;
    /// <summary>Likeness the remembered list picture needs to pin down where the list sits in a differently shaped window.</summary>
    public const double ListAnchorMin = 0.5, ListAnchorLead = 0.1;

    // ---- setup -------------------------------------------------------------
    /// <summary>Two patches this alike are the same screen (used to step back to a frame without mouse-over glow).</summary>
    public const double SameScreenMin = 0.5;
    /// <summary>An earlier frame is "before the glow" when at least GlowMinPixels patch pixels differ by more than GlowPixelDiff colour steps.</summary>
    public const double GlowPixelDiff = 6;
    public const int GlowMinPixels = Grid * Grid / 24300; // a fixed share of the picture area: 21 grid pixels at 720
    /// <summary>A recorded element already this alike in the previous step's picture is on the same page.</summary>
    public const double SamePageMin = 0.6;
    /// <summary>Fewest pixels that must differ between the selected and unselected choice looks.</summary>
    public const int ChoiceMaskMin = Grid * Grid / 14580; // a fixed share of the picture area: 35 grid pixels at 720
    public const double ChoiceDiffFloor = 8, ChoiceDiffShare = 0.3, ChoiceDiffMinPeak = 10;
    /// <summary>Mean colour change of a block that counts as "the message box covers this".</summary>
    public const double MessageDiffMin = 6;
    /// <summary>Limits on the message area around the OK click, in window heights.</summary>
    public const double MessageHalfWidth = 0.45, MessageAbove = 0.35, MessageBelow = 0.08;
    public const int ListAreaMinSize = Grid * 2 / 27;

    // ---- running: timings (ms) --------------------------------------------
    public const int PollMs = 200;
    public const int ElementWaitMs = 6000;
    public const int BeforeClickMs = 150;
    public const int AfterClickMs = 250;
    public const int ChoiceConfirmMs = 2500;
    public const int KeyGapMs = 15;
    /// <summary>
    /// Emptying a text box: Backspace and Delete are each pressed this many
    /// times. It is the longest text the box can hold (a name is at most 12
    /// letters), so 12 Backspaces remove everything left of the text cursor
    /// and 12 Deletes everything right of it, wherever the click put the
    /// cursor. (Before: End, then a fixed 16 Backspaces - which relied on End
    /// working in the game and on a guessed count.)
    /// </summary>
    public const int ClearEachWay = NameGenerator.MaxLength;
    public const int AfterTypeMs = 200;
    public const int NoReactionMs = 8000;
    public const int ListSettleMs = 600;
    public const int ListSecondLookMs = 2000;
    public const int UnknownAfterSubmitMs = 180_000;
    public const int SlowPollAfterMs = 20_000, SlowPollMs = 2000;
    public const int WaitingLookMs = 3000;
    public const int NotReadyRetryMs = 5000;
    public const int InterruptionWaitMs = 3000;
    public const int IdleNeededMs = 3000, IdleCheckMs = 500;
    public const int KeepPictureEveryMs = 60_000;
    public const int LeaveStepWaitMs = 2500;
    public const int LeaveTries = 8;

    // ---- running: pauses between attempts (ms) ----------------------------
    public const int SlowMinMs = 60_000, SlowMaxMs = 120_000;
    public const int NormalMinMs = 20_000, NormalMaxMs = 40_000;
    public const int FastMinMs = 6_000, FastMaxMs = 12_000;

    // ---- running: when to give up -----------------------------------------
    public const int OtherMessageSlowAfter = 2;
    public const int OtherMessageSlowFactor = 3;
    public const int OtherMessageGiveUp = 5;
    public const int SilentGiveUp = 3;
    public const int NoReactionGiveUp = 3;
    public const int AbandonGiveUp = 3;
}

/// <summary>Picture arithmetic on the common grid.</summary>
internal static class Px
{
    public static double WidthUnits(Frame f) => f.W * (double)Tuning.Grid / f.H;

    public static bool IsBlack(Frame f) => f.Rgb.AsSpan().IndexOfAnyExceptInRange((byte)0, (byte)Tuning.BlackMax) < 0;

    private static void Taps(int first, int count, double scale, int limit, out int[] start, out int[] n, out float[] weight, out int max)
    {
        max = (int)Math.Ceiling(scale) + 2;
        start = new int[count];
        n = new int[count];
        weight = new float[count * max];
        for (int i = 0; i < count; i++)
        {
            double a = (first + i) * scale, b = a + scale;
            int i0 = (int)Math.Floor(a + 1e-9);
            int i1 = (int)Math.Ceiling(b - 1e-9) - 1;
            if (i1 < i0) i1 = i0;
            start[i] = i0;
            int used = 0;
            double sum = 0;
            for (int k = i0; k <= i1 && used < max; k++)
            {
                double w = Math.Min(b, k + 1) - Math.Max(a, k);
                if (w <= 1e-9 && k != i0) continue;
                if (w < 1e-9) w = 1e-9;
                weight[i * max + used] = (float)w;
                sum += w;
                used++;
            }
            n[i] = used;
            for (int k = 0; k < used; k++) weight[i * max + k] = (float)(weight[i * max + k] / sum);
            // indexes are clamped by the caller through 'limit'
            _ = limit;
        }
    }

    /// <summary>
    /// The grid cells x0..x0+w, y0..y0+h of a picture as R,G,B bytes. Each
    /// cell is the area average of the pixels it covers; cells outside the
    /// picture repeat its edge.
    /// </summary>
    public static byte[] Extract(Frame f, int x0, int y0, int w, int h)
    {
        double scale = f.H / (double)Tuning.Grid;
        Taps(x0, w, scale, f.W, out int[] cs, out int[] cn, out float[] cw, out int cmax);
        Taps(y0, h, scale, f.H, out int[] rs, out int[] rn, out float[] rw, out int rmax);
        var result = new byte[w * h * 3];
        byte[] src = f.Rgb;
        int W = f.W, H = f.H;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float r = 0, g = 0, b = 0;
                for (int j = 0; j < rn[y]; j++)
                {
                    int sy = rs[y] + j;
                    if (sy < 0) sy = 0; else if (sy >= H) sy = H - 1;
                    float wy = rw[y * rmax + j];
                    int rowBase = sy * W;
                    for (int i = 0; i < cn[x]; i++)
                    {
                        int sx = cs[x] + i;
                        if (sx < 0) sx = 0; else if (sx >= W) sx = W - 1;
                        float wt = wy * cw[x * cmax + i];
                        int p = (rowBase + sx) * 3;
                        r += wt * src[p];
                        g += wt * src[p + 1];
                        b += wt * src[p + 2];
                    }
                }
                int d = (y * w + x) * 3;
                result[d] = (byte)(r + 0.5f);
                result[d + 1] = (byte)(g + 0.5f);
                result[d + 2] = (byte)(b + 0.5f);
            }
        }
        return result;
    }

    /// <summary>A patch of the given size centred on a grid position.</summary>
    public static byte[] Patch(Frame f, int cx, int cy, int w, int h) => Extract(f, cx - w / 2, cy - h / 2, w, h);

    /// <summary>
    /// Likeness of shape, -1..1, between a template and the same-sized part of
    /// a larger window starting at (ox, oy). Brightness and contrast changes
    /// do not lower it, so a button with and without glow still agree.
    /// Pixels whose 'skip' entry is non-zero are left out.
    /// </summary>
    public static double Likeness(byte[] t, int tw, int th, byte[] win, int ww, int ox, int oy, byte[]? skip = null)
    {
        double n = 0;
        Span<double> sa = stackalloc double[3], sb = stackalloc double[3];
        for (int y = 0; y < th; y++)
        {
            int a = y * tw * 3, b = ((y + oy) * ww + ox) * 3;
            for (int x = 0; x < tw; x++, a += 3, b += 3)
            {
                if (skip != null && skip[y * tw + x] != 0) continue;
                n++;
                sa[0] += t[a]; sa[1] += t[a + 1]; sa[2] += t[a + 2];
                sb[0] += win[b]; sb[1] += win[b + 1]; sb[2] += win[b + 2];
            }
        }
        if (n < 8) return 0;
        double ma0 = sa[0] / n, ma1 = sa[1] / n, ma2 = sa[2] / n;
        double mb0 = sb[0] / n, mb1 = sb[1] / n, mb2 = sb[2] / n;
        double saa = 0, sbb = 0, sab = 0;
        for (int y = 0; y < th; y++)
        {
            int a = y * tw * 3, b = ((y + oy) * ww + ox) * 3;
            for (int x = 0; x < tw; x++, a += 3, b += 3)
            {
                if (skip != null && skip[y * tw + x] != 0) continue;
                double a0 = t[a] - ma0, a1 = t[a + 1] - ma1, a2 = t[a + 2] - ma2;
                double b0 = win[b] - mb0, b1 = win[b + 1] - mb1, b2 = win[b + 2] - mb2;
                saa += a0 * a0 + a1 * a1 + a2 * a2;
                sbb += b0 * b0 + b1 * b1 + b2 * b2;
                sab += a0 * b0 + a1 * b1 + a2 * b2;
            }
        }
        double flat = Tuning.FlatStd * Tuning.FlatStd * n * 3;
        if (saa < flat || sbb < flat) return 0;
        return sab / Math.Sqrt(saa * sbb);
    }

    public static double Likeness(byte[] a, byte[] b, int w, int h) => Likeness(a, w, h, b, w, 0, 0);

    /// <summary>
    /// The likeness of the least alike part. The template is cut into small
    /// overlapping windows and each is compared on its own; the lowest result
    /// is returned. A strong shared feature (the frame of a button) can make
    /// two different buttons alike as a whole; it cannot rescue the window
    /// that holds only the differing lettering. Windows with next to nothing
    /// in them in both pictures come out near 1.
    /// </summary>
    public static double WeakestPart(byte[] t, int tw, int th, byte[] win, int ww, int ox, int oy)
    {
        int pw = Math.Max(4, tw / Tuning.PartsAcross), ph = Math.Max(4, th / Tuning.PartsDown);
        int sx = Math.Max(1, pw / 2), sy = Math.Max(1, ph / 2);
        double lowest = 1;
        double quietPerSample = Tuning.PartQuietStd * Tuning.PartQuietStd;
        for (int y0 = 0; y0 + ph <= th; y0 += sy)
        {
            for (int x0 = 0; x0 + pw <= tw; x0 += sx)
            {
                double n = pw * ph;
                double a0 = 0, a1 = 0, a2 = 0, b0 = 0, b1 = 0, b2 = 0;
                for (int y = y0; y < y0 + ph; y++)
                {
                    int a = (y * tw + x0) * 3, b = ((y + oy) * ww + ox + x0) * 3;
                    for (int x = 0; x < pw; x++, a += 3, b += 3)
                    {
                        a0 += t[a]; a1 += t[a + 1]; a2 += t[a + 2];
                        b0 += win[b]; b1 += win[b + 1]; b2 += win[b + 2];
                    }
                }
                a0 /= n; a1 /= n; a2 /= n; b0 /= n; b1 /= n; b2 /= n;
                double saa = 0, sbb = 0, sab = 0;
                for (int y = y0; y < y0 + ph; y++)
                {
                    int a = (y * tw + x0) * 3, b = ((y + oy) * ww + ox + x0) * 3;
                    for (int x = 0; x < pw; x++, a += 3, b += 3)
                    {
                        double d0 = t[a] - a0, d1 = t[a + 1] - a1, d2 = t[a + 2] - a2;
                        double e0 = win[b] - b0, e1 = win[b + 1] - b1, e2 = win[b + 2] - b2;
                        saa += d0 * d0 + d1 * d1 + d2 * d2;
                        sbb += e0 * e0 + e1 * e1 + e2 * e2;
                        sab += d0 * e0 + d1 * e1 + d2 * e2;
                    }
                }
                // "quiet" is added to both sides so that windows with little in them
                // drift towards 1 instead of being decided by rounding noise
                double quiet = quietPerSample * n * 3;
                double score = (sab + quiet) / ((saa + sbb) / 2 + quiet);
                if (score < lowest) lowest = score;
            }
        }
        return lowest;
    }

    /// <summary>Mean colour difference (0..255) between a template and part of a window; optionally only where 'only' is non-zero.</summary>
    public static double Difference(byte[] t, int tw, int th, byte[] win, int ww, int ox, int oy, byte[]? only = null)
    {
        double sum = 0, n = 0;
        for (int y = 0; y < th; y++)
        {
            int a = y * tw * 3, b = ((y + oy) * ww + ox) * 3;
            for (int x = 0; x < tw; x++, a += 3, b += 3)
            {
                if (only != null && only[y * tw + x] == 0) continue;
                sum += Math.Abs(t[a] - win[b]) + Math.Abs(t[a + 1] - win[b + 1]) + Math.Abs(t[a + 2] - win[b + 2]);
                n += 3;
            }
        }
        return n == 0 ? 0 : sum / n;
    }

    public static double Difference(byte[] a, byte[] b, int w, int h) => Difference(a, w, h, b, w, 0, 0);

    /// <summary>How many pixels of two equally sized patches differ by more than 'by' colour steps (mean over the three colours).</summary>
    public static int CountDifferent(byte[] a, byte[] b, double by)
    {
        int count = 0;
        for (int i = 0; i + 2 < a.Length; i += 3)
            if ((Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2])) / 3.0 > by) count++;
        return count;
    }

    /// <summary>Mean colour of each block of the list area, three bytes per block.</summary>
    public static byte[] Blocks(byte[] rgb, int w, int h, int block, out int bw, out int bh)
    {
        bw = Math.Max(1, w / block);
        bh = Math.Max(1, h / block);
        var result = new byte[bw * bh * 3];
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int y = by * block; y < Math.Min(h, (by + 1) * block); y++)
                {
                    int p = (y * w + bx * block) * 3;
                    for (int x = bx * block; x < Math.Min(w, (bx + 1) * block); x++, p += 3)
                    {
                        r += rgb[p]; g += rgb[p + 1]; b += rgb[p + 2]; n++;
                    }
                }
                if (n == 0) n = 1;
                int d = (by * bw + bx) * 3;
                result[d] = (byte)(r / n);
                result[d + 1] = (byte)(g / n);
                result[d + 2] = (byte)(b / n);
            }
        }
        return result;
    }
}
