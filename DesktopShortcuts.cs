using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace RobloxTools;

internal static class DesktopShortcuts
{
    internal static string PipeName
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return $"RobloxTools.QuickLaunch.{process.SessionId}";
        }
    }

    internal static bool Parse(string[] args, out Guid id)
    {
        id = Guid.Empty;
        return args is ["--quick", var key] && Guid.TryParseExact(key, "N", out id) && id != Guid.Empty;
    }

    internal static string Create(string folder, string exe, SavedEntry entry)
    {
        if (entry.Quick == null || entry.Id == Guid.Empty || !File.Exists(exe) || !Directory.Exists(folder))
            throw new InvalidOperationException();
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(entry.Name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).TrimEnd(' ', '.');
        string name = "RobloxTools - " + safe;
        string temp = Path.Combine(folder, $".{Guid.NewGuid():N}.lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            dynamic link = shell.CreateShortcut(temp);
            try
            {
                link.TargetPath = exe;
                link.WorkingDirectory = Path.GetDirectoryName(exe);
                link.Arguments = $"--quick {entry.Id:N}";
                link.Description = "RobloxTools Quick Launch";
                link.Save();
            }
            finally { Marshal.FinalReleaseComObject(link); }

            for (int i = 1; ; i++)
            {
                string file = Path.Combine(folder, i == 1 ? name + ".lnk" : $"{name} ({i}).lnk");
                try { File.Move(temp, file); return file; }
                catch (IOException) when (File.Exists(file) && i < 999) { }
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
            File.Delete(temp);
        }
    }

    // Only the ID crosses processes. Resolve the saved action in the running user's library.
    internal static async Task<bool> Send(string pipeName, Guid id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(id.ToByteArray(), timeout.Token).ConfigureAwait(false);
            var result = new byte[1];
            await pipe.ReadExactlyAsync(result, timeout.Token).ConfigureAwait(false);
            return result[0] == 1;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static async Task Listen(string pipeName, Func<Guid, bool> receive, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token);
                using var client = CancellationTokenSource.CreateLinkedTokenSource(token);
                client.CancelAfter(TimeSpan.FromSeconds(2));
                var request = new byte[16];
                await server.ReadExactlyAsync(request, client.Token);
                client.Token.ThrowIfCancellationRequested();
                bool accepted = receive(new Guid(request));
                await server.WriteAsync(new byte[] { accepted ? (byte)1 : (byte)0 }, client.Token);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await Task.Delay(150); }
            catch (UnauthorizedAccessException) { return; }
        }
    }
}

public partial class MainWindow
{
    void CreateDesktopShortcut(object sender, RoutedEventArgs e)
    {
        var entry = (SavedEntry)((Button)sender).DataContext;
        try
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string exe = Path.Combine(AppContext.BaseDirectory, "RobloxTools.exe");
            string file = DesktopShortcuts.Create(folder, exe, entry);
            ToolNote.Text = $"Created on desktop · {Path.GetFileNameWithoutExtension(file)}";
        }
        catch (Exception)
        {
            ToolNote.Text = "Could not create the shortcut. Check desktop write access and Windows Script Host.";
        }
    }

    internal void EnableShortcuts(Guid initial)
    {
        Loaded += (_, _) => {
            _ = DesktopShortcuts.Listen(DesktopShortcuts.PipeName, ReceiveShortcut, lifetime.Token);
            if (initial != Guid.Empty) ReceiveShortcut(initial);
            else ShowNews(true);
        };
    }

    internal bool ReceiveShortcut(Guid id)
    {
        if (lifetime.IsCancellationRequested) return false;
        RestoreTray();
        if (id == Guid.Empty) return true;
        if (busy || launching || !IsEnabled || Modal.Visibility == Visibility.Visible) return false;
        var entry = entries.FirstOrDefault(x => x.Quick != null && x.Id == id);
        OpenTrayShortcut(entry);
        if (entry == null)
            ToolNote.Text = libraryError ? "Unable to read library.dpapi." :
                "Shortcut unavailable. Create a desktop shortcut from a saved Quick Launch entry.";
        return true;
    }
}
