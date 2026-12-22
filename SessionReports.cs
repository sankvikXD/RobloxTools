using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobloxTools;

// Construct reports only from numeric samples and generated client labels.
// No screenshot, OCR text, account details or process IDs enter this renderer.
internal sealed record ReportLine(string Client,string Value,string Net,string Hour,decimal[] Points);
internal sealed record SessionReport(string Header,string Usage,decimal[] Cpu,ReportLine[] Lines)
{
    internal static SessionReport Create(ResourceSample sample,IReadOnlyList<OverlayClient> clients,
        TimeSpan elapsed,decimal[] cpu)
    {
        var watching=clients.Where(c=>c.Running).ToArray();
        var rows=sample.Rows.Where(r=>r.Player).ToArray();
        string ram=rows.Length==0 || rows.Any(r=>r.Bytes==null) ? "—" : ResourcePage.MB(rows.Sum(r=>r.Bytes!.Value));
        string header=$"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}  ·  {clients.Count} windows  ·  {watching.Count(c=>!c.Paused)} monitoring";
        string usage=$"CPU {ResourcePage.Percent(sample.Cpu)}   ·   RAM {ResourcePage.Percent(sample.MemoryPercent)}   ·   Player RAM {ram}";
        var lines=new List<ReportLine>();
        foreach (var client in watching)
        for (int i=0;i<client.Regions.Count;i++)
        {
            if (client.Regions[i].Tracker is not {} tracker) continue;
            bool available=tracker.Current!=null;
            string state=client.Paused ? "Paused" : tracker.Invalid || tracker.Confirming ? "Pending" : "";
            lines.Add(new($"{client.Name}   /   R{i+1}",
                state!="" ? state : available ? NumberTracker.Compact(tracker.Current!.Value) : "—",
                available ? NumberTracker.Compact(tracker.Net) : "—", tracker.RateLabel(3600), tracker.Samples.ToArray()));
        }
        return new(header,usage,cpu,lines.ToArray());
    }

    internal int Pages=>Math.Max(1,(Lines.Length+7)/8);
    internal string Message(int page)
    {
        var values=Lines.Skip(page*8).Take(8).Select(l=>$"{l.Client} · Net {l.Net} · {l.Hour}/h");
        string suffix=Pages>1 ? $" ({page+1}/{Pages})" : "";
        return string.Join("\n",new[] {"**RobloxTools · Session report**"+suffix,Header,Usage}.Concat(values));
    }

    internal BitmapSource Draw(int page)
    {
        var rows=Lines.Skip(page*8).Take(8).ToArray();
        int height=288+Math.Max(1,rows.Length)*72;
        var visual=new DrawingVisual();
        using (var d=visual.RenderOpen())
        {
            var accent=new SolidColorBrush(Color.FromRgb(153,229,206));
            var muted=new SolidColorBrush(Color.FromRgb(175,186,202));
            var panel=new SolidColorBrush(Color.FromRgb(39,44,52));
            void Text(string text,int x,int y,int size,Brush ink,bool bold=false)
            {
                var type=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,
                    bold ? FontWeights.SemiBold : FontWeights.Normal,FontStretches.Normal);
                d.DrawText(new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    type,size,ink,1),new Point(x,y));
            }
            void Graph(decimal[] data,double x,double y,double w,double h,bool system=false)
            {
                if (data.Length==0) return;
                decimal low=system ? 0 : data.Min(),high=system ? 100 : data.Max();
                var pen=new Pen(accent,3) { LineJoin=PenLineJoin.Round };
                Point At(int i)=>new(x+i*w/Math.Max(1,data.Length-1),
                    y+h*(low==high ? .5 : (double)((high-data[i])/(high-low))));
                for (int i=1;i<data.Length;i++) d.DrawLine(pen,At(i-1),At(i));
                d.DrawEllipse(accent,null,At(data.Length-1),4,4);
            }
            d.DrawRectangle(new SolidColorBrush(Color.FromRgb(26,29,35)),null,new Rect(0,0,920,height));
            Text("RobloxTools   /   Session",28,20,28,Brushes.White,true);
            Text(Header,430,27,20,muted);
            Text(Usage,28,76,24,accent,true);
            d.DrawRoundedRectangle(panel,null,new Rect(26,126,868,72),10,10);
            Text("CPU",44,147,21,muted,true);
            Graph(Cpu,120,136,748,52,true);
            Text("Counter",30,218,19,muted);
            Text("Current",231,218,19,muted);
            Text("Net",409,218,19,muted);
            Text("Per hour",578,218,19,muted);
            Text("Trend",765,218,19,muted);
            if (rows.Length==0) Text("No number regions are running.",30,266,23,muted);
            for (int i=0;i<rows.Length;i++)
            {
                int y=254+i*72;
                var r=rows[i];
                d.DrawRoundedRectangle(panel,null,new Rect(26,y,868,62),9,9);
                Text(r.Client,40,y+16,20,Brushes.White,true);
                Text(r.Value,231,y+16,21,Brushes.White);
                Text(r.Net,409,y+16,21,accent,true);
                Text(r.Hour,578,y+16,21,Brushes.White);
                Graph(r.Points,742,y+12,130,38);
            }
            Text("Recent trends   ·   Up to 120 samples per line",28,height-34,17,muted);
        }
        var result=new RenderTargetBitmap(920,height,96,96,PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}

public partial class SessionPage
{
    readonly Queue<decimal> cpuHistory=[];
    ResourceSample? latest;
    CancellationTokenSource? schedule;
    long intervalMs,due;
    bool sending;
    internal bool Scheduled=>schedule!=null;

