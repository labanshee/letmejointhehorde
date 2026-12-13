using System.Globalization;

namespace Latchkey;

public enum RunOutcome
{
    /// <summary>A new character exists. Stop and alert the person.</summary>
    Success,
    /// <summary>The cancellation token was cancelled.</summary>
    Cancelled,
    /// <summary>Too many failures of one kind; RunResult.Reason says which.</summary>
    GaveUp,
    /// <summary>After submitting, the screen never became recognisable. A character was probably created; the person must check. Nothing was pressed.</summary>
    ProbablyCreated,
}

public sealed class RunResult
{
    public RunOutcome Outcome { get; init; }
    /// <summary>One sentence for the person.</summary>
    public string Reason { get; init; } = "";
    public override string ToString() => $"{Outcome}: {Reason}";
}

public enum RunPhase { Starting, WaitingForGame, GoingBack, Attempting, AwaitingResult, WaitingBetweenAttempts, Finished }

/// <summary>
/// Keeps trying to create the character until it works. Create one, hook the
/// events, call Run on a background thread.
/// </summary>
public sealed class Runner
{
    private const int VkEscape = 0x1B, VkEnter = 0x0D, VkBack = 0x08, VkDelete = 0x2E;

    private readonly IGameSurface game;
    private readonly SavedSetup setup;
    private readonly IClock clock;
    private readonly Random random;
    private CancellationToken cancel;

    /// <summary>A short line for the person's activity log.</summary>
    public event Action<string>? Activity;
    /// <summary>A detailed line for the log file.</summary>
    public event Action<string>? Detail;
    /// <summary>A picture worth keeping, with a one-word reason (usable in a file name).</summary>
    public event Action<Frame, string>? Picture;
    /// <summary>Headline and detail for a status display.</summary>
    public event Action<string, string>? Status;

    /// <summary>Attempts started from the character list.</summary>
    public int Attempts { get; private set; }
    /// <summary>Times the submit button was pressed.</summary>
    public int Submits { get; private set; }
    /// <summary>Times the game answered a submit with the recorded "unavailable" message.</summary>
    public int UnavailableMessages { get; private set; }
    /// <summary>Times the game answered a submit with any other message.</summary>
    public int OtherMessages { get; private set; }
    /// <summary>Times the game lost the foreground in the middle of an attempt.</summary>
    public int Interruptions { get; private set; }
    /// <summary>Times the game went back to the list without a new character.</summary>
    public int SilentFailures { get; private set; }
    /// <summary>Times submitting changed nothing on screen.</summary>
    public int NoReactions { get; private set; }
    /// <summary>Attempts given up before submitting (a button missing, the choice not selected).</summary>
    public int Abandoned { get; private set; }
    /// <summary>The name typed in the latest attempt.</summary>
    public string LastName { get; private set; } = "";
    public RunPhase Phase { get; private set; } = RunPhase.Starting;

    public Runner(IGameSurface game, SavedSetup setup, IClock clock, Random random)
    {
        this.game = game;
        this.setup = setup;
        this.clock = clock;
        this.random = random;
    }

    // ---- state of a run ----------------------------------------------------

    private sealed class Interrupted : Exception { }

    private sealed class Abandon : Exception
    {
        public Abandon(string why) : base(why) { }
    }

    private enum Verdict { Unavailable, Other, Created, Silent, NoReaction, Unclear }

    private bool submitted;          // the submit click of the current attempt has been sent
    private bool verdictOwed;        // an attempt was submitted and its result is not known yet
    private bool verdictInterrupted; // ... and the foreground was lost while waiting for it
    private int otherRun, silentRun, noReactionRun, abandonRun;
    private long? lastKeptMs, lastWaitLogMs;
    private string lastWaitKind = "";
    private ListMemory? memory;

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

    /// <summary>A picture during an attempt; losing the foreground is an interruption.</summary>
    private Frame Shot()
    {
        cancel.ThrowIfCancellationRequested();
        Frame? f = game.InFront ? game.Capture() : null;
        return f ?? throw new Interrupted();
    }

