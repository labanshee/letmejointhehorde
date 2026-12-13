using System.Diagnostics;
using System.Globalization;
using System.Media;

namespace Latchkey.App;

/// <summary>
/// The main window: choose the game, teach the steps, check, run, stop.
/// It owns the floating bars and the background work, and is the only place
/// that decides what the program is doing at any moment.
/// </summary>
internal sealed class MainForm : Form
{
    // ---- choices made for this window (all untested starting values) ---------
    /// <summary>The system-wide stop shortcut: Ctrl+Alt+F9.</summary>
    public const string StopShortcut = "Ctrl+Alt+F9";
    private const uint StopModifiers = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, StopKey = 0x78; // 0x78 = F9
    private const int StopHotkeyId = 0x4C4B;
    /// <summary>How often the floating bar is put back in its place over the game.</summary>
    private const int FollowEveryMs = 250;
    /// <summary>How often, while nothing is going on, the program looks whether the game's window is there.</summary>
    private const int LookForGameEveryMs = 2000;
    /// <summary>How often the check view looks at the game.</summary>
    private const int CheckEveryMs = 400;
    /// <summary>Most lines kept in the activity list.</summary>
    private const int ActivityMax = 500;
    /// <summary>Sizes of the floating bars at 100% scaling, in pixels.</summary>
    private static readonly Size SetupBarSize = new(720, 230), SetupBarNarrowSize = new(720, 310), CheckBarSize = new(620, 104), RunBarSize = new(520, 84);

    private const string RiskNotice =
        "The risk is yours. Latchkey moves the real mouse and types on the real keyboard for you. " +
        "Automating input may break a game's terms of service and can lead to action against your account, " +
        "including suspension or a permanent ban. Whether to use it is your decision alone.";

    private enum Mode { Idle, Setup, Check, Running }

    private readonly TextLog log;
    private readonly PictureStore pictures = new(AppFiles.PictureFolder);
    private readonly IClock clock = new RealClock();
    private readonly GameWindow game;
    private readonly Alarm alarm = new();
    private readonly System.Windows.Forms.Timer follow = new() { Interval = FollowEveryMs };

    private GameChoice choice = new();
    private SavedSetup setup = new();
    private Mode mode = Mode.Idle;
    private bool loading, hotkeyOn, closing, barWarned, setupBarAtBottom;
    private long lastLookForGame;
    private IntPtr lastGameWindow;

    private FloatBar? bar;
    private Rectangle barSpot, barSpotFor;
    private float barScale;
    private SetupController? teaching;
    private CancellationTokenSource? runStop, checkStop;

