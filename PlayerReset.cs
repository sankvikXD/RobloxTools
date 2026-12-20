using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace RobloxTools;

internal static class PlayerReset
{
    internal record Target(int Id, DateTime Started, string Name);
    internal record Snapshot(Target[] Targets, int Inaccessible);

    // Roblox Studio ships a separate copy of the crash handler. Never match
    // helpers by name alone, or close all descendants of a launcher.
    internal static bool IsPlayer(string name, string? path)
    {
        if (name.Equals("RobloxPlayerBeta", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("RobloxPlayer", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(path)) return false;
        if (name.Equals("Windows10Universal", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileName(Path.GetDirectoryName(path))?.StartsWith("ROBLOXCORPORATION.ROBLOX_", StringComparison.OrdinalIgnoreCase) == true;
        if (!name.Equals("RobloxCrashHandler", StringComparison.OrdinalIgnoreCase)) return false;
        string? dir = Path.GetDirectoryName(path);
        return dir != null && File.Exists(Path.Combine(dir,"RobloxPlayerBeta.exe")) &&
            !File.Exists(Path.Combine(dir,"RobloxStudioBeta.exe"));
    }

    internal static Snapshot Find()
    {
        using var current = Process.GetCurrentProcess();
        int session = current.SessionId;
        var found = new List<Target>();
        int inaccessible = 0;
        foreach (var name in new[] { "RobloxPlayerBeta", "RobloxPlayer", "Windows10Universal", "RobloxCrashHandler" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (process.SessionId != session) continue;
                        if (!IsPlayer(name, null) && !IsPlayer(name, process.MainModule?.FileName)) continue;
                        found.Add(new Target(process.Id, process.StartTime, name));
                    }
                    catch (InvalidOperationException) { /* Already exited. */ }
                    catch (Win32Exception) { if (IsPlayer(name, null)) inaccessible++; }
                }
            }
        }
        return new(found.ToArray(), inaccessible);
    }

    internal static async Task<int> CloseAsync(Target[] confirmed)
    {
        var results = await Task.WhenAll(confirmed.Select(target => Task.Run(() => Close(target))));
        return results.Count(success => !success);
    }

    static bool Close(Target target)
    {
        try
        {
            using var process = Process.GetProcessById(target.Id);
            // The PID may have been reused while the confirmation was open.
            if (process.StartTime != target.Started ||
                !process.ProcessName.Equals(target.Name, StringComparison.OrdinalIgnoreCase)) return true;
            if (process.HasExited) return true;
            if (process.CloseMainWindow() && process.WaitForExit(3000)) return true;
            if (!process.HasExited) process.Kill(entireProcessTree: false);
            return process.WaitForExit(2500);
        }
        catch (ArgumentException) { return true; } // The original process has exited.
        catch (InvalidOperationException) { return true; }
        catch (Win32Exception) { return false; }
    }
}