    private void Click(Hit at)
    {
        cancel.ThrowIfCancellationRequested();
        if (!game.InFront) throw new Interrupted();
        game.Click(at.Fx, at.Fy);
    }

    private void Key(int vk)
    {
        cancel.ThrowIfCancellationRequested();
        if (!game.InFront) throw new Interrupted();
        game.Key(vk);
    }

    private RunResult End(RunOutcome outcome, string reason)
    {
        Phase = RunPhase.Finished;
        Say(reason);
        Show(outcome switch
        {
            RunOutcome.Success => "Character created",
            RunOutcome.Cancelled => "Stopped",
            RunOutcome.ProbablyCreated => "Probably created - please check",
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
        Log(F($"run starts: speed {setup.Settings.Speed}, wait for idle {setup.Settings.WaitForIdle}, {setup.Steps.Count} steps, setup width {setup.SetupWidth:F1} cells"));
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
        if (setup.Settings.WaitForIdle && !verdictOwed && game.IdleMs < Tuning.IdleNeededMs)
        {
            Phase = RunPhase.WaitingForGame;
            Show("Waiting for you", "The next attempt starts when mouse and keyboard have been left alone for a few seconds.");
            Waiting("idle", "waiting: the person is using the PC");
            Sleep(Tuning.IdleCheckMs);
            return null;
        }
        if (!game.Attach())
        {
            Phase = RunPhase.WaitingForGame;
            Show("Waiting for the game", "The game window was not found.");
            Waiting("attach", "waiting: game window not found");
            Sleep(Tuning.NotReadyRetryMs);
            return null;
        }
        if (!game.Ready(out string why))
        {
            Phase = RunPhase.WaitingForGame;
            Show("Waiting for the game", why);
            Waiting("ready:" + why, "waiting: game not ready: " + why);
            Sleep(Tuning.NotReadyRetryMs);
            return null;
        }

        try
        {
            if (verdictOwed) return Settle(Resolve());

            Frame? f = game.InFront ? game.Capture() : null;
            if (f == null)
            {
                Phase = RunPhase.WaitingForGame;
                Show("Waiting for the game", "The game is not the window in front.");
                Waiting("front", "waiting: no picture, the game is not in front");
                Sleep(Tuning.WaitingLookMs);
                return null;
            }
            Eyes.Inside seen = Eyes.LookInside(setup, f);
            switch (seen.Sight.Screen)
            {
                case ScreenKind.Black:
                    Phase = RunPhase.WaitingForGame;
                    Show("The game's picture is black", "The game cannot be seen in this display mode. Switch it to windowed or borderless mode.");
                    Waiting("black", "waiting: the picture is completely black - use windowed or borderless mode", f, "black");
                    Sleep(Tuning.WaitingLookMs);
                    return null;

                case ScreenKind.Unknown:
                    Phase = RunPhase.WaitingForGame;
                    Show("Waiting - not on the character list", "The game shows a screen the tool does not know. Nothing is clicked until the character list is showing.");
                    Waiting("unknown", "waiting: unrecognised screen, touching nothing: " + seen.Sight.Summary, f, "unknown");
                    Sleep(Tuning.WaitingLookMs);
                    return null;

                case ScreenKind.MessageUnavailable:
                case ScreenKind.MessageOther:
                    Phase = RunPhase.GoingBack;
                    Say("A message box is open; closing it.");
                    Log("leftover message box: " + seen.Sight.Summary);
                    if (seen.Sight.Screen == ScreenKind.MessageOther) Keep(f, "message");
                    CloseMessage(seen);
                    return null;

                case ScreenKind.Creation:
                    Phase = RunPhase.GoingBack;
                    Say("The game is on a character creation page; going back to the character list.");
                    Log("leftover creation page: " + seen.Sight.Summary);
                    if (!Leave()) Sleep(Tuning.WaitingLookMs);
                    return null;
            }

            // on the character list: one attempt
            lastWaitKind = "";
            return Settle(Attempt(seen));
        }
        catch (Interrupted)
        {
            Interruptions++;
            if (submitted) { verdictOwed = true; verdictInterrupted = true; }
            Phase = RunPhase.WaitingForGame;
            Say(submitted
                ? "The game lost the foreground right after submitting. Will check what happened before trying again."
                : "The game lost the foreground in the middle of an attempt. Will start again when it is back.");
            Log(F($"interruption {Interruptions}: foreground lost, submitted={submitted}"));
            Show("Interrupted", "Another window came to the front. Carrying on shortly.");
            Sleep(Tuning.InterruptionWaitMs);
            return null;
        }
        catch (Abandon reason)
        {
            Abandoned++;
            abandonRun++;
            Say("Attempt abandoned without submitting: " + reason.Message);
            Log(F($"abandoned attempt {Attempts} (abandoned in a row: {abandonRun} of {Tuning.AbandonGiveUp}); submit was not pressed"));
            if (abandonRun >= Tuning.AbandonGiveUp)
            {
                try { Leave(); } catch (Interrupted) { }
                return End(RunOutcome.GaveUp, $"Gave up: {abandonRun} attempts in a row had to be abandoned before submitting. Last reason: {reason.Message}");
            }
            return GoBackAndPause(1);
        }
    }

    /// <summary>Acts on the result of a submitted attempt.</summary>
    private RunResult? Settle(Verdict verdict)
    {
        bool interrupted = verdictInterrupted;
        verdictOwed = false;
        verdictInterrupted = false;
        submitted = false;
        switch (verdict)
        {
            case Verdict.Created:
                return End(RunOutcome.Success, $"A new character exists (attempt {Attempts}, name typed: {LastName}).");

            case Verdict.Unclear:
                return End(RunOutcome.ProbablyCreated, "After submitting, the tool could not tell what happened (an unknown screen that stayed, or a resized window). The character was probably created - please check. Nothing was pressed.");

            case Verdict.Unavailable:
                UnavailableMessages++;
                otherRun = silentRun = noReactionRun = abandonRun = 0;
                Say($"Attempt {Attempts}: the game answered \"unavailable\".");
                return GoBackAndPause(1);

            case Verdict.Other:
                OtherMessages++;
                otherRun++;
                abandonRun = 0;
                Say($"Attempt {Attempts}: the game showed a different message ({otherRun} in a row).");
                if (otherRun >= Tuning.OtherMessageGiveUp)
                {
                    try { Leave(); } catch (Interrupted) { }
                    return End(RunOutcome.GaveUp, $"Gave up: the game answered with a message other than the recorded \"unavailable\" one {otherRun} times in a row. Look at the kept pictures.");
                }
                if (otherRun >= Tuning.OtherMessageSlowAfter) Say("This keeps happening; slowing down.");
                return GoBackAndPause(otherRun >= Tuning.OtherMessageSlowAfter ? Tuning.OtherMessageSlowFactor : 1);

            case Verdict.Silent:
                abandonRun = 0;
                if (interrupted)
                {
                    Say($"Attempt {Attempts}: back on the character list with nothing new (after an interruption; not counted).");
                    return GoBackAndPause(1);
                }
                SilentFailures++;
                silentRun++;
                Say($"Attempt {Attempts}: back on the character list, but nothing was created ({silentRun} in a row).");
                if (silentRun >= Tuning.SilentGiveUp)
                    return End(RunOutcome.GaveUp, $"Gave up: {silentRun} times in a row the game went back to the character list without creating anything.");
                return GoBackAndPause(1);

            default: // NoReaction
                abandonRun = 0;
                if (interrupted)
                {
                    Say($"Attempt {Attempts}: nothing happened after submitting (after an interruption; not counted).");
                    return GoBackAndPause(1);
                }
                NoReactions++;
                noReactionRun++;
                Say($"Attempt {Attempts}: nothing happened after submitting ({noReactionRun} in a row).");
                if (noReactionRun >= Tuning.NoReactionGiveUp)
                {
                    try { Leave(); } catch (Interrupted) { }
                    return End(RunOutcome.GaveUp, $"Gave up: {noReactionRun} times in a row nothing happened after pressing the create button.");
                }
                return GoBackAndPause(1);
        }
    }

    private RunResult? GoBackAndPause(int factor)
    {
        try
        {
            Phase = RunPhase.GoingBack;
            Leave();
        }
        catch (Interrupted)
        {
            Interruptions++;
            Log(F($"interruption {Interruptions}: foreground lost while going back to the list"));
        }
        (int min, int max) = setup.Settings.Speed switch
        {
            Speed.Slow => (Tuning.SlowMinMs, Tuning.SlowMaxMs),
            Speed.Fast => (Tuning.FastMinMs, Tuning.FastMaxMs),
            _ => (Tuning.NormalMinMs, Tuning.NormalMaxMs),
        };
        int wait = random.Next(min, max + 1) * factor;
        Phase = RunPhase.WaitingBetweenAttempts;
        Log(F($"pause before the next attempt: {wait} ms (range {min}-{max} ms, factor {factor})"));
        Show("Waiting before the next attempt", $"Next attempt in about {wait / 1000} s. Attempts so far: {Attempts}.");
        Sleep(wait);
        return null;
    }

    /// <summary>Reports a waiting state: on change and then about once a minute, with a picture if there is one.</summary>
    private void Waiting(string kind, string line, Frame? picture = null, string reason = "")
    {
        long now = clock.NowMs;
        if (kind != lastWaitKind || lastWaitLogMs == null || now - lastWaitLogMs >= Tuning.KeepPictureEveryMs)
        {
            if (kind != lastWaitKind) Activity?.Invoke(line);
            Log(line);
            lastWaitKind = kind;
            lastWaitLogMs = now;
        }
        if (picture != null && (lastKeptMs == null || now - lastKeptMs >= Tuning.KeepPictureEveryMs))
        {
            lastKeptMs = now;
            Keep(picture, reason);
        }
    }

    // ---- getting back to the character list -------------------------------

    private void CloseMessage(Eyes.Inside seen)
    {
        Click(seen.OkHit);
        Log(F($"clicked {setup.Ok!.Label} at {seen.OkHit.Fx:F3},{seen.OkHit.Fy:F3} (likeness {seen.OkHit.Score:F2})"));
        Sleep(Tuning.AfterClickMs);
        long until = clock.NowMs + Tuning.LeaveStepWaitMs;
        while (clock.NowMs < until)
        {
            Eyes.Inside now = Eyes.LookInside(setup, Shot());
            if (now.Sight.Screen is not (ScreenKind.MessageUnavailable or ScreenKind.MessageOther)) return;
            Sleep(Tuning.PollMs);
        }
        Log("the message box is still there after clicking OK; pressing Enter");
        Key(VkEnter);
        Sleep(Tuning.AfterClickMs);
    }

    /// <summary>
    /// From a message box or creation page, works back to the character list.
    /// True once the list is showing. On a screen it does not know it does
    /// nothing and returns false.
    /// </summary>
    private bool Leave()
    {
        for (int tries = 0; tries < Tuning.LeaveTries; tries++)
        {
            Eyes.Inside seen = Eyes.LookInside(setup, Shot());
            switch (seen.Sight.Screen)
            {
                case ScreenKind.CharacterList:
                    return true;
                case ScreenKind.MessageUnavailable:
                case ScreenKind.MessageOther:
                    CloseMessage(seen);
                    continue;
                case ScreenKind.Creation:
                    Mark? back = setup.Back.FirstOrDefault(b => seen.Hits[b].Score >= Tuning.ButtonMin);
                    if (back != null && tries < Tuning.LeaveTries / 2)
                    {
                        Hit hit = seen.Hits[back];
                        Click(hit);
                        Log(F($"going back: clicked {back.Label} at {hit.Fx:F3},{hit.Fy:F3} (likeness {hit.Score:F2})"));
                    }
                    else
                    {
                        Key(VkEscape);
                        Log("going back: pressed Escape on " + seen.Sight.Summary);
                    }
                    Sleep(Tuning.AfterClickMs);
                    long until = clock.NowMs + Tuning.LeaveStepWaitMs;
                    int page = seen.Sight.Page;
                    while (clock.NowMs < until)
                    {
                        Sight now = Eyes.Look(setup, Shot());
                        if (now.Screen != ScreenKind.Creation || now.Page != page) break;
                        Sleep(Tuning.PollMs);
                    }
                    continue;
                default:
                    Log("going back: stopped at a screen the tool does not know, touching nothing: " + seen.Sight.Summary);
                    return false;
            }
        }
        Log("going back: the character list did not appear");
        return false;
    }

    // ---- one attempt -------------------------------------------------------

    private Verdict Attempt(Eyes.Inside first)
    {
        Attempts++;
        submitted = false;
        Phase = RunPhase.Attempting;
        LastName = setup.Settings.Name.Length > 0 ? setup.Settings.Name : NameGenerator.Name(random);
        string surname = setup.Settings.Surname.Length > 0 ? setup.Settings.Surname : NameGenerator.Surname(random);
        Show($"Attempt {Attempts}", $"Creating \"{LastName}\".");
        Activity?.Invoke($"Attempt {Attempts} starts.");
        Log(F($"attempt {Attempts} starts with name \"{LastName}\"; sees {first.Sight.Summary}"));

        RememberList();

        foreach (Mark step in setup.Steps)
        {
            (Frame f, Hit hit) = WaitFor(step);
            switch (step.Role)
            {
                case Role.Choice:
                    SelectChoice(f);
                    break;

                case Role.Name:
                case Role.Surname:
                    Press(step, hit);
                    EmptyBox();
                    cancel.ThrowIfCancellationRequested();
                    if (!game.InFront) throw new Interrupted();
                    string text = step.Role == Role.Name ? LastName : surname;
                    game.Text(text);
                    Log($"emptied the {step.Label} ({Tuning.ClearEachWay} x Backspace and {Tuning.ClearEachWay} x Delete) and typed \"{text}\"");
                    Sleep(Tuning.AfterTypeMs);
                    break;

                case Role.Submit:
                    Submit(step);
                    break;

                default:
                    Press(step, hit);
                    break;
            }
        }
        return Resolve();
    }

    /// <summary>Waits for a step's element to be on screen; abandons the attempt if it does not come.</summary>
    private (Frame, Hit) WaitFor(Mark step)
    {
        long until = clock.NowMs + Tuning.ElementWaitMs;
        double needed = step.Role == Role.Choice ? Tuning.ChoiceVisibleMin : Tuning.ButtonMin;
        double best = -1;
        while (true)
        {
            Frame f = Shot();
            Hit hit = step.Role == Role.Choice ? Eyes.ReadChoice(setup, f).Hit : Eyes.Find(setup, step, f);
            best = Math.Max(best, hit.Score);
            if (hit.Score >= needed)
            {
                // let the page finish appearing, then look once more
                Sleep(Tuning.BeforeClickMs);
                f = Shot();
                hit = step.Role == Role.Choice ? Eyes.ReadChoice(setup, f).Hit : Eyes.Find(setup, step, f);
                if (hit.Score >= needed) return (f, hit);
            }
            if (clock.NowMs >= until)
            {
                Keep(f, "missing");
                string where = Px.IsBlack(f) ? "the picture is black" : Eyes.Look(setup, f).Summary;
                Log(F($"the {step.Label} did not appear within {Tuning.ElementWaitMs} ms: best likeness {best:F2}, needs {needed:F2}; on screen: {where}"));
                throw new Abandon(F($"the {step.Label} did not appear (best likeness {best:F2}, needs {needed:F2})"));
            }
            Sleep(Tuning.PollMs);
        }
    }

    /// <summary>
    /// Empties the text box that has the keyboard. The click that gave it the
    /// keyboard may have put the text cursor anywhere in old text, so it
    /// deletes in both directions: Backspace takes what is left of the cursor,
    /// Delete what is right of it. Each is pressed as often as the box can
    /// hold letters, so nothing survives wherever the cursor was, and no key
    /// that moves the cursor (End, Home) has to work in the game.
    /// </summary>
    private void EmptyBox()
    {
        for (int i = 0; i < Tuning.ClearEachWay; i++)
        {
            Sleep(Tuning.KeyGapMs);
            Key(VkBack);
            Sleep(Tuning.KeyGapMs);
            Key(VkDelete);
        }
        Sleep(Tuning.KeyGapMs);
    }

    private void Press(Mark step, Hit hit)
    {
        Click(hit);
        Log(F($"clicked {step.Label} at {hit.Fx:F3},{hit.Fy:F3} (likeness {hit.Score:F2}, anchor {hit.Anchor})"));
        Sleep(Tuning.AfterClickMs);
    }

    private void SelectChoice(Frame f)
    {
        ChoiceRead choice = Eyes.ReadChoice(setup, f);
        if (choice.Selected)
        {
            Log("the choice is already selected, not clicking it: " + choice.Numbers);
            return;
        }
        Click(choice.Hit);
        Log(F($"clicked choice button at {choice.Hit.Fx:F3},{choice.Hit.Fy:F3}; before the click: {choice.Numbers}"));
        Sleep(Tuning.AfterClickMs);
        long until = clock.NowMs + Tuning.ChoiceConfirmMs;
        while (true)
        {
            f = Shot();
            choice = Eyes.ReadChoice(setup, f);
            if (choice.Selected)
            {
                Log("choice selection confirmed: " + choice.Numbers);
                return;
            }
            if (clock.NowMs >= until) break;
            Sleep(Tuning.PollMs);
        }
        Keep(f, "choice");
        Log("choice selection check FAILED after clicking: " + choice.Numbers);
        throw new Abandon(F($"the choice did not show as selected after clicking it (ratio {choice.Ratio:F2}, must be at most {Tuning.ChoiceSelectedMax:F2}; likeness {choice.Hit.Score:F2})"));
    }

    /// <summary>Looks one last time, checks the choice in that same picture, and only then presses submit.</summary>
    private void Submit(Mark step)
    {
        Frame f = Shot();
        Hit hit = Eyes.Find(setup, step, f);
        if (hit.Score < Tuning.ButtonMin)
        {
            Keep(f, "missing");
            Log(F($"the {step.Label} vanished just before pressing it: likeness {hit.Score:F2}, needs {Tuning.ButtonMin:F2}"));
            throw new Abandon(F($"the {step.Label} vanished just before pressing it (likeness {hit.Score:F2}, needs {Tuning.ButtonMin:F2})"));
        }
        ChoiceRead choice = Eyes.ReadChoice(setup, f);
        if (choice.Visible)
        {
            if (!choice.Selected)
            {
                Keep(f, "choice");
                Log("choice check before submitting FAILED: " + choice.Numbers);
                throw new Abandon(F($"the choice is not selected on the page with the submit button (ratio {choice.Ratio:F2}, must be at most {Tuning.ChoiceSelectedMax:F2})"));
            }
            Log("choice check before submitting passed: " + choice.Numbers);
        }
        else if (setup.ChoiceOnSubmitPage)
        {
            Keep(f, "choice");
            Log("choice check before submitting FAILED, the choice button should be on this page but is not: " + choice.Numbers);
            throw new Abandon(F($"the choice button cannot be seen on the page with the submit button (likeness {choice.Hit.Score:F2}, needs {Tuning.ChoiceVisibleMin:F2})"));
        }
        else
        {
            Log("choice button not on the submit page (as in setup); it was confirmed after selecting: " + choice.Numbers);
        }

        cancel.ThrowIfCancellationRequested();
        if (!game.InFront) throw new Interrupted();
        submitted = true;
        verdictOwed = true;
        Submits++;
        game.Click(hit.Fx, hit.Fy);
        Log(F($"clicked {step.Label} at {hit.Fx:F3},{hit.Fy:F3} (likeness {hit.Score:F2}); submit number {Submits}"));
        Phase = RunPhase.AwaitingResult;
        Sleep(Tuning.AfterClickMs);
    }

    // ---- what happened after submitting -----------------------------------

    private Verdict Resolve()
    {
        Phase = RunPhase.AwaitingResult;
        Show($"Attempt {Attempts}", "Submitted; waiting for the game's answer.");
        long pageSince = -1, unknownSince = -1, firstNoChange = -1;
        while (true)
        {
            Frame f = Shot();
            Eyes.Inside seen = Eyes.LookInside(setup, f);
            long now = clock.NowMs;
            switch (seen.Sight.Screen)
            {
                case ScreenKind.MessageUnavailable:
                    Log("after submitting: the \"unavailable\" message: " + seen.Sight.Summary);
                    CloseMessage(seen);
                    return Verdict.Unavailable;

                case ScreenKind.MessageOther:
                    Log("after submitting: a DIFFERENT message: " + seen.Sight.Summary);
                    Keep(f, "message");
                    CloseMessage(seen);
                    return Verdict.Other;

                case ScreenKind.CharacterList:
                    pageSince = unknownSince = -1;
                    Sleep(Tuning.ListSettleMs);
                    Verdict? list = CheckList();
                    if (list == null) continue; // the list went away again while looking
                    if (list != Verdict.Silent) return list.Value;
                    if (firstNoChange < 0)
                    {
                        firstNoChange = clock.NowMs;
                        Log("after submitting: character list with nothing new; looking once more shortly");
                        Sleep(Tuning.ListSecondLookMs);
                        continue;
                    }
                    Keep(f, "nothing-new");
                    return Verdict.Silent;

                case ScreenKind.Creation:
                    unknownSince = -1;
                    if (pageSince < 0) pageSince = now;
                    if (now - pageSince >= Tuning.NoReactionMs)
                    {
                        Log(F($"after submitting: still on a creation page after {now - pageSince} ms: {seen.Sight.Summary}"));
                        Keep(f, "no-reaction");
                        return Verdict.NoReaction;
                    }
                    Sleep(Tuning.PollMs);
                    break;

                default: // unknown or black: touch nothing
                    pageSince = -1;
                    if (unknownSince < 0)
                    {
                        unknownSince = now;
                        Log("after submitting: unrecognised screen (probably loading), waiting: " + seen.Sight.Summary);
                    }
                    if (now - unknownSince >= Tuning.UnknownAfterSubmitMs)
                    {
                        Log(F($"after submitting: screen still unrecognised after {now - unknownSince} ms; stopping without pressing anything"));
                        Keep(f, "unclear");
                        return Verdict.Unclear;
                    }
                    if (now - unknownSince >= Tuning.SlowPollAfterMs)
                    {
                        Show("Waiting - unrecognised screen after submitting", "Waiting to see where the game ends up. Nothing is pressed.");
                        Waiting("after-submit", "waiting: unrecognised screen after submitting, touching nothing", f, seen.Sight.Screen == ScreenKind.Black ? "black" : "unknown");
                        Sleep(Tuning.SlowPollMs);
                    }
                    else Sleep(Tuning.PollMs);
                    break;
            }
        }
    }

    // ---- is there a new character? ----------------------------------------

    /// <summary>
    /// What the list area has looked like so far in this run: for each block
    /// the lowest and highest colour seen. Anything that moves by itself ends
    /// up with a wide range and so cannot look like a change.
    /// </summary>
    private sealed class ListMemory
    {
        public int FrameW, FrameH;
        public List<int> Lefts = new();       // grid x of each place the list may be
        public List<byte[]> Low = new(), High = new();
    }

    private List<byte[]> ListBlocks(Frame f, ListMemory m)
    {
        Area area = setup.List!;
        var all = new List<byte[]>();
        foreach (int left in m.Lefts)
            all.Add(Px.Blocks(Px.Extract(f, left, (int)Math.Round(area.Y), area.W, area.H), area.W, area.H, Tuning.ListBlock, out _, out _));
        return all;
    }

    /// <summary>Takes pictures of the list before an attempt and widens the remembered ranges with them.</summary>
    private void RememberList()
    {
        Area area = setup.List!;
        for (int i = 0; i < Tuning.ListSamples; i++)
        {
            if (i > 0) Sleep(Tuning.ListSampleGapMs);
            Frame f = Shot();
            if (memory == null || memory.FrameW != f.W || memory.FrameH != f.H)
            {
                memory = new ListMemory { FrameW = f.W, FrameH = f.H };
                double wu = Px.WidthUnits(f);
                var places = Eyes.Places(setup.SetupWidth, wu, area.X);
                var scored = places.Select(p =>
                {
                    int left = (int)Math.Round(p.X);
                    double score = left + area.W < 0 || left > wu ? -1 : Px.Likeness(area.Bytes, Px.Extract(f, left, (int)Math.Round(area.Y), area.W, area.H), area.W, area.H);
                    return (Left: left, p.Anchor, Score: score);
                }).OrderByDescending(p => p.Score).ToList();
                bool sure = scored.Count == 1 || (scored[0].Score >= Tuning.ListAnchorMin && scored[0].Score - scored[1].Score >= Tuning.ListAnchorLead);
                foreach (var p in sure ? scored.Take(1) : scored.Where(p => p.Score > -1)) memory.Lefts.Add(p.Left);
                Log(F($"character list area in a {f.W}x{f.H} picture: {string.Join(", ", scored.Select(p => F($"anchor {p.Anchor} at x={p.Left} likeness {p.Score:F2}")))} -> watching {memory.Lefts.Count} place(s)"));
            }
            List<byte[]> blocks = ListBlocks(f, memory);
            for (int k = 0; k < blocks.Count; k++)
            {
                if (memory.Low.Count <= k) { memory.Low.Add((byte[])blocks[k].Clone()); memory.High.Add((byte[])blocks[k].Clone()); continue; }
                byte[] low = memory.Low[k], high = memory.High[k], b = blocks[k];
                for (int j = 0; j < b.Length; j++)
                {
                    if (b[j] < low[j]) low[j] = b[j];
                    if (b[j] > high[j]) high[j] = b[j];
                }
            }
        }
    }

    /// <summary>
    /// On the list after submitting: true if the list area shows something
    /// that was never there before, in every one of several pictures. Null if
    /// the list was not showing in all of them.
    /// </summary>
    private Verdict? CheckList()
    {
        if (memory == null)
        {
            Log("new-character check: no earlier picture of the list to compare with; cannot tell");
            return Verdict.Unclear;
        }
        var samples = new List<List<byte[]>>();
        for (int i = 0; i < Tuning.ListSamples; i++)
        {
            if (i > 0) Sleep(Tuning.ListSampleGapMs);
            Frame f = Shot();
            if (f.W != memory.FrameW || f.H != memory.FrameH)
            {
                Log("new-character check: the window changed size since the attempt started; cannot compare");
                return Verdict.Unclear;
            }
            if (Eyes.Find(setup, setup.Open, f).Score < Tuning.ButtonMin) return null;
            samples.Add(ListBlocks(f, memory));
        }
        int most = 0, total = 0;
        for (int k = 0; k < memory.Lefts.Count; k++)
        {
            byte[] low = memory.Low[k], high = memory.High[k];
            int changed = 0;
            total = low.Length / 3;
            for (int b = 0; b < total; b++)
            {
                bool moved = false;
                for (int c = 0; c < 3 && !moved; c++)
                {
                    int j = b * 3 + c;
                    bool above = true, below = true;
                    foreach (List<byte[]> s in samples)
                    {
                        if (s[k][j] <= high[j] + Tuning.ListMargin) above = false;
                        if (s[k][j] >= low[j] - Tuning.ListMargin) below = false;
                    }
                    moved = above || below;
                }
                if (moved) changed++;
            }
            most = Math.Max(most, changed);
        }
        bool isNew = most >= Tuning.ListChangedMin;
        Log(F($"new-character check: {most} of {total} blocks of the list area are outside everything seen before in all {samples.Count} pictures (needs {Tuning.ListChangedMin}) -> {(isNew ? "NEW CHARACTER" : "nothing new")}"));
        return isNew ? Verdict.Created : Verdict.Silent;
    }
}
