namespace LstMail.Config;

internal static class Program
{
    /// <summary>
    /// LstMail Konfiguration. Aufruf mit "--setup" am Ende der Installation (Erstkonfiguration).
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                ShowError(ex);
        };

        var setupMode = args.Any(a => a.Equals("--setup", StringComparison.OrdinalIgnoreCase) ||
                                      a.Equals("/setup", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(setupMode));
    }

    private static void ShowError(Exception ex) =>
        MessageBox.Show($"Unerwarteter Fehler:\n\n{ex.Message}\n\n{ex.GetType().FullName}",
            "LstMail Konfiguration", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
