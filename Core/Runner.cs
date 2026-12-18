using System.Globalization;

namespace Latchkey;

public enum RunOutcome
{
    /// <summary>The character list looks different from before: a new character exists. Stop and alert the person.</summary>
    Success,
    /// <summary>After Finish the game went back to the character list by itself, as it does when a character has been created, but the list area looks the same. The person must check. Nothing more was clicked.</summary>
    ProbablyCreated,
    /// <summary>The cancellation token was cancelled.</summary>
    Cancelled,
    /// <summary>It cannot go on; RunResult.Reason says why.</summary>
    GaveUp,
}

public sealed class RunResult
{
    public RunOutcome Outcome { get; init; }
    /// <summary>One sentence for the person.</summary>
    public string Reason { get; init; } = "";
    public override string ToString() => $"{Outcome}: {Reason}";
}

public enum RunPhase { Starting, WaitingForGame, Attempting, GoingBack, WaitingBetweenAttempts, Finished }

/// <summary>
/// Keeps trying to create the character until it works. Create one, hook the
/// events, call Run on a background thread.
///
/// One attempt is the person's own clicks from setup, made again at the
/// places where they were made: create, race, class, Customize, random name,
/// Finish, then Okay on the game's message and Back until the character list
/// is showing again. Nothing on the way is recognised by its looks, so no
/// button can fail to be "found". The tool recognises exactly one screen, the
/// character list, and uses that for the three things that must not go wrong:
///   - an attempt only starts on the character list;
///   - the buttons of the creation pages are only clicked while the character
///     list is gone (the list screen has other buttons at those places). It
///     looks before the mouse sets off and again when the mouse has arrived;
///   - when the list is showing again and looks different from before, a
///     character exists: it stops and clicks nothing more.
/// </summary>
public sealed class Runner
{
    private readonly IGameSurface game;
    private readonly SavedSetup setup;
    private readonly IClock clock;
    private readonly Random random;
    private CancellationToken cancel;

    /// <summary>A short line for the person's activity log.</summary>
    public event Action<string>? Activity;
    /// <summary>A detailed line for the log file.</summary>
    public event Action<string>? Detail;
    /// <summary>A picture worth keeping, with a short reason (usable in a file name).</summary>
    public event Action<Frame, string>? Picture;
    /// <summary>Headline and detail for a status display.</summary>
    public event Action<string, string>? Status;
    /// <summary>The run goes on, but it is waiting for the person: they should come and look.</summary>
    public event Action<string>? Attention;

    /// <summary>Attempts started: times the create-character button was clicked.</summary>
    public int Attempts { get; private set; }
    /// <summary>Times Finish was clicked.</summary>
    public int Finishes { get; private set; }
    /// <summary>Times the game's message was seen after Finish.</summary>
    public int Messages { get; private set; }
    /// <summary>Times the create-character button did not open character creation.</summary>
    public int NoOpens { get; private set; }
    /// <summary>Attempts broken off before Finish (a click could not be made, or the character list was unexpectedly showing).</summary>
    public int BrokenOff { get; private set; }
    /// <summary>Times the game went out of sight in the middle of an attempt.</summary>
    public int Interruptions { get; private set; }
    /// <summary>Times it could not get back to the character list by itself and waited for the person.</summary>
    public int Stuck { get; private set; }
    public RunPhase Phase { get; private set; } = RunPhase.Starting;

    public Runner(IGameSurface game, SavedSetup setup, IClock clock, Random random)
    {
        this.game = game;
        this.setup = setup;
        this.clock = clock;
        this.random = random;
    }

    // ---- state of a run ----------------------------------------------------

    /// <summary>The game cannot be seen or clicked right now (another window is in front, or its picture changed size).</summary>
    private sealed class Interrupted : Exception { }

    private enum Where
    {
        /// <summary>The character list is showing.</summary>
        List,
        /// <summary>The character list is gone: its button is not there.</summary>
        Away,
        /// <summary>Neither is certain: the picture is black, or the button is there but not in its normal look (the mouse is on it). Nothing is clicked.</summary>
        Unclear,
    }

    private enum Clicked { Yes, WrongScreen, No }
    private enum ListVerdict { Same, Changed, NotShowing }

    /// <summary>One picture of the list area: its pixels and the mean colour of each block.</summary>
    private sealed record ListPicture(byte[] Pixels, byte[] Blocks);

