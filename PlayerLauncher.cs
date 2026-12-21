using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RobloxTools;

internal static class PlayerLauncher
{
    const string Player = "RobloxPlayerBeta.exe";

    [DllImport("RobloxCore.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    internal static extern bool VerifyPlayer(string path);

    [DllImport("RobloxCore.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern uint LaunchPlayer(string path, ulong placeId);

    [DllImport("RobloxCore.dll")]
    internal static extern uint CountPlayerWindows();

    internal static bool HasPlayerProcess()
    {
        var players = Process.GetProcessesByName("RobloxPlayerBeta");
        foreach (var process in players) process.Dispose();
        return players.Length != 0;
    }

    internal static ulong ParsePlace(string input)
    {
        string value = input.Trim();
        if (value.Length == 0) return 0;
        var match = Regex.Match(value, @"\A(?:https://(?:www\.)?roblox\.com/(?:[a-z]{2}(?:-[a-z]{2})?/)?games/([1-9][0-9]{0,18})(?:[/?#].*)?|([1-9][0-9]{0,18}))\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) throw new FormatException();
        return ulong.Parse(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
    }

    internal static IEnumerable<string> Candidates(string local)
    {
        var roots = new[] {
            Path.Combine(local, "Bloxstrap"), Path.Combine(local, "Roblox"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox")
        };
        var paths = new List<string>();
        foreach (var root in roots)
        {
            paths.Add(Path.Combine(root,"Player", Player));
            paths.Add(Path.Combine(root, Player));
            var versions = Path.Combine(root,"Versions");
            try
            {
                if (Directory.Exists(versions))
                    paths.AddRange(Directory.GetDirectories(versions,"version-*").Select(d => Path.Combine(d,Player)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return paths.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc);
    }

    internal static uint Start(ulong placeId, CancellationToken token)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        uint error = 2;
        foreach (var file in Candidates(local))
        {
            token.ThrowIfCancellationRequested();
            error = LaunchPlayer(file, placeId);
            if (error != 191) return error; // ERROR_INVALID_EXE_SIGNATURE
        }
        return error;
    }

    // Keep the site-issued Play URI opaque. Do not log, persist, parse out
    // credentials, or send it to the shell or a user-specified launcher.
    internal static Task<uint> StartGame(string playUri, CancellationToken token)
    {
        if (!ProfilePlay.IsGameLaunch(playUri)) throw new ArgumentException("Expected a Roblox Play action.");
        return Task.Run(() =>
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            uint error = 2;
            foreach (var file in Candidates(local))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var locked = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (!VerifyPlayer(file)) { error = 191; continue; }
                    var start = new ProcessStartInfo(file) {
                        WorkingDirectory = Path.GetDirectoryName(file)!,
                        UseShellExecute = false
                    };
                    start.ArgumentList.Add(playUri);
                    token.ThrowIfCancellationRequested();
                    using var player = Process.Start(start);
                    return player == null ? 1u : 0u;
                }
                catch (FileNotFoundException) { continue; }
                catch (UnauthorizedAccessException) { return 5u; }
                catch (IOException ex) { return (uint)(ex.HResult & 0xffff); }
                catch (System.ComponentModel.Win32Exception ex) { return (uint)ex.NativeErrorCode; }
            }
            return error;
        }, token);
    }
}
