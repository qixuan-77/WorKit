namespace WorKit;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var shell = new TrayApp();
        if (shell.IsPrimary) Application.Run(shell);
    }
}
