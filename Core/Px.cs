namespace Latchkey;

/// <summary>Every number that was chosen rather than derived.</summary>
public static class Tuning
{
    // ---- looking -----------------------------------------------------------
    /// <summary>
    /// Pictures are compared on a grid this many cells tall, whatever the
    /// window size; sizes below that are given in grid cells derive from it.
    /// </summary>
    public const int Grid = 720;
    /// <summary>A picture counts as black when no colour value anywhere is above this.</summary>
    public const int BlackMax = 1;
    /// <summary>Size, in grid cells, of the picture remembered of the button that opens character creation.</summary>
    public const int LookW = Grid * 16 / 135, LookH = Grid * 8 / 135;
    /// <summary>How far (grid cells, each way) that picture may be shifted to line up.</summary>
    public const int Shift = Grid / 270;
    /// <summary>
    /// Score (-1..1) the place of the create-character button needs to count
    /// as "the character list is showing". The score is the lower of its
    /// likeness as a whole and the likeness of its least alike part.
    ///
    /// Measured on the real game (a 2560x1440 window): the button itself, with
    /// the mouse elsewhere, scored 1.00 at the start of twelve attempts; the
    /// same place on a character creation page scored -0.21; a button of this
    /// kind with the mouse resting on it (bright red, white lettering) scored
    /// 0.51 against its normal look. The value is the middle between the
    /// last two that must be told apart, 1.00 and 0.51.
    /// </summary>
    public const double ListMin = 0.75;
    /// <summary>
    /// Setup only: likeness as a whole at which two pictures of the place of
    /// the create-character button are the same button, mouse on it or not.
    /// Measured on the real game: the same button in its two looks 0.84 to
    /// 0.89; that place on a creation page -0.07.
    /// </summary>
    public const double SameButtonMin = 0.6;
    /// <summary>
    /// Likeness of the list area to how it looked when the attempt started
    /// below which it "no longer shows the list". Measured on the real game:
    /// the list itself 1.00, the same area on a creation page -0.08.
    /// </summary>
    public const double ListGoneMax = 0.5;
    /// <summary>When a look cannot tell where the game is, the mouse is moved away and it looks again, this many times in all.</summary>
    public const int UnclearLooks = 4;
    /// <summary>
    /// A button must also match part by part: its picture is cut into windows of a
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
    /// <summary>How many changed blocks mean "the list looks different".</summary>
    public const int ListChangedMin = 6;
    /// <summary>Pictures of the list taken to learn what it looks like: many the first time (anything that moves by itself shows its whole range), a few before every later attempt.</summary>
    public const int ListLearnSamples = 8, ListLearnGapMs = 300;
    public const int ListSamples = 3, ListSampleGapMs = 130;
    /// <summary>Pictures taken to decide whether the list looks different. A block only counts if it is different in every one of them, so nothing that comes and goes can look like a new character.</summary>
    public const int ListCheckSamples = 6, ListCheckGapMs = 400;
    /// <summary>
    /// A list that looks different is looked at again this many times, this
    /// far apart, before it is believed: a list that is only slow to fill in
    /// again must not be taken for a new character.
    /// </summary>
    public const int ListConfirmRounds = 3, ListConfirmGapMs = 3000;
    /// <summary>Smallest list area accepted in setup (grid cells each way).</summary>
    public const int ListAreaMinSize = Grid * 2 / 27;

    // ---- the place of the Okay button --------------------------------------
    /// <summary>Size, in grid cells, of the small box watched around the Okay click: small enough to lie inside the button.</summary>
    public const int SpotW = Grid / 15, SpotH = Grid / 72;
    /// <summary>Mean colour change (0..255) of that box that counts as "something appeared or went away there".</summary>
    public const double SpotChangedMin = 25;
    /// <summary>
    /// A message stands still; the animated figure behind it does not. What
    /// has appeared in that box only counts as a message once two looks in a
    /// row differ by no more than this (mean colour change, 0..255).
    /// </summary>
    public const double SpotSteadyMax = 4;

    // ---- setup -------------------------------------------------------------
    /// <summary>A picture taken this soon after a click may still show what was there before it.</summary>
    public const int AfterClickMs = 250;
    /// <summary>The mouse counts as "on the button" when it is within the button's picture widened by this many grid cells.</summary>
    public const int MouseClear = Grid / 60;

