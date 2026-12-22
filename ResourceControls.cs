using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RobloxTools;

public partial class ResourcePage
{
    readonly GpuSampler gpu=new();
    Task<GpuFrame?>? gpuJob;
    HashSet<(int,long)> gpuTargets=[];
    long requestedAt;
    bool gpuStarted;
    int minutes=1, metric, profile=1;
    (int,long)? editingKey;
    static readonly string[] metrics=["RAM","Private","CPU","GPU","VRAM","Shared GPU"];
    int streak;
    bool saving;
    long lastLoad;
    internal int ScanDelay => profile switch { 0=>550, 2=>1800, 3 when saving=>1800, _=>950 };

    void Adapt(ResourceSample sample)
    {
        if (profile!=3) return;
        if (sample.Time-lastLoad>5000 || sample.Time<=lastLoad) streak=0;
        lastLoad=sample.Time;
        bool high=sample.Cpu>=80 || sample.MemoryPercent>=85;
        bool low=sample.Cpu<65 && sample.MemoryPercent<78;
        streak=(saving ? low : high) ? streak+1 : 0;
        if (streak<(saving ? 8 : 3)) return;
        saving=!saving;
        streak=0;
        UpdateProfile();
        Record("Resources","Adaptive",saving ? "Sustained load · OCR delay 1800 ms" : "Load settled · OCR delay 950 ms");
    }
    IEnumerable<ResourceSample> Range(long now) => history.Where(s=>now-s.Time<=minutes*60000L);

    ResourceSample IncludeGpu(ResourceSample sample)
    {
        if (mini==null && (Visibility!=Visibility.Visible || Window.GetWindow(this)?.WindowState==WindowState.Minimized))
        {
            if (gpuJob is { IsCompleted:true }) StopGpu();
            return sample;
        }
        if (gpuJob is { IsCompleted:false }) return sample;
        if (gpuJob?.Result is { } frame && sample.Time-requestedAt<=5000)
        {
            sample=sample with {
                Gpu=frame.System,
                Rows=sample.Rows.Select(row=>gpuTargets.Contains(row.Key) && row.Created>0 ?
                    row with { Gpu=frame.Processes.GetValueOrDefault(row.Pid) } : row).ToArray()
            };
        }
        gpuStarted=gpuJob!=null;
        requestedAt=sample.Time;
        gpuTargets=sample.Rows.Select(r=>r.Key).ToHashSet();
        var ids=sample.Rows.Select(r=>r.Pid).ToArray();
        gpuJob=Task.Run(()=> {
            try { return gpu.Read(ids); }
            catch (Exception) { return null; }
        });
        return sample;
    }

    void StopGpu()
    {
        if (gpuJob is { IsCompleted:false } job) _=job.ContinueWith(_=>gpu.Dispose(),TaskScheduler.Default);
        else gpu.Dispose();
        gpuJob=null;
        gpuStarted=false;
    }

    void Paint(Button button,bool current)
    {
        button.SetResourceReference(BackgroundProperty,current ? "accentFill" : "panel");
        button.SetResourceReference(ForegroundProperty,current ? "onAccent" : "ink");
    }

    internal void Section(Button button)
    {
        foreach (var b in new[]{OverviewButton,HistoryButton,ManageButton,EventButton})
        {
            b.SetResourceReference(ForegroundProperty,b==button ? "accent" : "muted");
            if (b==button) b.SetResourceReference(BackgroundProperty,"selection");
            else b.ClearValue(BackgroundProperty);
        }
        Title.Text=button==OverviewButton ? "System overview" : button==HistoryButton ? "Client history" :
            button==ManageButton ? "Resource settings" : "Event history";
        ProcessList.Visibility=SystemGraphs.Visibility=button==OverviewButton ? Visibility.Visible : Visibility.Collapsed;
        RamPanel.Visibility=button==HistoryButton ? Visibility.Visible : Visibility.Collapsed;
        ManagePanel.Visibility=button==ManageButton ? Visibility.Visible : Visibility.Collapsed;
        EventPanel.Visibility=button==EventButton ? Visibility.Visible : Visibility.Collapsed;
        RangeButton.Visibility=button==OverviewButton || button==HistoryButton ? Visibility.Visible : Visibility.Collapsed;
        RefreshView();
    }
    void OverviewClick(object s,RoutedEventArgs e)=>Section(OverviewButton);
    void ToggleEvents(object s,RoutedEventArgs e)=>Section(EventButton);
    void ToggleManage(object s,RoutedEventArgs e)=>Section(ManageButton);

    internal void ChangeRange(object s,RoutedEventArgs e)
    {
        minutes=minutes switch {1=>5,5=>15,_=>1};
        RangeButton.Content=$"{minutes} min  ↻";
        foreach (var graph in new[]{CpuGraph,RamGraph,GpuGraph,ClientGraph}) graph.WindowMs=minutes*60000;
        RefreshView();
    }

    internal void ChangeMetric(object s,RoutedEventArgs e)
    {
        metric=(metric+1)%metrics.Length;
        RefreshView();
    }