    // the attempt in progress; kept across an interruption
    private bool away;              // the create-character button was clicked and the attempt has not been wound up yet
    private bool finished;          // Finish was clicked
    private bool answerAwaited;     // the wait for the game's answer has been done
    private bool sawMessage;        // a message appeared at, or was cleared from, the place of the Okay button
    private int backClicks;         // Back clicks made
    private int rounds;             // times Okay and Back have been gone through
    private string brokeOff = "";   // why the attempt stopped before Finish, if it did
    private byte[]? listAtStart;    // the list area when the attempt started
    private bool listPlain;         // that area had too little in it to be recognised by
    private byte[]? okaySpotBefore; // the place of the Okay button just before Finish
    private long lostSightMs = -1;  // when the game went out of sight during this attempt

    private int noOpenRun, noMessageRun;
    private bool parkedWhileWaiting, warnedNoMessage;
    private long? lastKeptMs, lastWaitLogMs;
    private string lastWaitKind = "";
    private byte[]? low, high;      // the list area so far in this run: lowest and highest colour of each block

    // ---- small helpers -----------------------------------------------------

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private void Say(string line) { Activity?.Invoke(line); Detail?.Invoke(line); }
    private void Log(string line) => Detail?.Invoke(line);
    private void Show(string headline, string detail) => Status?.Invoke(headline, detail);
    private void Keep(Frame f, string reason) => Picture?.Invoke(f, reason);

    private void Sleep(int ms)
    {
        while (ms > 0)
        {
            cancel.ThrowIfCancellationRequested();
            int step = Math.Min(ms, 100);
            clock.Sleep(step);
            ms -= step;
        }
        cancel.ThrowIfCancellationRequested();
    }

    /// <summary>A picture of the game at the size it had in setup; anything else is an interruption.</summary>
    private Frame Shot()
    {
        cancel.ThrowIfCancellationRequested();
        Frame? f = game.InFront ? game.Capture() : null;
        if (f == null || setup.SizeProblem(f.W, f.H) != null) throw new Interrupted();
        return f;
    }

    /// <summary>
    /// Where the game is, judged from one picture. With 'listMustBeGone' - used
    /// right after the create click, to make sure character creation really
    /// opened - "away" also needs the area of the character list to look
    /// unlike the list: something lying on top of the button (a notification,
    /// say) must not make the list screen pass for a creation page. A list
    /// area with nothing in it cannot be used for that.
    /// </summary>
    private Where See(Frame f, out string numbers, bool listMustBeGone = false)
    {
        Sight sight = Eyes.Look(setup, f);
        if (sight.Black || sight.ListShowing)
        {
            numbers = sight.ToString();
            return sight.Black ? Where.Unclear : Where.List;
        }
        bool listGone = true;
        string list = "list area: too plain to judge by";
        if (listAtStart != null && !listPlain)
        {
            Area a = setup.List!;
            double like = Px.Likeness(listAtStart, Eyes.ListPixels(setup, f), a.W, a.H);
            listGone = like < Tuning.ListGoneMax;
            list = F($"list area likeness to the list {like:F2} (gone is below {Tuning.ListGoneMax:F2})");
        }
        numbers = $"{sight}; {list}";
        if (sight.ButtonThere) return Where.Unclear; // the button is there, only not in its normal look
        return listGone || !listMustBeGone ? Where.Away : Where.Unclear;
    }

    /// <summary>
    /// Looks where the game is. If that is unclear - most often because the
    /// mouse is resting on the create-character button - it moves the mouse
    /// away and looks again, a few times.
    /// </summary>
    private Where LookAround(out Frame f, out string numbers)
    {
        f = Shot();
        Where now = See(f, out numbers);
        for (int looks = 1; now == Where.Unclear && looks < Tuning.UnclearLooks; looks++)
        {
            game.Park();
            Sleep(Tuning.PollMs * 2);
            f = Shot();
            now = See(f, out numbers);
        }
        return now;
    }

