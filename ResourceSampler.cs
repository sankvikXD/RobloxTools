using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RobloxTools;

internal record ProcessReading(string Name, int Pid, string Activity, double? Cpu, long? Bytes, long Created = 0, long? Private = null, GpuUsage? Gpu = null, bool Foreground = false)
{
    internal (int Pid,long Created) Key => (Pid,Created);
    internal bool Player => Pid > 0 && Pid != Environment.ProcessId && Created > 0;
}
internal record TrimResult(string Message, long? Before = null, long? After = null, bool Skipped = false);
internal record ResourceSample(long Time, double? Cpu, long Physical, long Used, ProcessReading[] Rows,GpuUsage? Gpu=null)
{
    internal double? MemoryPercent => Physical > 0 ? 100.0 * Used / Physical : null;
}

// Read only the launcher and the PIDs already associated with Player windows.
internal sealed class ResourceSampler
{
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Counters
    {
        public uint Size, Faults;
        public nuint Peak, WorkingSet, PagedPeak, Paged, NonPagedPeak, NonPaged, Page, PagePeak, PrivateUsage;
    }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window,out int pid);
    internal static int ForegroundPid()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        return pid;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus info);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeProcessHandle handle, out long created,
        out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(SafeProcessHandle process,
        ref Counters counters, uint size);
    [DllImport("kernel32.dll")] static extern bool K32EmptyWorkingSet(SafeProcessHandle process);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,[Out] char[] path,ref int length);

    internal static TrimResult Trim(ProcessReading row, GameWindow window, long threshold = 0, CancellationToken token = default)
    {
        const string changed = "Player changed. Refresh and retry.";
        const string denied = "Windows denied the trim request.";
        if (row.Pid != window.Pid || !row.Player) return new(changed);
        using var handle = OpenProcess(0x1000 | 0x0100, false, row.Pid); // query + set quota
        if (handle.IsInvalid) return new(denied);
        var path = new char[1024];
        int length = path.Length;
        if (!GetProcessTimes(handle,out var start,out _,out _,out _) || start != row.Created ||
            !QueryFullProcessImageName(handle,0,path,ref length) ||
            !new string(path,0,length).EndsWith(@"\RobloxPlayerBeta.exe",StringComparison.OrdinalIgnoreCase) ||
            !window.Exists || !GameWindow.List().Contains(window)) return new(changed);
        if (threshold>0 && row.Pid==ForegroundPid()) return new("Active Player protected.",Skipped:true);
        return TrimWorkingSet(handle,row.Name,threshold,token);
    }

#if DEBUG
    internal static TrimResult TestTrim(System.Diagnostics.Process child, long threshold = 0) =>
        TrimWorkingSet(child.SafeHandle,"Test helper",threshold,default);
#endif

    static TrimResult TrimWorkingSet(SafeProcessHandle handle,string name,long threshold,CancellationToken token)
    {
        const string denied = "Windows denied the trim request.";
        var info = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
        if (!K32GetProcessMemoryInfo(handle,ref info,info.Size)) return new(denied);
        long before = (long)info.WorkingSet;
        if (token.IsCancellationRequested || before < threshold) return new("Trim skipped.", Skipped:true);
        if (!K32EmptyWorkingSet(handle)) return new(denied);
        if (!K32GetProcessMemoryInfo(handle,ref info,info.Size)) return new("Trim requested. RAM reading unavailable.",before);
        long after = (long)info.WorkingSet;
        return new($"{name}  ·  {before/1048576d:N1} → {after/1048576d:N1} MB  ·  RAM can rise again.",before,after);
    }

    long previousIdle, previousTotal;
    Dictionary<int,(long Start,long Cpu)> prior = [];

    internal static double? Percent(long busy, long total) =>
        total <= 0 || busy < 0 ? null : Math.Clamp(100d * busy / total,0,100);

    internal ResourceSample Read(IEnumerable<OverlayClient> clients)
    {
        long elapsed = 0;
        double? cpu = null;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long total = kernel + user; // Kernel time includes idle time.
            if (previousTotal > 0)
            {
                elapsed = total - previousTotal;
                cpu = Percent(elapsed - (idle - previousIdle), elapsed);
            }
            previousTotal = total;
            previousIdle = idle;
        }
        else previousTotal = 0;

        var ram = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref ram)) ram = default;
        var current = new Dictionary<int,(long,long)>();
        var rows = new List<ProcessReading>();
        int foreground = ForegroundPid();
        void Measure(int pid, string name, string activity)
        {
            double? load = null;
            long? bytes = null, committed = null;
            using var handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (!handle.IsInvalid)
            {
                var info = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
                if (K32GetProcessMemoryInfo(handle, ref info, info.Size))
                {
                    bytes = (long)info.WorkingSet;
                    committed = (long)info.PrivateUsage;
                }
                if (GetProcessTimes(handle, out var start, out _, out var k, out var u))
                {
                    if (prior.TryGetValue(pid,out var old) && old.Start == start)
                        load = Percent(k + u - old.Cpu, elapsed);
                    current[pid] = (start,k + u);
                }
            }
            rows.Add(new(name,pid,activity,load,bytes,current.GetValueOrDefault(pid).Item1,committed,null,pid==foreground));
        }
        Measure(Environment.ProcessId,"RobloxTools","Launcher");
        foreach (var group in clients.GroupBy(c => c.Window.Pid))
        {
            var client = group.First();
            Measure(group.Key,string.Join(", ",group.Select(c=>c.Name)),
                client.Window.Minimized ? "Minimized" : client.Running ? client.State : client.Attached ? "Attached" : "Open");
        }
        prior = current;
        return new(Environment.TickCount64,cpu,(long)ram.Total,(long)(ram.Total-ram.Available),rows.ToArray());
    }
}
