using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace RobloxTools;

internal sealed class ClientStats(string name)
{
    internal string Name { get; } = name;
    internal readonly Stopwatch Clock = new();
    internal readonly Stopwatch Open = Stopwatch.StartNew();
    internal long PeakBytes;
    internal long Scans, Skips, Alerts;
    internal void Reset()
    {
        if (Clock.IsRunning) Clock.Restart();
        else Clock.Reset();
        Open.Restart();
        PeakBytes = 0;
        Scans = Skips = Alerts = 0;
    }
}

internal static class Releases
{
    internal const string Page = "https://github.com/sankvikXD/RobloxTools/releases/latest";
    internal static readonly Version Installed = Version.Parse(typeof(Releases).Assembly.GetName().Version!.ToString(3));
    internal static Version Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            !Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v','V'), out var version) ||
            version.Build < 0 || version.Revision >= 0) throw new FormatException();
        return version;
    }

    internal static async Task<ReleaseInfo> Latest(CancellationToken token)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies=false })
            { Timeout=TimeSpan.FromSeconds(10), MaxResponseContentBufferSize=1024*1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RobloxTools/"+Installed);
        return ReleaseInfo.Read(await http.GetStringAsync("https://api.github.com/repos/sankvikXD/RobloxTools/releases/latest",token));
    }
}

internal static partial class PlayerLayout
{
    [StructLayout(LayoutKind.Sequential)]
    internal record struct Box(int Left,int Top,int Right,int Bottom);
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Box Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd,int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);

    internal static Box[] Cells(Box area,int count,string mode)
    {
        if (count < 1) return [];
        int width=area.Right-area.Left, height=area.Bottom-area.Top;
        int cols = mode switch {
            "Columns" => count, "Rows" => 1,
            _ => (int)Math.Ceiling(Math.Sqrt(count))
        };
        int rows=(count+cols-1)/cols;
        Box[] cells=new Box[count];
        for (int i=0;i<count;i++)
        {
            int row=i/cols, col=i%cols, n=Math.Min(cols,count-row*cols);
            cells[i] = new(area.Left+width*col/n,area.Top+height*row/rows,
                area.Left+width*(col+1)/n,area.Top+height*(row+1)/rows);
        }
        return cells;
    }

    internal static string Arrange(nint owner,GameWindow[] targets,string mode)
    {
        if (targets.Length==0) return "Open or restore a Player window first.";
        var info = new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(owner,2),ref info)) return "Could not read the monitor work area.";
        var boxes=Cells(info.Work,targets.Length,mode);
        if (boxes.Any(b => b.Right-b.Left<320 || b.Bottom-b.Top<240)) return "Too little space. Try Grid or use fewer windows.";
        int moved=0;
        for (int i=0;i<targets.Length;i++)
        {
            var window=targets[i];
            if (!window.Exists || window.Minimized) continue;
            if (IsZoomed(window.Handle)) ShowWindowAsync(window.Handle,9);
            var b=boxes[i];
            const uint noZOrder=4, noActivate=16, asyncPosition=0x4000;
            if (window.Exists && SetWindowPos(window.Handle,0,b.Left,b.Top,b.Right-b.Left,b.Bottom-b.Top,
                noZOrder|noActivate|asyncPosition)) moved++;
        }
        return $"{mode} requested for {moved} of {targets.Length} windows.";
    }
}