    /// <summary>
    /// One click, tried again a few times if the mouse did not get there.
    /// With 'onlyWhileAway' it is a click on a creation page: when the mouse
    /// has arrived the game is looked at once more, and nothing is pressed
    /// unless the character list is still gone. Losing sight of the game is
    /// an interruption.
    /// </summary>
    private Clicked Click(string what, Spot at, bool onlyWhileAway)
    {
        for (int tries = 1; ; tries++)
        {
            cancel.ThrowIfCancellationRequested();
            if (!game.InFront) throw new Interrupted();
            bool wrongScreen = false;
            string numbers = "";
            Func<bool>? stillRight = !onlyWhileAway ? null : () =>
            {
                Frame? f = game.InFront ? game.Capture() : null;
                if (f == null || setup.SizeProblem(f.W, f.H) != null) return false; // out of sight; dealt with below
                if (See(f, out numbers) == Where.Away) return true;
                wrongScreen = true;
                return false;
            };
            if (game.Click(at.X, at.Y, stillRight))
            {
                Log($"clicked {what} at {at}");
                return Clicked.Yes;
            }
            cancel.ThrowIfCancellationRequested();
            if (!game.InFront) throw new Interrupted();
            if (wrongScreen)
            {
                Log($"did NOT click {what}: when the mouse got there the character list was no longer clearly gone - {numbers}");
                game.Park();
                Sleep(Tuning.AfterParkMs);
                return Clicked.WrongScreen;
            }
            Log($"could not click {what} at {at} (try {tries} of {Tuning.ClickTries}): the mouse did not get there, or something lies on top of that place");
            if (tries >= Tuning.ClickTries) break;
            Sleep(Tuning.ClickRetryMs);
        }
        game.Park();
        Sleep(Tuning.AfterParkMs);
        return Clicked.No;
    }

    private RunResult End(RunOutcome outcome, string reason)
    {
        Phase = RunPhase.Finished;
        Say(reason);
        Show(outcome switch
        {
            RunOutcome.Success => "Character created",
            RunOutcome.ProbablyCreated => "Probably created - please check",
            RunOutcome.Cancelled => "Stopped",
            _ => "Gave up",
        }, reason);
        return new RunResult { Outcome = outcome, Reason = reason };
    }

    // ---- the run -----------------------------------------------------------

    /// <summary>Runs until a character is created, it gives up, or the token is cancelled. Blocks.</summary>
    public RunResult Run(CancellationToken token)
    {
        cancel = token;
        string? problem = setup.Problem();
        if (problem != null) return End(RunOutcome.GaveUp, "The saved setup is not usable: " + problem);
        Log(F($"run starts: speed {setup.Settings.Speed}; setup made at {setup.PictureWidth}x{setup.PictureHeight}; clicks: create {setup.Create}, race {setup.Race}, class {setup.Class}, Customize {setup.Customize}, random name {setup.RandomName}, Finish {setup.Finish}, Okay {setup.Okay}, Back {string.Join(" / ", setup.Back)}; list area {setup.List!.X},{setup.List.Y} {setup.List.W}x{setup.List.H} cells"));
        try
        {
            while (true)
            {
                RunResult? result = Round();
                if (result != null) return result;
            }
        }
        catch (OperationCanceledException)
        {
            return End(RunOutcome.Cancelled, "Stopped on request.");
        }
    }

    /// <summary>One look at the game and whatever follows from it. Null = carry on.</summary>
    private RunResult? Round()
    {
        cancel.ThrowIfCancellationRequested();
        if (!game.Attach())
        {
            Wait("attach", "Waiting for the game", "The game window was not found.", Tuning.NotReadyRetryMs);
            return null;
        }
        if (!game.Ready(out string why))
        {
            Wait("ready:" + why, "Waiting for the game", why, Tuning.NotReadyRetryMs);
            return null;
        }

        try
        {
            Frame? f = game.InFront ? game.Capture() : null;
            if (f == null)
            {
                Wait("front", "Waiting for the game", "The game is not the window in front.", Tuning.WaitingLookMs);
                return null;
            }
            string? size = setup.SizeProblem(f.W, f.H);
            if (size != null)
            {
                Wait("size", "The game's picture has another size", size + " Nothing is clicked meanwhile.", Tuning.WaitingLookMs);
                return null;
            }

            if (away)
            {
                // an attempt is unfinished: wind it up - unless the game was out of sight for so long that anything may be showing now
                if (lostSightMs < 0 || clock.NowMs - lostSightMs <= Tuning.ResumeWithinMs)
                {
                    lostSightMs = -1;
                    return ComeBack();
                }
                away = false;
                lostSightMs = -1;
                if (!Eyes.Look(setup, f).ListShowing)
                    return GetStuck(f, $"the game was out of sight for more than {Tuning.ResumeWithinMs / 1000} seconds in the middle of the attempt, so the attempt is not carried on");
                Say($"Attempt {Attempts}: the game was out of sight for a long time in the middle of the attempt; it is back on the character list now.");
            }

            Sight sight = Eyes.Look(setup, f);
            if (sight.Black)
            {
                Wait("black", "The game's picture is black", "The game cannot be seen in this display mode. Switch it to windowed or borderless mode.", Tuning.WaitingLookMs, f, "black");
                return null;
            }
            if (!sight.ListShowing)
            {
                if (!parkedWhileWaiting)
                {
                    // perhaps only because the mouse is resting on the button: move it away once and look again
                    parkedWhileWaiting = true;
                    game.Park();
                    Sleep(Tuning.AfterParkMs);
                    return null;
                }
                Wait("not-list", "Waiting - the character list is not showing",
                    "Bring the game to its character list. Nothing is clicked until it is showing.", Tuning.WaitingLookMs, f, "not-list", sight.ToString());
                return null;
            }
            parkedWhileWaiting = false;
            lastWaitKind = "";
            return Attempt();
        }
        catch (Interrupted)
        {
            Interruptions++;
            Phase = RunPhase.WaitingForGame;
            if (away && lostSightMs < 0) lostSightMs = clock.NowMs;
            if (away && !finished && brokeOff.Length == 0)
            {
                brokeOff = "the game went out of sight";
                BrokenOff++;
            }
            Say(away
                ? "The game went out of sight in the middle of an attempt. Will find out how it ended when the game is back."
                : "The game went out of sight. Will carry on when it is back.");
            Log(F($"interruption {Interruptions}: the game is not in front or its picture changed size; attempt in progress: {away}, Finish clicked: {finished}"));
            Show("Interrupted", "The game is not in front. Carrying on when it is.");
            game.Park();
            Sleep(Tuning.InterruptionWaitMs);
            return null;
        }
    }

