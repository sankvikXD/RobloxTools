using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace RobloxTools;

internal sealed class SavedInputs(MainWindow window, string folder)
{
    readonly DispatcherTimer delay = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly string file = Path.Combine(folder,"inputs.dpapi");

    public void Connect()
    {
        try
        {
            if (File.Exists(file))
            {
                var data = ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
                try
                {
                    var fields = Encoding.UTF8.GetString(data).Split('\n');
                    if (fields.Length is not (2 or 3)) throw new FormatException();
                    window.Overlay.UseDiscord.IsChecked=fields.Length==2 || fields[2]!="local";
                    window.Place.Text = PlaceId(fields[0]);
                    if (Discord.Parse(fields[1]) != null) window.Overlay.Hook.Password = fields[1];
                }
                finally { CryptographicOperations.ZeroMemory(data); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or FormatException)
        {
            window.StateLabel.Text = "Could not restore saved inputs";
        }
        window.Place.TextChanged += Changed;
        window.Overlay.Hook.PasswordChanged += Changed;
        window.Overlay.UseDiscord.Checked += Changed;
        window.Overlay.UseDiscord.Unchecked += Changed;
        delay.Tick += Flush;
        window.Closing += Flush;
    }

    static string PlaceId(string input)
    {
        try
        {
            if (InviteLink.LooksPrivate(input)) return "";
            var id = PlayerLauncher.ParsePlace(input);
            return id == 0 ? "" : id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException) { return ""; }
    }

    void Changed(object sender,RoutedEventArgs args)
    {
        delay.Stop();
        delay.Start();
    }

    internal void Flush(object? sender,EventArgs args)
    {
        if (!delay.IsEnabled) return;
        delay.Stop();
        try
        {
            var place = PlaceId(window.Place.Text);
            var hook = window.Overlay.Hook.Password.Trim();
            if (Discord.Parse(hook) == null) hook = "";
            if (place.Length == 0 && hook.Length == 0)
            {
                if (File.Exists(file)) File.Delete(file);
                return;
            }
            var data = Encoding.UTF8.GetBytes(place + "\n" + hook +
                (window.Overlay.UseDiscord.IsChecked==true ? "" : "\nlocal"));
            try
            {
                var encrypted = ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(file+".new",encrypted);
                File.Move(file+".new",file,true);
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            window.StateLabel.Text = "Could not save inputs";
        }
    }
}
