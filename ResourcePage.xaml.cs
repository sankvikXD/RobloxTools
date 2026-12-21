using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace RobloxTools;
public sealed class HistoryGraph : FrameworkElement
{
    public static readonly DependencyProperty TintProperty=DependencyProperty.Register(nameof(Tint),typeof(Color),
        typeof(HistoryGraph),new FrameworkPropertyMetadata(Colors.Transparent,FrameworkPropertyMetadataOptions.AffectsRender));
    public Color Tint { get=>(Color)GetValue(TintProperty); set=>SetValue(TintProperty,value); }
    internal (long Time,double? Load)[] Samples = [];
    internal double? Threshold;
    internal int WindowMs=60000;
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth - 6, h = ActualHeight - 6;
        if (w <= 0 || h <= 0) return;
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(22,255,255,255)),1);
        for (int i=0;i<=4;i++) dc.DrawLine(grid,new(3,3+i*h/4),new(3+w,3+i*h/4));
        for (int i=1;i<6;i++) dc.DrawLine(grid,new(3+i*w/6,3),new(3+i*w/6,3+h));
        if (Threshold is double level)
        {
            double y = 3+h*(1-level/100);
            dc.DrawLine(new Pen(Brushes.LightSalmon,1) { DashStyle = DashStyles.Dash },new(3,y),new(3+w,y));
        }
        if (Samples.Length == 0) return;
        var brush = new SolidColorBrush(Tint);
        var pen = new Pen(brush,1.7) { LineJoin = PenLineJoin.Round };
        var shade = new LinearGradientBrush(Color.FromArgb(75,Tint.R,Tint.G,Tint.B),
            Color.FromArgb(4,Tint.R,Tint.G,Tint.B),90);
        int start = 0;
        while (start < Samples.Length)
        {
            if (Samples[start].Load == null) { start++; continue; }
            var points = new List<Point>();
            do {
                var sample = Samples[start++];
                points.Add(new(3+w*(1-(Samples[^1].Time-sample.Time)/(double)WindowMs),3+h*(1-sample.Load!.Value/100)));
            } while (start < Samples.Length && Samples[start].Load.HasValue && Samples[start].Time-Samples[start-1].Time < 5000);
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(new(points[0].X,h+3),true,false);
                ctx.LineTo(points[0],false,false);
                for (int i=1;i<points.Count;i++) ctx.LineTo(points[i],true,false);
                ctx.LineTo(new(points[^1].X,h+3),false,false);
            }
            dc.DrawGeometry(shade,pen,path);
            dc.DrawEllipse(brush,null,points[^1],2.7,2.7);
        }
    }
}
public partial class ResourcePage : UserControl
{
    readonly ResourceSampler sampler = new();
    readonly Queue<ResourceSample> history = [];
    OverlayPage? overlay;
    string? settings;
    int limit;
    bool valid = true;
    internal Action<bool>? AlertChanged;
    internal bool Warning { get; private set; }
    internal readonly TrimTracker Trims = new();
    (int Pid,long Created)? selected;
    CancellationTokenSource? automation;
    int thresholdMB = 1500;
    long resultUntil;
    string result = "";
    bool trimming, closed;
#if DEBUG
    internal Func<ProcessReading,long,TrimResult>? TestRequest;
#endif

    public ResourcePage()
    {
        InitializeComponent();
        TriggerMB.TextChanged += SettingsChanged;
        Interval.TextChanged += SettingsChanged;
        EventRows.ItemsSource=Events;
        Section(OverviewButton);
        UpdateProfile();
    }

    void ToggleHistory(object sender,RoutedEventArgs e) => DisplayHistory(true);
    internal void DisplayHistory(bool show) => Section(show ? HistoryButton : OverviewButton);