    /// <summary>Reports a waiting state (on change, then about once a minute, with a picture if there is one) and waits.</summary>
    private void Wait(string kind, string headline, string detail, int ms, Frame? picture = null, string reason = "", string numbers = "")
    {
        Phase = RunPhase.WaitingForGame;
        Show(headline, detail);
        long now = clock.NowMs;
        if (kind != lastWaitKind || lastWaitLogMs == null || now - lastWaitLogMs >= Tuning.KeepPictureEveryMs)
        {
            if (kind != lastWaitKind) Activity?.Invoke(headline + ". " + detail);
            Log("waiting: " + detail + (numbers.Length > 0 ? " [" + numbers + "]" : ""));
            lastWaitKind = kind;
            lastWaitLogMs = now;
        }
        if (picture != null && (lastKeptMs == null || now - lastKeptMs >= Tuning.KeepPictureEveryMs))
        {
            lastKeptMs = now;
            Keep(picture, reason);
        }
        Sleep(ms);
    }

    private RunResult? Pause()
    {
        (int min, int max) = setup.Settings.Speed switch
        {
            Speed.Slow => (Tuning.SlowMinMs, Tuning.SlowMaxMs),
            Speed.Fast => (Tuning.FastMinMs, Tuning.FastMaxMs),
            _ => (Tuning.NormalMinMs, Tuning.NormalMaxMs),
        };
        int wait = random.Next(min, max + 1);
        Phase = RunPhase.WaitingBetweenAttempts;
        Log(F($"pause before the next attempt: {wait} ms (range {min}-{max} ms)"));
        Show("Waiting before the next attempt", $"Next attempt in about {wait / 1000} s. Attempts so far: {Attempts}.");
        Sleep(wait);
        return null;
    }

    // ---- one attempt -------------------------------------------------------

