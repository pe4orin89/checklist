namespace Checklist;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var startInTray = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        using var activation = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Checklist.Desktop.Activate");
        using var instance = new Mutex(true, @"Local\Checklist.Desktop.Instance", out var firstInstance);
        if (!firstInstance)
        {
            if (!startInTray) activation.Set();
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var window = new ChecklistWindow();
        using var context = new ApplicationContext(window);
        window.Start(startInTray);
        var signal = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
        {
            try
            {
                if (!window.IsDisposed) window.BeginInvoke(window.OpenFromTray);
            }
            catch (InvalidOperationException)
            {
                // The primary window is closing.
            }
        }, null, Timeout.Infinite, false);
        try
        {
            Application.Run(context);
        }
        finally
        {
            signal.Unregister(null);
        }
    }
}
