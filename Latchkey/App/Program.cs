namespace Latchkey.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ApplicationConfiguration.Initialize(); // per-monitor DPI awareness, visual styles (set in the project file)

        // only one copy at a time: two would fight over the same mouse
        using var one = new Mutex(true, @"Local\Latchkey.OneCopy", out bool first);
        if (!first)
        {
            MessageBox.Show("Latchkey is already running.", "Latchkey", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var log = new TextLog(AppFiles.LogFile, AppFiles.OldLogFile);
        Application.ThreadException += (_, e) =>
        {
            log.Line("ERROR in the user interface: " + e.Exception);
            MessageBox.Show("Something went wrong inside Latchkey:\n\n" + e.Exception.Message + "\n\nThe details are in the log file.",
                "Latchkey", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Application.Run(new MainForm(log));
        GC.KeepAlive(one);
    }
}
