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
/// Everything the program can do with the game: look at it and click on it
/// like a person at the mouse. It never presses a key. The real game window
/// implements this; a mock can stand in for it in tests.
/// </summary>
public interface IGameSurface
{
    /// <summary>Finds the game window. False if the game isn't running.</summary>
    bool Attach();

    /// <summary>Tries to make the game visible and clickable right now. If it can't, says why in plain words.</summary>
    bool Ready(out string why);

    /// <summary>True while the game is the window in front. Looking and clicking only work then.</summary>
    bool InFront { get; }

    /// <summary>A picture of the game's whole picture area, or null if it can't be seen right now.</summary>
    Frame? Capture();

    /// <summary>
    /// Left-clicks at a position given as fractions (0..1) of the picture
    /// area's width and height, then moves the mouse away to its resting
    /// place. True only if the click was really made at that position: false
    /// if the game is not in front, something else lies on top of that spot,
    /// or the mouse did not get there (the person moved it).
    ///
    /// 'stillRight', if given, is asked once the mouse is on the spot, at the
    /// last moment before the button goes down; if it says no, nothing is
    /// pressed and the answer is false. It lets the caller look at the game
    /// one more time after the mouse has travelled.
    /// </summary>
    bool Click(double fx, double fy, Func<bool>? stillRight = null);

    /// <summary>
    /// Moves the mouse to its resting place, off everything the tool looks at
    /// and clicks, so that no button shows its mouse-over look. Clicks nothing.
    /// </summary>
    void Park();
}