    private RunResult? Attempt()
    {
        // The starting point: the character list, with the mouse off everything that is looked at.
        game.Park();
        Sleep(Tuning.AfterParkMs);
        Frame f = Shot();
        Sight sight = Eyes.Look(setup, f);
        if (!sight.ListShowing) return null; // gone again; the next round looks afresh

        // A list that looks different from before means a character exists already: never click again then.
        // Otherwise these same pictures are added to what the list is known to look like.
        List<ListPicture>? taken;
        if (low == null)
        {
            taken = ListPictures(Tuning.ListLearnSamples, Tuning.ListLearnGapMs, "to learn what it looks like");
            if (taken == null) return null;
            Learn(taken);
        }
        else
        {
            taken = ListPictures(Tuning.ListSamples, Tuning.ListSampleGapMs, "before the attempt");
            if (taken == null) return null;
            if (Different(taken, "before the attempt"))
            {
                ListVerdict sure = ConfirmChanged("before the attempt");
                if (sure == ListVerdict.Changed)
                    return End(RunOutcome.Success, "The character list looks different from before: a new character exists. Its name is the one the game's Randomize button picked. Nothing more is clicked.");
                return null; // it went away, or settled back: look afresh
            }
            Learn(taken);
        }
        listAtStart = taken[^1].Pixels;
        listPlain = Px.IsFlat(listAtStart, setup.List!.W, setup.List.H);

        Attempts++;
        finished = answerAwaited = sawMessage = false;
        backClicks = rounds = 0;
        brokeOff = "";
        okaySpotBefore = null;
        lostSightMs = -1;
        Phase = RunPhase.Attempting;
        Show($"Attempt {Attempts}", "Clicking through character creation.");
        Activity?.Invoke($"Attempt {Attempts} starts.");
        Log(F($"attempt {Attempts} starts on the character list: {sight}{(listPlain ? "; the list area is too plain to be recognised by" : "")}"));
        if (Attempts == 1) Keep(f, "a1-0-list");

        // 1. open character creation
        if (Click("the create-character button", setup.Create!, onlyWhileAway: false) != Clicked.Yes)
        {
            Say($"Attempt {Attempts}: could not click the create-character button (the mouse was moved, or something lies on top of it). Trying again shortly.");
            Attempts--;
            Sleep(Tuning.WaitingLookMs);
            return null;
        }
        away = true;
        Where now = AfterCreate(out f, out string numbers);
        if (now != Where.Away)
        {
            away = false;
            NoOpens++;
            noOpenRun++;
            Keep(f, "no-open");
            Log("character creation did not open: " + numbers);
            if (now == Where.Unclear)
                return GetStuck(f, "after clicking the create-character button the tool cannot tell what the game is showing");
            Say($"Attempt {Attempts}: the create-character button did not open character creation ({noOpenRun} in a row).");
            if (noOpenRun >= Tuning.NoOpenGiveUp)
                return End(RunOutcome.GaveUp, $"Gave up: {noOpenRun} times in a row the button that opens character creation did nothing. Check that the game lets you create a character at all (the character limit may be reached) and that nothing is lying on top of the game.");
            // a message of the game may be in the way: one click on the place of its Okay button
            Click("the place of the Okay button, in case a message is in the way", setup.Okay!, onlyWhileAway: false);
            return Pause();
        }
        noOpenRun = 0;
        Log("character creation has opened: " + numbers);
        Sleep(Tuning.PageSettleMs);

        // 2. the clicks on the creation pages
        bool ok = Step("a1-1-race", "your race", setup.Race!, Tuning.StepMs, Tuning.ChoiceClicks)
            && Step("a1-2-class", "your class", setup.Class!, Tuning.StepMs, Tuning.ChoiceClicks)
            && Step("a1-3-customize", "the Customize button", setup.Customize!, Tuning.CustomizeMs)
            && Step("a1-4-random-name", "the random-name button", setup.RandomName!, Tuning.RandomNameMs, Tuning.ChoiceClicks);
        if (ok && Step("a1-5-finish", "the Finish button", setup.Finish!, 0, 1, beforeFinish: true))
        {
            finished = true;
            Finishes++;
        }
        else BrokenOff++;

        // 3. the game's answer, and back to the character list
        return ComeBack();
    }

    /// <summary>
    /// After the create click: waits for the character list to be gone in two
    /// looks in a row - its button and the list itself. Gives the last look
    /// back: Away if it opened; List if the list is still plainly showing
    /// after OpenWaitMs; Unclear if it could not be told for OpenMaxMs.
    /// </summary>
    private Where AfterCreate(out Frame f, out string numbers)
    {
        long start = clock.NowMs;
        int gone = 0;
        Sleep(Tuning.AfterParkMs);
        while (true)
        {
            f = Shot();
            Where now = See(f, out numbers, listMustBeGone: true);
            gone = now == Where.Away ? gone + 1 : 0;
            if (gone >= 2) return Where.Away;
            long waited = clock.NowMs - start;
            if (now == Where.List && waited >= Tuning.OpenWaitMs) return Where.List;
            if (now != Where.Away && waited >= Tuning.OpenMaxMs) return now;
            Sleep(Tuning.PollMs);
        }
    }

