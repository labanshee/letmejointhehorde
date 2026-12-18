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
/// game still refuses it, and turns that into a SavedSetup. It has no user
/// interface: feed it the person's clicks and commands, show Instruction,
/// Notice and Commands.
///
/// What it keeps of each click is only WHERE it was. Nothing on the way is
/// recognised by its looks later, so it does not matter what a button looked
/// like when it was clicked (bright under the mouse or not). The one thing
/// the tool does have to recognise is the character list; the picture for
/// that - the button that opens character creation - is taken at the very
/// end, when the list is showing again and the mouse is somewhere else.
///
/// The steps, each one click:
///   1, 2. the two corners of the area where the characters are listed,
///   3. the button that opens character creation,
///   4. the race, 5. the class, 6. Customize,
///   7. the game's own button that fills in a random name,
///   8. Finish, which creates the character,
///   9. Okay on the game's message that this is unavailable,
///  10. Back, as often as it takes (usually twice), until the list is showing.
/// </summary>
public sealed class SetupSession
{
    public const string CmdDone = "done", CmdUndo = "undo", CmdRestart = "restart";

    private enum Stage { ListCorner1, ListCorner2, Create, Race, Class, Customize, RandomName, Finish, Okay, Back, Done }

    /// <summary>A picture of the character list, with where the mouse was and what the tool's own windows hid at that moment.</summary>
    private sealed record Clean(Frame Picture, double MouseX, double MouseY, IReadOnlyList<RectangleF> Covered);

    private sealed class State
    {
        public Stage Stage = Stage.ListCorner1;
        public Spot? Create, Race, Class, Customize, RandomName, Finish, Okay;
        public List<Spot> Back = new();
        public Area? List;
        /// <summary>The create-character button as first seen. Only used to notice that the character list is back.</summary>
        public Look? Provisional;
        public int Corner1X, Corner1Y;
        public long LastClickMs = long.MinValue;
        public int FrameW, FrameH;
        public List<Clean> Clean = new();

        public State Clone()
        {
            var copy = (State)MemberwiseClone();
            copy.Back = new List<Spot>(Back);
            copy.Clean = new List<Clean>(Clean);
            return copy;
        }
    }

    private State st = new();
    private readonly Stack<State> history = new();
    private byte[]? candidate; // a picture of the create-character button that the next picture has to confirm

    /// <summary>The person's settings; they are copied into the result. May be changed at any time before finishing.</summary>
    public Settings Settings { get; set; } = new();

    /// <summary>Raised whenever Instruction, Notice, Commands or Finished may have changed.</summary>
    public event Action? Changed;

    /// <summary>The latest refusal or remark, or "" - show it next to the instruction.</summary>
    public string Notice { get; private set; } = "";

    public bool Finished => st.Stage == Stage.Done;

    /// <summary>The finished setup; null until Finished.</summary>
    public SavedSetup? Result { get; private set; }

    /// <summary>Which of the steps the person is on (1-based) and how many there are.</summary>
    public int StepNumber => Math.Min(StepCount, (int)st.Stage + 1);
    public int StepCount => 10;

    /// <summary>What to tell the person right now.</summary>
    public string Instruction => st.Stage switch
    {
        Stage.ListCorner1 => "Bring the game to its character list. What you want must still be unavailable right now. Then click the top-left corner of the area where your characters are listed.",
        Stage.ListCorner2 => "Now click the bottom-right corner of that area. Include the empty space where a new character would appear, but not the buttons below it.",
        Stage.Create => "Click the button that opens character creation.",
        Stage.Race => "Wait until character creation is showing. Then select your race: click the race you want - the one the game currently refuses. Click it even if it is selected already.",
        Stage.Class => "Select your class: click the class you want. Click it even if it is selected already.",
        Stage.Customize => "Click Customize, the button that takes you on to the page with the name.",
        Stage.RandomName => "Wait until that page is showing. Then click the game's Randomize button for the name (the dice). Do not type a name yourself.",
        Stage.Finish => "Wait until the random name has appeared. Then click Finish, the button that creates the character.",
        Stage.Okay => "Wait until the game answers with its message that this is unavailable. Then click Okay on that message.",
        Stage.Back => st.Back.Count == 0
            ? "Now go back to the character list: click the game's Back button (with the mouse, not the Escape key). It usually takes two clicks, one for each page."
            : "Click Back again if the character list is not showing yet. Setup finishes by itself once it is. If it does not, move the mouse off the game's buttons and press \"I am back on the character list\".",
        _ => "Setup is complete.",
    };