    void DrawMetric(ResourceSample latest,ProcessReading? client)
    {
        MetricButton.Content=metrics[metric]+"  ↻";
        double? Value(ProcessReading? r)=>metric switch {
            1=>r?.Private, 2=>r?.Cpu, 3=>r?.Gpu?.Busy, 4=>r?.Gpu?.Dedicated, 5=>r?.Gpu?.Shared, _=>r?.Bytes
        };
        bool percent=metric is 2 or 3;
        string Format(double? n)=>n==null ? "—" : percent ? Percent(n) : MB((long)n);
        var points=Range(latest.Time).Select(s=>(s.Time,Value:Value(s.Rows.FirstOrDefault(r=>r.Key==selected)))).ToArray();
        double? peak=points.Max(p=>p.Value);
        double ceiling=percent ? 100 : Math.Max(128,Math.Ceiling(peak.GetValueOrDefault()/(128d*1048576))*128)*1048576;
        ClientValue.Text=Format(Value(client));
        ClientGraph.Samples=points.Select(p=>(p.Time,p.Value*100/ceiling)).ToArray();
        long threshold=client==null ? Trims.Threshold : Trims.Limit(client);
        ClientGraph.Threshold=metric==0 && automation!=null && threshold<=ceiling && client!=null &&
            Trims.Get(client)?.Excluded!=true ? threshold*100d/ceiling : null;
        TriggerLegend.Text=ClientGraph.Threshold.HasValue ? "– –   "+MB(threshold) : "";
        ClientGraph.InvalidateVisual();
        GraphMessage.Visibility=peak.HasValue ? Visibility.Collapsed : Visibility.Visible;
        GraphMessage.Text=client==null ? "Open Roblox Player to see its history." : metrics[metric]+" reading unavailable";
        ClientPeak.Text=peak.HasValue ? "Peak  "+Format(peak) : "";
        ClientAverage.Text=peak.HasValue ? "Average  "+Format(points.Average(p=>p.Value)) : "";
    }

    internal void ChooseProfile(object s,RoutedEventArgs e)
    {
        profile=s==Adaptive ? 3 : s==Performance ? 0 : s==Economy ? 2 : 1;
        streak=0;
        saving=false;
        Eco.IsChecked=profile!=0;
        UpdateProfile();
    }

    void UpdateProfile()
    {
        overlay?.SetScanDelay(ScanDelay);
        Paint(Performance,profile==0);
        Paint(Balanced,profile==1);
        Paint(Economy,profile==2);
        Paint(Adaptive,profile==3);
        ProfileInfo.Text=$"OCR delay {ScanDelay} ms   ·   Eco {(Eco.IsChecked==true?"on":"off")}   ·   "+
            (profile==3 ? saving ? "High load · Slower scans" : "Slows down at 80% CPU or 85% RAM." :
            profile==2 ? "Brief messages may be missed." : "Auto Trim settings stay unchanged.");
        Pressure.Content=Trims.PressurePercent==0 ? "RAM gate off  ↻" : $"RAM ≥ {Trims.PressurePercent}%  ↻";
    }

    internal void ChangePressure(object s,RoutedEventArgs e)
    {
        Trims.PressurePercent=Trims.PressurePercent switch {0=>70,70=>80,80=>90,_=>0};
        UpdateProfile();
        RefreshView();
    }

    void ShowPolicy(ResourceSample sample)
    {
        var row=sample.Rows.FirstOrDefault(r=>r.Player && r.Key==selected) ?? sample.Rows.FirstOrDefault(r=>r.Player);
        selected=row?.Key;
        PolicyBody.Visibility=row==null ? Visibility.Collapsed : Visibility.Visible;
        if (row==null) { editingKey=null; PolicyName.Text="Open Player to set per-client limits"; return; }
        var state=Trims.Get(row)!;
        PolicyName.Text=$"{row.Name}   ·   PID {row.Pid}   ·   {(row.Foreground?"Active":"Background")}";
        if (editingKey!=row.Key)
        {
            editingKey=row.Key;
            PolicyInput.Text=state.OverrideBytes==0 ? "" : (state.OverrideBytes/1048576).ToString();
        }
        Exclude.IsChecked=state.Excluded;
        string status=state.Excluded ? "Excluded" : automation==null ? "Auto off" : state.AutoPaused ? "Paused" :
            row.Foreground ? "Active window" : Trims.PressurePercent>0 && !(sample.MemoryPercent>=Trims.PressurePercent) ? "Low pressure" :
            state.AutoSecondsLeft(sample.Time,Trims.Cooldown)>0 ?
            $"Wait {state.AutoSecondsLeft(sample.Time,Trims.Cooldown)} s" : "Ready";
        PolicyNote.Text=$"{status}   ·   Trigger {MB(state.OverrideBytes>0 ? state.OverrideBytes : (long)thresholdMB*1048576)}   ·   "+
            $"Private commit {(row.Private is long n ? MB(n) : "—")}   ·   Overrides expire on exit";
    }

    void PolicyEdited(object sender,TextChangedEventArgs e)
    {
        PolicyHint.Visibility=PolicyInput.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        PolicyInput.Foreground=Brushes.White;
    }

    internal void ToggleExclude(object s,RoutedEventArgs e)=>ChangePolicy(true);
    internal void ApplyPolicy(object s,RoutedEventArgs e)=>ChangePolicy(false);
    void ChangePolicy(bool exclude)
    {
        if (history.Count==0 || history.Last().Rows.FirstOrDefault(r=>r.Key==editingKey) is not {} row ||
            Trims.Get(row) is not {} state) return;
        if (exclude) state.Excluded=Exclude.IsChecked==true;
        else
        {
            if (!ParseLimit(PolicyInput.Text,out int mb) || mb>1048576)
            {
                PolicyInput.Foreground=Brushes.LightSalmon;
                Detail.Text="Enter 1–1,048,576 MB or clear to inherit the global trigger.";
                return;
            }
            state.OverrideBytes=(long)mb*1048576;
            PolicyInput.Text=mb==0 ? "" : mb.ToString(CultureInfo.InvariantCulture);
        }
        state.HighReadings=0;
        Record(row.Name,"Policy",exclude ? state.Excluded ? "Excluded from automatic trims" : "Automatic trims allowed" :
            state.OverrideBytes==0 ? "Using global trigger" : $"Custom trigger {MB(state.OverrideBytes)}");
        RefreshView();
    }
}