    /// <summary>
    /// A click on a creation page, made 'times' times. It is only made while
    /// the character list is gone: on the list screen other buttons are at
    /// these places. False if it was not made; the rest of the attempt is
    /// then skipped.
    /// </summary>
    private bool Step(string pictureName, string what, Spot at, int pauseAfterMs, int times = 1, bool beforeFinish = false)
    {
        for (int time = 1; time <= times; time++)
        {
            Where now = LookAround(out Frame f, out string numbers);
            if (now != Where.Away)
            {
                brokeOff = now == Where.List
                    ? $"the character list was showing again before {what} was clicked"
                    : $"the tool could not tell what the game was showing before clicking {what}";
                Log($"not clicking {what}: {numbers}");
                Keep(f, "broken-off");
                return false;
            }
            if (Attempts == 1 && time == 1) Keep(f, pictureName); // the first attempt of a run is kept in pictures, one before each click
            if (beforeFinish) okaySpotBefore = Eyes.SpotPixels(f, setup.Okay!);
            Clicked made = Click(time == 1 ? what : what + " once more, to be sure", at, onlyWhileAway: true);
            if (made != Clicked.Yes)
            {
                brokeOff = made == Clicked.WrongScreen
                    ? $"the game was no longer on a creation page when {what} was about to be clicked"
                    : $"{what} could not be clicked (the mouse was moved, or something lies on top of it)";
                return false;
            }
            Sleep(pauseAfterMs);
        }
        return true;
    }

    // ---- the answer, back to the list, and what happened -------------------

    /// <summary>
    /// Winds an attempt up: waits for the game's answer, clicks Okay and Back
    /// until the character list is showing, then judges whether a character
    /// was created. Also where a run picks up after an interruption.
    /// </summary>
    private RunResult? ComeBack()
    {
        Phase = RunPhase.GoingBack;
        if (finished && !answerAwaited)
        {
            answerAwaited = true; // not repeated after an interruption
            Show($"Attempt {Attempts}", "Finish clicked; waiting for the game's answer.");
            AwaitAnswer();
        }
        Show($"Attempt {Attempts}", "Going back to the character list.");

        Where now = LookAround(out Frame f, out string numbers);
        while (now == Where.Away && rounds < Tuning.ReturnRounds)
        {
            if (rounds > 0)
            {
                // Okay and Back did not lead to the list. The game's answer may still be on its way: wait, longer each time.
                int gap = Tuning.RoundGapMs << (rounds - 1);
                Log(F($"not back on the character list after going through Okay and Back {rounds} time(s); trying again in {gap} ms [{numbers}]"));
                Sleep(gap);
                now = LookAround(out f, out numbers);
                if (now != Where.Away) break;
            }
            rounds++;
            if (Attempts == 1 && rounds == 1) Keep(f, "a1-7-okay");
            OkayAndBack(f);
            now = LookAround(out f, out numbers);
        }
        if (now != Where.List)
        {
            away = false;
            Log("could not get back to the character list: " + numbers);
            return GetStuck(f, now == Where.Unclear
                ? "the tool cannot tell what the game is showing"
                : $"Okay and Back were clicked {rounds} times over and the character list is still not showing");
        }

        // On the character list. Did the game come here by itself, and does the list look different?
        bool byItself = finished && backClicks == 0;
        Log(F($"back on the character list after {backClicks} Back click(s){(byItself ? " - the game came back BY ITSELF after Finish" : "")}"));
        Sleep(Tuning.ListSettleMs);
        List<ListPicture>? taken = ListPictures(Tuning.ListCheckSamples, Tuning.ListCheckGapMs, "after the attempt");
        if (taken == null) return null; // it went away again; the next round carries on from here
        if (Different(taken, "after the attempt"))
        {
            ListVerdict sure = ConfirmChanged("after the attempt");
            if (sure == ListVerdict.NotShowing) return null;
            if (sure == ListVerdict.Changed)
            {
                away = false;
                return End(RunOutcome.Success, $"A new character exists (attempt {Attempts}): the character list looks different from before. Its name is the one the game's Randomize button picked. Nothing more is clicked.");
            }
        }
        else Learn(taken);
        away = false;
        if (byItself)
            return End(RunOutcome.ProbablyCreated, "After Finish the game went back to the character list by itself, which is what it does when a character has been created - but the list area looks the same as before. Please check the game. Nothing more is clicked.");

        if (!finished)
        {
            Say($"Attempt {Attempts}: stopped before Finish - {brokeOff}. Back on the character list.");
        }
        else if (sawMessage)
        {
            Messages++;
            noMessageRun = 0;
            Say($"Attempt {Attempts}: the game answered with its message; closed it and went back to the character list.");
        }
        else
        {
            noMessageRun++;
            Say($"Attempt {Attempts}: no message was seen after Finish ({noMessageRun} in a row); back on the character list.");
            if (noMessageRun >= Tuning.NoMessageWarn && !warnedNoMessage)
            {
                warnedNoMessage = true;
                Say($"Warning: {noMessageRun} attempts in a row ended without the game's message showing where Okay is clicked. The clicks may not be landing on the right buttons. Watch one attempt; if it goes wrong, stop and run setup again.");
            }
        }
        return Pause();
    }

