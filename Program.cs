namespace Blinder;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Una sola instancia por sesión de usuario.
        using var mutex = new Mutex(true, @"Local\Blinder.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
            return;

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.ThreadException += (_, e) => AppPaths.Log("ThreadException: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppPaths.Log("UnhandledException: " + e.ExceptionObject);

        Application.Run(new TrayApp());
    }
}
