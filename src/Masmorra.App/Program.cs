namespace Masmorra.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Masmorra.Core.DotEnv.Load(Directory.GetCurrentDirectory(), AppContext.BaseDirectory);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(AppSettings.Load()));
    }
}
