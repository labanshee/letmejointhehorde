using System.Media;

namespace Latchkey.App;

/// <summary>
/// The alarm: a generated sound played over and over until stopped. If the
/// sound cannot be played, a Windows system sound is repeated instead.
/// How loud it is depends on the PC's volume; a muted PC stays silent.
/// </summary>
internal sealed class Alarm : IDisposable
{
    /// <summary>How often the stand-in system sound is repeated.</summary>
    private const int FallbackEveryMs = 1200;

    private SoundPlayer? player;
    private MemoryStream? sound;
    private readonly System.Windows.Forms.Timer fallback = new() { Interval = FallbackEveryMs };

    public bool IsOn { get; private set; }

    public Alarm() => fallback.Tick += (_, _) => SystemSounds.Hand.Play();

    public void Start()
    {
        if (IsOn) return;
        IsOn = true;
        try
        {
            sound = new MemoryStream(AlarmSound.BuildWav());
            player = new SoundPlayer(sound);
            player.PlayLooping();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException)
        {
            SystemSounds.Hand.Play();
            fallback.Start();
        }
    }

    public void Stop()
    {
        if (!IsOn) return;
        IsOn = false;
        fallback.Stop();
        try { player?.Stop(); } catch (InvalidOperationException) { }
        player?.Dispose();
        player = null;
        sound?.Dispose();
        sound = null;
    }

    public void Dispose()
    {
        Stop();
        fallback.Dispose();
    }
}
