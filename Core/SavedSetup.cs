using System.Text.Json;
using System.Text.Json.Serialization;

namespace Latchkey;

public enum Speed { Slow, Normal, Fast }

/// <summary>The person's own choices, stored with the setup.</summary>
public sealed class Settings
{
    public Speed Speed { get; set; } = Speed.Normal;
    /// <summary>Wait until mouse and keyboard have been left alone for a few seconds before each attempt.</summary>
    public bool WaitForIdle { get; set; }
}

/// <summary>What one recorded click was for.</summary>
public static class Role
{
    public const string Open = "open";       // on the character list: opens creation
    public const string Extra = "extra";     // any other click on the way
    public const string Choice = "choice";     // selects the race the person wants (the thing the game refuses)
    public const string Class = "class";       // selects the class the person wants
    public const string Customize = "customize"; // the Customize button that leads on to the page with the name
    public const string Randomize = "randomize"; // the game's button that fills in a random name
    public const string Submit = "submit";   // creates the character
    public const string Ok = "ok";           // closes the message box
    public const string Back = "back";       // leads back towards the character list
}

/// <summary>
/// One thing on screen the person clicked during setup: where it was and what
/// it looked like. Positions are in grid cells (the window is always
/// Tuning.Grid cells tall) measured from the left edge at setup time.
/// </summary>
public sealed class Mark
{
    private string patch = "", selected = "", mask = "";
    private byte[]? patchBytes, selectedBytes, maskBytes;

    public string Role { get; set; } = "";
    /// <summary>Name used in instructions and logs, e.g. "name box".</summary>
    public string Label { get; set; } = "";
    /// <summary>Creation page this was clicked on (1, 2, ...); 0 for things not on a creation page.</summary>
    public int Page { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public int PatchW { get; set; }
    public int PatchH { get; set; }
    /// <summary>The look around the click without mouse-over glow (for the race and the class: unselected), R,G,B, base64.</summary>
    public string Patch { get => patch; set { patch = value ?? ""; patchBytes = null; } }
    /// <summary>Race and class only: the same patch with it selected.</summary>
    public string Selected { get => selected; set { selected = value ?? ""; selectedBytes = null; } }
    /// <summary>Race and class only: one byte per patch pixel, non-zero where the two looks differ.</summary>
    public string Mask { get => mask; set { mask = value ?? ""; maskBytes = null; } }

    /// <summary>The race and the class are things that get selected: they have two looks, and the tool checks which one is showing.</summary>
    internal bool TwoLooks => Role is Latchkey.Role.Choice or Latchkey.Role.Class;
    /// <summary>What to call it in messages and logs.</summary>
    internal string Kind => Role == Latchkey.Role.Class ? "class" : "race";

    internal byte[] PatchBytes => patchBytes ??= Convert.FromBase64String(patch);
    internal byte[] SelectedBytes => selectedBytes ??= Convert.FromBase64String(selected);
    internal byte[] MaskBytes => maskBytes ??= Convert.FromBase64String(mask);

    internal bool Sound => PatchW > 0 && PatchH > 0 && SafeLength(() => PatchBytes) == PatchW * PatchH * 3;
    internal bool ChoiceSound => Sound && SafeLength(() => SelectedBytes) == PatchW * PatchH * 3 && SafeLength(() => MaskBytes) == PatchW * PatchH;

    private static int SafeLength(Func<byte[]> get)
    {
        try { return get().Length; } catch (FormatException) { return -1; }
    }
}

/// <summary>A remembered rectangle of the picture, in grid cells.</summary>
public sealed class Area
{
    private string pixels = "";
    private byte[]? bytes;

    /// <summary>Left and top. For the list area: from the window's left/top at setup. For the message area: relative to the centre of the OK button.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public string Pixels { get => pixels; set { pixels = value ?? ""; bytes = null; } }