    /// <summary>The buttons to show right now.</summary>
    public IReadOnlyList<SetupCommand> Commands => new[]
    {
        new SetupCommand { Id = CmdDone, Label = "I am back on the character list", Enabled = st.Stage == Stage.Back && st.Back.Count > 0 },
        new SetupCommand { Id = CmdUndo, Label = "Undo last step", Enabled = history.Count > 0 && !Finished },
        new SetupCommand { Id = CmdRestart, Label = "Start over", Enabled = true },
    };

    /// <summary>
    /// Runs a command. For "done", pass the current picture of the game, where
    /// the mouse is (as fractions of the picture) and what the tool's own
    /// windows cover. Returns false (with Notice set) if the command was not
    /// possible.
    /// </summary>
    public bool Command(string id, Frame? current = null, double mouseX = -1, double mouseY = -1, IReadOnlyList<RectangleF>? covered = null)
    {
        SetupCommand? command = Commands.FirstOrDefault(c => c.Id == id);
        if (command == null || !command.Enabled) return Say(false, "That is not possible right now.");
        candidate = null;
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
            case CmdDone:
                return Done(current, mouseX, mouseY, covered ?? Array.Empty<RectangleF>());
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

    private ClickVerdict Accept(State next, string notice)
    {
        history.Push(st);
        st = next;
        Say(true, notice);
        return new ClickVerdict { Accepted = true, Message = notice };
    }

    /// <summary>
    /// Feeds one left-click the person made on the game.
    /// fx, fy: position as fractions of the picture area. timeMs: when it
    /// happened. before: the latest picture taken before the click (none
    /// after it), with its TakenMs on the same clock, or null if there is
    /// none. covered: the parts of the picture (as fractions) hidden by the
    /// tool's own windows at that moment.
    /// </summary>
    public ClickVerdict Click(double fx, double fy, long timeMs, Frame? before, IReadOnlyList<RectangleF> covered)
    {
        if (Finished) return Refuse("Setup is already complete.");
        if (!(fx >= 0 && fx <= 1 && fy >= 0 && fy <= 1)) return Refuse("That click was outside the game's picture.");
        candidate = null;

        // a picture only counts if it was taken between the previous click and this one
        Frame? shot = before != null && before.TakenMs <= timeMs && before.TakenMs > st.LastClickMs ? before : null;
        if (shot != null)
        {
            if (Px.IsBlack(shot))
                return Refuse("The picture of the game is completely black. Switch the game to windowed or borderless mode and press \"Start over\".");
            if (st.FrameW != 0 && (shot.W != st.FrameW || shot.H != st.FrameH))
                return Refuse("The game window changed size during setup. Press \"Start over\" and do not resize the game until setup is done.");
        }
        const string noPicture = "That click came before I could take a picture of the game. Wait a second and click the same place again.";
        const string moveBar = " Move the tool's bar somewhere else and click again.";

        State next = st.Clone();
        next.LastClickMs = timeMs;

        // ---- the list area: two corner clicks ------------------------------
        if (st.Stage == Stage.ListCorner1)
        {
            if (shot == null) return Refuse(noPicture);
            next.FrameW = shot.W;
            next.FrameH = shot.H;
            (next.Corner1X, next.Corner1Y) = Eyes.Cell(shot, fx, fy);
            next.Clean.Add(new Clean(shot, fx, fy, covered.ToList()));
            next.Stage = Stage.ListCorner2;
            return Accept(next, "");
        }

        double wu = st.FrameW * (double)Tuning.Grid / st.FrameH; // the picture's width in grid cells
        int cx = (int)Math.Round(fx * wu), cy = (int)Math.Round(fy * Tuning.Grid);

        bool IsCovered(IReadOnlyList<RectangleF> hidden, double left, double top, double w, double h) => hidden.Any(c => c.IntersectsWith(Fractions(wu, left, top, w, h)));

        if (st.Stage == Stage.ListCorner2)
        {
            if (shot == null) return Refuse(noPicture);
            int x0 = Math.Max(0, Math.Min(st.Corner1X, cx)), y0 = Math.Max(0, Math.Min(st.Corner1Y, cy));
            int w = Math.Abs(st.Corner1X - cx), h = Math.Abs(st.Corner1Y - cy);
            if (w < Tuning.ListAreaMinSize || h < Tuning.ListAreaMinSize)
                return Refuse("That area is too small. Click the corner diagonally opposite the first one, so that the whole character list lies between the two clicks.");
            if (IsCovered(covered, x0, y0, w, h)) return Refuse("The tool's bar is covering part of the character list." + moveBar);
            next.List = new Area { X = x0, Y = y0, W = w, H = h };
            next.Clean.Add(new Clean(shot, fx, fy, covered.ToList()));
            next.Stage = Stage.Create;
            return Accept(next, "");
        }

        // ---- the button that opens character creation ----------------------
        if (st.Stage == Stage.Create)
        {
            var place = new Look { X = cx, Y = cy, W = Tuning.LookW, H = Tuning.LookH };
            if (IsCovered(covered, place.X - place.W / 2, place.Y - place.H / 2, place.W, place.H))
                return Refuse("The tool's bar is covering the place you clicked." + moveBar);
            byte[]? atClick = shot == null ? null : Px.Patch(shot, cx, cy, place.W, place.H);
            byte[]? seen = null;
            // best: a picture from one of the corner clicks, when the mouse was up at the list and not on this button
            for (int i = st.Clean.Count - 1; i >= 0 && seen == null; i--)
            {
                Clean c = st.Clean[i];
                if (OnButton(wu, place, c.MouseX, c.MouseY)) continue;
                if (IsCovered(c.Covered, place.X - place.W / 2, place.Y - place.H / 2, place.W, place.H)) continue;
                byte[] then = Px.Patch(c.Picture, cx, cy, place.W, place.H);
                if (atClick != null && Px.Likeness(then, atClick, place.W, place.H) < Tuning.SameButtonMin) continue; // not what is there now
                seen = then;
            }
            seen ??= atClick;
            if (seen == null)
                return Refuse("That click came before I could take a picture of the game. Go back to the character list, wait a second and click the button again.");
            if (Px.IsFlat(seen, place.W, place.H))
                return Refuse("There is too little to see at the place you clicked for me to recognise it later. Go back to the character list and click right on the lettering of the button.");
            place.Pixels = Convert.ToBase64String(seen);
            next.Provisional = place;
            next.Create = new Spot(fx, fy);
            next.Clean.Clear(); // the big pictures are not needed any more
            next.Stage = Stage.Race;
            return Accept(next, "");
        }

        // ---- everything after that is only a place ------------------------
        var spot = new Spot(fx, fy);
        switch (st.Stage)
        {
            case Stage.Race:
                // a picture taken a good second after the create click still showing the list: creation never opened
                if (shot != null && st.Provisional != null && shot.TakenMs >= st.LastClickMs + 1000
                    && Eyes.Compare(st.Provisional.Bytes, st.Provisional, shot).Whole >= Tuning.SameButtonMin)
                    return Refuse("The character list still seems to be showing, so character creation has not opened. Press \"Undo last step\" and click the button that opens character creation again.");
                next.Race = spot;
                next.Stage = Stage.Class;
                return Accept(next, "");
            case Stage.Class:
                next.Class = spot;
                next.Stage = Stage.Customize;
                return Accept(next, "");
            case Stage.Customize:
                next.Customize = spot;
                next.Stage = Stage.RandomName;
                return Accept(next, "");
            case Stage.RandomName:
                next.RandomName = spot;
                next.Stage = Stage.Finish;
                return Accept(next, "");
            case Stage.Finish:
                next.Finish = spot;
                next.Stage = Stage.Okay;
                return Accept(next, "");
            case Stage.Okay:
                next.Okay = spot;
                next.Stage = Stage.Back;
                return Accept(next, "");
            default: // Back
                next.Back.Add(spot);
                return Accept(next, next.Back.Count == 1 ? "Recorded the Back button." : $"Recorded Back click {next.Back.Count}.");
        }
    }

    private static RectangleF Fractions(double wu, double left, double top, double w, double h) =>
        RectangleF.FromLTRB((float)(left / wu), (float)(top / Tuning.Grid), (float)((left + w) / wu), (float)((top + h) / Tuning.Grid));

    /// <summary>True if the mouse (as fractions of the picture) is on the button or close enough to light it up.</summary>
    private static bool OnButton(double wu, Look place, double mouseX, double mouseY)
    {
        int clear = Tuning.MouseClear;
        return Fractions(wu, place.X - place.W / 2 - clear, place.Y - place.H / 2 - clear, place.W + 2 * clear, place.H + 2 * clear).Contains((float)mouseX, (float)mouseY);
    }

    private SavedSetup Build(byte[] createLook)
    {
        Look place = st.Provisional!;
        return new SavedSetup
        {
            PictureWidth = st.FrameW,
            PictureHeight = st.FrameH,
            Create = st.Create,
            Race = st.Race,
            Class = st.Class,
            Customize = st.Customize,
            RandomName = st.RandomName,
            Finish = st.Finish,
            Okay = st.Okay,
            Back = new List<Spot>(st.Back),
            CreateLook = new Look { X = place.X, Y = place.Y, W = place.W, H = place.H, Pixels = Convert.ToBase64String(createLook) },
            List = st.List,
            Settings = new Settings { Speed = Settings.Speed },
        };
    }

    /// <summary>True while the only thing left is for the game to be back on its character list.</summary>
    public bool AwaitingList => st.Stage == Stage.Back;

    /// <summary>
    /// While AwaitingList, show it each new picture of the game together with
    /// where the mouse is (as fractions of the picture) and what the tool's
    /// own windows cover. Setup finishes by itself once the character list is
    /// showing again and the create-character button looks the same in two
    /// pictures in a row, with the mouse off it and nothing covering it; the
    /// button's picture is taken from the later of the two. True if it
    /// finished. Says nothing while it has not.
    /// </summary>
    public bool Arrived(Frame current, double mouseX, double mouseY, IReadOnlyList<RectangleF> covered)
    {
        byte[]? earlier = candidate;
        candidate = null;
        if (st.Stage != Stage.Back || st.Back.Count == 0 || st.Provisional == null) return false;
        if (current.TakenMs < st.LastClickMs + Tuning.AfterClickMs) return false; // may still show what was there before the click
        if (Px.IsBlack(current) || current.W != st.FrameW || current.H != st.FrameH) return false;
        Look place = st.Provisional;
        double wu = st.FrameW * (double)Tuning.Grid / st.FrameH;
        if (OnButton(wu, place, mouseX, mouseY)) return false; // the button may be showing its mouse-over look
        if (covered.Any(c => c.IntersectsWith(Fractions(wu, place.X - place.W / 2, place.Y - place.H / 2, place.W, place.H)))) return false;
        if (!Eyes.Compare(place.Bytes, place, current).ButtonThere) return false; // not the character list
        byte[] now = Px.Patch(current, place.X, place.Y, place.W, place.H);
        if (Px.IsFlat(now, place.W, place.H)) return false;
        // the same in two pictures in a row: the list has finished appearing
        if (earlier != null && Px.Difference(earlier, now) <= Tuning.SpotSteadyMax) return Complete(now);
        candidate = now;
        return false;
    }

    /// <summary>The person says the character list is showing: check it, and take the button's picture from what is showing now.</summary>
    private bool Done(Frame? current, double mouseX, double mouseY, IReadOnlyList<RectangleF> covered)
    {
        if (current == null) return Say(false, "I cannot see the game right now. Click on the game window and press this again.");
        if (Px.IsBlack(current)) return Say(false, "The picture of the game is completely black.");
        if (current.W != st.FrameW || current.H != st.FrameH) return Say(false, "The game window changed size during setup. Press \"Start over\".");
        Look place = st.Provisional!;
        double wu = st.FrameW * (double)Tuning.Grid / st.FrameH;
        if (covered.Any(c => c.IntersectsWith(Fractions(wu, place.X - place.W / 2, place.Y - place.H / 2, place.W, place.H))))
            return Say(false, "The tool's bar is covering the button that opens character creation. Move the bar to the other edge and press this again.");
        if (OnButton(wu, place, mouseX, mouseY))
            return Say(false, "The mouse is on the button that opens character creation. Move it away and press this again.");
        if (!Eyes.Compare(place.Bytes, place, current).ButtonThere)
            return Say(false, "I cannot see the character list: the button that opens character creation is not showing where you clicked it. Go back to the character list and press this again.");
        return Complete(Px.Patch(current, place.X, place.Y, place.W, place.H));
    }

    private bool Complete(byte[] createLook)
    {
        SavedSetup result = Build(createLook);
        string? problem = result.Problem();
        if (problem != null) return Say(false, problem);
        history.Push(st);
        st = st.Clone();
        st.Stage = Stage.Done;
        Result = result;
        return Say(true, "Setup is complete.");
    }
}
