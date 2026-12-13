namespace Latchkey;

/// <summary>Time source. Kept behind an interface so tests can supply a clock that only moves when something sleeps.</summary>
public interface IClock
{
    long NowMs { get; }
    void Sleep(int ms);
}

public sealed class RealClock : IClock
{
    public long NowMs => Environment.TickCount64;
    public void Sleep(int ms) => Thread.Sleep(ms);
}

/// <summary>
/// Everything the program can do with the game: look at it and act like a
/// person at the keyboard and mouse. The real game window implements this;
/// a mock can stand in for it in tests.
/// </summary>
public interface IGameSurface
{
    /// <summary>Finds the game window. False if the game isn't running.</summary>
    bool Attach();

    /// <summary>Tries to make the game visible and clickable right now. If it can't, says why in plain words.</summary>
    bool Ready(out string why);

    /// <summary>True while the game is the window in front. Looking and acting only work then.</summary>
    bool InFront { get; }

    /// <summary>A picture of the game's whole picture area, or null if it can't be seen right now.</summary>
    Frame? Capture();

    /// <summary>Left-clicks at a position given as fractions (0..1) of the picture area's width and height.</summary>
    void Click(double fx, double fy);

    /// <summary>Presses and releases one key, given as a Windows virtual-key code.</summary>
    void Key(int virtualKey);

    /// <summary>Types text into whatever has keyboard focus in the game.</summary>
    void Text(string text);

    /// <summary>Milliseconds since the person last touched the mouse or keyboard.</summary>
    int IdleMs { get; }
}