    // ---- running: timings (ms) --------------------------------------------
    public const int PollMs = 200;
    /// <summary>After the mouse has moved away, the game needs a moment to draw a button without its mouse-over look.</summary>
    public const int AfterParkMs = 200;
    /// <summary>
    /// After the create-character click: if the character list is still
    /// plainly showing after OpenWaitMs, the click did nothing. While the
    /// picture cannot be judged (black while the page loads), it waits up to
    /// OpenMaxMs. On the real game the page was there within 0.6 s.
    /// </summary>
    public const int OpenWaitMs = 6000, OpenMaxMs = 20_000;
    /// <summary>Pause after a page has appeared, before the first click on it.</summary>
    public const int PageSettleMs = 1500;
    /// <summary>Pause after a click that stays on the same page (race, class).</summary>
    public const int StepMs = 900;
    /// <summary>
    /// Race and class are each clicked this many times. Clicking what is
    /// selected already changes nothing, and a click the game happened to miss
    /// would otherwise leave whatever race it picked at random - possibly one
    /// that can be created.
    /// </summary>
    public const int ChoiceClicks = 2;
    /// <summary>Pause after the Customize click, for the page with the name to appear.</summary>
    public const int CustomizeMs = 2500;
    /// <summary>Pause after the random-name click: the game asks its server for the name, and it must be in place before Finish.</summary>
    public const int RandomNameMs = 2500;
    /// <summary>After Finish: the shortest and longest wait for the game's answer before clicking Okay.</summary>
    public const int AnswerMinMs = 1200, AnswerMaxMs = 15_000;
    /// <summary>Pause after the Okay click.</summary>
    public const int OkayMs = 900;
    /// <summary>After a Back click that leads to another page: the wait before the next click. After the last one: how long to wait for the character list.</summary>
    public const int BackStepMs = 1500, BackLastWaitMs = 4000;
    /// <summary>
    /// How many times Okay and the Back clicks are gone through to get back to
    /// the list after one attempt, and the wait before the second time; that
    /// wait doubles each further time (a slow answer may still be on its way).
    /// </summary>
    public const int ReturnRounds = 5, RoundGapMs = 3000;
    /// <summary>How many times one click is tried when the mouse did not get there.</summary>
    public const int ClickTries = 3;
    public const int ClickRetryMs = 400;
    /// <summary>Back on the list: pause before judging whether it looks different.</summary>
    public const int ListSettleMs = 700;
    public const int WaitingLookMs = 3000;
    public const int NotReadyRetryMs = 5000;
    public const int InterruptionWaitMs = 3000;
    /// <summary>An attempt that lost sight of the game is only carried on if the game is back within this time; after longer, anything may be showing.</summary>
    public const int ResumeWithinMs = 30_000;
    public const int KeepPictureEveryMs = 60_000;

    // ---- running: pauses between attempts (ms) ----------------------------
    public const int SlowMinMs = 60_000, SlowMaxMs = 120_000;
    public const int NormalMinMs = 20_000, NormalMaxMs = 40_000;
    public const int FastMinMs = 6_000, FastMaxMs = 12_000;

    // ---- running: when to give up or warn ---------------------------------
    /// <summary>Attempts in a row in which the create-character button did not open character creation.</summary>
    public const int NoOpenGiveUp = 3;
    /// <summary>Attempts in a row with no message after Finish before the person is warned (the run goes on).</summary>
    public const int NoMessageWarn = 5;
}

/// <summary>Picture arithmetic on the common grid.</summary>
internal static class Px
{
    public static double WidthUnits(Frame f) => f.W * (double)Tuning.Grid / f.H;

    public static bool IsBlack(Frame f) => f.Rgb.AsSpan().IndexOfAnyExceptInRange((byte)0, (byte)Tuning.BlackMax) < 0;

    private static void Taps(int first, int count, double scale, out int[] start, out int[] n, out float[] weight, out int max)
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
        Taps(x0, w, scale, out int[] cs, out int[] cn, out float[] cw, out int cmax);
        Taps(y0, h, scale, out int[] rs, out int[] rn, out float[] rw, out int rmax);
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
    /// do not lower it. A picture with next to nothing in it scores 0.
    /// </summary>
    public static double Likeness(byte[] t, int tw, int th, byte[] win, int ww, int ox, int oy)
    {
        double n = (double)tw * th;
        if (n < 8) return 0;
        double sa0 = 0, sa1 = 0, sa2 = 0, sb0 = 0, sb1 = 0, sb2 = 0;
        for (int y = 0; y < th; y++)
        {
            int a = y * tw * 3, b = ((y + oy) * ww + ox) * 3;
            for (int x = 0; x < tw; x++, a += 3, b += 3)
            {
                sa0 += t[a]; sa1 += t[a + 1]; sa2 += t[a + 2];
                sb0 += win[b]; sb1 += win[b + 1]; sb2 += win[b + 2];
            }
        }
        double ma0 = sa0 / n, ma1 = sa1 / n, ma2 = sa2 / n;
        double mb0 = sb0 / n, mb1 = sb1 / n, mb2 = sb2 / n;
        double saa = 0, sbb = 0, sab = 0;
        for (int y = 0; y < th; y++)
        {
            int a = y * tw * 3, b = ((y + oy) * ww + ox) * 3;
            for (int x = 0; x < tw; x++, a += 3, b += 3)
            {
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

    /// <summary>True if a picture has too little in it to be told apart from anything else by its shape.</summary>
    public static bool IsFlat(byte[] rgb, int w, int h) => Likeness(rgb, rgb, w, h) < 0.5;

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

    /// <summary>Mean colour difference (0..255) between two equally sized pictures.</summary>
    public static double Difference(byte[] a, byte[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length;
    }

    /// <summary>Mean colour of each block of an area, three bytes per block.</summary>
    public static byte[] Blocks(byte[] rgb, int w, int h, int block)
    {
        int bw = Math.Max(1, w / block), bh = Math.Max(1, h / block);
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
