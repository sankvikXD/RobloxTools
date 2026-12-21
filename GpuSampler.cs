using System.Runtime.InteropServices;

namespace RobloxTools;

internal record GpuUsage(double? Busy,long? Dedicated,long? Shared);
internal record GpuFrame(GpuUsage System,Dictionary<int,GpuUsage> Processes);

// One query at a time. Windows exposes one engine instance per process,
// adapter and engine. Sum the processes on each physical engine before
// taking the busiest engine. Adding percentages across engines overcounts.
internal sealed class GpuSampler : IDisposable
{
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(nint data,nuint user,out nint query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PdhAddEnglishCounterW(nint query,string path,nuint user,out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(nint counter,uint format,
        ref uint size,out uint count,nint data);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);

    [StructLayout(LayoutKind.Sequential)]
    struct Item { public nint Name; public uint Status; public double Value; }

    nint query,buffer;
    uint capacity;
    readonly nint[] counters = new nint[5];
    static readonly string[] paths = [
        @"\GPU Engine(*)\Utilization Percentage",
        @"\GPU Adapter Memory(*)\Dedicated Usage",
        @"\GPU Adapter Memory(*)\Shared Usage",
        @"\GPU Process Memory(*)\Dedicated Usage",
        @"\GPU Process Memory(*)\Shared Usage"
    ];

    internal GpuFrame? Read(int[] pids)
    {
        if (query == 0)
        {
            if (PdhOpenQueryW(0,0,out query)!=0) return null;
            for (int i=0;i<paths.Length;i++)
                if (PdhAddEnglishCounterW(query,paths[i],0,out counters[i])!=0) counters[i]=0;
        }
        if (PdhCollectQueryData(query)!=0) { Dispose(); return null; }
        return Aggregate(pids,Values(0),Values(1),Values(2),Values(3),Values(4));
    }

    IEnumerable<(string Name,double Value)> Values(int index)
    {
        var counter=counters[index];
        if (counter==0) yield break;
        const uint more=0x800007d2, format=0x200;
        for (int attempt=0;attempt<3;attempt++)
        {
            uint bytes=capacity;
            var status=PdhGetFormattedCounterArrayW(counter,format,ref bytes,out uint count,buffer);
            if (status==more)
            {
                bytes=0;
                if (PdhGetFormattedCounterArrayW(counter,format,ref bytes,out _,0)!=more ||
                    bytes==0 || bytes>32*1024*1024) yield break;
                var next=Marshal.AllocHGlobal((int)bytes+4096);
                Marshal.FreeHGlobal(buffer);
                buffer=next;
                capacity=bytes+4096;
                continue;
            }
            int stride=Marshal.SizeOf<Item>();
            if (status!=0 || count>capacity/stride) yield break;
            for (int i=0;i<count;i++)
            {
                var item=Marshal.PtrToStructure<Item>(buffer+i*stride);
                if (item.Status>1 || !double.IsFinite(item.Value) || item.Value<0 || item.Name==0) continue;
                string name=Marshal.PtrToStringUni(item.Name) ?? "";
                if (name.Length>0 && name!="_Total") yield return (name,item.Value);
            }
            yield break;
        }
    }

    internal static GpuFrame Aggregate(int[] pids,IEnumerable<(string Name,double Value)> engines,
        IEnumerable<(string Name,double Value)> dedicated,IEnumerable<(string Name,double Value)> shared,
        IEnumerable<(string Name,double Value)> local,IEnumerable<(string Name,double Value)> mapped)
    {
        static int Pid(string name,out int end)
        {
            end=name.IndexOf("_luid_",StringComparison.OrdinalIgnoreCase);
            return end>4 && name.StartsWith("pid_",StringComparison.OrdinalIgnoreCase)
                && int.TryParse(name.AsSpan(4,end-4),out int id) ? id : -1;
        }
        static long? Total(IEnumerable<(string Name,double Value)> rows)
        {
            long? total=null;
            foreach (var row in rows) total=(total??0)+(long)row.Value;
            return total;
        }
        var totals=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        var processes=pids.Distinct().ToDictionary(p=>p,_=>new GpuUsage(null,null,null));
        foreach (var (name,value) in engines)
        {
            int id=Pid(name,out int start);
            if (id<0) continue;
            int end=name.IndexOf("_engtype_",StringComparison.OrdinalIgnoreCase);
            string key=name[start..(end>start ? end : name.Length)];
            totals[key]=totals.GetValueOrDefault(key)+value;
            if (processes.TryGetValue(id,out var usage))
                processes[id]=usage with { Busy=Math.Min(100,Math.Max(value,usage.Busy??0)) };
        }
        void Memory(IEnumerable<(string Name,double Value)> rows,bool isShared)
        {
            foreach (var (name,value) in rows)
            {
                int id=Pid(name,out _);
                if (!processes.TryGetValue(id,out var usage)) continue;
                processes[id]=isShared ? usage with { Shared=(usage.Shared??0)+(long)value }
                    : usage with { Dedicated=(usage.Dedicated??0)+(long)value };
            }
        }
        Memory(local,false);
        Memory(mapped,true);
        return new(new(totals.Count==0 ? null : Math.Min(100,totals.Values.Max()),Total(dedicated),Total(shared)),processes);
    }

    public void Dispose()
    {
        if (query!=0) PdhCloseQuery(query);
        Marshal.FreeHGlobal(buffer);
        query=buffer=0;
        capacity=0;
    }
}