    /// <summary>
    /// After Finish: waits for the game to answer. The message cannot be read,
    /// but it puts its Okay button where there was none before, and it stands
    /// still; and if a character was created the game goes to the character
    /// list by itself. If neither is seen in time, Okay is clicked anyway.
    /// </summary>
    private void AwaitAnswer()
    {
        long start = clock.NowMs;
        Sleep(Tuning.AnswerMinMs);
        byte[]? last = null;
        while (true)
        {
            Frame f = Shot();
            if (Eyes.Look(setup, f).ListShowing)
            {
                Log(F($"after Finish: the character list is showing after {clock.NowMs - start} ms"));
                return;
            }
            byte[] spot = Eyes.SpotPixels(f, setup.Okay!);
            double change = okaySpotBefore == null ? 0 : Px.Difference(spot, okaySpotBefore);
            double moving = last == null ? double.MaxValue : Px.Difference(spot, last);
            if (change >= Tuning.SpotChangedMin && moving <= Tuning.SpotSteadyMax)
            {
                sawMessage = true;
                Log(F($"after Finish: a message is showing at the place of the Okay button after {clock.NowMs - start} ms (colour change {change:F0}, needs {Tuning.SpotChangedMin:F0}; standing still)"));
                if (Attempts == 1) Keep(f, "a1-6-answer");
                return;
            }
            if (clock.NowMs - start >= Tuning.AnswerMaxMs)
            {
                Log(F($"after Finish: no message was seen at the place of the Okay button within {Tuning.AnswerMaxMs} ms (colour change {change:F0}, needs {Tuning.SpotChangedMin:F0}); clicking it anyway"));
                Keep(f, "no-answer");
                return;
            }
            last = spot;
            Sleep(Tuning.PollMs);
        }
    }

    /// <summary>
    /// Clicks Okay and then each Back in turn. Every one of these clicks is
    /// only made while the character list is gone, and it stops as soon as
    /// the list is showing: a click too many would land on whatever the list
    /// screen has at that place.
    /// </summary>
    private void OkayAndBack(Frame f)
    {
        byte[] before = Eyes.SpotPixels(f, setup.Okay!);
        if (Click("the Okay button", setup.Okay!, onlyWhileAway: true) == Clicked.WrongScreen) return;
        Sleep(Tuning.OkayMs);
        f = Shot();
        if (See(f, out _) != Where.Away) return;
        double cleared = Px.Difference(Eyes.SpotPixels(f, setup.Okay!), before);
        if (cleared >= Tuning.SpotChangedMin) sawMessage = true;
        Log(F($"the Okay click {(cleared >= Tuning.SpotChangedMin ? "cleared something from" : "changed nothing at")} that place (colour change {cleared:F0}, needs {Tuning.SpotChangedMin:F0})"));

        for (int i = 0; i < setup.Back.Count; i++)
        {
            Clicked made = Click($"the Back button (click {i + 1} of {setup.Back.Count})", setup.Back[i], onlyWhileAway: true);
            if (made == Clicked.WrongScreen) return;
            if (made == Clicked.Yes) backClicks++;
            // the last Back brings the list; the ones before it another page
            long until = clock.NowMs + (i == setup.Back.Count - 1 ? Tuning.BackLastWaitMs : Tuning.BackStepMs);
            Sleep(Tuning.AfterParkMs);
            while (true)
            {
                if (Eyes.Look(setup, Shot()).ListShowing) return;
                if (clock.NowMs >= until) break;
                Sleep(Tuning.PollMs);
            }
        }
    }

    /// <summary>It cannot get back to the character list by itself: clicks nothing more and waits for the list.</summary>
    private RunResult? GetStuck(Frame f, string why)
    {
        Stuck++;
        Keep(f, "stuck");
        string line = $"Attempt {Attempts}: {why}. Nothing more is clicked until the character list is showing again - bring the game back to it by hand, or stop.";
        Say(line);
        Phase = RunPhase.WaitingForGame;
        Show("Waiting - please bring the game back to its character list", line);
        Attention?.Invoke(line);
        parkedWhileWaiting = false;
        lastWaitKind = "stuck";
        lastWaitLogMs = clock.NowMs;
        Sleep(Tuning.WaitingLookMs);
        return null;
    }

    // ---- does the character list look different? ---------------------------

