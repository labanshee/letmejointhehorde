using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Latchkey;

public enum Speed { Slow, Normal, Fast }

/// <summary>The person's own choices, stored with the setup.</summary>
public sealed class Settings
{
    /// <summary>How long to wait between attempts.</summary>
    public Speed Speed { get; set; } = Speed.Normal;
}

/// <summary>A place the tool clicks, as fractions (0..1) of the width and height of the game's picture.</summary>
public sealed class Spot
{
    public double X { get; set; }
    public double Y { get; set; }

    public Spot() { }
    public Spot(double x, double y) { X = x; Y = y; }

    internal bool Sound => X is >= 0 and <= 1 && Y is >= 0 and <= 1;
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X:F3},{Y:F3}");
}

/// <summary>
/// What one small piece of the game's picture looked like. Position and size
/// are in grid cells (the picture is always Tuning.Grid cells tall); X and Y
/// are its centre.
/// </summary>
public sealed class Look
{
    private string pixels = "";
    private byte[]? bytes;

    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    /// <summary>R,G,B bytes, row by row, base64.</summary>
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

/// <summary>A rectangle of the game's picture, in grid cells: left, top, width, height.</summary>
public sealed class Area
{
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }

    internal bool Sound => X >= 0 && Y >= 0 && W > 0 && H > 0;
}

/// <summary>
/// Everything learned in setup plus the person's settings: where to click,
/// what the button that opens character creation looks like, and where the
/// characters are listed. The runner never changes it.
/// </summary>
public sealed class SavedSetup
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    /// <summary>Size of the game's picture during setup, in pixels. The clicks only fit a picture of this size.</summary>
    public int PictureWidth { get; set; }
    public int PictureHeight { get; set; }

    /// <summary>On the character list: the button that opens character creation.</summary>
    public Spot? Create { get; set; }
    public Spot? Race { get; set; }
    public Spot? Class { get; set; }
    /// <summary>The button that leads on to the page with the name.</summary>
    public Spot? Customize { get; set; }
    /// <summary>The game's own button that fills in a random name.</summary>
    public Spot? RandomName { get; set; }
    /// <summary>The button that creates the character.</summary>
    public Spot? Finish { get; set; }
    /// <summary>The button that closes the game's message.</summary>
    public Spot? Okay { get; set; }
    /// <summary>The clicks that lead back to the character list, in order (usually two).</summary>
    public List<Spot> Back { get; set; } = new();

    /// <summary>What the create-character button looks like on the character list while the mouse is somewhere else.</summary>
    public Look? CreateLook { get; set; }
    /// <summary>Where the characters are listed.</summary>
    public Area? List { get; set; }

    public Settings Settings { get; set; } = new();

    [JsonIgnore]
    public bool IsComplete => Problem() == null;

    /// <summary>True if this was saved by an earlier version of the program, whose setups cannot be used any more.</summary>
    [JsonIgnore]
    public bool FromOlderVersion => Version != CurrentVersion;

    /// <summary>Why this setup cannot be used, or null if it can.</summary>
    public string? Problem()
    {
        if (FromOlderVersion) return "The saved setup was made with an earlier version of Latchkey and cannot be used any more. Run setup again; it takes about a minute.";
        if (PictureWidth <= 0 || PictureHeight <= 0) return "The setup has no window size.";
        foreach ((string name, Spot? at) in Named())
        {
            if (at == null) return $"The click on {name} was not recorded.";
            if (!at.Sound) return $"The recorded click on {name} is damaged.";
        }
        if (Back == null || Back.Count == 0) return "The Back button was not recorded.";
        if (Back.Any(b => b == null || !b.Sound)) return "A recorded Back click is damaged.";
        if (CreateLook == null || !CreateLook.Sound) return "The picture of the button that opens character creation is missing or damaged.";
        if (List == null || !List.Sound) return "The character list area was not recorded.";
        if (Settings == null) return "The settings are missing.";
        return null;
    }

    /// <summary>
    /// Why a picture of the given size does not fit this setup, or null if it
    /// does. The recorded clicks are positions in a picture of one particular
    /// size; in a window of another size or shape the game lays its buttons
    /// out differently.
    /// </summary>
    public string? SizeProblem(int width, int height)
    {
        if (Math.Abs(width - PictureWidth) <= SizeSlack && Math.Abs(height - PictureHeight) <= SizeSlack) return null;
        return $"The game's picture is now {width} x {height} pixels, but setup was done at {PictureWidth} x {PictureHeight}. Put the game back to that size, or stop and run setup again.";
    }

    /// <summary>Pixels by which the picture may differ from its size at setup (window borders can differ by one or two).</summary>
    public const int SizeSlack = 2;

    private IEnumerable<(string Name, Spot? At)> Named()
    {
        yield return ("the button that opens character creation", Create);
        yield return ("your race", Race);
        yield return ("your class", Class);
        yield return ("the Customize button", Customize);
        yield return ("the random-name button", RandomName);
        yield return ("the Finish button", Finish);
        yield return ("the Okay button", Okay);
    }

    /// <summary>Every place the tool clicks. Only for a complete setup.</summary>
    internal IEnumerable<Spot> Clicks()
    {
        foreach ((_, Spot? at) in Named())
            if (at != null) yield return at;
        foreach (Spot b in Back) yield return b;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SavedSetup FromJson(string json)
    {
        SavedSetup read = JsonSerializer.Deserialize<SavedSetup>(json, Json) ?? throw new InvalidDataException("The setup file is empty.");
        read.Back ??= new List<Spot>();
        read.Settings ??= new Settings();
        return read;
    }

    /// <summary>Writes the setup to a file (replacing it).</summary>
    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, true);
    }

    /// <summary>
    /// Reads a setup from a file. A file written by an earlier version comes
    /// back as an unusable setup that keeps only the person's speed setting
    /// (see FromOlderVersion). Throws if the file is missing or not a setup.
    /// </summary>
    public static SavedSetup Load(string path)
    {
        string json = File.ReadAllText(path);
        try
        {
            // look at the version first: an earlier version's file has the same field names with other meanings
            int version = 0;
            Speed speed = Speed.Normal;
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("The setup file cannot be read: it is not a setup.");
                if (doc.RootElement.TryGetProperty(nameof(Version), out JsonElement v) && v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out version);
                if (doc.RootElement.TryGetProperty(nameof(Settings), out JsonElement s) && s.ValueKind == JsonValueKind.Object
                    && s.TryGetProperty(nameof(Latchkey.Settings.Speed), out JsonElement sp) && sp.ValueKind == JsonValueKind.String
                    && Enum.TryParse(sp.GetString(), out Speed parsed) && Enum.IsDefined(parsed)) speed = parsed;
            }
            if (version != CurrentVersion) return new SavedSetup { Version = version, Settings = new Settings { Speed = speed } };
            return FromJson(json);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The setup file cannot be read: " + e.Message, e);
        }
    }
}
