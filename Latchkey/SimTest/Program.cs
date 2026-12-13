using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Latchkey.SimTest;

/// <summary>
/// Sits between the runner and the simulator, counts what passes through, and
/// can stage situations the simulator has no switch for (without changing it).
/// </summary>
public sealed class Probe : IGameSurface
{
    private readonly FakeGame game;
    private readonly SimClock clock;
    public int Keys, ClicksSent, Backspaces, Deletes, OtherKeys, Attaches, Readies, ActionsWhileHidden;
    public long FirstClickAt = -1;
    public List<string> Typed { get; } = new();
    /// <summary>Take the foreground away right after the click that presses Finish.</summary>
    public bool LoseFocusOnSubmit;
    /// <summary>The person is at the mouse until this time.</summary>
    public long BusyUntilMs;
    /// <summary>Ready() fails until this time.</summary>
    public long NotReadyUntilMs;
    /// <summary>The game shows some unknown grey screen until this time.</summary>
    public long GreyUntilMs;
    /// <summary>After Finish is pressed the game shows an unknown grey screen for good.</summary>
    public bool GreyAfterSubmit;
    /// <summary>The click on Finish never reaches the game.</summary>
    public bool SwallowSubmit;
    private bool greyForGood;

    public Probe(FakeGame game, SimClock clock) { this.game = game; this.clock = clock; }

    private bool Hidden => greyForGood || clock.NowMs < GreyUntilMs;
    public bool Attach() { Attaches++; return game.Attach(); }
    public bool Ready(out string why)
    {
        Readies++;
        if (clock.NowMs < NotReadyUntilMs) { why = "The game window is minimised."; return false; }
        return game.Ready(out why);
    }
    public bool InFront => game.InFront;
    public Frame? Capture()
    {
        Frame? real = game.Capture();
        if (real == null || !Hidden) return real;
        var grey = new byte[real.Rgb.Length];
        Array.Fill(grey, (byte)90);
        return new Frame(real.W, real.H, grey, real.TakenMs);
    }
    public int IdleMs => clock.NowMs < BusyUntilMs ? 400 : game.IdleMs;
    public void Key(int vk) { Keys++; if (Hidden) ActionsWhileHidden++; if (vk == 0x08) Backspaces++; else if (vk == 0x2E) Deletes++; else if (vk != 0x1B && vk != 0x0D) OtherKeys++; game.Key(vk); }
    public void Text(string text) { Typed.Add(text); if (Hidden) ActionsWhileHidden++; game.Text(text); }

    public void Click(double fx, double fy)
    {
        ClicksSent++;
        if (Hidden) ActionsWhileHidden++;
        if (FirstClickAt < 0) FirstClickAt = clock.NowMs;
        (double sx, double sy) = game.Spot("finish");
        bool onFinish = Math.Abs(fx - sx) < 0.01 && Math.Abs(fy - sy) < 0.01;
        if (onFinish && SwallowSubmit) return;
        if (LoseFocusOnSubmit && game.InFront && onFinish)
        {
            game.LoseFocusAfterClicks = game.Clicks + 1; // this click arrives, then the foreground is gone
            LoseFocusOnSubmit = false;
        }
        int before = game.FinishClicks;
        game.Click(fx, fy);
        if (GreyAfterSubmit && game.FinishClicks > before) greyForGood = true;
    }
}

public sealed class RunLog
{
    public List<string> Activity { get; } = new();
    public List<string> Detail { get; } = new();
    public List<(string Reason, long At, bool Black)> Pictures { get; } = new();
    public List<(string Headline, string Detail)> Status { get; } = new();
}

public sealed class Trial
{
    public required FakeGame Game;
    public required Probe Probe;
    public required SimClock Clock;
    public required Runner Runner;
    public required RunLog Log;
    public required RunResult Result;
    public int Wanteds => Game.Created.Count(c => c.StartsWith("wanted:"));
}

public static class Program
{
    private const string SetupName = "Setuptester";
    private static int passed, failed;
    private static bool verbose;
    private static string setupPath = "";

