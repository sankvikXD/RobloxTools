using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RobloxTools;

public partial class MiniMonitor : Window
{
    internal MiniMonitor(bool showEarnings=false)
    {
        InitializeComponent();
        EarningsSwitch.IsChecked=showEarnings;
        EarningsSwitch.Checked+=RefreshEarnings;
        EarningsSwitch.Unchecked+=RefreshEarnings;
        Left=SystemParameters.WorkArea.Right-Width-18;
        Top=SystemParameters.WorkArea.Top+18;
    }

    internal record EarningLine(string Region,string Net,string Hour,string Details);
    internal record ClientLine(string Name,string Ram,string Gpu,string Description,EarningLine[] Earnings);
    ResourceSample? lastSample;
    IReadOnlyList<OverlayClient> lastClients=[];

    void RefreshEarnings(object sender,RoutedEventArgs e)
    {
        if (lastSample!=null) Update(lastSample,lastClients);
    }

    EarningLine[] EarningsFor(int pid)
    {
        if (EarningsSwitch.IsChecked!=true) return [];
        var lines=new List<EarningLine>();
        foreach (var client in lastClients.Where(c=>c.Window.Pid==pid))
        {
            for (int i=0;i<client.Regions.Count;i++)
            {
                if (client.Regions[i].Tracker is not {} tracker) continue;
                string state=!client.Running ? "Stopped" : client.Paused ? "Paused" :
                    tracker.Confirming ? "Checking" : tracker.Invalid ? "Unclear" : "Live";
                string net=tracker.Current==null ? "—" :
                    (tracker.Net>0 ? "+" : "")+NumberTracker.Compact(tracker.Net);
                string detail=$"{client.Name} · Region {i+1} · {state}\nNet {tracker.Net:#,0.##} · {tracker.RateLabel(60)}/min";
                lines.Add(new($"R{i+1}  {(state=="Live" ? "" : "· "+state)}",net,
                    tracker.Ready ? tracker.RateLabel(3600)+"/h" : "—",detail));
            }
        }
        return lines.ToArray();
    }

    internal void Update(ResourceSample sample,IReadOnlyList<OverlayClient> clients)
    {
        lastSample=sample;
        lastClients=clients;
        Load.Text=ResourcePage.Percent(sample.Cpu);
        Memory.Text=ResourcePage.Percent(sample.MemoryPercent);
        Graphics.Text=ResourcePage.Percent(sample.Gpu?.Busy);
        // Keep one line per process, just like Resources, even if a reading is unavailable.
        var lines=sample.Rows.Where(r=>r.Pid!=Environment.ProcessId).Select(r=>new ClientLine(
            r.Name, r.Bytes is long bytes ? ResourcePage.MB(bytes) : "—",
            ResourcePage.Percent(r.Gpu?.Busy), $"{r.Name} · PID {r.Pid} · {r.Activity}",EarningsFor(r.Pid))).ToArray();
        ClientRows.ItemsSource=lines;
        ClientSection.Visibility=lines.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        int active=clients.Count(x=>x.Running && !x.Paused);
        int paused=clients.Count(x=>x.Paused);
        int errors=clients.Count(x=>x.Error.Length>0);
        Status.Text="OCR  ·  "+(active+paused==0 ? "Off" : $"{active} live"+(paused>0?$"  ·  {paused} paused":""))+
            (errors>0?$"  ·  {errors} errors":$"  ·  {clients.Count} {(clients.Count==1?"window":"windows")}");
        Status.Foreground=errors>0 ? Brushes.LightSalmon : active>0 ? Brushes.White : Brushes.LightGray;
    }

    void MovePanel(object sender,MouseButtonEventArgs e)
    {
        if (e.LeftButton==MouseButtonState.Pressed) DragMove();
    }
    void Dismiss(object sender,RoutedEventArgs e)=>Close();
}

public partial class ResourcePage
{
    MiniMonitor? mini;
    internal bool ShowEarnings;
    internal void ToggleMini(object sender,RoutedEventArgs e)
    {
        if (mini!=null) { mini.Close(); return; }
        mini=new(ShowEarnings);
        mini.Closed+=(_,_)=>{ ShowEarnings=mini.EarningsSwitch.IsChecked==true; mini=null; MiniButton.Content="Mini"; };
        if (history.Count>0 && overlay!=null) mini.Update(history.Last(),overlay.Clients);
        mini.Show();
        MiniButton.Content="Hide";
    }
}