    /// <summary>Takes pictures of the list area. Null if the character list went away while doing so.</summary>
    private List<ListPicture>? ListPictures(int count, int gapMs, string when)
    {
        var taken = new List<ListPicture>(count);
        Area a = setup.List!;
        for (int i = 0; i < count; i++)
        {
            if (i > 0) Sleep(gapMs);
            Frame f = Shot();
            if (!Eyes.Look(setup, f).ListShowing)
            {
                Log($"looking at the character list {when}: the list went away while looking");
                return null;
            }
            byte[] pixels = Eyes.ListPixels(setup, f);
            taken.Add(new ListPicture(pixels, Px.Blocks(pixels, a.W, a.H, Tuning.ListBlock)));
        }
        return taken;
    }

    /// <summary>
    /// Adds pictures to what the list is known to look like: for every block,
    /// the lowest and the highest colour seen so far in this run. Anything
    /// that moves by itself ends up with a wide range and so cannot look like
    /// a change. After the first time, a picture that on its own looks
    /// different from everything before is never taken in - whatever the
    /// other pictures taken with it look like - so a new character cannot
    /// become part of "what the list looks like".
    /// </summary>
    private void Learn(List<ListPicture> taken)
    {
        if (low == null || high == null)
        {
            low = (byte[])taken[0].Blocks.Clone();
            high = (byte[])taken[0].Blocks.Clone();
            foreach (ListPicture p in taken) Widen(p.Blocks);
            Log(F($"learned what the character list looks like ({taken.Count} pictures, {low.Length / 3} blocks)"));
            return;
        }
        // judge every picture against what was known before this batch, then take in the ones that fit
        List<ListPicture> fit = taken.Where(p => Outside(p.Blocks) < Tuning.ListChangedMin).ToList();
        foreach (ListPicture p in fit) Widen(p.Blocks);
    }

    private void Widen(byte[] blocks)
    {
        for (int j = 0; j < low!.Length; j++)
        {
            if (blocks[j] < low[j]) low[j] = blocks[j];
            if (blocks[j] > high![j]) high[j] = blocks[j];
        }
    }

    /// <summary>How many blocks of one picture lie outside everything the list has looked like before.</summary>
    private int Outside(byte[] blocks)
    {
        int count = 0;
        for (int b = 0; b < blocks.Length / 3; b++)
        {
            for (int c = 0; c < 3; c++)
            {
                int j = b * 3 + c;
                if (blocks[j] > high![j] + Tuning.ListMargin || blocks[j] < low![j] - Tuning.ListMargin)
                {
                    count++;
                    break;
                }
            }
        }
        return count;
    }

    /// <summary>
    /// True if the list area looks different from everything it has looked
    /// like before. A block counts only if it lies outside all of that in
    /// every one of the pictures, so nothing that comes and goes can count.
    /// </summary>
    private bool Different(List<ListPicture> taken, string when)
    {
        int total = low!.Length / 3, changed = 0;
        for (int b = 0; b < total; b++)
        {
            bool moved = false;
            for (int c = 0; c < 3 && !moved; c++)
            {
                int j = b * 3 + c;
                bool above = true, below = true;
                foreach (ListPicture p in taken)
                {
                    if (p.Blocks[j] <= high![j] + Tuning.ListMargin) above = false;
                    if (p.Blocks[j] >= low[j] - Tuning.ListMargin) below = false;
                }
                moved = above || below;
            }
            if (moved) changed++;
        }
        bool different = changed >= Tuning.ListChangedMin;
        Log(F($"character list {when}: {changed} of {total} blocks are outside everything seen before in all {taken.Count} pictures (needs {Tuning.ListChangedMin}) -> {(different ? "DIFFERENT" : "the same")}"));
        return different;
    }

    /// <summary>
    /// The list looked different. Before that is believed it is looked at
    /// again a few times, seconds apart: a list that is only slow to fill in
    /// again must not be taken for a new character.
    /// </summary>
    private ListVerdict ConfirmChanged(string when)
    {
        Show("The character list looks different", "Making sure before saying so. Nothing is clicked.");
        for (int round = 1; round <= Tuning.ListConfirmRounds; round++)
        {
            Sleep(Tuning.ListConfirmGapMs);
            List<ListPicture>? taken = ListPictures(Tuning.ListCheckSamples, Tuning.ListCheckGapMs, when);
            if (taken == null) return ListVerdict.NotShowing;
            if (!Different(taken, $"{when}, making sure ({round} of {Tuning.ListConfirmRounds})"))
            {
                Learn(taken);
                return ListVerdict.Same;
            }
        }
        return ListVerdict.Changed;
    }
}