    private static void Check(string what, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 && (!ok || verbose) ? "   [" + detail + "]" : "")}");
    }

    // ---- a person doing setup in the simulator ------------------------------

    private sealed class Person
    {
        public readonly SimClock Clock = new();
        public readonly FakeGame Game;
        public readonly SetupSession Session = new();
        private readonly List<Frame> recent = new();
        public List<RectangleF> Covered = new();

        public Person(int w, int h) => Game = new FakeGame(Clock, w, h);

        /// <summary>The user interface looking at the game four times a second.</summary>
        public void Watch(int ms)
        {
            for (int t = 0; t < ms; t += 250)
            {
                Clock.Sleep(250);
                Frame? f = Game.Capture();
                if (f != null) recent.Add(f);
                while (recent.Count > 6) recent.RemoveAt(0);
            }
        }

        /// <summary>Waits a moment, moves the mouse onto the spot, then clicks it.</summary>
        public ClickVerdict Click(double fx, double fy, bool reachesGame = true)
        {
            Watch(1000);
            Game.Hover(fx, fy);
            Watch(500);
            ClickVerdict verdict = Session.Click(fx, fy, Clock.NowMs, recent.ToList(), Covered);
            if (reachesGame) Game.Click(fx, fy);
            return verdict;
        }

        public ClickVerdict Click(string control) { (double fx, double fy) = Game.Spot(control); return Click(fx, fy); }
    }

    /// <summary>Does the whole setup at the given size the way a person would. Returns null and says why if it fails.</summary>
    private static SavedSetup? DoSetup(int w, int h, bool backButton, List<string> trouble)
    {
        var p = new Person(w, h);
        FakeGame g = p.Game;
        float u = h;
        bool Ok(ClickVerdict v, string what)
        {
            if (!v.Accepted) trouble.Add($"{what} refused: {v.Message}");
            return v.Accepted;
        }

        // the list area: its top-left and bottom-right corners
        if (!Ok(p.Click((w - 0.36 * u) / w, 0.10), "list corner 1")) return null;
        if (!Ok(p.Click((w - 0.04 * u) / w, 0.84), "list corner 2")) return null;
        if (!Ok(p.Click("create"), "create")) return null;
        if (!Ok(p.Click("wanted"), "wanted")) return null;
        if (!p.Session.Command(SetupSession.CmdExtra)) { trouble.Add("extra command refused"); return null; }
        if (!Ok(p.Click("next"), "next")) return null;
        if (!Ok(p.Click("name"), "name box")) return null;
        g.Text(SetupName);
        if (!Ok(p.Click("finish"), "finish")) return null;
        if (!Ok(p.Click("ok"), "ok")) return null;
        if (backButton)
        {
            if (!Ok(p.Click("back"), "back")) return null;
        }
        else
        {
            p.Watch(500);
            g.Key(0x1B);
        }
        p.Watch(1000);
        if (!p.Session.Command(SetupSession.CmdDone, g.Capture()))
        {
            trouble.Add("done refused: " + p.Session.Notice);
            return null;
        }
        if (!p.Session.Finished || p.Session.Result == null) { trouble.Add("session not finished"); return null; }
        if (g.Created.Count != 0) trouble.Add("setup created a character");
        return p.Session.Result;
    }

    // ---- running ------------------------------------------------------------

    private static Trial Go(int w, int h, Action<FakeGame, Probe>? prepare = null, SavedSetup? setup = null,
        long virtualLimitMs = 3 * 3600_000L, Action<Runner, CancellationTokenSource>? onStatus = null, int seed = 7)
    {
        var clock = new SimClock();
        var game = new FakeGame(clock, w, h);
        var probe = new Probe(game, clock);
        prepare?.Invoke(game, probe);
        setup ??= SavedSetup.Load(setupPath);
        var runner = new Runner(probe, setup, clock, new Random(seed));
        var log = new RunLog();
        using var stop = new CancellationTokenSource();
        runner.Activity += line => log.Activity.Add(line);
        runner.Detail += line => { log.Detail.Add($"{clock.NowMs,9} {line}"); if (verbose) Console.WriteLine($"      {clock.NowMs,9} {line}"); };
        runner.Picture += (f, reason) => log.Pictures.Add((reason, clock.NowMs, f.Rgb.All(b => b == 0)));
        runner.Status += (headline, detail) => { log.Status.Add((headline, detail)); onStatus?.Invoke(runner, stop); };
        clock.DeadlineMs = clock.NowMs + virtualLimitMs;
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, clock.Token);
        RunResult result = runner.Run(both.Token);
        return new Trial { Game = game, Probe = probe, Clock = clock, Runner = runner, Log = log, Result = result };
    }

    private static string Tell(Trial t) =>
        $"{t.Result.Outcome}; attempts {t.Runner.Attempts}, submits {t.Runner.Submits}, closed {t.Runner.UnavailableMessages}, other {t.Runner.OtherMessages}, silent {t.Runner.SilentFailures}, " +
        $"abandoned {t.Runner.Abandoned}, interruptions {t.Runner.Interruptions}; created [{string.Join(",", t.Game.Created)}]; finish clicks {t.Game.FinishClicks}; clicks {t.Game.Clicks}; reason: {t.Result.Reason}";

    private static void Queue(FakeGame g, params string[] replies) { foreach (string r in replies) g.Replies.Enqueue(r); }

    // ---- driving the simulator by hand, for the "what it sees" checks -------

    private static void Do(FakeGame g, SimClock c, params string[] actions)
    {
        foreach (string a in actions)
        {
            if (a.StartsWith("type:")) g.Text(a[5..]);
            else if (a == "esc") g.Key(0x1B);
            else { (double fx, double fy) = g.Spot(a); g.Click(fx, fy); }
            c.Sleep(900);
        }
    }

    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        verbose = args.Contains("-v");
        var watch = Stopwatch.StartNew();
        if (Environment.GetEnvironmentVariable("SIM_MEASURE") == "1") return Measure();
        if (Environment.GetEnvironmentVariable("SIM_NAMES") == "1")
        {
            var r = new Random(2026);
            Console.WriteLine("names: " + string.Join(", ", Enumerable.Range(0, 20).Select(_ => NameGenerator.Name(r))));
            Console.WriteLine("surnames: " + string.Join(", ", Enumerable.Range(0, 10).Select(_ => NameGenerator.Surname(r))));
            return 0;
        }
        setupPath = Path.Combine(AppContext.BaseDirectory, "setup-1600x900.json");
        string escapePath = Path.Combine(AppContext.BaseDirectory, "setup-escape.json");
        (int W, int H)[] sizes = { (1600, 900), (1920, 1080), (2560, 1080), (1280, 720), (1024, 768), (3840, 2160) };

        // ================= setup ============================================
        var trouble = new List<string>();
        SavedSetup? made = DoSetup(1600, 900, backButton: true, trouble);
        Check("setup: a person's walkthrough at 1600x900 is accepted and finishes", made != null && trouble.Count == 0, string.Join("; ", trouble));
        if (made == null)
        {
            Console.WriteLine("OVERALL: FAILED - setup did not finish, nothing else can run.");
            return 1;
        }
        made.Save(setupPath);
        SavedSetup loaded = SavedSetup.Load(setupPath);
        Check("setup: saved to a file, loaded again, complete", loaded.IsComplete && loaded.ToJson() == made.ToJson(), loaded.Problem() ?? "");
        Check("setup: steps are open, race, extra, name, submit; one back button; race seen on the submit page",
            string.Join(",", loaded.Steps.Select(s => s.Role)) == "open,choice,extra,name,submit" && loaded.Back.Count == 1 && loaded.ChoiceOnSubmitPage,
            string.Join(",", loaded.Steps.Select(s => $"{s.Role}@p{s.Page}")) + $" back={loaded.Back.Count} raceOnSubmit={loaded.ChoiceOnSubmitPage}");
        Check("setup: pages worked out (race and next on page 1, name and submit on page 2)",
            string.Join(",", loaded.Steps.Select(s => s.Page)) == "0,1,1,2,2", string.Join(",", loaded.Steps.Select(s => s.Page)));
        Check("setup: settings travel with the file", RoundTripSettings());

        trouble.Clear();
        SavedSetup? madeEscape = DoSetup(1600, 900, backButton: false, trouble);
        Check("setup: walkthrough that returns with Escape instead of a Back button is accepted", madeEscape != null && madeEscape.Back.Count == 0 && trouble.Count == 0, string.Join("; ", trouble));
        madeEscape?.Save(escapePath);

        SetupRefusals();

        // ================= 17: what the tool sees ===========================
        foreach ((int w, int h) in sizes) Sees(w, h);
        if (Environment.GetEnvironmentVariable("SIM_MATRIX") == "1") return 0;

        // ================= 16: names ========================================
        Names();

        // ================= 10: read areas ===================================
        foreach ((int w, int h) in new[] { (1600, 900), (2560, 1080), (1024, 768), (1280, 720) }) ReadAreas(w, h);

        // ================= 1 ================================================
        {
            Trial t = Go(1600, 900, (g, _) => Queue(g, "locked", "locked", "locked", "open"));
            Check("1: closed three times then open -> success", t.Result.Outcome == RunOutcome.Success, Tell(t));
            Check("1: success came on the fourth attempt", t.Runner.Attempts == 4 && t.Game.FinishClicks == 4, Tell(t));
            Check("1: exactly one character exists and it is Wanted", t.Game.Created.Count == 1 && t.Wanteds == 1, Tell(t));
            string name = t.Game.Created.Count == 1 ? t.Game.Created[0].Split(':')[1] : "";
            Check("1: its name is a freshly generated one, not the name typed in setup",
                name.Length > 0 && name != SetupName && name == t.Runner.LastName && NameGenerator.IsValid(name) && t.Probe.Typed.Distinct().Count() == 4, $"name '{name}', typed {string.Join(",", t.Probe.Typed)}");
            Check("1: the closed message was never counted as a different message", t.Runner.OtherMessages == 0 && t.Runner.UnavailableMessages == 3, Tell(t));
            Check("1: the name box was emptied before typing (backspaces sent each attempt)", t.Probe.Backspaces >= 12 * 4, $"backspaces {t.Probe.Backspaces}");
            Check("1: emptying works wherever the text cursor is: as many Deletes as Backspaces, enough of each for the longest name, and no cursor-moving key",
                t.Probe.Deletes == t.Probe.Backspaces && t.Probe.Backspaces == NameGenerator.MaxLength * 4 && t.Probe.OtherKeys == 0, $"backspaces {t.Probe.Backspaces}, deletes {t.Probe.Deletes}, other keys {t.Probe.OtherKeys}");
            Check("1: Attach and Ready were called before each attempt", t.Probe.Attaches >= 4 && t.Probe.Readies >= 4, $"attach {t.Probe.Attaches} ready {t.Probe.Readies}");
            Check("15a: the detailed log shows what was seen at the start of each attempt",
                Enumerable.Range(1, 4).All(n => t.Log.Detail.Any(l => l.Contains($"attempt {n} starts") && l.Contains("sees CharacterList") && Regex.IsMatch(l, @"create-character button \d\.\d\d"))),
                string.Join(" | ", t.Log.Detail.Where(l => l.Contains("starts"))));

            if (madeEscape != null)
            {
                Trial e = Go(1600, 900, (g, _) => Queue(g, "locked", "open"), SavedSetup.Load(escapePath));
                Check("1b: the same with the setup that goes back with Escape", e.Result.Outcome == RunOutcome.Success && e.Runner.Attempts == 2 && e.Wanteds == 1 && e.Game.Created.Count == 1 && e.Runner.OtherMessages == 0, Tell(e));
            }
        }

        // ================= 2 ================================================
        foreach ((int w, int h) in sizes.Skip(1))
        {
            Trial t = Go(w, h, (g, _) => Queue(g, "locked", "locked", "open"));
            Check($"2: {w}x{h} with the 1600x900 setup: closed twice then open -> success on attempt 3, one Wanted character, no other message",
                t.Result.Outcome == RunOutcome.Success && t.Runner.Attempts == 3 && t.Game.Created.Count == 1 && t.Wanteds == 1 && t.Runner.OtherMessages == 0 && t.Runner.UnavailableMessages == 2 && t.Runner.Abandoned == 0, Tell(t));
        }

        // ================= 3 ================================================
        {
            Trial t = Go(1600, 900, (g, _) => Queue(g, "locked", "taken", "locked", "open"));
            Check("3: a name-taken message in between is counted as exactly one different message", t.Runner.OtherMessages == 1 && t.Runner.UnavailableMessages == 2, Tell(t));
            Check("3: still ends in success with one character", t.Result.Outcome == RunOutcome.Success && t.Game.Created.Count == 1 && t.Wanteds == 1, Tell(t));
            Check("15b: the different message was kept as a picture", t.Log.Pictures.Count(p => p.Reason == "message") == 1, string.Join(",", t.Log.Pictures.Select(p => p.Reason)));

            Trial many = Go(1600, 900, (g, _) => Queue(g, Enumerable.Repeat("taken", 30).ToArray()));
            List<int> pauses = Pauses(many);
            Check("3b: name-taken every time -> slows down, then gives up; nothing created",
                many.Result.Outcome == RunOutcome.GaveUp && many.Game.Created.Count == 0 && many.Runner.OtherMessages >= 3 && pauses.Count >= 2 && pauses[^1] > Tuning.NormalMaxMs,
                Tell(many) + " pauses " + string.Join(",", pauses));
        }

        // ================= 4 ================================================
        {
            Trial t = Go(1600, 900, (g, _) => Queue(g, Enumerable.Repeat("silent", 30).ToArray()));
            Check("4: the game keeps returning to the list without creating -> gives up, never claims success",
                t.Result.Outcome == RunOutcome.GaveUp && t.Runner.SilentFailures >= 2 && !t.Log.Activity.Any(a => a.Contains("new character exists")), Tell(t));
            Check("4: nothing was created", t.Game.Created.Count == 0, Tell(t));
        }

        // ================= 5 ================================================
        {
            Trial t = Go(1600, 900, (g, _) => { g.WantedStuck = true; Queue(g, "open", "open", "open", "open", "open", "open"); });
            Check("5: the Wanted button ignores clicks -> gives up", t.Result.Outcome == RunOutcome.GaveUp, Tell(t));
            Check("5: submit was never pressed and no character of any camp exists", t.Game.FinishClicks == 0 && t.Runner.Submits == 0 && t.Game.Created.Count == 0, Tell(t));
            string? line = t.Log.Detail.FirstOrDefault(l => l.Contains("choice selection check FAILED"));
            Check("15c: the failed race-selection check logs the numbers behind it",
                line != null && Regex.IsMatch(line, @"ratio \d\.\d\d") && Regex.IsMatch(line, @"likeness \d\.\d\d") && line.Contains("distance to selected look"), line ?? "no such line");
        }

        // ================= 6 ================================================
        {
            const int minutes = 5;
            Trial t = Go(1600, 900, (g, _) => g.Black = true, virtualLimitMs: minutes * 60_000 + 5_000);
            Check("6: black picture -> keeps waiting until cancelled", t.Result.Outcome == RunOutcome.Cancelled && t.Runner.Attempts == 0, Tell(t));
            Check("6: zero clicks and zero keys", t.Game.Clicks == 0 && t.Probe.ClicksSent == 0 && t.Probe.Keys == 0, Tell(t));
            int kept = t.Log.Pictures.Count(p => p.Reason == "black" && p.Black), lines = t.Log.Detail.Count(l => l.Contains("completely black"));
            bool spaced = t.Log.Pictures.Zip(t.Log.Pictures.Skip(1), (a, b) => b.At - a.At).All(gap => gap >= 55_000);
            Check("6: the black picture is in the detailed log and kept as a picture, not more than about once a minute",
                kept >= 2 && kept <= minutes + 1 && lines >= 2 && lines <= minutes + 1 && spaced && t.Log.Pictures.Count == kept, $"kept {kept}, log lines {lines}, spaced {spaced}");
            Check("6: reported as black with the windowed/borderless hint, distinct from 'not on the character list'",
                t.Log.Status.Any(s => s.Headline.Contains("black") && s.Detail.Contains("windowed or borderless")) && !t.Log.Status.Any(s => s.Headline.Contains("not on the character list")),
                string.Join(" | ", t.Log.Status.Select(s => s.Headline).Distinct()));
        }

        // ================= 7 ================================================
        foreach (string where in new[] { "naming", "message", "races" })
        {
            Trial t = Go(1600, 900, (g, _) => { g.StartOn(where); Queue(g, "open"); });
            Check($"7: starting on a leftover {(where == "message" ? "message box" : where + " page")} -> finds its way back, success with one Wanted character",
                t.Result.Outcome == RunOutcome.Success && t.Game.Created.Count == 1 && t.Wanteds == 1 && t.Runner.Attempts == 1, Tell(t));
        }

        // ================= 8 ================================================
        {
            Trial t = Go(1600, 900, (g, _) => Queue(g, "locked", "locked", "locked", "open"),
                onStatus: (runner, stop) => { if (runner.Phase == RunPhase.WaitingBetweenAttempts && runner.Attempts == 2) stop.Cancel(); });
            Check("8: cancelled while waiting between attempts -> returns cancelled, nothing created",
                t.Result.Outcome == RunOutcome.Cancelled && t.Game.Created.Count == 0 && t.Runner.Attempts == 2 && t.Runner.Phase == RunPhase.Finished, Tell(t));
            List<int> pauses = Pauses(t);
            long waited = t.Clock.NowMs - long.Parse(t.Log.Detail.Last(l => l.Contains("pause before")).Trim().Split(' ')[0]);
            Check("8: the cancellation was noticed promptly (within 0.2 s of virtual time)", waited <= 200, $"waited {waited} ms of a {pauses.LastOrDefault()} ms pause");
        }

        // ================= pauses by speed (requirement 7) ==================
        foreach ((Speed speed, int min, int max) in new[] { (Speed.Slow, 60_000, 120_000), (Speed.Normal, 15_000, 60_000), (Speed.Fast, 5_000, 15_000) })
        {
            SavedSetup s = SavedSetup.Load(setupPath);
            s.Settings.Speed = speed;
            Trial t = Go(1280, 720, (g, _) => Queue(g, "locked", "locked", "locked", "locked", "open"), s);
            List<int> pauses = Pauses(t);
            Check($"speed {speed}: four pauses between attempts, all random within {min / 1000}-{max / 1000} s",
                t.Result.Outcome == RunOutcome.Success && pauses.Count == 4 && pauses.All(p => p >= min && p <= max) && pauses.Distinct().Count() > 1, string.Join(",", pauses));
        }

        // ================= 9 ================================================
        {
            string original = File.ReadAllText(setupPath);
            string path = Path.Combine(AppContext.BaseDirectory, "setup-carried.json");
            File.Copy(setupPath, path, true);
            bool allGood = true, unchanged = true;
            var told = new List<string>();
            foreach ((int w, int h) in new[] { (2560, 1080), (1024, 768), (1920, 1080) })
            {
                SavedSetup s = SavedSetup.Load(path);
                Trial t = Go(w, h, (g, _) => Queue(g, "locked", "open"), s);
                allGood &= t.Result.Outcome == RunOutcome.Success && t.Game.Created.Count == 1 && t.Wanteds == 1 && t.Runner.Attempts == 2;
                told.Add($"{w}x{h}: {Tell(t)}");
                s.Save(path);
                unchanged &= File.ReadAllText(path) == original;
            }
            Check("9: a setup used for a run, saved, loaded and used again works at three sizes in a row", allGood, string.Join(" || ", told));
            Check("9: nothing from a run is written into the file (it stays byte for byte the same)", unchanged);
            Check("9: the file holds no window pixel sizes", !Regex.IsMatch(Regex.Replace(original, @"""[A-Za-z0-9+/=\\]{40,}""", "x"), @"1600|2560|1024|1920|1080|768|900"), "found a window size in the file");
        }

        // ================= 11 ===============================================
        {
            Trial t = Go(1600, 900, (g, _) => { g.WantedDrops = true; Queue(g, "open", "open", "open", "open", "open"); });
            Check("11: Wanted silently reverts on the naming page -> gives up", t.Result.Outcome == RunOutcome.GaveUp, Tell(t));
            Check("11: submit never pressed, nothing created", t.Game.FinishClicks == 0 && t.Game.Created.Count == 0 && t.Runner.Submits == 0, Tell(t));
            Check("11: the log says the race check before submitting failed, with numbers",
                t.Log.Detail.Any(l => l.Contains("choice check before submitting FAILED") && Regex.IsMatch(l, @"ratio \d\.\d\d")), "");
        }

        // ================= 12 ===============================================
        foreach ((int w, int h) in new[] { (1600, 900), (2560, 1080) })
        {
            Trial silent = Go(w, h, (g, _) => { g.Flicker = true; Queue(g, Enumerable.Repeat("silent", 30).ToArray()); });
            Check($"12: animated list background, silent failures at {w}x{h} -> never claims success, nothing created",
                silent.Result.Outcome == RunOutcome.GaveUp && silent.Game.Created.Count == 0 && silent.Runner.SilentFailures >= 2, Tell(silent));
            Trial open = Go(w, h, (g, _) => { g.Flicker = true; Queue(g, "locked", "open"); });
            Check($"12: animated list background, closed then open at {w}x{h} -> success on the second attempt",
                open.Result.Outcome == RunOutcome.Success && open.Runner.Attempts == 2 && open.Game.Created.Count == 1 && open.Wanteds == 1, Tell(open));
        }
        {
            Trial mixed = Go(1600, 900, (g, _) => { g.Flicker = true; Queue(g, "silent", "locked", "silent", "open"); });
            Check("12: animated background, silent / closed / silent / open -> success on the fourth attempt, one character",
                mixed.Result.Outcome == RunOutcome.Success && mixed.Runner.Attempts == 4 && mixed.Game.Created.Count == 1 && mixed.Runner.SilentFailures == 2, Tell(mixed));
        }

        // ================= 13 ===============================================
        foreach (int after in new[] { 1, 2, 3, 4 })
        {
            Trial t = Go(1600, 900, (g, _) => { g.LoseFocusAfterClicks = after; Queue(g, "open"); });
            Check($"13: foreground lost after click {after} of an attempt -> recovers, success, one Wanted character, interruption recorded",
                t.Result.Outcome == RunOutcome.Success && t.Game.Created.Count == 1 && t.Wanteds == 1 && t.Runner.Interruptions >= 1 && t.Runner.Abandoned == 0 && t.Game.FinishClicks == 1, Tell(t));
        }

        // ================= 14 ===============================================
        {
            Trial t = Go(1600, 900, (g, p) => { p.LoseFocusOnSubmit = true; Queue(g, "open", "open", "open"); });
            Check("14: foreground lost right after submitting an attempt that succeeded -> success", t.Result.Outcome == RunOutcome.Success && t.Runner.Interruptions >= 1, Tell(t));
            Check("14: exactly one character and exactly one press of submit", t.Game.Created.Count == 1 && t.Wanteds == 1 && t.Game.FinishClicks == 1 && t.Runner.Submits == 1, Tell(t));

            Trial closed = Go(1600, 900, (g, p) => { p.LoseFocusOnSubmit = true; Queue(g, "locked", "open"); });
            Check("14b: foreground lost right after submitting an attempt that was refused -> carries on, success, one character, two presses",
                closed.Result.Outcome == RunOutcome.Success && closed.Game.Created.Count == 1 && closed.Game.FinishClicks == 2 && closed.Runner.OtherMessages == 0, Tell(closed));
        }

        // ================= 15d ==============================================
        foreach (string role in new[] { Role.Name, Role.Extra })
        {
            SavedSetup s = SavedSetup.Load(setupPath);
            Mark mark = s.Steps.First(m => m.Role == role);
            mark.X -= 140;
            mark.Y -= 90;
            Trial t = Go(1600, 900, (g, _) => Queue(g, "open", "open", "open", "open"), s);
            string? line = t.Log.Detail.FirstOrDefault(l => l.Contains($"the {mark.Label} did not appear"));
            Check($"15d: recorded position of the {mark.Label} corrupted -> attempt abandoned without submitting, gives up, nothing created",
                t.Result.Outcome == RunOutcome.GaveUp && t.Game.FinishClicks == 0 && t.Game.Created.Count == 0 && t.Runner.Abandoned >= 1, Tell(t));
            Check($"15d: the detailed log names the {mark.Label} and how close it came",
                line != null && Regex.IsMatch(line, @"best likeness -?\d\.\d\d, needs \d\.\d\d"), line ?? "no such line");
        }

        // ================= situations staged by the probe ===================
        {
            Trial t = Go(1600, 900, (g, p) => { p.BusyUntilMs = 1_000_000 + 47_000; Queue(g, "open"); },
                SavedSetup.FromJson(File.ReadAllText(setupPath).Replace("\"WaitForIdle\": false", "\"WaitForIdle\": true")));
            Check("requirement 8: with 'wait until idle' on, nothing is clicked while the person is at the PC; afterwards it succeeds",
                t.Result.Outcome == RunOutcome.Success && t.Probe.FirstClickAt >= 1_000_000 + 47_000 && t.Game.Created.Count == 1, $"first click at {t.Probe.FirstClickAt}; {Tell(t)}");
            Trial off = Go(1600, 900, (g, p) => { p.BusyUntilMs = 1_000_000 + 47_000; Queue(g, "open"); });
            Check("requirement 8: with it off, the attempt starts at once", off.Result.Outcome == RunOutcome.Success && off.Probe.FirstClickAt < 1_000_000 + 5_000, $"first click at {off.Probe.FirstClickAt}");
        }
        {
            Trial t = Go(1600, 900, (g, p) => { p.NotReadyUntilMs = 1_000_000 + 30_000; Queue(g, "open"); });
            Check("requirement 9: while Ready fails its reason is reported and nothing is clicked; afterwards it succeeds",
                t.Result.Outcome == RunOutcome.Success && t.Probe.FirstClickAt >= 1_000_000 + 30_000 && t.Log.Status.Any(s => s.Detail.Contains("minimised")) && t.Log.Detail.Any(l => l.Contains("minimised")),
                $"first click at {t.Probe.FirstClickAt}; {Tell(t)}");
        }
        {
            Trial t = Go(1600, 900, (g, p) => { p.GreyUntilMs = 1_000_000 + 200_000; Queue(g, "open"); });
            int kept = t.Log.Pictures.Count(p => p.Reason == "unknown");
            Check("requirement 1: on an unrecognised screen nothing is clicked or pressed, it reports waiting, and carries on when the list is back",
                t.Result.Outcome == RunOutcome.Success && t.Probe.ActionsWhileHidden == 0 && t.Probe.FirstClickAt >= 1_000_000 + 200_000
                && t.Log.Status.Any(s => s.Headline.Contains("not on the character list")) && kept >= 2 && kept <= 5,
                $"actions while hidden {t.Probe.ActionsWhileHidden}, kept {kept}; {Tell(t)}");
        }
        {
            Trial t = Go(1600, 900, (g, p) => { p.GreyAfterSubmit = true; Queue(g, "open"); });
            int kept = t.Log.Pictures.Count;
            Check("requirement 4: an unrecognised screen that stays after submitting -> stops with 'probably created, please check', pressing nothing",
                t.Result.Outcome == RunOutcome.ProbablyCreated && t.Probe.ActionsWhileHidden == 0 && t.Game.FinishClicks == 1 && t.Result.Reason.Contains("please check") && kept >= 2 && kept <= 5,
                $"actions while hidden {t.Probe.ActionsWhileHidden}, kept {kept}; {Tell(t)}");
        }
        {
            Trial t = Go(1600, 900, (g, p) => { p.SwallowSubmit = true; Queue(g, "open", "open", "open", "open"); });
            Check("requirement 4: no reaction at all to submitting, repeatedly -> counted, gives up, nothing created",
                t.Result.Outcome == RunOutcome.GaveUp && t.Runner.NoReactions >= 2 && t.Game.Created.Count == 0 && t.Result.Reason.Contains("nothing happened"), Tell(t));
        }
        {
            SavedSetup s = SavedSetup.Load(setupPath);
            s.Settings.Name = "Fixedname";
            Trial t = Go(1600, 900, (g, _) => Queue(g, "locked", "open"), s);
            Check("settings: a fixed name is used as given", t.Result.Outcome == RunOutcome.Success && t.Game.Created.SequenceEqual(new[] { "wanted:Fixedname" }), Tell(t));
        }

        // ================= speed of looking =================================
        {
            var clock = new SimClock();
            var g = new FakeGame(clock, 3840, 2160);
            Frame f = g.Capture()!;
            SavedSetup s = SavedSetup.Load(setupPath);
            Eyes.Look(s, f);
            long best = long.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                var sw = Stopwatch.StartNew();
                Eyes.Look(s, f);
                best = Math.Min(best, sw.ElapsedMilliseconds);
            }
            Check("looking at a 3840x2160 picture takes well under a fifth of a second", best < 150, $"{best} ms");
        }

        // ================= the application's own arithmetic ================
        AppChecks(sizes);

        Console.WriteLine();
        Console.WriteLine(failed == 0
            ? $"OVERALL: ALL {passed} CHECKS PASSED ({watch.Elapsed.TotalSeconds:F0} s)"
            : $"OVERALL: FAILED - {failed} of {passed + failed} checks failed ({watch.Elapsed.TotalSeconds:F0} s)");
        return failed == 0 ? 0 : 1;
    }

    // ---- measurements behind Tuning.Grid and Tuning.ButtonMin (SIM_MEASURE=1) ----

    private static int Measure()
    {
        var trouble = new List<string>();
        SavedSetup? s = DoSetup(1600, 900, true, trouble);
        if (s == null) { Console.WriteLine($"grid {Tuning.Grid}: setup failed: {string.Join("; ", trouble)}"); return 1; }
        string json = s.ToJson();
        double genuineMin = 2, wrongMax = -2, sameMin = 2, otherMax = -2, selMax = -2, unselMin = 2, alikeMax = -2;
        string alikeWhat = "", genuineWhat = "", wrongWhat = "";
        (int W, int H)[] sizes = { (1600, 900), (1920, 1080), (2560, 1080), (1280, 720), (1024, 768), (3840, 2160) };
        foreach ((int w, int h) in sizes)
        {
            var clock = new SimClock();
            var g = new FakeGame(clock, w, h);
            void See(string screen, string[] expected, bool nameTyped = false)
            {
                Frame f = g.Capture()!;
                Sight sight = Eyes.Look(s, f);
                foreach (MarkScore m in sight.Scores)
                {
                    if (nameTyped && m.Role == Role.Name) continue;
                    if (expected.Contains(m.Role)) { if (m.Score < genuineMin) { genuineMin = m.Score; genuineWhat = $"{m.Label} on {screen} at {w}x{h}"; } }
                    else if (m.Score > wrongMax) { wrongMax = m.Score; wrongWhat = $"{m.Label} on {screen} at {w}x{h}"; }
                }
                if (screen == "closed") sameMin = Math.Min(sameMin, sight.MessageLikeness);
                if (screen == "taken" || screen == "empty") otherMax = Math.Max(otherMax, sight.MessageLikeness);
                if (expected.Contains(Role.Choice))
                {
                    if (g.Camp == "wanted") selMax = Math.Max(selMax, sight.ChoiceRatio); else unselMin = Math.Min(unselMin, sight.ChoiceRatio);
                }
                // same-styled buttons with another text in the same place: move each recorded button onto every other button showing
                if (Math.Abs(w * 9 - h * 16) > 0) return;
                var showing = new Dictionary<string, string[]> { ["list"] = new[] { "create" }, ["races"] = new[] { "next", "back" }, ["naming"] = new[] { "finish", "back" }, ["closed"] = new[] { "ok", "finish", "back" } };
                if (!showing.TryGetValue(screen, out string[]? targets)) return;
                var own = new Dictionary<string, string> { [Role.Open] = "create", [Role.Extra] = "next", [Role.Submit] = "finish", [Role.Back] = "back", [Role.Ok] = "ok" };
                foreach (string target in targets)
                    foreach ((string role, string button) in own)
                    {
                        if (button == target) continue;
                        SavedSetup moved = SavedSetup.FromJson(json);
                        Mark mark = moved.Steps.Concat(moved.Back).Append(moved.Ok!).First(m => m.Role == role);
                        (double fx, double fy) = g.Spot(target);
                        mark.X = Math.Round(fx * w * Tuning.Grid / h);
                        mark.Y = Math.Round(fy * Tuning.Grid);
                        double score = Eyes.Look(moved, f).Scores.First(m => m.Role == role).Score;
                        if (score > alikeMax) { alikeMax = score; alikeWhat = $"'{button}' picture laid over the '{target}' button at {w}x{h}"; }
                    }
            }
            string[] page2 = { Role.Choice, Role.Name, Role.Submit, Role.Back };
            See("list", new[] { Role.Open });
            Do(g, clock, "create");
            See("races", new[] { Role.Choice, Role.Extra, Role.Back });
            Do(g, clock, "wanted");
            See("races", new[] { Role.Choice, Role.Extra, Role.Back });
            Do(g, clock, "next");
            See("naming", page2);
            Do(g, clock, "other");
            See("naming", page2);
            Do(g, clock, "wanted", "name", "type:Zugzug");
            See("naming", page2, true);
            Queue(g, "locked", "taken", "silent");
            Do(g, clock, "finish");
            See("closed", page2.Append(Role.Ok).ToArray(), true);
            Do(g, clock, "ok", "finish");
            See("taken", page2.Append(Role.Ok).ToArray(), true);
            Do(g, clock, "ok");
            (double x, double y) = g.Spot("finish");
            g.Click(x, y);
            clock.Sleep(300);
            See("loading", Array.Empty<string>());
            g = new FakeGame(clock, w, h);
            g.StartOn("naming");
            Do(g, clock, "finish");
            See("empty", page2.Append(Role.Ok).ToArray());
        }
        double Time(int w, int h, bool message)
        {
            var clock = new SimClock();
            var g = new FakeGame(clock, w, h);
            if (message) g.StartOn("message");
            Frame f = g.Capture()!;
            Eyes.Look(s, f);
            double best = double.MaxValue;
            for (int i = 0; i < 7; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                Eyes.Look(s, f);
                best = Math.Min(best, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }
            return best;
        }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"grid {Tuning.Grid}: genuine min {genuineMin:F3} ({genuineWhat}); wrong max {wrongMax:F3} ({wrongWhat}); look-alike max {alikeMax:F3} ({alikeWhat}); " +
            $"message same min {sameMin:F3}, other max {otherMax:F3}; choice ratio selected max {selMax:F3}, unselected min {unselMin:F3}; " +
            $"ButtonMin by the two-thirds rule {alikeMax + (genuineMin - alikeMax) * 2 / 3:F2}; look ms: 4K list {Time(3840, 2160, false):F1}, 4K message {Time(3840, 2160, true):F1}, 1080p list {Time(1920, 1080, false):F1}, 1080p message {Time(1920, 1080, true):F1}; setup file {json.Length / 1024} KB"));
        return 0;
    }

    private static List<int> Pauses(Trial t) =>
        t.Log.Detail.Select(l => Regex.Match(l, @"pause before the next attempt: (\d+) ms")).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    private static bool RoundTripSettings()
    {
        SavedSetup s = SavedSetup.Load(setupPath);
        s.Settings = new Settings { Speed = Speed.Fast, WaitForIdle = true, Name = "Grok", Surname = "Stonehoof" };
        string path = Path.Combine(AppContext.BaseDirectory, "setup-settings.json");
        s.Save(path);
        SavedSetup back = SavedSetup.Load(path);
        bool same = back.Settings.Speed == Speed.Fast && back.Settings.WaitForIdle && back.Settings.Name == "Grok" && back.Settings.Surname == "Stonehoof" && back.IsComplete;
        back.Settings.Name = "x1";
        return same && !back.IsComplete;
    }

    // ---- setup: refusals, undo, an already selected race --------------------

    private static void SetupRefusals()
    {
        {
            var p = new Person(1600, 900);
            float u = 900;
            p.Click((1600 - 0.36 * u) / 1600, 0.10);
            p.Click((1600 - 0.04 * u) / 1600, 0.84);
            (double fx, double fy) = p.Game.Spot("create");
            p.Covered = new List<RectangleF> { new((float)fx - 0.1f, (float)fy - 0.02f, 0.2f, 0.04f) };
            ClickVerdict hidden = p.Click(fx, fy, reachesGame: false);
            p.Covered = new List<RectangleF> { new(0.1f, 0.0f, 0.25f, 0.045f) };
            ClickVerdict clear = p.Click(fx, fy);
            Check("setup: a click whose picture area is under the tool's bar is refused with an explanation; accepted once the bar is elsewhere",
                !hidden.Accepted && hidden.Message.Contains("bar") && clear.Accepted, $"hidden: {hidden.Accepted} '{hidden.Message}', clear: {clear.Accepted} '{clear.Message}'");

            // wrong click, then undo
            string before = p.Session.Instruction;
            p.Click("other");
            bool moved = p.Session.Instruction != before;
            bool undone = p.Session.Command(SetupSession.CmdUndo) && p.Session.Instruction == before;
            Check("setup: undo takes back the last recorded click", moved && undone, p.Session.Instruction);
            Check("setup: commands are listed with labels and enabled states; 'done' is not offered yet",
                p.Session.Commands.Count >= 4 && p.Session.Commands.All(c => c.Label.Length > 0) && !p.Session.Commands.First(c => c.Id == SetupSession.CmdDone).Enabled
                && p.Session.Commands.First(c => c.Id == SetupSession.CmdUndo).Enabled && !p.Session.Finished && p.Session.Result == null);
        }
        {
            // the Wanted race is already selected when the person clicks it: nothing changes, so setup must ask again
            var p = new Person(1600, 900);
            float u = 900;
            p.Click((1600 - 0.36 * u) / 1600, 0.10);
            p.Click((1600 - 0.04 * u) / 1600, 0.84);
            p.Click("create");
            p.Watch(1000);                                 // the races page appears
            Do(p.Game, p.Clock, "wanted");                 // selected before the tool is told
            bool wasSelected = p.Game.Camp == "wanted";
            ClickVerdict race = p.Click("wanted");          // recorded as the race click, but it changes nothing
            p.Session.Command(SetupSession.CmdExtra);
            ClickVerdict next = p.Click("next");
            Check("setup: a race that was already selected when clicked is noticed and asked for again",
                wasSelected && race.Accepted && !next.Accepted && next.Message.Contains("choice") && p.Session.Instruction.Contains("you want"), $"'{next.Message}' / '{p.Session.Instruction}'");
        }
        {
            // clicking OK before any message is showing
            var p = new Person(1600, 900);
            float u = 900;
            p.Click((1600 - 0.36 * u) / 1600, 0.10);
            p.Click((1600 - 0.04 * u) / 1600, 0.84);
            p.Click("create");
            p.Click("wanted");
            p.Session.Command(SetupSession.CmdExtra);
            p.Click("next");
            p.Click("name");
            p.Game.Text("Abc");
            (double fx, double fy) = p.Game.Spot("finish");
            p.Watch(500);
            ClickVerdict finish = p.Session.Click(fx, fy, p.Clock.NowMs, new List<Frame> { p.Game.Capture()! }, p.Covered); // told about it, but the game never got the click
            ClickVerdict ok = p.Click("ok");
            Check("setup: an OK click with no message box on screen is refused", finish.Accepted && !ok.Accepted && ok.Message.Contains("message"), ok.Message);
            bool done = p.Session.Command(SetupSession.CmdDone, p.Game.Capture());
            Check("setup: cannot be finished early", !done && !p.Session.Finished);
        }
    }

    // ---- 17 -----------------------------------------------------------------

    private static void Sees(int w, int h)
    {
        SavedSetup s = SavedSetup.Load(setupPath);
        var problems = new List<string>();
        var lines = new List<string>();
        void Expect(string what, Sight sight, ScreenKind kind, int page = 0, bool? raceVisible = null, bool? raceSelected = null)
        {
            lines.Add($"{what}: {sight.Summary}");
            if (sight.Screen != kind) problems.Add($"{what}: seen as {sight.Screen}, expected {kind}  <{sight.Summary}>");
            else if (kind == ScreenKind.Creation && sight.Page != page) problems.Add($"{what}: page {sight.Page}, expected {page}  <{sight.Summary}>");
            if (raceVisible != null && sight.ChoiceVisible != raceVisible) problems.Add($"{what}: race visible {sight.ChoiceVisible}, expected {raceVisible}  <{sight.Summary}>");
            if (raceSelected != null && sight.ChoiceSelected != raceSelected) problems.Add($"{what}: race selected {sight.ChoiceSelected}, expected {raceSelected}  <{sight.Summary}>");
        }
        FakeGame Fresh(out SimClock c) { c = new SimClock(); return new FakeGame(c, w, h); }

        FakeGame g = Fresh(out SimClock clock);
        Expect("list", Eyes.Look(s, g.Capture()!), ScreenKind.CharacterList, raceVisible: false);
        g.Flicker = true;
        Expect("list with animated background", Eyes.Look(s, g.Capture()!), ScreenKind.CharacterList, raceVisible: false);
        g.Flicker = false;
        Do(g, clock, "create");
        Expect("races page, Wanted not selected", Eyes.Look(s, g.Capture()!), ScreenKind.Creation, 1, true, false);
        Do(g, clock, "wanted");
        Expect("races page, Wanted selected", Eyes.Look(s, g.Capture()!), ScreenKind.Creation, 1, true, true);
        Do(g, clock, "next");
        Expect("naming page, Wanted selected", Eyes.Look(s, g.Capture()!), ScreenKind.Creation, 2, true, true);
        Do(g, clock, "other");
        Expect("naming page, Wanted not selected", Eyes.Look(s, g.Capture()!), ScreenKind.Creation, 2, true, false);
        Do(g, clock, "wanted", "name", "type:Zugzug");
        Expect("naming page with a name typed, Wanted selected", Eyes.Look(s, g.Capture()!), ScreenKind.Creation, 2, true, true);
        Queue(g, "locked", "taken", "silent");
        Do(g, clock, "finish");
        Sight closed = Eyes.Look(s, g.Capture()!);
        Expect("camp-closed message", closed, ScreenKind.MessageUnavailable);
        Do(g, clock, "ok", "finish");
        Sight taken = Eyes.Look(s, g.Capture()!);
        Expect("name-taken message", taken, ScreenKind.MessageOther);
        Do(g, clock, "ok");
        (double fx, double fy) = g.Spot("finish");
        g.Click(fx, fy);
        clock.Sleep(300);
        Expect("loading screen", Eyes.Look(s, g.Capture()!), ScreenKind.Unknown, raceVisible: false);
        g.Black = true;
        Expect("black picture", Eyes.Look(s, g.Capture()!), ScreenKind.Black, raceVisible: false);

        // an empty-name message is a third kind of text
        g = Fresh(out clock);
        g.StartOn("naming");
        Do(g, clock, "finish");
        Expect("enter-a-name message", Eyes.Look(s, g.Capture()!), ScreenKind.MessageOther);

        Check($"17: at {w}x{h} every simulator screen is named correctly, with the race button's state where it is visible", problems.Count == 0,
            problems.Count > 0 ? string.Join(" ## ", problems) : $"closed {closed.MessageLikeness:F2}, taken {taken.MessageLikeness:F2}");
        if (verbose || Environment.GetEnvironmentVariable("SIM_MATRIX") == "1") foreach (string line in lines) Console.WriteLine("      " + line);
    }

    // ---- 16 -----------------------------------------------------------------

    private static void Names()
    {
        var random = new Random(12345);
        var names = Enumerable.Range(0, 2000).Select(_ => NameGenerator.Name(random)).ToList();
        bool Rules(string n) => n.Length >= 2 && n.Length <= 12 && n.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) && char.IsUpper(n[0]);
        Check("16: 2000 names all satisfy the name rules and start with a capital", names.All(Rules), string.Join(",", names.Where(n => !Rules(n)).Take(5)));
        Check("16: at least 500 of them are distinct", names.Distinct().Count() >= 500, $"{names.Distinct().Count()} distinct; e.g. {string.Join(", ", names.Take(12))}");
        var surnames = Enumerable.Range(0, 2000).Select(_ => NameGenerator.Surname(random)).ToList();
        Check("16: 2000 surnames satisfy the same rules, at least 200 distinct", surnames.All(Rules) && surnames.Distinct().Count() >= 200, $"{surnames.Distinct().Count()} distinct; e.g. {string.Join(", ", surnames.Take(8))}");
        Check("16: no name or surname contains a barred fragment", names.Concat(surnames).All(NameGenerator.IsClean));
    }

    // ---- 10 -----------------------------------------------------------------

    private static void ReadAreas(int w, int h)
    {
        SavedSetup s = SavedSetup.Load(setupPath);
        var area = new Rectangle(137, 61, w, h);
        IReadOnlyList<ReadArea> read = Eyes.ReadAreas(s, area);
        bool inside = read.Count > 0 && read.All(r => r.Rect.Width > 0 && r.Rect.Height > 0 && area.Contains(r.Rect));
        var labels = s.Steps.Select(m => m.Label).Append(s.Ok!.Label).Concat(s.Back.Select(m => m.Label)).Append("message").Append("character list").ToList();
        var missing = labels.Where(l => !read.Any(r => r.Element == l)).ToList();

        // a 400x40 bar lying against some edge of the game area, touching none of them
        bool Free(Rectangle bar) => area.Contains(bar) && !read.Any(r => r.Rect.IntersectsWith(bar));
        bool room = false;
        string where = "";
        for (int x = area.Left; x + 400 <= area.Right && !room; x += 4)
        {
            if (Free(new Rectangle(x, area.Top, 400, 40))) { room = true; where = $"top edge at x={x - area.Left}"; }
            else if (Free(new Rectangle(x, area.Bottom - 40, 400, 40))) { room = true; where = $"bottom edge at x={x - area.Left}"; }
        }
        for (int y = area.Top; y + 400 <= area.Bottom && !room; y += 4)
        {
            if (Free(new Rectangle(area.Left, y, 40, 400))) { room = true; where = $"left edge at y={y - area.Top}"; }
            else if (Free(new Rectangle(area.Right - 40, y, 40, 400))) { room = true; where = $"right edge at y={y - area.Top}"; }
        }
        Check($"10: {w}x{h} at an offset: all read areas lie inside the game area", inside, $"{read.Count} areas");
        Check($"10: {w}x{h}: at least one read area per recorded element (and the message and the list)", missing.Count == 0, "missing: " + string.Join(",", missing));
        Check($"10: {w}x{h}: a 400x40 bar fits at an edge without touching any read area", room, where);

        // and the tool really reads nowhere else: pictures that differ only outside the read areas look the same to it
        var clock = new SimClock();
        var g = new FakeGame(clock, w, h);
        Frame f = g.Capture()!;
        byte[] noisy = (byte[])f.Rgb.Clone();
        var rnd = new Random(1);
        var isRead = new bool[w * h];
        foreach (ReadArea r in read)
            for (int y = r.Rect.Top - area.Top; y < r.Rect.Bottom - area.Top; y++)
                for (int x = r.Rect.Left - area.Left; x < r.Rect.Right - area.Left; x++)
                    isRead[y * w + x] = true;
        for (int i = 0; i < w * h; i++)
        {
            if (isRead[i]) continue;
            noisy[i * 3] = (byte)rnd.Next(256); noisy[i * 3 + 1] = (byte)rnd.Next(256); noisy[i * 3 + 2] = (byte)rnd.Next(256);
        }
        Check($"10: {w}x{h}: scribbling over everything outside the read areas does not change what the tool sees",
            Eyes.Look(s, new Frame(w, h, noisy, 0)).Summary == Eyes.Look(s, f).Summary);
    }

    // ---- the application's pure logic (no window, no mouse, no keyboard, no screen) ----

    /// <summary>A person doing setup the way the application hears it: screen pixels in, pictures from the application's shelf.</summary>
    private sealed class AppPerson
    {
        public readonly SimClock Clock = new();
        public readonly FakeGame Game;
        public readonly SetupSession Session = new();
        public readonly App.FrameShelf Shelf = new();
        public readonly Rectangle Client;
        public List<Rectangle> OwnWindows = new();

        public AppPerson(int w, int h, Point at)
        {
            Game = new FakeGame(Clock, w, h);
            Client = new Rectangle(at.X, at.Y, w, h);
        }

        /// <summary>The application's camera: a picture every 250 ms.</summary>
        public void Watch(int ms)
        {
            for (int t = 0; t < ms; t += 250)
            {
                Clock.Sleep(250);
                Frame? f = Game.Capture();
                if (f != null) Shelf.Add(f); else Shelf.Clear();
            }
        }

        public Point Pixel(string control)
        {
            (double fx, double fy) = Game.Spot(control);
            return App.Geometry.FromFractions(Client, fx, fy);
        }

        /// <summary>Waits, moves the mouse onto a screen pixel, and clicks it a moment after the latest picture.</summary>
        public ClickVerdict Click(Point screen)
        {
            (double fx, double fy) = App.Geometry.ToFractions(Client, screen);
            Watch(1000);
            Game.Hover(fx, fy);
            Watch(500);
            Clock.Sleep(100);
            long time = Clock.NowMs;
            List<Frame> before = Shelf.Before(time, out _);
            ClickVerdict verdict = Session.Click(fx, fy, time, before, App.Geometry.Covered(Client, OwnWindows));
            Game.Click(fx, fy);
            return verdict;
        }

        public ClickVerdict Click(string control) => Click(Pixel(control));
    }

    private static void AppChecks((int W, int H)[] sizes)
    {
        // ---- screen pixels <-> fractions of the picture ----
        {
            var client = new Rectangle(-1913, 47, 1600, 900); // a monitor to the left of the main one
            bool round = true;
            var rnd = new Random(3);
            for (int i = 0; i < 2000; i++)
            {
                var p = new Point(client.Left + rnd.Next(client.Width), client.Top + rnd.Next(client.Height));
                (double fx, double fy) = App.Geometry.ToFractions(client, p);
                if (fx < 0 || fx > 1 || fy < 0 || fy > 1 || App.Geometry.FromFractions(client, fx, fy) != p) round = false;
            }
            Check("app: a screen pixel turned into fractions and back is the same pixel (also at negative screen positions)", round);
            Point corner = App.Geometry.FromFractions(client, 1.0, 1.0), origin = App.Geometry.FromFractions(client, 0, 0);
            Check("app: fractions 0 and 1 stay inside the picture", client.Contains(corner) && client.Contains(origin), $"{origin} {corner}");
            (double ox, _) = App.Geometry.ToFractions(client, new Point(client.Left - 5, client.Top + 5));
            Check("app: a pixel left of the picture gives a fraction below 0", ox < 0);

            var bar = new Rectangle(client.Left + 400, client.Top - 30, 800, 130); // sticks out above the picture
            List<RectangleF> covered = App.Geometry.Covered(client, new[] { bar, new Rectangle(5000, 5000, 10, 10), Rectangle.Empty });
            bool one = covered.Count == 1;
            RectangleF c = one ? covered[0] : default;
            Check("app: what a bar covers is reported as fractions of the picture, clipped to it, never too small",
                one && c.Top == 0 && c.Left <= 400f / 1600 && c.Right >= 1200f / 1600 && c.Bottom >= 100f / 900 && c.Bottom < 110f / 900, one ? c.ToString() : $"{covered.Count} rectangles");
        }

        // ---- floating bar and resting mouse keep off what the tool reads ----
        {
            SavedSetup s = SavedSetup.Load(setupPath);
            foreach ((int w, int h) in sizes)
            {
                var client = new Rectangle(137, 61, w, h);
                List<Rectangle> read = Eyes.ReadAreas(s, client).Select(a => a.Rect).ToList();
                foreach (float scale in new[] { 1f, 1.5f, 2f })
                {
                    if (scale > 1f && h < 1080 * scale * 0.6f) continue; // such scaling is not used on so small a picture
                    foreach ((string name, Size size) in new[] { ("run bar", new Size(520, 84)), ("check bar", new Size(620, 104)) })
                    {
                        var bar = new Size((int)(size.Width * scale), (int)(size.Height * scale));
                        Rectangle spot = App.Placement.PlaceBar(client, bar, read, client, out bool clear);
                        Check($"app: {w}x{h} at {scale * 100:F0}%: the {name} finds a place on the picture that touches nothing the tool reads",
                            clear && client.Contains(spot) && spot.Size == bar && !read.Any(r => r.IntersectsWith(spot)), $"{spot}, clear={clear}");
                    }
                }
                Point rest = App.Placement.RestPoint(client, read);
                double room = read.Min(r =>
                {
                    double dx = Math.Max(Math.Max(r.Left - rest.X, rest.X - r.Right), 0), dy = Math.Max(Math.Max(r.Top - rest.Y, rest.Y - r.Bottom), 0);
                    return Math.Sqrt(dx * dx + dy * dy);
                });
                Check($"app: {w}x{h}: the resting place of the mouse is on the picture, well away from everything the tool reads, and always the same",
                    client.Contains(rest) && room >= h / 30.0 && rest == App.Placement.RestPoint(client, read), $"{rest}, {room:F0} px clear");
            }
            {
                var client = new Rectangle(0, 0, 1280, 720);
                var everything = new List<Rectangle> { client };
                Rectangle inside = App.Placement.PlaceBar(client, new Size(520, 84), everything, client, out bool clearInside);
                var bigScreen = new Rectangle(0, -200, 1920, 1280);
                Rectangle outside = App.Placement.PlaceBar(client, new Size(520, 84), everything, bigScreen, out bool clearOutside);
                Check("app: when the whole picture is read and the screen has no other room, the bar says so (not clear) and stays on the picture",
                    !clearInside && client.Contains(inside), $"{inside}");
                Check("app: when the whole picture is read but the screen has room beside it, the bar goes there",
                    clearOutside && !outside.IntersectsWith(client) && bigScreen.Contains(outside), $"{outside}");
                Rectangle tiny = App.Placement.PlaceBar(new Rectangle(10, 10, 300, 60), new Size(520, 84), new List<Rectangle>(), client, out _);
                Check("app: a bar larger than the picture is cut down to it", tiny == new Rectangle(10, 10, 300, 60), $"{tiny}");
            }
        }

        // ---- the mouse path ----
        {
            var rnd = new Random(11);
            bool ends = true, smooth = true, timely = true;
            for (int i = 0; i < 300; i++)
            {
                var from = new Point(rnd.Next(-2000, 4000), rnd.Next(-500, 2500));
                var to = new Point(rnd.Next(-2000, 4000), rnd.Next(-500, 2500));
                var path = App.HumanPath.Points(from, to, rnd);
                if (path.Count == 0 || path[^1].At != to) ends = false;
                double distance = Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
                Point last = from;
                foreach ((Point at, int wait) in path)
                {
                    double hop = Math.Sqrt(Math.Pow(at.X - last.X, 2) + Math.Pow(at.Y - last.Y, 2));
                    if (hop > Math.Max(8, distance * 0.35)) smooth = false;
                    if (wait < 1 || wait > 50) timely = false;
                    last = at;
                }
                int total = path.Sum(x => x.WaitMs);
                if (total > App.HumanPath.MaxMs + 50) timely = false;
            }
            Check("app: every mouse path ends exactly on the target", ends);
            Check("app: no mouse path jumps (no step longer than about a third of the way)", smooth);
            Check("app: every mouse path takes a bounded time", timely);
        }

        // ---- how long the person has been idle ----
        {
            var idle = new App.IdleTracker();
            bool ok = idle.IdleMs(10_000, 4_000) == 6_000;                // the person's last input was at 4000
            idle.BeforeOwnInput(4_000); idle.AfterOwnInput(10_010);      // the tool clicks at 10010; Windows now reports 10010
            ok &= idle.IdleMs(10_500, 10_010) == 6_500;                   // ... which is not the person's
            ok &= idle.IdleMs(10_500, 10_040) == 6_500;                   // nor is input reported within the slack after it
            ok &= idle.IdleMs(12_000, 11_500) == 500;                     // the person touched the mouse at 11500
            idle.BeforeOwnInput(11_900); idle.AfterOwnInput(12_100);      // the person at 11900, then the tool at 12100
            ok &= idle.IdleMs(12_600, 12_100) == 700;
            ok &= idle.IdleMs(20_000, 12_100) == 8_100;
            Check("app: the tool's own input does not count as the person using the PC; the person's does", ok);

            var wrap = new App.IdleTracker();
            uint nearEnd = uint.MaxValue - 1000;
            bool wraps = wrap.IdleMs(nearEnd, nearEnd - 500) == 500;
            wrap.BeforeOwnInput(nearEnd - 500); wrap.AfterOwnInput(nearEnd + 100);
            wraps &= wrap.IdleMs(unchecked(nearEnd + 3000), nearEnd + 100) == 3500;  // the tick counter has wrapped round to small numbers
            wraps &= wrap.IdleMs(unchecked(nearEnd + 5000), unchecked(nearEnd + 4000)) == 1000;
            Check("app: idle time stays right when Windows' tick counter wraps round", wraps);
        }

        // ---- the pictures handed over with a click ----
        {
            var shelf = new App.FrameShelf();
            Frame At(long ms) => new Frame(2, 2, new byte[12], ms);
            for (int i = 0; i < 10; i++) shelf.Add(At(1000 + i * 250));        // 1000 .. 3250
            List<Frame> got = shelf.Before(3250, out int gen);
            Check("app: a click gets only pictures finished strictly before it, the newest few, oldest first",
                shelf.Count == App.FrameShelf.Keep && got.Count == App.FrameShelf.Keep - 1 && got[^1].TakenMs == 3000 && got.SequenceEqual(got.OrderBy(f => f.TakenMs)) && got.All(f => f.TakenMs < 3250),
                string.Join(",", got.Select(f => f.TakenMs)));
            List<Frame> late = shelf.Before(3250 + App.FrameShelf.MaxAgeMs - 100, out _);
            Check("app: pictures from too long before a click are not handed over", late.Count == 1 && late[0].TakenMs == 3250 && shelf.Before(9000, out _).Count == 0, string.Join(",", late.Select(f => f.TakenMs)));
            shelf.Reset();
            Check("app: moving the bar empties the shelf and marks earlier snapshots as outdated", shelf.Count == 0 && shelf.Generation == gen + 1);
        }

        // ---- a whole setup fed the way the application feeds it, then a run with the result ----
        {
            var p = new AppPerson(1600, 900, new Point(-1913, 47));
            float u = 900;
            var answers = new List<string>();
            bool Ok(ClickVerdict v, string what) { if (!v.Accepted) answers.Add($"{what}: {v.Message}"); return v.Accepted; }
            Point Frac(double fx, double fy) => App.Geometry.FromFractions(p.Client, fx, fy);
            bool done =
                Ok(p.Click(Frac((1600 - 0.36 * u) / 1600, 0.10)), "list corner 1") &&
                Ok(p.Click(Frac((1600 - 0.04 * u) / 1600, 0.84)), "list corner 2") &&
                Ok(p.Click("create"), "create") &&
                Ok(p.Click("wanted"), "choice") &&
                p.Session.Command(SetupSession.CmdExtra) &&
                Ok(p.Click("next"), "next");
            bool refusedUnderBar = false;
            if (done)
            {
                // the tool's bar lies over the name box: the click must be refused and nothing recorded
                Point name = p.Pixel("name");
                p.OwnWindows.Add(new Rectangle(name.X - 300, name.Y - 40, 600, 80));
                ClickVerdict under = p.Click("name");
                refusedUnderBar = !under.Accepted && under.Message.Contains("covering");
                p.OwnWindows.Clear();
                p.Shelf.Reset();           // the bar moved away: the application drops the pictures that showed it
                done =
                    Ok(p.Click("name"), "name box");
                p.Game.Text(SetupName);
                done = done &&
                    Ok(p.Click("finish"), "finish") &&
                    Ok(p.Click("ok"), "ok") &&
                    Ok(p.Click("back"), "back");
                p.Watch(1000);
                done = done && p.Session.Command(SetupSession.CmdDone, p.Game.Capture());
                if (!p.Session.Finished) answers.Add("done: " + p.Session.Notice);
            }
            SavedSetup? made = p.Session.Result;
            Check("app: a click on something under the tool's own bar is refused", refusedUnderBar);
            Check("app: a setup fed through the application's pixel arithmetic and picture shelf is accepted and complete",
                done && made != null && made.IsComplete && p.Game.Created.Count == 0, string.Join("; ", answers));
            if (made != null && made.IsComplete)
            {
                Trial t = Go(1600, 900, (g, _) => Queue(g, "locked", "locked", "open"), made);
                Check("app: a run with that setup closes the \"unavailable\" messages and creates exactly the wanted character",
                    t.Result.Outcome == RunOutcome.Success && t.Wanteds == 1 && t.Game.Created.Count == 1 && t.Runner.UnavailableMessages == 2, Tell(t));
            }
        }

        // ---- choosing the game's window without guessing ----
        {
            var open = new List<App.GamePick.Candidate>
            {
                new(11, "notepad", "Untitled"), new(21, "TheGame", "The Game"), new(31, "launcher", "Launcher"),
            };
            long one = App.GamePick.Choose(open, "thegame", "", 0, out string why1);
            long none = App.GamePick.Choose(open, "absent", "", 0, out string why2);
            long unset = App.GamePick.Choose(open, "", "", 21, out string why3);
            open.Add(new(22, "TheGame", "The Game - second window"));
            long several = App.GamePick.Choose(open, "TheGame", "", 0, out string why4);
            long byTitle = App.GamePick.Choose(open, "TheGame", "The Game - second window", 0, out _);
            long kept = App.GamePick.Choose(open, "TheGame", "", 21, out _);
            long stale = App.GamePick.Choose(open, "TheGame", "", 99, out _);
            open.Add(new(23, "TheGame", "The Game - second window"));
            long twins = App.GamePick.Choose(open, "TheGame", "The Game - second window", 0, out _);
            Check("app: one window of the chosen program is taken (whatever the capitals); none, or no choice, gives a plain reason",
                one == 21 && why1 == "" && none == 0 && why2.Contains("not running") && unset == 0 && why3.Length > 0, $"{one} {none} {unset}");
            Check("app: several windows of the chosen program: no guess, unless the person pointed at one or exactly one has the remembered title",
                several == 0 && why4.Contains("will not guess") && byTitle == 22 && kept == 21 && stale == 0 && twins == 0, $"{several} {byTitle} {kept} {stale} {twins}");
        }

        // ---- the remembered choice, the alarm sound, the picture folder, the log ----
        {
            var choice = new App.GameChoice { ProcessName = "TheGame", WindowTitle = "The \"Game\"", TypeAsCharacters = true };
            App.GameChoice back = App.GameChoice.FromJson(choice.ToJson());
            App.GameChoice broken = App.GameChoice.FromJson("{ not json"), empty = App.GameChoice.FromJson("{\"ProcessName\":null}");
            Check("app: the remembered game survives saving and loading; an unreadable file gives 'nothing chosen'",
                back.ProcessName == "TheGame" && back.WindowTitle == choice.WindowTitle && back.TypeAsCharacters && broken.ProcessName == "" && empty.ProcessName == "" && empty.WindowTitle == "");

            byte[] wav = App.AlarmSound.BuildWav();
            string Tag(int at) => System.Text.Encoding.ASCII.GetString(wav, at, 4);
            int dataBytes = wav.Length >= 44 ? BitConverter.ToInt32(wav, 40) : -1;
            int loudest = 0;
            for (int i = 44; i + 1 < wav.Length; i += 2) loudest = Math.Max(loudest, Math.Abs((int)BitConverter.ToInt16(wav, i)));
            double seconds = dataBytes / 2.0 / App.AlarmSound.SampleRate;
            Check("app: the alarm is a well-formed sound (WAV, 16-bit, one channel), about a second or two long, and loud",
                wav.Length > 44 && Tag(0) == "RIFF" && Tag(8) == "WAVE" && Tag(12) == "fmt " && Tag(36) == "data" && BitConverter.ToInt32(wav, 4) == wav.Length - 8
                && dataBytes == wav.Length - 44 && BitConverter.ToInt16(wav, 20) == 1 && BitConverter.ToInt16(wav, 22) == 1 && BitConverter.ToInt32(wav, 24) == App.AlarmSound.SampleRate
                && BitConverter.ToInt16(wav, 34) == 16 && seconds > 0.8 && seconds < 2.5 && loudest > 26000 && BitConverter.ToInt16(wav, wav.Length - 2) == 0,
                $"{wav.Length} bytes, {seconds:F2} s, peak {loudest}");

            string folder = Path.Combine(Path.GetTempPath(), "latchkey-simtest-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);
                var day = new DateTime(2026, 1, 2, 3, 4, 5);
                for (int i = 0; i < 12; i++) File.WriteAllText(Path.Combine(folder, App.PictureStore.FileName(day.AddSeconds(i / 3), i, "unknown")), "x");
                File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a picture");
                int deleted = App.PictureStore.Prune(folder, 5);
                List<string> left = Directory.GetFiles(folder, "*.png").Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToList();
                Check("app: the picture folder is cut back to its limit, oldest pictures first, and other files are left alone",
                    deleted == 7 && left.Count == 5 && left[0] == App.PictureStore.FileName(day.AddSeconds(2), 7, "unknown") && File.Exists(Path.Combine(folder, "notes.txt")), string.Join(",", left));
                string odd = App.PictureStore.FileName(day, 3, "..\\evil/na:me*?"), blank = App.PictureStore.FileName(day, 12345, "");
                Check("app: a picture's file name is always a plain, safe name",
                    odd == "20260102-030405-0003-evilname.png" && blank == "20260102-030405-2345-picture.png", odd + " " + blank);

                var frameGame = new FakeGame(new SimClock(), 320, 180);
                var store = new App.PictureStore(Path.Combine(folder, "kept"));
                string? saved = store.Save(frameGame.Capture()!, "message");
                bool readable = false;
                if (saved != null) { using var bmp = new Bitmap(saved); readable = bmp.Width == 320 && bmp.Height == 180; }
                Check("app: a kept picture is written as a PNG file of the picture's size", readable, saved ?? "not saved");

                string logFile = Path.Combine(folder, "log.txt"), oldFile = Path.Combine(folder, "log.previous.txt");
                var log = new App.TextLog(logFile, oldFile);
                log.Line("first line");
                log.Roll();
                bool smallStays = File.Exists(logFile) && !File.Exists(oldFile);
                File.WriteAllBytes(logFile, new byte[App.TextLog.MaxBytes + 10]);
                log.Roll();
                log.Line("after rolling");
                string[] lines = File.ReadAllLines(logFile);
                Check("app: the log gets a dated line per entry, and a log that has grown too large is set aside as the single 'previous' log",
                    smallStays && File.Exists(oldFile) && lines.Length == 1 && Regex.IsMatch(lines[0], @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}  after rolling$"), lines.Length > 0 ? lines[0] : "");
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (IOException) { }
            }
        }
    }
}
