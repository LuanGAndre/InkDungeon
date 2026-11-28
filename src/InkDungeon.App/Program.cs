namespace InkDungeon.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        InkDungeon.Core.DotEnv.Load(Directory.GetCurrentDirectory(), AppContext.BaseDirectory);
        ApplicationConfiguration.Initialize();
        AppSettings.BringOldFolder();
        Application.Run(new MainForm(AppSettings.Load()));
    }
}
