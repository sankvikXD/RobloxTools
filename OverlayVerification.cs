#if DEBUG
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobloxTools;

internal static class OverlayVerification
{
    internal sealed class Mailbox : HttpMessageHandler
    {
        public HttpStatusCode Status=HttpStatusCode.OK;
        public readonly List<byte[]> Images=[];
        public readonly List<(Uri Hook, string Text, JsonElement Mentions)> Posts = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            var payload=req.Content!;
            if (payload is MultipartFormDataContent parts)
            {
                payload=parts.First();
                var photo=parts.Last();
                if (photo.Headers.ContentType?.MediaType!="image/jpeg" ||
                    photo.Headers.ContentDisposition?.Name?.Trim('"')!="files[0]") throw new Exception("upload fields");
                Images.Add(await photo.ReadAsByteArrayAsync(token));
            }
            using var json = JsonDocument.Parse(await payload.ReadAsStringAsync(token));
            Posts.Add((req.RequestUri!,json.RootElement.GetProperty("content").GetString()!,
                json.RootElement.GetProperty("allowed_mentions").Clone()));
            return new HttpResponseMessage(Status);
        }
    }

    // Benchmark only windows created by this process. No network or saved profiles.
    internal static async Task Benchmark(string dir)
    {
        using var self = Process.GetCurrentProcess();
        using var http = new HttpClient(new Mailbox());
        var discord = new Discord(http);
        var destination = new DiscordTarget(new Uri("https://example.invalid"),null);
        var areas = new[]{new Int32Rect(10,10,1860,651),new Int32Rect(10,10,1599,616)};
        var windows = new List<Window>();
        var clients = new List<OverlayClient>();
        var running = new List<Task>();
        var samples = new List<long>();
        var scans = new int[2];
        var misses = 0;
        var log = Path.Combine(dir,"benchmark.txt");
        File.WriteAllText(log,"");
        try
        {
            for (int i=0;i<2;i++)
            {
                var win = new Window {
                    Title="OCR benchmark", ShowActivated=false, WindowStyle=WindowStyle.None,
                    ResizeMode=ResizeMode.NoResize, Width=1280, Height=500, Background=Brushes.White,
                    Content = new TextBlock { Text="TEST 12345", FontFamily=new FontFamily("Arial"), FontSize=42,
                        Foreground=Brushes.Black, VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center }
                };
                windows.Add(win);
                win.Show();
                var dpi = VisualTreeHelper.GetDpi(win);
                win.Width = 1900/dpi.DpiScaleX;
                win.Height = 720/dpi.DpiScaleY;
                await Task.Delay(250);
                var game = new GameWindow(new WindowInteropHelper(win).Handle,Environment.ProcessId);
                using var capture = new GameCapture(game);
                var image = await capture.Read(areas[i],default);
                var client = new OverlayClient(i+1,game);
                client.SetArea(capture.Width,capture.Height,areas[i],image,"");
                client.SetStorage(true,false);
                clients.Add(client);
            }
            foreach(var client in clients)
            {
                var engine=Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
                running.Add(client.Run(discord,destination.Hook,engine,[new("12345")]));
            }
            var clock = Stopwatch.StartNew();
            long allocated = 0, start=0;
            int count=0, gen2=0, tick=0;
            TimeSpan cpu = default;
            while (scans.Min()<16 && clock.Elapsed.TotalSeconds<55)
            {
                foreach (var win in windows)
                    win.Background = new SolidColorBrush(Color.FromRgb((byte)(210+tick%45),240,245));
                tick++;
                await Task.Delay(100);
                if (running.Any(t=>t.IsCompleted)) throw new Exception(string.Join(", ",clients.Select(c=>c.Error)));
                for (int i=0;i<clients.Count;i++)
                {
                    if (clients[i].ScanCount>scans[i] && !clients[i].Text.Contains("12345")) misses++;
                    scans[i]=clients[i].ScanCount;
                }
                if (scans.Min()<3) continue;
                self.Refresh();
                if (start==0)
                {
                    start=clock.ElapsedMilliseconds;
                    count=scans.Sum();
                    allocated=GC.GetTotalAllocatedBytes(true);
                    gen2=GC.CollectionCount(2);
                    cpu=self.TotalProcessorTime;
                }
                samples.Add(self.WorkingSet64);
            }
            int n=scans.Sum()-count;
            if (n<=0 || scans.Min()<16) throw new Exception("Insufficient OCR samples");
            File.AppendAllText(log,FormattableString.Invariant($"scans={n} misses={misses} avgWS_MiB={samples.Average()/1048576:F1} peakWS_MiB={samples.Max()/1048576d:F1} allocated_MiB={(GC.GetTotalAllocatedBytes(true)-allocated)/1048576d:F2} gen2={GC.CollectionCount(2)-gen2} cpuMs={(self.TotalProcessorTime-cpu).TotalMilliseconds:F0} wallMs={clock.ElapsedMilliseconds-start}"));
            if (misses!=0) throw new Exception("Unexpected missed phrase");
            File.AppendAllText(log,$" nativeCrop={clients.All(c=>c.NativeCrop)}");
        }
        finally
        {
            foreach(var c in clients) c.Stop();
            await Task.WhenAll(running);
            foreach(var win in windows) win.Close();
        }
    }

    public static async Task TestPings(Uri hook)
    {
        const string id = "123456789012345678";
        const string alert = "[Client 1] @everyone <@987654321098765432> <@&987654321098765432>";
        foreach (var invalid in new[] { "@everyone", "@here", "role:", "123", "18446744073709551616", id+" "+id, "<@"+id })
            if (DiscordPing.TryParse(invalid,out _)) throw new Exception("Invalid ping accepted");
        var fake = new Mailbox();
        using var http = new HttpClient(fake);
        var discord = new Discord(http);
        foreach (var (input, prefix, users, roles) in new[] {
            ("", "", "", ""), ("  ", "", "", ""),
            (id, $"<@{id}> ", id, ""), ($"<@{id}>", $"<@{id}> ", id, ""), ($"<@!{id}>", $"<@{id}> ", id, ""),
            ($" role: {id} ", $"<@&{id}> ", "", id), ($"<@&{id}>", $"<@&{id}> ", "", id) })
        {
            if (!DiscordPing.TryParse(input,out var ping)) throw new Exception("Valid ping rejected");
            await discord.Send(new DiscordTarget(hook,ping),alert,default);
            var post = fake.Posts.Last();
            string Allowed(string key) => string.Join(",",post.Mentions.GetProperty(key).EnumerateArray().Select(v=>v.GetString()));
            if (post.Text != prefix+alert || post.Mentions.GetProperty("parse").GetArrayLength()!=0 ||
                Allowed("users")!=users || Allowed("roles")!=roles) throw new Exception("Incorrect Discord mention");
        }
    }

    static async Task WaitFor(Func<bool> ready, string message)
    {
        for (int i = 0; i < 80; i++)
        {
            if (ready()) return;
            await Task.Delay(100);
        }
        throw new Exception(message);
    }

    public static void Preview(OverlayPage page, BitmapSource sample)
    {
        GameWindow a = new(101,4212), b = new(102,8256), c = new(103,9704);
        page.Sync([a,b,c]);
        var clients = page.ClientList.Items.Cast<OverlayClient>().ToArray();
        foreach (var client in clients.Take(2))
            client.SetArea(800,600,new Int32Rect(20,40,420,120),sample,"TEST 12345");
        page.Sync([c,b,a,b]);
        if (page.ClientList.Items.Count != 3 || page.ClientList.SelectedItem != clients[0] ||
            clients[1].Name != "Client 2" || clients[1].Window != b) throw new Exception("client identity changed");
        page.WatchText.Text = "12345";
        if (page.MatchLabel.Text != "Match found") throw new Exception("match preview");
        page.WatchText.Text = "not present";
        if (page.MatchLabel.Text != "No match") throw new Exception("negative match preview");
        page.WatchText.Text = "12345";
    }

    public static async Task Concurrent(MainWindow main)
    {
        var page = main.Overlay;
        var fake = new Mailbox();
        using var http = new HttpClient(fake);
        page.TestDelivery = new Discord(http);
        page.Hook.Password = "https://discord.com/api/webhooks/123456789098765432/" + new string('a',64);
        var wins = new List<Window>();
        try
        {
            var targets = new List<GameWindow>();
            for (int index=0; index<2; index++)
            {
                var win = new Window {
                    Width=460, Height=180, Title="RobloxTools test", Background=Brushes.White,
                    Content = new TextBlock { Text="TEST 67890", FontFamily=new FontFamily("Arial"), FontSize=48,
                        Foreground=Brushes.Black, VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center }
                };
                wins.Add(win);
                win.Show();
                targets.Add(new GameWindow(new WindowInteropHelper(win).Handle,Environment.ProcessId));
            }
            await Task.Delay(400);
            page.Sync(targets);
            var pair = page.ClientList.Items.Cast<OverlayClient>().ToArray();
            foreach (var item in pair)
            {
                using var capture = new GameCapture(item.Window);
                var rect = new Int32Rect(10,42,capture.Width-20,capture.Height-50);
                var crop = await capture.Read(rect,default);
                item.SetArea(capture.Width,capture.Height,rect,crop,"");
            }
            page.Sync(targets);
            page.WatchText.Text = "   ";
            page.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (pair.Any(c=>c.Running) || !page.WatchText.IsEnabled) throw new Exception("empty watch text");
            page.WatchText.Text = "12345";
            page.Ping.Text = "@everyone";
            page.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (pair.Any(c=>c.Running) || page.PingType.Text!="Invalid ID") throw new Exception("invalid ping");
            page.Ping.Text = "role:123456789012345678";
            if (page.PingType.Text!="Role") throw new Exception("role preview");
            page.Ping.Text = "123456789012345678";
            page.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (page.Ping.IsEnabled || page.PingType.Text!="User") throw new Exception("shared ping not locked");
            await WaitFor(()=>pair.All(c=>c.Text.Contains("67890")), "nonmatching OCR");
            await WaitFor(()=>pair.All(c=>c.Skipped>0),"Eco mode did not skip unchanged regions");
            if (pair[0].Preview == null || pair[1].Preview != null) throw new Exception("selected preview only");
            main.PageClick(main.ResourcesTab,new RoutedEventArgs());
            await WaitFor(()=>pair.All(c=>c.Preview == null),"drop background previews");
            main.PageClick(main.OverlayTab,new RoutedEventArgs());
            await WaitFor(()=>pair[0].Preview!=null,"restore preview on static frame");
            if (fake.Posts.Count!=0 || page.WatchText.IsEnabled) throw new Exception("nonmatching text must not be sent");
            foreach (var win in wins) ((TextBlock)win.Content).Text="TEST 12345";
            await WaitFor(() => fake.Posts.Count >= 2, "Two window OCR: " + string.Join(" ",pair.Select(c=>c.State+c.Error)));
            ((TextBlock)wins[1].Content).Text="NEXT 12345";
            await WaitFor(()=>pair[1].Text.Contains("NEXT",StringComparison.OrdinalIgnoreCase), "changed context");
            if (fake.Posts.Count!=2 || fake.Posts.Select(p=>p.Hook).Distinct().Count()!=1 ||
                pair.Any(c=>!fake.Posts.Any(p=>p.Text == $"<@123456789012345678> [{c.Name}] 12345")))
                throw new Exception("One shared hook, independent deduplication and prefixes");
            wins[0].WindowState = WindowState.Minimized;
            await WaitFor(()=>pair[0].Paused && !pair[1].Paused,"independent minimize");
            wins[0].WindowState = WindowState.Normal;
            await WaitFor(()=>!pair[0].Paused && pair[0].Running,"resume on restore");
            await Task.Delay(1500);
            if (fake.Posts.Count != 2) throw new Exception("restore duplicate");
            wins[0].Close();
            page.Sync([targets[1]]);
            if (pair[0].Attached || !pair[1].Running) throw new Exception("auto detach");
            ((TextBlock)wins[1].Content).Text="TEST 67890";
            await WaitFor(()=>pair[1].Text.Contains("67890"), "target disappeared");
            await Task.Delay(1600);
            if (fake.Posts.Count!=2) throw new Exception("alert leaked unrelated text");
            ((TextBlock)wins[1].Content).Text="TEST 12345";
            await WaitFor(()=>fake.Posts.Count==3, "alert again after reappearance");
            if(fake.Posts[2].Text!="<@123456789012345678> [Client 2] 12345") throw new Exception("second client alert");
            bool handled=false;
            page.Messages(0,0x312,807,0,ref handled);
            await WaitFor(()=>!pair[1].Running && page.Hook.IsEnabled && page.WatchText.IsEnabled && page.Ping.IsEnabled && handled,"F8 stop all");
            page.Ping.Clear();
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>fake.Posts.Count==4,"no ping after clearing the field");
            if (fake.Posts[3].Text!="[Client 2] 12345") throw new Exception("previous ping persisted");
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>!pair[1].Running && page.Ping.IsEnabled,"single stop");
            if (!pair[1].Attached) throw new Exception("stop should keep selection");
            page.EditRules(page,new());
            page.PresetPlace.Text="987";
            page.SavePreset(page,new());
            page.ApplyRules(page,new());
            var original=pair[1].Area;
            pair[1].Detach();
            page.EditRules(page,new());
            page.PresetPlace.Text="987";
            page.LoadPreset(page,new());
            page.RestoreArea.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>page.RulesPanel.IsEnabled && pair[1].Area==original,"restore region");
            page.PresetPlace.Text="123";
            page.LoadPreset(page,new());
            page.ApplyRules(page,new());
            ((TextBlock)wins[1].Content).Text="Bonus 12345";
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>fake.Posts.Count==6,"two rule alerts");
            await Task.Delay(1300);
            if (fake.Posts.Count!=6 || fake.Posts[4].Text!="[Client 2] Round complete" ||
                fake.Posts[5].Text!="<@&123456789012345678> [Client 2] Bonus unlocked") throw new Exception("independent rules");
            main.PageClick(main.SessionTab,new());
            if (main.Session.Alerts.Text!="6" || page.History.Count!=2) throw new Exception("session totals");
            main.Session.ResetStats(main,new());
            if (page.History.Count!=1 || main.Session.Alerts.Text!="0" || !pair[1].Stats.Clock.IsRunning) throw new Exception("reset stats");
            main.PageClick(main.OverlayTab,new());
            page.Stop();
            await WaitFor(()=>!pair[1].Running,"stop rules");
            var c=pair[1];
            var smaller=new Int32Rect(original.X+10,original.Y,original.Width-20,original.Height);
            var counter=new TrackedRegion(smaller,c.Preview,"",true);
            c.ReplaceRegions(c.Width,c.Height,[new(original,c.Preview,"",false),counter,
                new(smaller,c.Preview,"",false)]);
            page.EditRules(page,new());
            page.ClearRules(page,new());
            page.WatchText.Text="12345";
            page.UseDiscord.IsChecked=false;
            page.Desktop.IsChecked=true;
            page.KeepImages.IsChecked=true;
            var desktop=new List<string>();
            page.DesktopNotify=desktop.Add;
            page.ClearAlerts(page,new());
            main.PageClick(main.ResourcesTab,new());
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>desktop.Count==2 && counter.Tracker!.Current==12345,"multiple regions, local alerts and earnings");
            if (fake.Posts.Count!=6 || c.Preview!=null || page.Matches.Items.Count!=2) throw new Exception("local alert privacy");
            var crops=page.Matches.Items.Cast<MatchEntry>().ToArray();
            if (crops[0].Decode()?.PixelWidth!=smaller.Width || crops[1].Decode()?.PixelWidth!=original.Width ||
                !crops[0].Message.Contains("Region 3")) throw new Exception("wrong match crop");
            ((TextBlock)wins[1].Content).Text="Bonus 12789";
            await WaitFor(()=>counter.Tracker!.Net==444,"numeric change");
            ((TextBlock)wins[1].Content).Text="Bonus 67890";
            await WaitFor(()=>counter.Tracker!.Confirming,"suspicious change held");
            if (counter.Tracker!.Net!=444) throw new Exception("unconfirmed change counted");
            await WaitFor(()=>counter.Tracker.Current==67890,"Eco must recheck an unchanged candidate");
            page.Stop();
            await WaitFor(()=>!c.Running,"multiple region stop");
            main.PageClick(main.OverlayTab,new());
            page.UseDiscord.IsChecked=true;
            page.UploadImages.IsChecked=true;
            page.KeepImages.IsChecked=false;
            page.ClearAlerts(page,new());
            ((TextBlock)wins[1].Content).Text="Bonus 12345";
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>fake.Images.Count==2,"multipart images");
            if (page.Matches.Items.Cast<MatchEntry>().Any(m=>m.Image!=null) || fake.Posts.Count!=8)
                throw new Exception("independent image options");
            page.Stop();
            await WaitFor(()=>!c.Running,"stop uploads");
            page.UploadImages.IsChecked=false;
            fake.Status=HttpStatusCode.Forbidden;
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>c.Error.Contains("Discord paused") && counter.Tracker!.Current==12345,"webhook failure isolation");
            if (!c.Running) throw new Exception("client stopped on webhook failure");
            page.Stop();
            await WaitFor(()=>!c.Running,"stop after offline fallback");
            page.WatchText.Clear();
            c.ReplaceRegions(c.Width,c.Height,[new(original,c.Preview,"",true)]);
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>c.Regions[0].Tracker!.Current==12345,"counter only");
            page.Stop();
            await WaitFor(()=>!c.Running,"counter only stop");
            fake.Status=HttpStatusCode.OK;
            c.Regions[0].Tracker!.Rule=new(12000);
            int priorPosts=fake.Posts.Count;
            page.StartAttached();
            await WaitFor(()=>fake.Posts.Count==priorPosts+1,"number trigger delivery");
            if (!fake.Posts.Last().Text.Contains("Target reached") || fake.Images.Count!=2) throw new Exception("number privacy");
            main.Session.ReportMinutes.Text="1";
            main.Session.ToggleReports(page,new());
            if (!main.Session.Scheduled) throw new Exception("schedule enable");
            var sample=new ResourceSample(Environment.TickCount64,12,100,40,[]);
            main.Session.ReportTick(sample);
            if (fake.Posts.Count!=priorPosts+1) throw new Exception("premature report");
            main.Session.ReportTick(sample with { Time=sample.Time+61000 });
            await WaitFor(()=>fake.Posts.Count==priorPosts+2,"scheduled report");
            var last=fake.Posts.Last();
            if (fake.Images.Count!=3 || !last.Text.Contains("Session report") || !last.Text.Contains("Net") ||
                last.Text.Contains("Bonus") || last.Mentions.GetProperty("users").GetArrayLength()>0)
                throw new Exception("report content");
            handled=false;
            page.Messages(0,0x312,807,0,ref handled);
            await WaitFor(()=>handled && !c.Running && !main.Session.Scheduled,"F8 stops reports");
            main.Session.ReportTick(sample with { Time=sample.Time+130000 });
            if (fake.Posts.Count!=priorPosts+2) throw new Exception("stopped report");
            main.Session.TestReportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>main.Session.TestReportButton.IsEnabled && fake.Posts.Count==priorPosts+3,"manual report");
            if (main.Session.Scheduled || !fake.Posts.Last().Text.StartsWith("[TEST]") || fake.Images.Count!=4)
                throw new Exception("one-off report");
            main.Place.Text="123";
            var desk=main.CaptureWorkspace();
            c.Detach();
            wins[1].Width+=40;
            await Task.Delay(350);
            var originalPing=page.Ping.Text;
            if (await page.RestoreSlots(desk with {Ping="123"},layoutOnly:true)!=1 || c.Attached || page.Ping.Text!=originalPing)
                throw new Exception("layout only changed monitoring");
            wins[1].Width+=40;
            await Task.Delay(350);
            if (await page.RestoreSlots(desk)!=1 || c.Regions[0].Tracker?.Rule.Target!=12000 || c.Running)
                throw new Exception("workspace layout and OCR restore");
            wins[1].Width += 80;
            await Task.Delay(350);
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>!pair[1].Attached && pair[1].Error.Contains("resized"), "resize requires reattachment");
            if (!PlayerLayout.Arrange(targets[1].Handle,[targets[1]],"Grid").Contains("1 of 1")) throw new Exception("tile test window");
        }
        finally
        {
            page.Stop();
            page.Sync([]);
            page.Hook.Clear();
            page.TestDelivery = null;
            foreach (var win in wins.Where(w=>w.IsVisible)) win.Close();
        }
    }
}
#endif