    // ---- controls ------------------------------------------------------------
    private readonly Label gameLabel = Wrapping(""), setupLabel = Wrapping(""), nameHint = Wrapping(""), shortcutLabel = Wrapping(""),
        statusHead = Wrapping("Not running."), statusDetail = Wrapping("");
    private readonly ListBox windowList = new() { IntegralHeight = false, Height = 72, Dock = DockStyle.Fill, HorizontalScrollbar = true };
    private readonly Button refreshButton = Push("Refresh the list"), useButton = Push("This is the game"),
        setupButton = Push("Start setup"), checkButton = Push("Check view"),
        startButton = Push("Start"), stopButton = Push("Stop  (" + StopShortcut + ")"), folderButton = Push("Open the folder with the log and pictures"),
        alarmButton = new() { Text = "SILENCE THE ALARM", AutoSize = true, Visible = false, BackColor = Color.FromArgb(200, 30, 30), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(3, 8, 3, 3) };
    private readonly ComboBox speedBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 },
        typingBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    private readonly CheckBox idleBox = new() { Text = "Before each attempt, wait until I have left mouse and keyboard alone for a few seconds", AutoSize = true };
    private readonly TextBox nameBox = new() { Width = 160, MaxLength = NameGenerator.MaxLength }, surnameBox = new() { Width = 160, MaxLength = NameGenerator.MaxLength };
    private readonly ListBox activity = new() { IntegralHeight = false, Dock = DockStyle.Fill, HorizontalScrollbar = true, MinimumSize = new Size(0, 110) };

    public MainForm(TextLog log)
    {
        this.log = log;
        game = new GameWindow(clock);

        Text = "Latchkey";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(680, 940);
        MinimumSize = new Size(696, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();

        refreshButton.Click += (_, _) => RefreshWindowList();
        useButton.Click += (_, _) => ChooseGame();
        setupButton.Click += (_, _) => StartSetup();
        checkButton.Click += (_, _) => StartCheck();
        startButton.Click += (_, _) => StartRun();
        stopButton.Click += (_, _) => StopEverything();
        alarmButton.Click += (_, _) => StopEverything();
        folderButton.Click += (_, _) => OpenFolder();
        speedBox.SelectedIndexChanged += (_, _) => SettingsChanged();
        typingBox.SelectedIndexChanged += (_, _) => SettingsChanged();
        idleBox.CheckedChanged += (_, _) => SettingsChanged();
        nameBox.TextChanged += (_, _) => SettingsChanged();
        surnameBox.TextChanged += (_, _) => SettingsChanged();
        follow.Tick += (_, _) => Tick();

        LoadEverything();
        follow.Start();
    }

    // ---- building the window -------------------------------------------------

    /// <summary>Width, at 100% scaling, at which the window's longer texts wrap. The window is never narrower than this needs.</summary>
    private const int TextWidth = 600;

    private static Label Wrapping(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(TextWidth, 0), Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 3, 6) };

    private static Button Push(string text) => new() { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 3, 8, 3) };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    private static TableLayoutPanel Column(params Control[] controls)
    {
        var column = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (Control c in controls)
        {
            column.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            column.Controls.Add(c);
        }
        return column;
    }

    private static GroupBox Group(string title, Control content)
    {
        var box = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 6) };
        box.Controls.Add(content);
        return box;
    }

    private void BuildLayout()
    {
        var notice = new Label
        {
            Text = RiskNotice, AutoSize = true, MaximumSize = new Size(TextWidth + 40, 0), Anchor = AnchorStyles.Left, Padding = new Padding(8), Margin = new Padding(3, 3, 3, 8),
            BackColor = Color.FromArgb(255, 240, 196), ForeColor = Color.FromArgb(70, 40, 0), BorderStyle = BorderStyle.FixedSingle,
        };
        notice.Font = new Font(notice.Font, FontStyle.Bold);
        statusHead.Font = new Font(statusHead.Font, FontStyle.Bold);
        nameHint.ForeColor = Color.FromArgb(170, 30, 30);

        speedBox.Items.AddRange(new object[]
        {
            $"Slow - {Tuning.SlowMinMs / 1000} to {Tuning.SlowMaxMs / 1000} seconds between attempts",
            $"Normal - {Tuning.NormalMinMs / 1000} to {Tuning.NormalMaxMs / 1000} seconds between attempts",
            $"Fast - {Tuning.FastMinMs / 1000} to {Tuning.FastMaxMs / 1000} seconds between attempts",
        });
        typingBox.Items.AddRange(new object[] { "Type names with key presses (try this first)", "Type names as text characters" });

        var settings = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Setting(string label, Control control)
        {
            settings.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            settings.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 6) });
            settings.Controls.Add(control);
        }
        void Wide(Control control)
        {
            settings.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            settings.Controls.Add(control);
            settings.SetColumnSpan(control, 2);
        }
        Setting("Speed", speedBox);
        Wide(idleBox);
        Setting("Fixed name", nameBox);
        Setting("Fixed surname", surnameBox);
        Wide(Wrapping("Leave a name empty to have a new random one typed on every attempt. The surname is only used if a surname box was recorded in setup."));
        Wide(nameHint);
        Setting("Typing", typingBox);

        var root = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(10), AutoScroll = true };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Control[] rows =
        {
            notice,
            Group("1.  The game", Column(gameLabel, windowList, Row(refreshButton, useButton))),
            Group("2.  Setup - show Latchkey the steps once", Column(setupLabel, Row(setupButton, checkButton))),
            Group("3.  Settings", settings),
            Group("4.  Run", Column(Row(startButton, stopButton), shortcutLabel, statusHead, statusDetail, alarmButton)),
            new Label { Text = "Activity", AutoSize = true, Margin = new Padding(3, 8, 3, 0) },
        };
        foreach (Control c in rows)
        {
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(c);
        }
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(activity);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(Row(folderButton));
        Controls.Add(root);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // never taller than the screen it opens on
        Rectangle work = Screen.FromControl(this).WorkingArea;
        if (Height > work.Height) Height = work.Height;
        if (Bottom > work.Bottom) Top = Math.Max(work.Top, work.Bottom - Height);
    }

    // ---- the stop shortcut ---------------------------------------------------

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        hotkeyOn = Native.RegisterHotKey(Handle, StopHotkeyId, StopModifiers, StopKey);
        shortcutLabel.Text = hotkeyOn
            ? $"Stop shortcut: {StopShortcut}. It works from anywhere, also while the game has the keyboard, and stops running, setup, the check view and the alarm at once."
            : $"The stop shortcut {StopShortcut} could not be set up, probably because another program uses it. Stop with the Stop button here or on the floating bar instead.";
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (hotkeyOn) Native.UnregisterHotKey(Handle, StopHotkeyId);
        hotkeyOn = false;
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && (int)m.WParam == StopHotkeyId)
        {
            StopEverything();
            return;
        }
        base.WndProc(ref m);
    }

    // ---- small helpers -------------------------------------------------------

    /// <summary>Runs something on the user-interface thread later; safe to call from any thread, also while closing.</summary>
    private void Post(Action action)
    {
        try
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    private void AddActivity(string line)
    {
        activity.Items.Add(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + line);
        while (activity.Items.Count > ActivityMax) activity.Items.RemoveAt(0);
        activity.TopIndex = Math.Max(0, activity.Items.Count - 1);
    }

    private void Tell(string text) => MessageBox.Show(this, text, "Latchkey", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private void SetStatus(string headline, string detail)
    {
        statusHead.Text = headline;
        statusDetail.Text = detail;
        if (mode == Mode.Running) ShowRunBar();
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(AppFiles.PictureFolder);
            Process.Start(new ProcessStartInfo(AppFiles.Folder) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Tell("The folder could not be opened:\n" + AppFiles.Folder + "\n\n" + e.Message);
        }
    }

    /// <summary>Brings this window back and in front of the others.</summary>
    private void BringForward()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        // on top for a moment: this puts it above the game even when Windows will not hand over the keyboard
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE);
        Native.SetWindowPos(Handle, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE);
        Activate();
        Native.SetForegroundWindow(Handle);
        var flash = new Native.FLASHWINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.FLASHWINFO>(), hwnd = Handle, dwFlags = Native.FLASHW_ALL | Native.FLASHW_TIMERNOFG };
        Native.FlashWindowEx(ref flash);
    }

    /// <summary>Minimises this window if it lies over the game's window.</summary>
    private void GetOutOfTheWay(bool always)
    {
        if (WindowState == FormWindowState.Minimized) return;
        Rectangle gameWindow = Native.WindowOnScreen(game.Handle);
        if (always || gameWindow.IntersectsWith(Bounds)) WindowState = FormWindowState.Minimized;
    }

    private void UpdateControls()
    {
        bool idle = mode == Mode.Idle;
        string? problem = setup.Problem();
        setupLabel.Text = problem == null
            ? $"A setup is saved ({setup.Steps.Count} clicks per attempt). Use the check view before the first run. You can redo setup at any time."
            : "No usable setup yet. Bring the game to its character list while what you want is still unavailable, then press Start setup.";
        setupButton.Text = problem == null ? "Redo setup" : "Start setup";
        setupButton.Enabled = idle;
        checkButton.Enabled = idle && problem == null;
        startButton.Enabled = idle;
        stopButton.Enabled = !idle || alarm.IsOn;
        refreshButton.Enabled = useButton.Enabled = windowList.Enabled = idle;
        speedBox.Enabled = idleBox.Enabled = nameBox.Enabled = surnameBox.Enabled = typingBox.Enabled = idle;
        alarmButton.Visible = alarm.IsOn;
    }

    private void UpdateGameLabel()
    {
        string name = game.ProcessName;
        if (name.Length == 0) gameLabel.Text = "No game chosen yet. Start the game, press Refresh, select its line below and press \"This is the game\". Until then Latchkey touches no window.";
        else if (game.Handle != IntPtr.Zero) gameLabel.Text = $"The game is \"{name}\". Its window is open.";
        else gameLabel.Text = $"The game is \"{name}\". {game.Problem}";
    }

    // ---- loading and saving --------------------------------------------------

    private void LoadEverything()
    {
        loading = true;
        choice = GameChoice.Load(AppFiles.ChoiceFile);
        try
        {
            if (File.Exists(AppFiles.SetupFile)) setup = SavedSetup.Load(AppFiles.SetupFile);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            setup = new SavedSetup();
            AddActivity("The saved setup could not be read and is ignored: " + e.Message);
        }
        setup.Settings ??= new Settings();
        setup.Settings.Name ??= "";
        setup.Settings.Surname ??= "";
        // a stored name that is not valid would make the whole setup unusable
        if (setup.Settings.Name.Length > 0 && !NameGenerator.IsValid(setup.Settings.Name)) setup.Settings.Name = "";
        if (setup.Settings.Surname.Length > 0 && !NameGenerator.IsValid(setup.Settings.Surname)) setup.Settings.Surname = "";

        speedBox.SelectedIndex = Math.Clamp((int)setup.Settings.Speed, 0, 2);
        idleBox.Checked = setup.Settings.WaitForIdle;
        nameBox.Text = setup.Settings.Name;
        surnameBox.Text = setup.Settings.Surname;
        typingBox.SelectedIndex = choice.TypeAsCharacters ? 1 : 0;
        loading = false;

        game.Choose(choice.ProcessName, choice.WindowTitle, IntPtr.Zero);
        game.TypeAsCharacters(choice.TypeAsCharacters);
        game.SetLayout(setup);
        if (choice.ProcessName.Length > 0) game.Attach();
        RefreshWindowList();
        UpdateGameLabel();
        UpdateControls();
    }

    private void SaveSetup()
    {
        try
        {
            Directory.CreateDirectory(AppFiles.Folder);
            setup.Save(AppFiles.SetupFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AddActivity("Could not save to " + AppFiles.SetupFile + ": " + e.Message);
        }
    }

    private void SaveChoice()
    {
        try { choice.Save(AppFiles.ChoiceFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AddActivity("Could not save to " + AppFiles.ChoiceFile + ": " + e.Message);
        }
    }

    private void SettingsChanged()
    {
        if (loading || mode != Mode.Idle) return;
        Settings s = setup.Settings;
        s.Speed = (Speed)Math.Clamp(speedBox.SelectedIndex, 0, 2);
        s.WaitForIdle = idleBox.Checked;
        string name = nameBox.Text.Trim(), surname = surnameBox.Text.Trim();
        bool nameOk = name.Length == 0 || NameGenerator.IsValid(name), surnameOk = surname.Length == 0 || NameGenerator.IsValid(surname);
        if (nameOk) s.Name = name;
        if (surnameOk) s.Surname = surname;
        nameHint.Text = nameOk && surnameOk ? "" :
            $"A fixed name or surname must be {NameGenerator.MinLength} to {NameGenerator.MaxLength} letters A-Z and nothing else. What is typed now is not saved; the last valid value stays in use.";
        SaveSetup();
        bool characters = typingBox.SelectedIndex == 1;
        if (characters != choice.TypeAsCharacters)
        {
            choice.TypeAsCharacters = characters;
            game.TypeAsCharacters(characters);
            SaveChoice();
        }
    }

    // ---- choosing the game ---------------------------------------------------

    private void RefreshWindowList()
    {
        windowList.BeginUpdate();
        windowList.Items.Clear();
        foreach (OpenWindow w in WindowList.All().OrderBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase)) windowList.Items.Add(w);
        windowList.EndUpdate();
    }

    private void ChooseGame()
    {
        if (mode != Mode.Idle) return;
        if (windowList.SelectedItem is not OpenWindow picked)
        {
            Tell("Select the game's line in the list first. If the game is not in the list, start it and press Refresh.");
            return;
        }
        choice.ProcessName = picked.ProcessName;
        choice.WindowTitle = picked.Title;
        SaveChoice();
        game.Choose(picked.ProcessName, picked.Title, picked.Handle);
        game.Attach();
        AddActivity($"The game is now \"{picked.ProcessName}\".");
        UpdateGameLabel();
    }

    /// <summary>Makes sure there is a game window to work with; says why not otherwise.</summary>
    private bool HaveGame()
    {
        if (game.ProcessName.Length == 0)
        {
            Tell("Choose the game first (step 1).");
            return false;
        }
        bool found = game.Attach();
        UpdateGameLabel();
        if (!found) Tell(game.Problem);
        return found;
    }

    // ---- the timer: keeps the bar on the game, looks for the game ------------

    private void Tick()
    {
        if (mode == Mode.Idle)
        {
            long now = clock.NowMs;
            if (game.ProcessName.Length > 0 && now - lastLookForGame >= LookForGameEveryMs)
            {
                lastLookForGame = now;
                game.Attach();
                UpdateGameLabel();
            }
            return;
        }
        if (mode == Mode.Running) UpdateGameLabel();
        IntPtr window = game.Handle;
        if (window != lastGameWindow)
        {
            // the game's window has just appeared (or been replaced): do not lie on top of it
            lastGameWindow = window;
            if (window != IntPtr.Zero && mode != Mode.Setup) GetOutOfTheWay(always: false);
        }
        FollowGame();
    }

    private static bool IsOwnWindow(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(window, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>Puts the floating bar where it belongs over the game, or hides it while the game cannot be seen.</summary>
    private void FollowGame()
    {
        if (bar == null) return;
        IntPtr window = game.Handle;
        Rectangle client = game.Client();
        IntPtr front = Native.GetForegroundWindow();
        bool show = window != IntPtr.Zero && client.Width >= 200 && client.Height >= 150 && !game.Minimised && (front == window || IsOwnWindow(front));
        if (!show)
        {
            bar.ShowBar(false);
            return;
        }
        float scale = Native.ScaleOfMonitor(window);
        if (client != barSpotFor || Math.Abs(scale - barScale) > 0.001f)
        {
            barSpot = mode == Mode.Setup ? SetupSpot(client, scale) : ReadingSpot(client, scale, window);
            barSpotFor = client;
            barScale = scale;
            game.SetBar(barSpot);
            teaching?.BarMovedTo(barSpot);
        }
        bar.Place(barSpot, scale); // every time: also puts it back above a game that is itself "always on top"
        bar.ShowBar(true);
    }

    private static Size Scaled(Size size, float scale) => new((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));

    /// <summary>Setup: along the top or the bottom edge of the game's picture, whichever the person chose.</summary>
    private Rectangle SetupSpot(Rectangle client, float scale)
    {
        Size size = Scaled(SetupBarSize, scale);
        if (size.Width > client.Width) size = Scaled(SetupBarNarrowSize, scale); // narrower means more lines of text
        size = new Size(Math.Min(size.Width, client.Width), Math.Min(size.Height, client.Height));
        int x = client.Left + (client.Width - size.Width) / 2;
        return new Rectangle(x, setupBarAtBottom ? client.Bottom - size.Height : client.Top, size.Width, size.Height);
    }

    /// <summary>Check view and running: somewhere that touches nothing the tool reads.</summary>
    private Rectangle ReadingSpot(Rectangle client, float scale, IntPtr window)
    {
        Size size = Scaled(mode == Mode.Check ? CheckBarSize : RunBarSize, scale);
        List<Rectangle> avoid = setup.IsComplete ? Eyes.ReadAreas(setup, client).Select(a => a.Rect).ToList() : new List<Rectangle>();
        Rectangle spot = Placement.PlaceBar(client, size, avoid, Screen.FromHandle(window).Bounds, out bool clear);
        if (!clear && !barWarned)
        {
            barWarned = true;
            string warning = "Warning: there is no place for the floating bar that is off everything Latchkey reads. It now covers part of it, and some screens may not be recognised. A larger game window gives more room.";
            AddActivity(warning);
            log.Line(warning);
        }
        return spot;
    }

    private void OpenBar(bool buttonsBeside)
    {
        CloseBar();
        bar = new FloatBar(buttonsBeside);
        bar.Pressed += id => Post(() => BarPressed(id)); // later: the handler may close the very bar that called it
        barSpotFor = Rectangle.Empty;
        barWarned = false;
    }

    private void CloseBar()
    {
        if (bar == null) return;
        bar.Hide();
        bar.Dispose();
        bar = null;
        game.SetBar(Rectangle.Empty);
    }

    private void BarPressed(string id)
    {
        switch (id)
        {
            case "stop":
            case "close":
            case "abandon":
                StopEverything();
                break;
            case "move":
                setupBarAtBottom = !setupBarAtBottom;
                barSpotFor = Rectangle.Empty;
                FollowGame();
                break;
            default:
                teaching?.Command(id);
                break;
        }
    }

    // ---- stopping ------------------------------------------------------------

    /// <summary>The one stop for everything: running, setup, check view and alarm.</summary>
    private void StopEverything()
    {
        if (alarm.IsOn)
        {
            alarm.Stop();
            AddActivity("Alarm silenced.");
        }
        switch (mode)
        {
            case Mode.Running:
                game.Halt();          // stops a mouse movement or typing in progress
                runStop?.Cancel();    // the runner ends itself; RunEnded follows
                statusHead.Text = "Stopping...";
                break;
            case Mode.Setup:
                EndSetup();
                AddActivity("Setup abandoned. Nothing was saved.");
                break;
            case Mode.Check:
                EndCheck();
                break;
        }
        UpdateControls();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        closing = true;
        StopEverything();
        if (mode == Mode.Running)
        {
            // let the runner finish its current step first; RunEnded closes the window
            e.Cancel = true;
            return;
        }
        follow.Stop();
        alarm.Dispose();
        base.OnFormClosing(e);
    }

    // ---- setup ---------------------------------------------------------------

    private void StartSetup()
    {
        if (mode != Mode.Idle || !HaveGame()) return;
        if (setup.IsComplete && MessageBox.Show(this, "A setup is already saved. Record a new one? The old one is only replaced when the new one is finished.",
                "Latchkey", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        alarm.Stop();
        GetOutOfTheWay(always: true); // this window must not cover the game during setup
        if (!game.Ready(out string why))
        {
            BringForward();
            Tell("Setup cannot start: " + why);
            return;
        }
        mode = Mode.Setup;
        setupBarAtBottom = false;
        OpenBar(buttonsBeside: false);
        teaching = new SetupController(game, clock, this, setup.Settings, OwnWindows);
        teaching.Changed += ShowSetupBar;
        teaching.Finished += result => Post(() => SetupFinished(result));
        AddActivity("Setup started. Follow the instructions on the bar over the game.");
        ShowSetupBar();
        FollowGame();
        UpdateControls();
    }

    /// <summary>The tool's own windows that may lie over the game right now.</summary>
    private IReadOnlyList<Rectangle> OwnWindows()
    {
        var own = new List<Rectangle>();
        if (bar != null) own.Add(barSpot); // counted even while hidden: better to refuse a click than to record the bar
        if (Visible && WindowState != FormWindowState.Minimized) own.Add(Bounds);
        return own;
    }

    private void ShowSetupBar()
    {
        if (bar == null || teaching == null) return;
        SetupSession session = teaching.Session;
        var buttons = session.Commands.Select(c => new BarButton(c.Id, c.Label, c.Enabled)).ToList();
        buttons.Add(new BarButton("move", "Move this bar to the other edge", true));
        buttons.Add(new BarButton("abandon", "Abandon setup", true));
        string notice = teaching.Notice;
        if (!teaching.Listening) notice = "Windows did not let Latchkey listen for your clicks, so setup cannot work. Abandon setup and start Latchkey again.";
        bar.SetContent($"Latchkey setup - step {session.StepNumber} of {session.StepCount}     (abandon: {StopShortcut})", session.Instruction, notice, buttons);
    }

    private void SetupFinished(SavedSetup result)
    {
        if (mode != Mode.Setup) return;
        result.Settings = setup.Settings; // the settings as they are now in this window
        setup = result;
        SaveSetup();
        game.SetLayout(setup);
        EndSetup();
        UpdateControls();
        BringForward();
        AddActivity("Setup finished and saved.");
        Tell("Setup is finished and saved.\n\nBefore the first run, open the check view: it clicks nothing and shows what Latchkey believes it is looking at. " +
             "Walk through the game's screens by hand (character list, each creation page, the \"unavailable\" message) and confirm that each one is recognised.");
    }

    private void EndSetup()
    {
        teaching?.Dispose();
        teaching = null;
        CloseBar();
        mode = Mode.Idle;
    }

    // ---- check view ----------------------------------------------------------

    private void StartCheck()
    {
        if (mode != Mode.Idle || !setup.IsComplete || !HaveGame()) return;
        alarm.Stop();
        mode = Mode.Check;
        game.SetLayout(setup);
        OpenBar(buttonsBeside: true);
        ShowSight(null);
        lastGameWindow = game.Handle;
        GetOutOfTheWay(always: false);
        checkStop = new CancellationTokenSource();
        CancellationToken token = checkStop.Token;
        SavedSetup looking = setup;
        new Thread(() =>
        {
            // looks and reports; clicks nothing, presses nothing, moves no window
            int unseen = 0;
            while (!token.IsCancellationRequested)
            {
                Frame? picture = game.Capture();
                Sight? sight = picture == null ? null : Eyes.Look(looking, picture);
                if (picture == null && ++unseen % 5 == 0) game.Attach(); // the game may have been closed and opened again
                Post(() => { if (!token.IsCancellationRequested) ShowSight(sight); });
                token.WaitHandle.WaitOne(CheckEveryMs);
            }
        }) { IsBackground = true, Name = "Latchkey check view" }.Start();
        FollowGame();
        UpdateControls();
    }

    private void ShowSight(Sight? sight)
    {
        if (bar == null || mode != Mode.Check) return;
        var close = new[] { new BarButton("close", $"Close ({StopShortcut})", true) };
        const string hint = "";
        if (sight == null)
        {
            bar.SetContent("Check view: the game is not in front", "Click on the game window. Latchkey only looks while the game is in front and not minimised. Nothing is clicked in this view.", hint, close);
            return;
        }
        string title = sight.Screen switch
        {
            ScreenKind.Black => "Black picture - the game cannot be seen in this display mode",
            ScreenKind.CharacterList => "Character list",
            ScreenKind.Creation => $"Creation page {sight.Page}",
            ScreenKind.MessageUnavailable => "Message box: the \"unavailable\" message",
            ScreenKind.MessageOther => "Message box: a different message",
            _ => "Unknown screen - nothing recorded is showing",
        };
        var facts = new List<string>();
        if (sight.Screen == ScreenKind.Black) facts.Add("Switch the game to windowed or borderless mode.");
        if (sight.ChoiceVisible)
            facts.Add(string.Create(CultureInfo.InvariantCulture, $"Your option: {(sight.ChoiceSelected ? "SELECTED" : "not selected")} (ratio {sight.ChoiceRatio:F2})"));
        if (sight.Screen is ScreenKind.MessageUnavailable or ScreenKind.MessageOther)
            facts.Add(string.Create(CultureInfo.InvariantCulture, $"message text likeness {sight.MessageLikeness:F2}"));
        string scores = string.Join("   ", sight.Scores.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Label} {s.Score:F2}{(s.Visible ? " (seen)" : "")}")));
        string body = facts.Count > 0 ? string.Join(".  ", facts) + "\n" + scores : scores;
        bar.SetContent("Check view: " + title, body, hint, close);
    }

    private void EndCheck()
    {
        checkStop?.Cancel();
        checkStop = null;
        CloseBar();
        mode = Mode.Idle;
    }

    // ---- running -------------------------------------------------------------

    private void StartRun()
    {
        if (mode != Mode.Idle) return;
        string? problem = setup.Problem();
        if (problem != null)
        {
            Tell("Latchkey cannot run yet: " + problem + "\n\nDo the setup first (step 2).");
            return;
        }
        if (game.ProcessName.Length == 0)
        {
            Tell("Choose the game first (step 1).");
            return;
        }
        alarm.Stop();
        mode = Mode.Running;
        SavedSetup running = setup;
        game.ClearHalt();
        game.SetLayout(running);
        game.Attach();
        UpdateGameLabel();
        log.Roll();
        log.Line($"==== run started; game \"{game.ProcessName}\"; typing {(choice.TypeAsCharacters ? "as characters" : "with key presses")} ====");
        AddActivity("Run started.");
        OpenBar(buttonsBeside: true);
        SetStatus("Starting", "");
        lastGameWindow = game.Handle;
        GetOutOfTheWay(always: false);

        runStop = new CancellationTokenSource();
        CancellationToken token = runStop.Token;
        var runner = new Runner(game, running, clock, new Random());
        runner.Activity += line => Post(() => AddActivity(line));
        runner.Status += (headline, detail) => Post(() => { if (mode == Mode.Running) SetStatus(headline, detail); });
        runner.Detail += log.Line;
        runner.Picture += (picture, reason) =>
        {
            string? saved = pictures.Save(picture, reason);
            log.Line(saved != null ? $"picture kept ({reason}): {Path.GetFileName(saved)}" : $"a picture ({reason}) could not be saved");
        };
        new Thread(() =>
        {
            RunResult result;
            // ask Windows not to sleep or turn the display off; this belongs to the thread, so it is set and cleared here
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);
            try
            {
                result = runner.Run(token);
            }
            catch (Exception e)
            {
                log.Line("ERROR, the run ended unexpectedly: " + e);
                result = new RunResult { Outcome = RunOutcome.GaveUp, Reason = "Stopped because of an unexpected error inside Latchkey: " + e.Message };
            }
            finally
            {
                Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
            }
            Post(() => RunEnded(result, runner));
        }) { IsBackground = true, Name = "Latchkey runner" }.Start();
        FollowGame();
        UpdateControls();
    }

    private void ShowRunBar()
    {
        bar?.SetContent("Latchkey: " + statusHead.Text, statusDetail.Text, "", new[] { new BarButton("stop", $"Stop ({StopShortcut})", true) });
    }

    private void RunEnded(RunResult result, Runner runner)
    {
        if (mode != Mode.Running) return;
        mode = Mode.Idle;
        runStop?.Dispose();
        runStop = null;
        CloseBar();
        string counts = $"Attempts {runner.Attempts}, submitted {runner.Submits}, \"unavailable\" answers {runner.UnavailableMessages}, other messages {runner.OtherMessages}, " +
                        $"nothing new {runner.SilentFailures}, no reaction {runner.NoReactions}, abandoned {runner.Abandoned}, interruptions {runner.Interruptions}.";
        log.Line($"==== run ended: {result.Outcome}: {result.Reason} {counts} ====");
        AddActivity(counts);
        string reason = result.Reason;
        if (result.Outcome == RunOutcome.GaveUp && game.EverRefused)
            reason += " Note: at least once Windows did not accept Latchkey's input. If the game runs with administrator rights, Latchkey must be started with \"Run as administrator\" too.";
        statusHead.Text = result.Outcome switch
        {
            RunOutcome.Success => "A CHARACTER WAS CREATED",
            RunOutcome.ProbablyCreated => "PROBABLY CREATED - PLEASE CHECK THE GAME",
            RunOutcome.Cancelled => "Stopped.",
            _ => "Gave up.",
        };
        statusDetail.Text = reason;
        game.ClearHalt(); // so that setup and the check view can use the window again
        UpdateGameLabel();
        if (closing)
        {
            Close();
            return;
        }
        switch (result.Outcome)
        {
            case RunOutcome.Success:
            case RunOutcome.ProbablyCreated:
                alarm.Start();
                UpdateControls();
                BringForward();
                break;
            case RunOutcome.GaveUp:
                UpdateControls();
                BringForward();
                SystemSounds.Exclamation.Play();
                break;
            default:
                UpdateControls(); // stopped by the person: the window stays where it is
                break;
        }
    }
}
