using System.Globalization;
using System.IO;
using System.Windows;

namespace RobloxTools;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        using var mutex = new Mutex(true, @"Local\RobloxTools.Main", out bool first);
        if (!first && args.Length == 0)
        {
            MessageBox.Show("RobloxTools is already open.", "RobloxTools");
            return;
        }
        var app = new Application();
#if DEBUG
        if (args is ["--verify" or "--benchmark", var dir])
        {
            Directory.CreateDirectory(dir);
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Startup += async (_, _) => {
                try
                {
                    if (args[0] == "--benchmark") await OverlayVerification.Benchmark(dir);
                    else await Verification.Run(dir);
                    app.Shutdown();
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(dir,"error.log"), ex.ToString()); app.Shutdown(1); }
            };
            app.Run();
            return;
        }
#endif
        if (!first) return;
        try { app.Run(new MainWindow()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show("Could not read profiles in " + ProfileStore.Root + ". Check profiles.json.", "RobloxTools");
        }
    }
}
