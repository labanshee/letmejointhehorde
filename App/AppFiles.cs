using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;

namespace Latchkey.App;

/// <summary>Where Latchkey keeps its own files: %APPDATA%\Latchkey. Nothing is written anywhere else.</summary>
public static class AppFiles
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Latchkey");
    /// <summary>The saved setup together with the person's settings (the core library's file).</summary>
    public static string SetupFile => Path.Combine(Folder, "setup.json");
    /// <summary>Which program is the game.</summary>
    public static string ChoiceFile => Path.Combine(Folder, "game.json");
    public static string LogFile => Path.Combine(Folder, "log.txt");
    public static string OldLogFile => Path.Combine(Folder, "log.previous.txt");
    public static string PictureFolder => Path.Combine(Folder, "pictures");
}

/// <summary>What the application itself remembers between runs.</summary>
public sealed class GameChoice
{
    /// <summary>Name of the game's program as Windows lists it, without ".exe". Empty = not chosen.</summary>
    public string ProcessName { get; set; } = "";
    /// <summary>Title of the window that was chosen; only used to tell several windows of the same program apart.</summary>
    public string WindowTitle { get; set; } = "";
    /// <summary>Type names as text characters instead of key presses.</summary>
    public bool TypeAsCharacters { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a choice; anything unreadable gives an empty one.</summary>
    public static GameChoice FromJson(string json)
    {
        try
        {
            GameChoice? read = JsonSerializer.Deserialize<GameChoice>(json, Json);
            if (read == null) return new GameChoice();
            read.ProcessName ??= "";
            read.WindowTitle ??= "";
            return read;
        }
        catch (JsonException)
        {
            return new GameChoice();
        }
    }

    public static GameChoice Load(string path)
    {
        try { return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new GameChoice(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new GameChoice(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ToJson());
    }
}

/// <summary>The text log on disk: one line per detailed line of the runner, with date and time.</summary>
public sealed class TextLog
{
    /// <summary>When the log is larger than this at the start of a run, it becomes the "previous" log and a new one starts.</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    private readonly object gate = new();
    private readonly string file, oldFile;

    public TextLog(string file, string oldFile)
    {
        this.file = file;
        this.oldFile = oldFile;
    }

    /// <summary>Moves a log that has grown too large out of the way. At most two files ever exist.</summary>
    public void Roll()
    {
        lock (gate)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxBytes) File.Move(file, oldFile, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Line(string text)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + text + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>The folder of pictures the runner asks to keep. Never holds more than Max files.</summary>
public sealed class PictureStore
{
    public const int Max = 200;

    private readonly object gate = new();
    private readonly string folder;
    private int counter;

    public PictureStore(string folder) => this.folder = folder;

    /// <summary>A file name for a picture kept for the given reason: time, a running number, and the reason reduced to plain letters.</summary>
    public static string FileName(DateTime when, int number, string reason)
    {
        var plain = new string(reason.Where(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-').Take(24).ToArray());
        if (plain.Length == 0) plain = "picture";
        return string.Create(CultureInfo.InvariantCulture, $"{when:yyyyMMdd-HHmmss}-{number % 10000:D4}-{plain}.png");
    }

    /// <summary>Deletes the oldest pictures until at most 'max' remain. Returns how many were deleted.</summary>
    public static int Prune(string folder, int max)
    {
        if (!Directory.Exists(folder)) return 0;
        // the names start with the time and a running number, so name order is age order
        List<string> files = Directory.GetFiles(folder, "*.png").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
        int deleted = 0;
        for (int i = 0; i < files.Count - max; i++)
        {
            try { File.Delete(files[i]); deleted++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return deleted;
    }

    /// <summary>Saves a picture as a PNG file and keeps the folder within its limit. Returns the file's path, or null if it could not be saved.</summary>
    public string? Save(Frame picture, string reason)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, FileName(DateTime.Now, counter++, reason));
                using (Bitmap bitmap = picture.ToBitmap()) bitmap.Save(path, ImageFormat.Png);
                Prune(folder, Max);
                return path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
            {
                return null;
            }
        }
    }
}