    internal byte[] Bytes => bytes ??= Convert.FromBase64String(pixels);
    internal bool Sound
    {
        get
        {
            try { return W > 0 && H > 0 && Bytes.Length == W * H * 3; } catch (FormatException) { return false; }
        }
    }
}

/// <summary>
/// Everything learned in setup plus the person's settings. Nothing in here
/// depends on the window size of any later run; the runner never changes it.
/// </summary>
public sealed class SavedSetup
{
    public int Version { get; set; } = 1;
    /// <summary>Width of the window at setup, in grid cells (its height is always Tuning.Grid).</summary>
    public double SetupWidth { get; set; }
    /// <summary>The clicks that make one attempt, in order: open, race (choice), class, customize, randomize, submit, with any extra clicks in between.</summary>
    public List<Mark> Steps { get; set; } = new();
    /// <summary>The OK button of the message box.</summary>
    public Mark? Ok { get; set; }
    /// <summary>What the "unavailable" message looked like.</summary>
    public Area? Message { get; set; }
    /// <summary>Buttons the person clicked to get back to the list. Empty = Escape is used.</summary>
    public List<Mark> Back { get; set; } = new();
    /// <summary>Where the characters are listed.</summary>
    public Area? List { get; set; }
    /// <summary>The race button was still on screen on the page with the submit button.</summary>
    public bool ChoiceOnSubmitPage { get; set; }
    /// <summary>The class button was still on screen on the page with the submit button.</summary>
    public bool ClassOnSubmitPage { get; set; }
    public Settings Settings { get; set; } = new();

    [JsonIgnore]
    public bool IsComplete => Problem() == null;

    /// <summary>Why this setup cannot be used, or null if it can.</summary>
    public string? Problem()
    {
        if (SetupWidth <= 0) return "The setup has no window size.";
        if (Steps.Count == 0 || Steps[0].Role != Role.Open) return "The button that opens character creation was not recorded.";
        int choice = Steps.FindIndex(m => m.Role == Role.Choice);
        int randomize = Steps.FindIndex(m => m.Role == Role.Randomize);
        int submit = Steps.FindIndex(m => m.Role == Role.Submit);
        if (choice < 0) return "The button for the race you want was not recorded.";
        // also what a setup from before names stopped being typed runs into: it has a name box instead
        if (randomize < 0) return "The game's Randomize button for the name was not recorded.";
        if (submit < 0) return "The button that creates the character was not recorded.";
        if (!(choice < randomize && randomize < submit && submit == Steps.Count - 1)) return "The recorded clicks are in an order that cannot be replayed.";
        if (Steps.Count(m => m.Role == Role.Choice) != 1 || Steps.Count(m => m.Role == Role.Randomize) != 1 || Steps.Count(m => m.Role == Role.Submit) != 1)
            return "The race, Randomize or submit button was recorded more than once.";
        // the class and the Customize button come between the race and Randomize (a setup made before they were steps of their own has neither)
        foreach (string between in new[] { Role.Class, Role.Customize })
        {
            if (Steps.Count(m => m.Role == between) > 1) return "The class or Customize button was recorded more than once.";
            int at = Steps.FindIndex(m => m.Role == between);
            if (at >= 0 && !(choice < at && at < randomize)) return "The recorded clicks are in an order that cannot be replayed.";
        }
        foreach (Mark m in Steps)
            if (m.TwoLooks ? !m.ChoiceSound : !m.Sound) return $"The picture of the {m.Label} is missing or damaged.";
        if (Ok == null || !Ok.Sound) return "The OK button of the message box was not recorded.";
        if (Message == null || !Message.Sound) return "The \"unavailable\" message was not recorded.";
        if (List == null || !List.Sound) return "The character list area was not recorded.";
        foreach (Mark m in Back)
            if (!m.Sound) return $"The picture of the {m.Label} is missing or damaged.";
        if (Settings == null) return "The settings are missing.";
        return null;
    }

    internal Mark Open => Steps[0];
    internal Mark ChoiceMark => Steps.First(m => m.Role == Role.Choice);
    internal Mark? ClassMark => Steps.FirstOrDefault(m => m.Role == Role.Class);
    /// <summary>Whether setup saw this race or class button on the page with the submit button.</summary>
    internal bool OnSubmitPage(Mark pick) => pick.Role == Role.Class ? ClassOnSubmitPage : ChoiceOnSubmitPage;

    /// <summary>Every recorded element: the attempt's steps, then OK, then the back buttons.</summary>
    internal IEnumerable<Mark> AllMarks()
    {
        foreach (Mark m in Steps) yield return m;
        if (Ok != null) yield return Ok;
        foreach (Mark m in Back) yield return m;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SavedSetup FromJson(string json) =>
        JsonSerializer.Deserialize<SavedSetup>(json, Json) ?? throw new InvalidDataException("The setup file is empty.");

    /// <summary>Writes the setup to a file (replacing it).</summary>
    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, true);
    }

    /// <summary>Reads a setup from a file. Throws if the file is missing or not a setup; check IsComplete afterwards.</summary>
    public static SavedSetup Load(string path)
    {
        try
        {
            return FromJson(File.ReadAllText(path));
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The setup file cannot be read: " + e.Message, e);
        }
    }
}
