using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;

namespace RobloxTools;

public partial class ResourcePage
{
    internal record Entry(string Time,string Name,string Kind,string Message,string Color);
    internal readonly ObservableCollection<Entry> Events=[];
    sealed class Observed(string name)
    {
        internal readonly string Name=name;
        internal int Missing;
        internal bool High;
        internal long? Minute;
        internal bool Suppress;
    }
    readonly Dictionary<(int Pid,long Created),Observed> tracked=[];
    CancellationTokenSource? alerts;
    Uri? destination;

    void Record(string name,string kind,string message)
    {
        Events.Insert(0,new(DateTime.Now.ToString("HH:mm:ss"),name,kind,message,
            kind is "RAM alert" or "Closed" or "Error" ? "#FFB294" : "#96DEC7"));
        if (Events.Count>250) Events.RemoveAt(250);
        NoEvents.Visibility=Visibility.Collapsed;
    }

    internal void SuppressReset()
    {
        foreach (var item in tracked.Values) item.Suppress=true;
    }

    internal void Track(ResourceSample sample)
    {
        foreach (var row in sample.Rows.Where(r=>r.Player))
        {
            if (!tracked.TryGetValue(row.Key,out var item))
            {
                tracked[row.Key]=item=new(row.Name);
                Record(row.Name,"Detected",$"Player window · PID {row.Pid}");
            }
            item.Missing=0;
            if (item.Suppress && !resetting) item.Suppress=false;
            if (Above(row))
            {
                if (!item.High) Record(row.Name,"RAM alert",$"{MB(row.Bytes!.Value)} · limit {limit:N0} MB");
                item.High=true;
            }
            else if (limit==0 || row.Bytes < limit*1048576L*0.95) item.High=false;
            if (Trims.Get(row) is { Minute:long after } state && state.LastSuccess!=item.Minute)
            {
                item.Minute=state.LastSuccess;
                Record(row.Name,"After 60 s",$"{MB(after)} · {Difference(state.Before,after)}"+
                    (state.AutoPaused ? " · Auto paused" : state.QuickReturns>0 ? " · Cooldown doubled" : ""));
            }
        }
        foreach (var (key,item) in tracked.ToArray())
        {
            if (sample.Rows.Any(r=>r.Pid==key.Pid && (r.Created==0 || r.Created==key.Created))) continue;
            if (++item.Missing<3) continue;
            tracked.Remove(key);
            Record(item.Name,"Closed",item.Suppress ? "Player reset" : "Window no longer detected");
            if (!item.Suppress && alerts!=null && destination!=null)
                _=SendExit(item.Name,destination,alerts.Token);
        }
    }

    bool resetting;
    internal void SetReset(bool active)
    {
        resetting=active;
        if (active) SuppressReset();
    }

    void ClearEvents(object sender,RoutedEventArgs e)
    {
        Events.Clear();
        NoEvents.Visibility=Visibility.Visible;
    }

    internal void ExitChanged(object sender,RoutedEventArgs e)
    {
        StopAlerts();
        if (NotifyExit.IsChecked!=true) return;
        if (overlay?.UseDiscord.IsChecked!=true)
        {
            NotifyExit.IsChecked=false;
            ExitInfo.Text="Enable Use webhook in Overlay → Discord first.";
            return;
        }
        destination=Discord.Parse(overlay.Hook.Password);
        if (destination==null)
        {
            NotifyExit.IsChecked=false;
            ExitInfo.Text="Set a valid webhook in Overlay first.";
            return;
        }
        alerts=new();
        ExitInfo.Text=overlay!.RequestAlertKey(true) ? "This session · Includes normal closes · No ping · F8 stops" :
            "Includes normal closes · No ping · F8 unavailable";
    }

    internal void DisableAlerts()
    {
        NotifyExit.IsChecked=false;
        StopAlerts();
    }

    void StopAlerts()
    {
        if (alerts!=null) overlay?.RequestAlertKey(false);
        alerts?.Cancel();
        alerts?.Dispose();
        alerts=null;
        destination=null;
        ExitInfo.Text="Off · Local history only";
    }

    async Task SendExit(string name,Uri hook,CancellationToken token)
    {
        var sender=Discord.Live;
#if DEBUG
        sender=overlay?.TestDelivery ?? sender;
#endif
        try
        {
            bool sent=await sender.SendForClient(new(hook,null),$"[{name}] Player window no longer detected.",
                ()=>!closed && destination==hook && !token.IsCancellationRequested,token);
            if (!token.IsCancellationRequested) Record(name,sent?"Discord":"Error",sent?"Window alert delivered":"Window alert rate limited");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { if (!closed) Record(name,"Error","Discord delivery failed"); }
    }

    internal void WriteCsv(TextWriter writer)
    {
        writer.WriteLine("AgeSeconds,Client,PID,CPUPercent,WorkingSetBytes,PrivateBytes,GPUPercent,DedicatedBytes,SharedBytes,SystemCPUPercent,SystemRAMPercent,SystemGPUPercent");
        var now=history.Last().Time;
        foreach (var sample in Range(now))
            foreach (var r in sample.Rows)
                writer.WriteLine(FormattableString.Invariant($"{(now-sample.Time)/1000d:F1},\"{r.Name}\",{r.Pid},{r.Cpu:F2},{r.Bytes},{r.Private},{r.Gpu?.Busy:F2},{r.Gpu?.Dedicated},{r.Gpu?.Shared},{sample.Cpu:F2},{sample.MemoryPercent:F2},{sample.Gpu?.Busy:F2}"));
    }

    void Export(object sender,RoutedEventArgs e)
    {
        if (history.Count==0) return;
        var dialog=new Microsoft.Win32.SaveFileDialog {
            Filter="CSV files|*.csv", FileName=$"RobloxTools-{minutes}min-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            Title="Export resource samples"
        };
        if (dialog.ShowDialog(Window.GetWindow(this))!=true) return;
        try
        {
            using (var output=new StreamWriter(dialog.FileName,false,new UTF8Encoding(true))) WriteCsv(output);
            Record("Resources","Export",$"Saved {minutes} min sample range to CSV");
        }
        catch (Exception) { Record("Resources","Error","Could not write CSV file"); }
    }
}
