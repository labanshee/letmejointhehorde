namespace Latchkey;

/// <summary>A button the user interface should show during setup.</summary>
public sealed class SetupCommand
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public bool Enabled { get; init; }
}

/// <summary>Answer to one click fed into setup.</summary>
public sealed class ClickVerdict
{
    /// <summary>True if the click was recorded. False if it was refused; then Message says why and what to do.</summary>
    public bool Accepted { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>
/// Watches the person go through character creation by hand once, while the
/// game still refuses it with its "unavailable" message, and turns that into
/// a SavedSetup. It has no user
/// interface: feed it the person's clicks and commands, show Instruction,
/// Notice and Commands.
///
/// The person is led through fixed steps; each click is taken to be the thing
/// the current instruction asks for:
///   1. two clicks marking the corners of the character list area,
///   2. the button that opens character creation,
///   3. the choice (or other option) the person wants - the "choice",
///   4. the name box,
///   5. the button that creates the character,
///   6. the OK button of the "unavailable" message,
///   7. the way back to the list (Back button clicks, or just Escape), then "done".
/// Clicks needed in between (a Next button, a tab) are announced with the
/// "extra" command before making them; a surname box with "surname".
/// </summary>
public sealed class SetupSession
{
    public const string CmdExtra = "extra", CmdSurname = "surname", CmdDone = "done", CmdUndo = "undo", CmdRestart = "restart";

    private enum Stage { ListCorner1, ListCorner2, Open, Choice, Name, Submit, Ok, Back, Done }

    private sealed class State
    {
        public Stage Stage = Stage.ListCorner1;
        public List<Mark> Steps = new();
        public List<Mark> Back = new();
        public Mark? Ok;
        public Area? Message, List;
        public double Corner1X, Corner1Y;
        public bool ExtraArmed, SurnameArmed, ChoicePending, ChoiceOnSubmitPage;
        public int Extras, Page;
        public long LastClickMs = long.MinValue;
        public int FrameW, FrameH;
        public Frame? PreviousFrame;   // picture used for the previous recorded step
        public Frame? SubmitFrame;     // picture just before submitting
        public State Clone()
        {
            var copy = (State)MemberwiseClone();
            copy.Steps = new List<Mark>(Steps);
            copy.Back = new List<Mark>(Back);
            return copy;
        }
    }

    private State st = new();
    private readonly Stack<State> history = new();

    /// <summary>The person's settings; they are copied into the result. May be changed at any time before finishing.</summary>
    public Settings Settings { get; set; } = new();

    /// <summary>Raised whenever Instruction, Notice, Commands or Finished may have changed.</summary>
    public event Action? Changed;

    /// <summary>The latest refusal or remark, or "" — show it next to the instruction.</summary>
    public string Notice { get; private set; } = "";

    public bool Finished => st.Stage == Stage.Done;

    /// <summary>The finished setup; null until Finished.</summary>
    public SavedSetup? Result { get; private set; }

    /// <summary>Which of the main steps the person is on (1-based) and how many there are.</summary>
    public int StepNumber => Math.Min(StepCount, (int)st.Stage + 1);
    public int StepCount => 8;

    /// <summary>What to tell the person right now.</summary>
    public string Instruction
    {
        get
        {
            if (st.ExtraArmed) return "Click the other thing you need to click first (for example a Next button). It will be clicked the same way on every attempt.";
            if (st.SurnameArmed) return "Click the box where the surname is typed, then type any surname.";
            const string extra = " If you have to click something else first to get there, press \"Other click first\" before you do.";
            return st.Stage switch
            {
                Stage.ListCorner1 => "Bring the game to its character list. What you want must still be unavailable right now. Then click the top-left corner of the area where your characters are listed.",
                Stage.ListCorner2 => "Now click the bottom-right corner of that area. Include the empty space where a new character would appear, but not the buttons below it.",
                Stage.Open => "Click the button that opens character creation.",
                Stage.Choice => "Click the choice (or other option) you want - the one the game currently refuses. It must not be selected already when you click it." + extra,
                Stage.Name => "Click the box where the character's name is typed." + extra,
                Stage.Submit => "Type any name (it will not be used later). If there is a surname box, press \"There is a surname box\". Then click the button that creates the character." + extra,
                Stage.Ok => "Wait until the game answers with its message that what you chose is unavailable. Then click its OK button.",
                Stage.Back => "Go back to the character list: click the Back button or press Escape, as often as needed. When the character list is showing, press \"I am back on the character list\".",
                _ => "Setup is complete.",
            };
        }
    }

    /// <summary>The buttons to show right now.</summary>
    public IReadOnlyList<SetupCommand> Commands
    {
        get
        {
            bool mid = st.Stage is Stage.Choice or Stage.Name or Stage.Submit;
            return new[]
            {
                new SetupCommand { Id = CmdExtra, Label = st.ExtraArmed ? "Cancel \"other click\"" : "Other click first", Enabled = mid && !st.SurnameArmed },
                new SetupCommand { Id = CmdSurname, Label = st.SurnameArmed ? "No surname box after all" : "There is a surname box", Enabled = st.Stage == Stage.Submit && !st.ExtraArmed && (st.SurnameArmed || !st.Steps.Any(m => m.Role == Role.Surname)) },
                new SetupCommand { Id = CmdDone, Label = "I am back on the character list", Enabled = st.Stage == Stage.Back },
                new SetupCommand { Id = CmdUndo, Label = "Undo last step", Enabled = history.Count > 0 && !Finished },
                new SetupCommand { Id = CmdRestart, Label = "Start over", Enabled = true },
            };
        }
    }

    /// <summary>
    /// Runs a command. For "done", pass the current picture of the game if
    /// there is one, so the tool can confirm the character list is showing.
    /// Returns false (with Notice set) if the command was not possible.
    /// </summary>
    public bool Command(string id, Frame? current = null)
    {
        SetupCommand? command = Commands.FirstOrDefault(c => c.Id == id);
        if (command == null || !command.Enabled) return Say(false, "That is not possible right now.");
        switch (id)
        {
            case CmdRestart:
                st = new State();
                history.Clear();
                Result = null;
                return Say(true, "");
            case CmdUndo:
                st = history.Pop();
                return Say(true, "The last step was removed. Put the game back the way it was before that step.");
            case CmdExtra:
                history.Push(st.Clone());
                st.ExtraArmed = !st.ExtraArmed;
                return Say(true, "");
            case CmdSurname:
                history.Push(st.Clone());
                st.SurnameArmed = !st.SurnameArmed;
                return Say(true, "");
            case CmdDone:
                return Finish(current);
        }
        return Say(false, "Unknown command.");
    }

    private bool Say(bool ok, string notice)
    {
        Notice = notice;
        Changed?.Invoke();
        return ok;
    }

    private ClickVerdict Refuse(string why)
    {
        Say(false, why);
        return new ClickVerdict { Accepted = false, Message = why };
    }

    /// <summary>
    /// Feeds one left-click the person made on the game.
    /// fx, fy: position as fractions of the picture area. timeMs: when it
    /// happened. before: pictures taken shortly before the click (none after
    /// it), each with its TakenMs on the same clock. covered: the parts of the
    /// picture (as fractions) hidden by the tool's own windows at that moment.
    /// </summary>
    public ClickVerdict Click(double fx, double fy, long timeMs, IReadOnlyList<Frame> before, IReadOnlyList<RectangleF> covered)
    {
        if (Finished) return Refuse("Setup is already complete.");
        if (fx < 0 || fx > 1 || fy < 0 || fy > 1) return Refuse("That click was outside the game's picture.");

        List<Frame> frames = before.Where(f => f.TakenMs <= timeMs && f.TakenMs > st.LastClickMs).OrderBy(f => f.TakenMs).ToList();
        if (frames.Count == 0)
            return Refuse("That click came before I could take a picture of the game. Put the game back the way it was before the click, wait a second and click again.");
        Frame last = frames[^1];
        if (Px.IsBlack(last))
            return Refuse("The picture of the game is completely black. Switch the game to windowed or borderless mode and press \"Start over\".");
        if (st.FrameW != 0 && (last.W != st.FrameW || last.H != st.FrameH))
            return Refuse("The game window changed size during setup. Press \"Start over\" and do not resize the game until setup is done.");
        frames = frames.Where(f => f.W == last.W && f.H == last.H).ToList();

        double wu = Px.WidthUnits(last);
        int cx = (int)Math.Round(fx * wu), cy = (int)Math.Round(fy * Tuning.Grid);
        State next = st.Clone();
        next.FrameW = last.W;
        next.FrameH = last.H;
        next.LastClickMs = timeMs;

        bool IsCovered(double left, double top, double w, double h)
        {
            var need = RectangleF.FromLTRB((float)(left / wu), (float)(top / Tuning.Grid), (float)((left + w) / wu), (float)((top + h) / Tuning.Grid));
            return covered.Any(c => c.IntersectsWith(need));
        }
        const string moveBar = " Move the tool's bar somewhere else, put the game back the way it was before this click, and click again.";

        // ---- the list area: two corner clicks ------------------------------
        if (st.Stage == Stage.ListCorner1)
        {
            next.Corner1X = cx;
            next.Corner1Y = cy;
            next.Stage = Stage.ListCorner2;
            return Accept(next, "");
        }
        if (st.Stage == Stage.ListCorner2)
        {
            int x0 = (int)Math.Min(st.Corner1X, cx), y0 = (int)Math.Min(st.Corner1Y, cy);
            int w = (int)Math.Abs(st.Corner1X - cx), h = (int)Math.Abs(st.Corner1Y - cy);
            if (w < Tuning.ListAreaMinSize || h < Tuning.ListAreaMinSize)
                return Refuse("That area is too small. Click the corner diagonally opposite the first one, so that the whole character list lies between the two clicks.");
            if (IsCovered(x0, y0, w, h)) return Refuse("The tool's bar is covering part of the character list." + moveBar);
            next.List = new Area { X = x0, Y = y0, W = w, H = h, Pixels = Convert.ToBase64String(Px.Extract(last, x0, y0, w, h)) };
            next.Stage = Stage.Open;
            return Accept(next, "");
        }

        // ---- everything else is a click on one thing ----------------------
        string role = st.Stage switch
        {
            Stage.Open => Role.Open,
            Stage.Choice => st.ExtraArmed ? Role.Extra : Role.Choice,
            Stage.Name => st.ExtraArmed ? Role.Extra : Role.Name,
            Stage.Submit => st.SurnameArmed ? Role.Surname : st.ExtraArmed ? Role.Extra : Role.Submit,
            Stage.Ok => Role.Ok,
            _ => Role.Back,
        };
        int pw = role == Role.Choice ? Tuning.ChoicePatch : Tuning.PatchW, ph = role == Role.Choice ? Tuning.ChoicePatch : Tuning.PatchH;
        if (IsCovered(cx - pw / 2, cy - ph / 2, pw, ph)) return Refuse("The tool's bar is covering the place you clicked." + moveBar);

        Frame clean = WithoutGlow(frames, cx, cy, pw, ph);

        // The click before this one selected the choice: only now can its selected look be seen.
        if (st.ChoicePending)
        {
            int at = next.Steps.FindIndex(m => m.Role == Role.Choice);
            Mark choice = next.Steps[at];
            if (IsCovered(choice.X - choice.PatchW / 2, choice.Y - choice.PatchH / 2, choice.PatchW, choice.PatchH))
                return Refuse("The tool's bar is covering the button of your choice, so I cannot see whether it is selected." + moveBar);
            Mark? done = FinishChoice(choice, clean, last);
            if (done == null)
            {
                // back to the choice step, dropping the choice click
                next = st.Clone();
                next.Steps.RemoveAt(at);
                next.ChoicePending = false;
                next.ExtraArmed = false;
                next.SurnameArmed = false;
                next.Stage = Stage.Choice;
                next.LastClickMs = timeMs;
                history.Push(st);
                st = next;
                string why = "I could not see the button of your choice change when you clicked it, so I cannot tell selected from not selected. Put the game back on the page with that button, press \"Other click first\" and click a different option, then click the one you want again.";
                Say(false, why);
                return new ClickVerdict { Accepted = false, Message = why };
            }
            next.Steps[at] = done;
            next.ChoicePending = false;
        }

        var mark = new Mark
        {
            Role = role,
            X = cx,
            Y = cy,
            PatchW = pw,
            PatchH = ph,
            Patch = Convert.ToBase64String(Px.Patch(clean, cx, cy, pw, ph)),
        };

        if (role == Role.Ok)
        {
            mark.Label = "OK button";
            Area? message = st.SubmitFrame == null ? null : MessageArea(st.SubmitFrame, clean, cx, cy);
            if (message == null)
                return Refuse("I cannot see a message box that appeared after you pressed the create button. Wait for the \"unavailable\" message, then click its OK button.");
            if (IsCovered(cx + message.X, cy + message.Y, message.W, message.H)) return Refuse("The tool's bar is covering part of the message box." + moveBar);
            next.Ok = mark;
            next.Message = message;
            next.Stage = Stage.Back;
            return Accept(next, "");
        }
        if (role == Role.Back)
        {
            mark.Label = next.Back.Count == 0 ? "back button" : $"back button {next.Back.Count + 1}";
            next.Back.Add(mark);
            return Accept(next, "Recorded as a way back. Keep going until the character list is showing.");
        }

        // a step of the attempt itself: which creation page is it on?
        if (role == Role.Open)
        {
            mark.Page = 0;
        }
        else
        {
            bool samePage = false;
            if (next.Page > 0 && st.PreviousFrame != null)
            {
                byte[] earlier = Px.Patch(st.PreviousFrame, cx, cy, pw, ph);
                samePage = Px.Likeness(earlier, mark.PatchBytes, pw, ph) >= Tuning.SamePageMin;
            }
            if (!samePage) next.Page++;
            mark.Page = next.Page;
        }
        mark.Label = role switch
        {
            Role.Open => "create-character button",
            Role.Choice => "choice button",
            Role.Name => "name box",
            Role.Surname => "surname box",
            Role.Submit => "submit button",
            _ => $"extra click {++next.Extras}",
        };
        next.Steps.Add(mark);
        next.PreviousFrame = clean;
        next.ExtraArmed = false;
        next.SurnameArmed = false;
        string notice = "";
        switch (role)
        {
            case Role.Open: next.Stage = Stage.Choice; break;
            case Role.Choice: next.Stage = Stage.Name; next.ChoicePending = true; break;
            case Role.Name: next.Stage = Stage.Submit; break;
            case Role.Submit:
                next.Stage = Stage.Ok;
                next.SubmitFrame = clean;
                next.ChoiceOnSubmitPage = ReadChoiceDuringSetup(next, clean).Selected;
                break;
            case Role.Extra: notice = "Recorded the extra click."; break;
            case Role.Surname: notice = "Recorded the surname box."; break;
        }
        return Accept(next, notice);
    }

    private ClickVerdict Accept(State next, string notice)
    {
        history.Push(st);
        st = next;
        Say(true, notice);
        return new ClickVerdict { Accepted = true, Message = notice };
    }

    private SavedSetup Build(State from) => new()
    {
        SetupWidth = from.FrameW * (double)Tuning.Grid / from.FrameH,
        Steps = new List<Mark>(from.Steps),
        Ok = from.Ok,
        Message = from.Message,
        Back = new List<Mark>(from.Back),
        List = from.List,
        ChoiceOnSubmitPage = from.ChoiceOnSubmitPage,
        Settings = new Settings { Speed = Settings.Speed, WaitForIdle = Settings.WaitForIdle, Name = Settings.Name, Surname = Settings.Surname },
    };

    private ChoiceRead ReadChoiceDuringSetup(State from, Frame f) => Eyes.ReadChoice(Build(from), f);

    private bool Finish(Frame? current)
    {
        SavedSetup result = Build(st);
        if (current != null)
        {
            if (Px.IsBlack(current)) return Say(false, "The picture of the game is completely black.");
            if (current.W != st.FrameW || current.H != st.FrameH) return Say(false, "The game window changed size during setup. Press \"Start over\".");
            Hit open = Eyes.Find(result, result.Open, current);
            if (open.Score < Tuning.ButtonMin)
                return Say(false, "I cannot see the character list yet (the button that opens character creation is not showing). Go back to the character list, move the mouse off that button, and press this again.");
        }
        string? problem = result.Problem();
        if (problem != null) return Say(false, problem);
        history.Push(st);
        st = st.Clone();
        st.Stage = Stage.Done;
        Result = result;
        return Say(true, "Setup is complete.");
    }

    // ---- reading the pictures ----------------------------------------------

    /// <summary>
    /// The picture at the moment of a click usually shows the button glowing
    /// under the mouse. Steps back to the most recent earlier picture of the
    /// same screen in which the clicked spot looks different (no glow yet).
    /// </summary>
    private static Frame WithoutGlow(List<Frame> frames, int cx, int cy, int pw, int ph)
    {
        Frame last = frames[^1];
        byte[] atClick = Px.Patch(last, cx, cy, pw, ph);
        for (int i = frames.Count - 2; i >= 0; i--)
        {
            byte[] earlier = Px.Patch(frames[i], cx, cy, pw, ph);
            if (Px.Likeness(earlier, atClick, pw, ph) < Tuning.SameScreenMin) break;
            if (Px.CountDifferent(earlier, atClick, Tuning.GlowPixelDiff) >= Tuning.GlowMinPixels) return frames[i];
        }
        return last;
    }

    /// <summary>Adds the selected look to the choice mark, from pictures taken after it was clicked. Null if nothing changed.</summary>
    private static Mark? FinishChoice(Mark choice, Frame after, Frame later)
    {
        int w = choice.PatchW, h = choice.PatchH;
        byte[] unselected = choice.PatchBytes;
        byte[] selected = Px.Patch(after, (int)choice.X, (int)choice.Y, w, h);
        var diff = new double[w * h];
        for (int i = 0; i < diff.Length; i++)
            diff[i] = (Math.Abs(unselected[i * 3] - selected[i * 3]) + Math.Abs(unselected[i * 3 + 1] - selected[i * 3 + 1]) + Math.Abs(unselected[i * 3 + 2] - selected[i * 3 + 2])) / 3.0;
        double[] sorted = (double[])diff.Clone();
        Array.Sort(sorted);
        double peak = sorted[(int)(sorted.Length * 0.99)];
        if (peak < Tuning.ChoiceDiffMinPeak) return null;
        double threshold = Math.Max(Tuning.ChoiceDiffFloor, Tuning.ChoiceDiffShare * peak);
        var mask = new byte[w * h];
        int count = 0;
        for (int i = 0; i < diff.Length; i++)
            if (diff[i] > threshold) { mask[i] = 1; count++; }
        if (count < Tuning.ChoiceMaskMin) return null;

        // drop pixels that move by themselves (animated background)
        if (!ReferenceEquals(after, later))
        {
            byte[] again = Px.Patch(later, (int)choice.X, (int)choice.Y, w, h);
            var steady = (byte[])mask.Clone();
            int left = count;
            for (int i = 0; i < diff.Length; i++)
            {
                if (steady[i] == 0) continue;
                double moved = (Math.Abs(again[i * 3] - selected[i * 3]) + Math.Abs(again[i * 3 + 1] - selected[i * 3 + 1]) + Math.Abs(again[i * 3 + 2] - selected[i * 3 + 2])) / 3.0;
                if (moved > threshold / 2) { steady[i] = 0; left--; }
            }
            if (left >= Tuning.ChoiceMaskMin) mask = steady;
        }

        return new Mark
        {
            Role = choice.Role, Label = choice.Label, Page = choice.Page, X = choice.X, Y = choice.Y, PatchW = w, PatchH = h,
            Patch = choice.Patch,
            Selected = Convert.ToBase64String(selected),
            Mask = Convert.ToBase64String(mask),
        };
    }

    /// <summary>
    /// Finds the message box: the connected part of the picture around the OK
    /// click that changed between "just before submitting" and "message
    /// showing". Returned relative to the OK click.
    /// </summary>
    private static Area? MessageArea(Frame beforeSubmit, Frame withMessage, int okX, int okY)
    {
        int gw = (int)Math.Round(Px.WidthUnits(withMessage)), gh = Tuning.Grid, block = Tuning.ListBlock;
        byte[] a = Px.Extract(beforeSubmit, 0, 0, gw, gh), b = Px.Extract(withMessage, 0, 0, gw, gh);
        int bw = gw / block, bh = gh / block;
        var changed = new bool[bw * bh];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                double sum = 0;
                for (int y = by * block; y < (by + 1) * block; y++)
                {
                    int p = (y * gw + bx * block) * 3;
                    for (int x = 0; x < block * 3; x++, p++) sum += Math.Abs(a[p] - b[p]);
                }
                changed[by * bw + bx] = sum / (block * block * 3) > Tuning.MessageDiffMin;
            }

        // limits around the OK click
        int minX = Math.Max(0, (int)((okX - Tuning.MessageHalfWidth * gh) / block)), maxX = Math.Min(bw - 1, (int)((okX + Tuning.MessageHalfWidth * gh) / block));
        int minY = Math.Max(0, (int)((okY - Tuning.MessageAbove * gh) / block)), maxY = Math.Min(bh - 1, (int)((okY + Tuning.MessageBelow * gh) / block));

        int sx = Math.Clamp(okX / block, 0, bw - 1), sy = Math.Clamp(okY / block, 0, bh - 1);
        if (!changed[sy * bw + sx])
        {
            bool found = false;
            for (int r = 1; r <= 3 && !found; r++)
                for (int y = Math.Max(0, sy - r); y <= Math.Min(bh - 1, sy + r) && !found; y++)
                    for (int x = Math.Max(0, sx - r); x <= Math.Min(bw - 1, sx + r) && !found; x++)
                        if (changed[y * bw + x]) { sx = x; sy = y; found = true; }
            if (!found) return null;
        }

        var seen = new bool[bw * bh];
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue((sx, sy));
        seen[sy * bw + sx] = true;
        int x0 = sx, x1 = sx, y0 = sy, y1 = sy;
        while (queue.Count > 0)
        {
            (int x, int y) = queue.Dequeue();
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            foreach ((int nx, int ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
            {
                if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;
                if (seen[ny * bw + nx] || !changed[ny * bw + nx]) continue;
                seen[ny * bw + nx] = true;
                queue.Enqueue((nx, ny));
            }
        }
        int left = x0 * block, top = y0 * block, w = (x1 - x0 + 1) * block, h = (y1 - y0 + 1) * block;
        if (w < Tuning.Grid / 9 || h < Tuning.Grid / 18) return null;
        return new Area { X = left - okX, Y = top - okY, W = w, H = h, Pixels = Convert.ToBase64String(Px.Extract(withMessage, left, top, w, h)) };
    }
}