    void OpenHistory(object sender,RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProcessReading row } || !row.Player) return;
        metric=0;
        selected = row.Key;
        DisplayHistory(true);
    }

    void PreviousClient(object sender,RoutedEventArgs e) => Step(-1);
    void NextClient(object sender,RoutedEventArgs e) => Step(1);

    internal void Step(int direction)
    {
        if (history.Count == 0) return;
        var rows = history.Last().Rows.Where(r=>r.Player).ToArray();
        if (rows.Length == 0) return;
        int i = Array.FindIndex(rows,r=>r.Key == selected);
        selected = rows[(Math.Max(0,i)+rows.Length+direction)%rows.Length].Key;
        RefreshView();
    }

    void SettingsChanged(object sender,TextChangedEventArgs e)
    {
        bool triggerOk = ParseLimit(TriggerMB.Text,out int threshold) && threshold is >= 1 and <= 1048576;
        bool intervalOk = ParseLimit(Interval.Text,out int seconds) && seconds is >= 60 and <= 3600;
        TriggerMB.Foreground = triggerOk ? Brushes.White : Brushes.LightSalmon;
        Interval.Foreground = intervalOk ? Brushes.White : Brushes.LightSalmon;
        if (triggerOk) thresholdMB = threshold;
        if (intervalOk) Trims.Cooldown = seconds;
        Auto.IsEnabled = triggerOk && intervalOk;
        AutoHelp.Foreground = Auto.IsEnabled ? (Brush)FindResource("muted") : Brushes.LightSalmon;
        AutoHelp.Text = !triggerOk ? "Enter a threshold from 1 to 1,048,576 MB." :
            !intervalOk ? "Enter a cooldown from 60 to 3600 seconds." :
            "Background · Trims after 3 high readings. May cause stutters.";
        RefreshView();
    }

    void AutoChanged(object sender,RoutedEventArgs e)
    {
        automation?.Cancel();
        automation?.Dispose();
        bool enabled = Auto.IsChecked == true && Auto.IsEnabled;
        automation = enabled ? new CancellationTokenSource() : null;
        Trims.Configure(enabled ? (long)thresholdMB*1048576 : 0);
        TriggerMB.IsReadOnly = Interval.IsReadOnly = enabled;
        AutoHelp.Text = enabled ? "Background · Switch off to edit settings." :
            "Background · Trims after 3 high readings. May cause stutters.";
        RefreshView();
    }

    void TrimClick(object sender,RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProcessReading row }) RequestTrim(row,false);
    }

    async void RequestTrim(ProcessReading row,bool automatic)
    {
        long now = Environment.TickCount64;
        if (closed || trimming || !row.Player || Trims.Get(row) is not { } state ||
            state.SecondsLeft(now,Trims.Cooldown) > 0) return;
        var client = overlay?.Clients.FirstOrDefault(c=>c.Window.Pid == row.Pid);
        if (client == null || !history.Last().Rows.Any(r=>r.Key == row.Key)) return;
        var token = automatic ? automation!.Token : CancellationToken.None;
        long threshold = automatic ? Trims.Limit(row) : 0;
        trimming = true;
        RefreshView();
        TrimResult outcome;
        try
        {
#if DEBUG
            if (TestRequest != null) outcome = TestRequest(row,threshold);
            else
#endif
            outcome = await Task.Run(()=>ResourceSampler.Trim(row,client.Window,threshold,token));
        }
        catch (Exception) { outcome = new("Trim unavailable. Check that Player is still running."); }
        trimming = false;
        if (closed) return;
        now = Environment.TickCount64;
        Trims.Complete(row,now,outcome,automatic);
        if (!outcome.Skipped)
        {
            Record(row.Name,outcome.Before.HasValue ? automatic ? "Auto trim" : "Trim" : "Error",outcome.Message);
            result = outcome.Message;
            resultUntil = now+10000;
        }
        RefreshView();
    }

    int Remaining(ProcessReading row) => Trims.Get(row)?.SecondsLeft(Environment.TickCount64,Trims.Cooldown) ?? 0;
    string TrimCaption(ProcessReading row) => Remaining(row) is > 0 and var left ? $"{left} s" : "Trim RAM";

    static string Difference(long before,long after)
    {
        long delta = before-after;
        if (delta == 0) return "No change";
        return $"{MB(Math.Abs(delta))} {(delta>0 ? "lower" : "higher")}";
    }

    void DrawClient(ResourceSample latest)
    {
        var rows = latest.Rows.Where(r=>r.Player).ToArray();
        var client = rows.FirstOrDefault(r=>r.Key == selected) ?? rows.FirstOrDefault();
        selected = client?.Key;
        var state = client == null ? null : Trims.Get(client);
        ClientPicker.Visibility = rows.Length>1 ? Visibility.Visible : Visibility.Collapsed;
        ClientName.Text = client == null ? "Player RAM" : $"{client.Name}   ·   PID {client.Pid}";
        ClientValue.Text = client?.Bytes is long bytes ? MB(bytes) : "—";
        ClientTrim.Tag = client;
        ClientTrim.IsEnabled = client != null && !trimming && Remaining(client)==0;
        ClientTrim.Content = client == null ? "Trim RAM" : TrimCaption(client);
        DrawMetric(latest,client);
        TrimCount.Text = state is { Count: > 0 } ? $"·  {state.Count} total" : "";
        Immediate.Text = "No trims yet";
        Reduction.Text = "";
        Minute.Text = "After 60 s  ·  —";
        if (state is { Count: > 0 })
        {
            Immediate.Text = $"{MB(state.Before)} → " + (state.After is long after ? MB(after) : "—");
            Reduction.Text = (state.Automatic ? "Auto" : "Manual") +
                (state.After is long value ? $"  ·  {Difference(state.Before,value)} immediately" : "");
            Minute.Text = "After 60 s  ·  " + (state.Minute is long later ? $"{MB(later)}  ·  {Difference(state.Before,later)}" :
                state.MinuteExpired ? "No reading" : "Waiting for sample");
        }
        if (state?.Failure != null)
        {
            Reduction.Text = automation == null ? "Trim failed" : "Trim failed  ·  Auto paused for this client";
            Reduction.Foreground = Brushes.LightSalmon;
            Reduction.ToolTip = state.Failure;
        }
        else
        {
            Reduction.ClearValue(ForegroundProperty);
            Reduction.ToolTip = null;
        }
        bool paused = state?.AutoPaused == true;
        if (automation != null)
        {
            int wait = state?.AutoSecondsLeft(latest.Time,Trims.Cooldown) ?? 0;
            AutoStatus.Text = state?.Excluded==true ? "Excluded" : paused ? "Paused" : client?.Foreground==true ? "Active" : wait>0 ? $"Wait  {wait} s" : "On";
            AutoHelp.Text = state switch {
                { Excluded:true } => "Excluded for this session. Change this in Manage.",
                _ when client?.Foreground==true => "Active window protected from Auto Trim.",
                _ when Trims.PressurePercent>0 && !(latest.MemoryPercent>=Trims.PressurePercent) => $"Waiting for system RAM usage ≥ {Trims.PressurePercent}%.",
                { Failure: not null } => "Trim failed. Toggle Auto Trim to retry.",
                { QuickReturns: >= 2 } => "RAM returned quickly twice. Toggle Auto Trim to resume.",
                { QuickReturns: 1 } => "RAM returned quickly. Auto cooldown doubled.",
                { } s when s.ReadyAt>latest.Time => "Waiting for Player memory to settle.",
                _ => "Background · Switch off to edit settings."
            };
        }
        else AutoStatus.Text = "Off";
        if (automation!=null && paused) AutoStatus.Foreground=Brushes.LightSalmon;
        else AutoStatus.SetResourceReference(ForegroundProperty,automation==null ? "muted" : "accent");
    }

    internal void Connect(OverlayPage source, string? folder)
    {
        overlay = source;
        source.StopWindowAlerts=DisableAlerts;
        source.Hook.PasswordChanged+=(_,_)=>DisableAlerts();
        source.UseDiscord.Unchecked+=(_,_)=>DisableAlerts();
        if (folder == null) return;
        settings = Path.Combine(folder,"resources.txt");
        try
        {
            if (!File.Exists(settings)) return;
            var options = File.ReadAllLines(settings);
            if (options.Length < 2) return;
            ShowEarnings=options.Length>=8 && options[7]=="on";
            Eco.IsChecked = options[0] == "on";
            if (ParseLimit(options[1],out var value) && value > 0) Budget.Text = options[1];
            if (options.Length >= 5)
            {
                TriggerMB.Text = options[2];
                Interval.Text = options[3];
                if (options.Length>=7)
                {
                    if (int.TryParse(options[5],out int p) && p is >=0 and <=3) profile=p;
                    if (int.TryParse(options[6],out int gate) && gate is 70 or 80 or 90) Trims.PressurePercent=gate;
                }
                UpdateProfile();
                Auto.IsChecked = Auto.IsEnabled && options[4] == "on";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    internal void Save()
    {
        closed = true;
        mini?.Close();
        DisableAlerts();
        StopGpu();
        automation?.Cancel();
        automation?.Dispose();
        if (settings == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
            File.WriteAllLines(settings+".new",[Eco.IsChecked == true ? "on" : "off",limit.ToString(CultureInfo.InvariantCulture),
                thresholdMB.ToString(CultureInfo.InvariantCulture),Trims.Cooldown.ToString(CultureInfo.InvariantCulture),
                Auto.IsChecked == true ? "on" : "off",profile.ToString(),Trims.PressurePercent.ToString(),ShowEarnings ? "on" : "off"]);
            File.Move(settings+".new",settings,true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    void EcoChanged(object sender,RoutedEventArgs e)
    {
        overlay?.SetEco(Eco.IsChecked == true);
        UpdateProfile();
        RefreshView();
    }
    static bool ParseLimit(string text,out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(text) || (int.TryParse(text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out value) && value > 0);
    }
    void LimitChanged(object sender,TextChangedEventArgs e)
    {
        Hint.Visibility = Budget.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        valid = ParseLimit(Budget.Text,out var value);
        if (valid) limit = value;
        Budget.Foreground = valid ? Brushes.White : Brushes.LightSalmon;
        RefreshView();
    }
    internal Action<ResourceSample>? ReportTick;
    internal bool CanIdle=>mini==null && automation==null && alerts==null && !trimming && limit==0;
    internal void Sample()
    {
        if (!closed && overlay != null) Add(IncludeGpu(sampler.Read(overlay.Clients)));
    }
    internal void Add(ResourceSample sample)
    {
        if (overlay != null)
            foreach (var client in overlay.Clients)
                if (sample.Rows.FirstOrDefault(r=>r.Player && r.Pid==client.Window.Pid)?.Bytes is long bytes)
                    client.Stats.PeakBytes = Math.Max(client.Stats.PeakBytes,bytes);
        if (overlay!=null) mini?.Update(sample,overlay.Clients);
        Adapt(sample);
        var next = Trims.Observe(sample);
        Track(sample);
        history.Enqueue(sample);
        ReportTick?.Invoke(sample);
        while (history.Count > 460 || sample.Time-history.Peek().Time > 900000) history.Dequeue();
        RefreshView();
        if (!closed && next != null && automation != null) RequestTrim(next,true);
    }
    internal static string Percent(double? value) => value.HasValue ? $"{value:0.#}%" : "—";
    static string GB(long bytes) => $"{bytes / 1073741824d:0.0} GB";
    internal static string MB(long bytes) => $"{bytes / 1048576d:N0} MB";
    bool Above(ProcessReading row) => limit > 0 && row.Pid != Environment.ProcessId && row.Bytes >= (long)limit*1048576;
    internal void RefreshView()
    {
        if (history.Count == 0) return;
        var latest = history.Last();
        var hot = latest.Rows.FirstOrDefault(Above);
        Warning = hot != null;
        AlertChanged?.Invoke(Warning);
        if (Visibility != Visibility.Visible || Window.GetWindow(this)?.WindowState==WindowState.Minimized) return;
        bool details = RamPanel.Visibility == Visibility.Visible;
        bool paused = automation != null && latest.Rows.Any(r=>Trims.Get(r)?.AutoPaused == true);
        HistoryButton.Content = automation==null ? "Clients" : paused ? "Clients · !" : "Clients · Auto";
        if (details) DrawClient(latest);
        else if (ManagePanel.Visibility==Visibility.Visible) ShowPolicy(latest);
        else if (SystemGraphs.Visibility==Visibility.Visible) RefreshOverview(latest);
        NoEvents.Visibility=Events.Count==0 ? Visibility.Visible : Visibility.Collapsed;
        Detail.ToolTip=null;
        Detail.Foreground = !valid || Warning ? Brushes.LightSalmon : (Brush)FindResource("muted");
        Detail.Text = trimming ? "Requesting memory trim…" : Environment.TickCount64 < resultUntil ? result :
            !valid ? "Use a positive whole number or clear the field." :
            hot != null ? $"{hot.Name} reached the alert threshold  ·  {MB(hot.Bytes!.Value)}" :
            ManagePanel.Visibility==Visibility.Visible ? "Enable Auto Trim separately under Clients. Trim may cause stutters." :
            EventPanel.Visibility==Visibility.Visible ? $"Last {Events.Count} events  ·  Export covers {minutes} min of resource samples." :
            details ? "Click the metric to cycle through six charts." :
            paused ? "Auto Trim paused for a client. Check Clients." :
            latest.Rows.Any(r=>r.Player) ? PlayerTotals(latest) :
            Eco.IsChecked == true ? "Eco on · Waiting for a Player window." :
            limit > 0 ? $"Alert set at {limit:N0} MB per Player process." : "Select a Player RAM value to see its history.";
    }

    string PlayerTotals(ResourceSample latest)
    {
        var rows=latest.Rows.Where(r=>r.Player).ToArray();
        string cpu=Percent(rows.All(r=>r.Cpu!=null) ? rows.Sum(r=>r.Cpu) : null);
        string ram=rows.All(r=>r.Bytes!=null) ? MB(rows.Sum(r=>r.Bytes!.Value)) : "—";
        Detail.ToolTip="Sum of Player working sets. Shared pages may count more than once. "+
            $"Eco saved an estimated {(overlay?.Clients.Sum(c=>c.SavedBytes) ?? 0)/1048576d:0.0} MB of pixel buffers.";
        return $"Players  ·  CPU {cpu}  ·  RAM {ram}"+
            (Eco.IsChecked==true ? $"  ·  {overlay?.Clients.Sum(c=>c.Skipped) ?? 0:N0} Eco skips" : "");
    }

    void RefreshOverview(ResourceSample latest)
    {
        var range=Range(latest.Time).ToArray();
        GpuValue.Text=Percent(latest.Gpu?.Busy);
        GpuHint.Text=latest.Gpu?.Busy==null ? gpuStarted ? "Counter unavailable" : "Sampling…" : "";
        GpuMemory.Text="VRAM "+(latest.Gpu?.Dedicated is long d ? GB(d) : "—")+"  ·  Shared "+(latest.Gpu?.Shared is long g ? GB(g) : "—");
        GpuGraph.Samples=range.Select(s=>(s.Time,s.Gpu?.Busy)).ToArray();
        GpuGraph.InvalidateVisual();
        CpuValue.Text = Percent(latest.Cpu);
        CpuAverage.Text = "Average  " + Percent(range.Average(s=>s.Cpu));
        CpuPeak.Text = "Peak  " + Percent(range.Max(s=>s.Cpu));
        RamValue.Text = Percent(latest.MemoryPercent);
        RamUsed.Text = latest.Physical == 0 ? "Unavailable" : $"{GB(latest.Used)} of {GB(latest.Physical)}";
        RamFree.Text = latest.Physical == 0 ? "" : $"{GB(latest.Physical-latest.Used)} free";
        CpuGraph.Samples = range.Select(s=>(s.Time,s.Cpu)).ToArray();
        RamGraph.Samples = range.Select(s=>(s.Time,s.MemoryPercent)).ToArray();
        CpuGraph.InvalidateVisual();
        RamGraph.InvalidateVisual();
        Processes.ItemsSource = latest.Rows.Select(r=>new {
            Reading = r, TrimVisibility = r.Pid == Environment.ProcessId ? Visibility.Collapsed : Visibility.Visible,
            HasChart = r.Player, CanTrim = !trimming && r.Player && Remaining(r) == 0,
            TrimLabel = TrimCaption(r),
            r.Name, Pid = $"PID {r.Pid}", r.Activity, Cpu = Percent(r.Cpu),
            Gpu=Percent(r.Gpu?.Busy),Vram=r.Gpu?.Dedicated is long v ? MB(v) : "—",
            Ram = r.Bytes is long bytes ? MB(bytes) : "—",
            RamColor = Above(r) ? "#FFB294" : "#F6F7F9",
            Color = Above(r) ? "#FFB294" : r.Activity switch {
                "Launcher"=>"#B4BBFF", "Minimized" or "Paused"=>"#A8ABB4", _=>"#96DEC7" }
        }).ToArray();
        Empty.Visibility = latest.Rows.Length == 1 ? Visibility.Visible : Visibility.Collapsed;
    }
}