    internal void OpenReports(object sender,RoutedEventArgs e)
    {
        Summary.Visibility=Visibility.Collapsed;
        ReportsPanel.Visibility=Visibility.Visible;
        if (ReportNote.Text.Length==0) ReportNote.Text="Choose 1–1440 minutes. The first report is sent after one interval.";
        PreviewReport(sender,e);
    }

    void PreviewReport(object sender,RoutedEventArgs e)
    {
        ReportImages.Children.Clear();
        if (latest==null) { PreviewStatus.Text="Waiting for readings"; return; }
        var report=SessionReport.Create(latest,overlay.Clients,elapsed.Elapsed,cpuHistory.ToArray());
        for (int i=0;i<report.Pages;i++)
            ReportImages.Children.Add(new Image { Source=report.Draw(i),Stretch=Stretch.Uniform,Margin=new(0,0,0,6) });
        PreviewStatus.Text=$"{DateTime.Now:HH:mm:ss} · {report.Pages} image(s)";
    }

    CancellationTokenSource? testSend;

    internal async void SendTest(object sender,RoutedEventArgs e)
    {
        if (sending || lifetime.IsCancellationRequested) return;
        var hook=Discord.Parse(overlay.Hook.Password);
        if (overlay.UseDiscord.IsChecked!=true || hook==null)
        { ReportNote.Text="Enable Use webhook in Overlay → Discord and enter a valid Discord webhook."; return; }
        if (latest==null) { ReportNote.Text="Waiting for resource readings. Try again shortly."; return; }
        using var request=new CancellationTokenSource();
        testSend=request;
        overlay.RequestReportKey(true);
        try
        {
            var report=SessionReport.Create(latest,overlay.Clients,elapsed.Elapsed,cpuHistory.ToArray());
            await SendReport(report,hook,request.Token,true);
        }
        finally
        {
            testSend=null;
            if (!Scheduled) overlay.RequestReportKey(false);
        }
    }

    internal void ToggleReports(object sender,RoutedEventArgs e)
    {
        if (Scheduled) { StopReports(); return; }
        if (!int.TryParse(ReportMinutes.Text,out int minutes) || minutes is <1 or >1440)
        { ReportNote.Text="Enter an interval of 1–1440 minutes."; return; }
        if (overlay.UseDiscord.IsChecked!=true || Discord.Parse(overlay.Hook.Password)==null)
        { ReportNote.Text="Enable Use webhook in Overlay → Discord and enter a valid Discord webhook."; return; }
        schedule=new();
        intervalMs=minutes*60000L;
        due=Environment.TickCount64+intervalMs;
        ScheduleButton.Content="Stop reports";
        ReportsButton.Content="Reports · On";
        ReportMinutes.IsEnabled=false;
        bool key=overlay.RequestReportKey(true);
        ReportNote.Text=$"First report at {DateTime.Now.AddMinutes(minutes):HH:mm}. Skips intervals without Player windows."+
            (key ? "" : " F8 unavailable.");
    }

    internal void StopReports()
    {
        if (testSend!=null)
        {
            testSend.Cancel();
            ReportNote.Text="Test canceled.";
        }
        if (schedule==null) return;
        var prior=schedule;
        schedule=null;
        prior.Cancel();
        prior.Dispose();
        overlay.RequestReportKey(false);
        ReportsButton.Content="Reports";
        ScheduleButton.Content="Start reports";
        ReportMinutes.IsEnabled=true;
        ReportNote.Text="Reports stopped.";
    }

    internal void ReportTick(ResourceSample sample)
    {
        latest=sample;
        if (sample.Cpu is double cpu && double.IsFinite(cpu))
        {
            cpuHistory.Enqueue((decimal)Math.Clamp(cpu,0,100));
            if (cpuHistory.Count>120) cpuHistory.Dequeue();
        }
        if (schedule==null || sending || sample.Time<due) return;
        due=sample.Time+intervalMs;
        if (overlay.Clients.Count==0)
        { ReportNote.Text="No Player windows. Waiting for the next interval."; return; }
        var hook=Discord.Parse(overlay.Hook.Password);
        if (overlay.UseDiscord.IsChecked!=true || hook==null) { StopReports(); return; }
        var report=SessionReport.Create(sample,overlay.Clients,elapsed.Elapsed,cpuHistory.ToArray());
        _=SendReport(report,hook,schedule.Token);
    }

    async Task SendReport(SessionReport report,Uri hook,CancellationToken token,bool test=false)
    {
        sending=true;
        TestReportButton.IsEnabled=false;
        try
        {
            ReportNote.Text=test ? "Sending test…" : "Sending report…";
            for (int i=0;i<report.Pages;i++)
            {
                token.ThrowIfCancellationRequested();
                var image=report.Draw(i);
                var jpeg=await Task.Run(()=>MatchEntry.Encode(image),token);
                bool Valid()=>!token.IsCancellationRequested && overlay.UseDiscord.IsChecked==true &&
                    Discord.Parse(overlay.Hook.Password)==hook;
                if (!await overlay.Sender.SendForClient(new(hook,null),(test ? "[TEST] " : "")+report.Message(i),Valid,token,jpeg,"session.jpg"))
                {
                    if (!token.IsCancellationRequested) ReportNote.Text=test ? "Rate limited. Try the test again later." : "Rate limited. Waiting for the next interval.";
                    return;
                }
            }
            if (!token.IsCancellationRequested) ReportNote.Text=test ? $"Test sent at {DateTime.Now:HH:mm:ss}." : $"Sent at {DateTime.Now:HH:mm} · next in {intervalMs/60000} min.";
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (test) { ReportNote.Text="Test failed. Check the webhook and connection."; return; }
            StopReports();
            ReportNote.Text="Report failed. Check the webhook and connection, then restart reports.";
        }
        finally { sending=false; TestReportButton.IsEnabled=true; }
    }
}
