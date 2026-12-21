using System.Globalization;
using System.IO;
using System.Windows;

namespace RobloxTools;

public static class Program
{
    static int ConfirmRemoval(bool first)
    {
        if (!first)
        {
            MessageBox.Show("Exit RobloxTools, including the tray icon, and retry removal.","RobloxTools");
            return 1;
        }
        try
        {
            var root=ProfileStore.Root;
            if (!Path.IsPathFullyQualified(root) || !InstallerAsset.InstalledByMsi) return 1;
            if (!Directory.Exists(root)) return 0;
            if (MessageBox.Show("Permanently erase RobloxTools profiles, sign-ins, webhook, settings, presets and cached updates? This affects portable copies too. Data cannot be restored if uninstall fails.\n\n"+root,
                "RobloxTools · Delete local data",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
                return 1;
            ClearData(root);
            return 0;
        }
        catch (Exception)
        {
            MessageBox.Show("Some files could not be removed. Close RobloxTools and retry. Local data may have been partially removed.","RobloxTools");
            return 1;
        }
    }

    internal static void ClearData(string root)
    {
        // Only the app's own data is eligible. Never delete an installation tree or follow links.
        if ((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0) throw new IOException();
        foreach (var name in new[]{"WebView2","Presets","Updates"})
        {
            var dir=Path.Combine(root,name);
            if (!Directory.Exists(dir)) continue;
            if ((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0 ||
                AppContext.BaseDirectory.StartsWith(dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            if (name=="WebView2") Directory.Delete(dir,true);
            else
            {
                var pattern=name=="Presets" ? @"^\d+\.dpapi(\.new)?$" :
                    @"^RobloxTools-\d+\.\d+\.\d+-win-x64\.msi(\.[a-f0-9]{32}\.part)?$";
                foreach (var file in Directory.GetFiles(dir))
                    if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),pattern)) File.Delete(file);
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }
        foreach (var name in new[]{"profiles.json","inputs.dpapi","library.dpapi","appearance.txt","favorites.txt",
            "resources.txt","shortcuts.txt","window-size.txt","auto-install","check-updates","quiet-disabled"})
        {
            File.Delete(Path.Combine(root,name));
            File.Delete(Path.Combine(root,name+".new"));
        }
        foreach (var file in Directory.GetFiles(root,"news-*"))
            if (Version.TryParse(Path.GetFileName(file)[5..],out _)) File.Delete(file);
        if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
    }

    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        using var mutex = new Mutex(true, @"Local\RobloxTools.Main", out bool first);
        if (args is ["--confirm-remove-data"])
        {
            Environment.ExitCode=ConfirmRemoval(first);
            return;
        }
        var app = new Application();
        Appearance.Default.Apply();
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
        bool news=args is ["--whats-new"];
        if (news) args=[];
        bool shortcut = DesktopShortcuts.Parse(args, out var initial);
        if (args.Length != 0 && !shortcut)
        {
            MessageBox.Show("Invalid shortcut. Create it again from Accounts → Quick Launch.", "RobloxTools");
            return;
        }
        if (!first)
        {
            if (!DesktopShortcuts.Send(DesktopShortcuts.PipeName, initial).GetAwaiter().GetResult())
                MessageBox.Show("RobloxTools is busy or unavailable. Check the open window and try again.", "RobloxTools");
            return;
        }
        try
        {
            Appearance.Load(ProfileStore.Root).Apply();
            var window = new MainWindow();
            window.EnableShortcuts(initial);
            if (news) window.Loaded+=(_,_)=>window.ShowNews(false);
            bool ending=false;
            app.SessionEnding+=(_,_)=>ending=true;
            app.Run(window);
            if (!ending) window.Session.InstallOnExit();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show("Could not read profiles in " + ProfileStore.Root + ". Check profiles.json.", "RobloxTools");
        }
    }
}
