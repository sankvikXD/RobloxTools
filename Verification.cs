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
using Windows.Media.Ocr;
using Microsoft.Web.WebView2.Core;

namespace RobloxTools;

internal static class Verification
{
    static void Check(bool test, string what)
    {
        if (!test) throw new Exception(what);
    }

    static void CheckAutoTrim(string dir)
    {
        var tracker = new TrimTracker();
        const long mb = 1L << 20;
        var row = new ProcessReading("Client 1",int.MaxValue,"Open",4,1700*mb,12);
        ProcessReading? Tick(int second,ProcessReading reading) =>
            tracker.Observe(new(second*1000L,null,0,0,[reading]));
        Check(Tick(0,row)==null && Tick(2,row)==null && Tick(4,row)==null,"default off");
        tracker.Configure(1500*mb);
        var other = row with { Created = 13 };
        for(int i=6;i<60;i+=2) Check(Tick(i,row)==null,"startup protection");
        Check(Tick(60,row)==null && Tick(62,row)==null && Tick(64,row with { Bytes=1400*mb })==null,"transient spike");
        for(int i=66;i<82;i+=2) Check(Tick(i,row)==null,"rapid growth protection");
        Check(Tick(82,row)==null && Tick(84,row)==null && Tick(86,row)==row,"three high readings");
        tracker.Complete(row,86000,new("OK",1700*mb,360*mb),true);
        Check(Tick(88,row)==null && Tick(90,row)==null && Tick(92,row)==null,"cooldown");
        Check(Tick(94,other)==null && tracker.Get(other)?.Count==0,"PID reuse");
        Tick(144,row);
        Check(tracker.Get(row)?.Minute==null,"no early measurement");
        Tick(146,row with {Bytes=920*mb});
        Check(tracker.Get(row)?.Minute==920*mb,"one-minute reading");
        Check(Tick(206,row)==null && Tick(208,row)==null && Tick(210,row)==row,"cooldown rearm");
        tracker.Complete(row,210000,new("Denied"),true);
        Check(Tick(270,row)==null && Tick(272,row)==null && Tick(274,row)==null,"pause on failure");
        tracker.Configure(0);
        var adaptive = new TrimTracker { Cooldown = 60 };
        adaptive.Configure(1500*mb);
        ProcessReading? Pair(int t) => adaptive.Observe(new(t*1000L,null,0,0,[row,other]));
        Pair(0); Pair(60); Pair(62);
        Check(Pair(64)==row,"first ready client");
        adaptive.Complete(row,64000,new("OK",1700*mb,360*mb),true);
        Check(Pair(66)==null && Pair(68)==null && Pair(70)==null && Pair(74)==null && Pair(76)==other,"stagger trims");
        adaptive.Complete(other,76000,new("denied"),true);
        Pair(124); Pair(126);
        Check(Pair(128)==null && adaptive.Get(row)?.QuickReturns==1,"back off after rapid return");
        Pair(184); Pair(186);
        Check(Pair(188)==row,"extended cooldown expires");
        adaptive.Complete(row,188000,new("OK",1700*mb,380*mb),true);
        Pair(248); Pair(410); Pair(412);
        Check(Pair(414)==null && adaptive.Get(row)?.AutoPaused==true,"two quick returns pause client");
        adaptive.Configure(0);
        Check(adaptive.Get(row)?.AutoPaused==false,"manual reset of auto protection");
        var folder = Directory.CreateDirectory(Path.Combine(dir,"settings")).FullName;
        File.WriteAllLines(Path.Combine(folder,"resources.txt"),["on","4096"]);
        var view = new ResourcePage();
        view.Connect(new OverlayPage(),folder);
        Check(view.Eco.IsChecked==true && view.Budget.Text=="4096" && view.Auto.IsChecked==false,"legacy settings");
        view.Interval.Text="59";
        Check(!view.Auto.IsEnabled,"cooldown validation");
        view.Interval.Text="180";
        view.TriggerMB.Text="1800";
        view.Auto.IsChecked=true;
        view.Save();
        var restored = new ResourcePage();
        restored.Connect(new OverlayPage(),folder);
        Check(restored.Trims.Threshold==1800*mb && restored.Trims.Cooldown==180,"restore Auto Trim");
        restored.Auto.IsChecked=false;
        Check(restored.Trims.Threshold==0,"stop Auto Trim");
        restored.Save();
        var source = new OverlayPage();
        source.Sync([new GameWindow(999,row.Pid)]);
        var hidden = new ResourcePage { Visibility = Visibility.Collapsed };
        hidden.Connect(source,null);
        int calls = 0;
        hidden.TestRequest = (target,threshold) => {
            calls++;
            return target.Key == row.Key && threshold == 1500*mb ?
                new TrimResult("test",1700*mb,360*mb) : new TrimResult("unexpected");
        };
        hidden.Auto.IsChecked = true;
        long start = Environment.TickCount64-64000;
        for (int i=0;i<38;i++) hidden.Add(new(start+2000*i,0,0,0,[row]));
        Check(calls==1 && hidden.Trims.Get(row)?.Count==1,"one automatic request while tab hidden");
        hidden.Auto.IsChecked = false;
        hidden.Save();
    }

    static async Task TestReset(string dir, MainWindow window)
    {
        Check(PlayerReset.IsPlayer("RobloxPlayerBeta", null) && PlayerReset.IsPlayer("RobloxPlayer", null), "Player names");
        foreach (var other in new[] { "RobloxStudioBeta", "Bloxstrap", "RobloxTools", "Windows10Universal", "RobloxCrashHandler" })
            Check(!PlayerReset.IsPlayer(other, null), "Excluded process " + other);

        // The helper waits for input on our pipe. Only pass the two processes
        // we created to the close routine, never any user applications.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"findstr.exe"), "probe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
        };
        using var first = Process.Start(start)!;
        using var second = Process.Start(start)!;
        try
        {
            var targets = new[] { first, second }.Select(p => new PlayerReset.Target(p.Id, p.StartTime, p.ProcessName)).ToArray();
            var monitor = new ResourceSampler();
            var read = monitor.Read([new(1,new(0,first.Id)),new(2,new(1,first.Id))]);
            Check(read.Rows.Length == 2 && read.Rows[1].Bytes > 0,"read child working set and deduplicate");
            Check(ResourceSampler.Trim(read.Rows[1],new GameWindow(0,first.Id)).Message.Contains("changed"),"reject non-Player trim");
            Check(ResourceSampler.TestTrim(first,long.MaxValue).Skipped,"threshold rechecked immediately before trim");
            var trimmed = ResourceSampler.TestTrim(first);
            Check(trimmed.Before > 0 && trimmed.After.HasValue && !first.HasExited,"native trim on disposable helper");
            File.AppendAllText(Path.Combine(dir,"result.log"),trimmed.Message+Environment.NewLine);
            window.ShowReset(new PlayerReset.Snapshot(targets, 0));
            Check(window.Modal.Visibility == Visibility.Visible && !window.Confirm.IsDefault &&
                window.DialogText.Text.Contains("2 Roblox Player processes"), "reset confirmation");
            Render(window.Shell,(int)window.Width,(int)window.Height,Path.Combine(dir,"reset.png"));
            window.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(window.Modal.Visibility == Visibility.Collapsed && window.Pages.IsEnabled, "reset cancellation");
            await PlayerReset.CloseAsync([targets[0] with { Started = DateTime.MinValue }]);
            Check(!first.HasExited && !second.HasExited, "ignore a stale process ID");
            Check(await PlayerReset.CloseAsync(targets) == 0 && first.HasExited && second.HasExited, "reset background processes");
            Check(await PlayerReset.CloseAsync(targets) == 0, "already closed");
        }
        finally { first.StandardInput.Close(); second.StandardInput.Close(); }
    }
    sealed class FakeDiscord : HttpMessageHandler
    {
        public int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
            var root = json.RootElement;
            var mentions = root.GetProperty("allowed_mentions");
            Check(req.Method == HttpMethod.Post && root.GetProperty("content").GetString() == "Test message" &&
                mentions.GetProperty("parse").GetArrayLength() == 0 && mentions.GetProperty("users").GetArrayLength() == 0 &&
                mentions.GetProperty("roles").GetArrayLength() == 0, "no mention by default");
            Count++;
            return new HttpResponseMessage(Count == 1 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK);
        }
    }

    static BitmapSource Render(FrameworkElement element, int w, int h, string path)
    {
        var size = new Size(w,h);
        element.Measure(size);
        element.Arrange(new Rect(size));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
        return bitmap;
    }

    public static async Task Run(string dir)
    {
        Directory.CreateDirectory(dir);
        string log = Path.Combine(dir,"result.log");
        File.WriteAllText(Path.Combine(dir,"error.log"),"");
        File.WriteAllText(log,"Start\n");
        void Note(string message) => File.AppendAllText(log, message + "\n");
        var fake = new FakeDiscord();
        using var client = new HttpClient(fake);
        var discord = new Discord(client);
        var hook = Discord.Parse("https://discord.com/api/webhooks/123456789098765432/" + new string('a',64));
        Check(hook != null && Discord.Parse("https://evil.local/api/webhooks/1/x") == null, "URL");
        var watch = new TextWatch("  Test   message ");
        Check(!watch.ShouldAlert("Something else") && watch.ShouldAlert("round: TEST\nmessage!"), "watch phrase");
        await OverlayVerification.TestPings(hook!);
        Note("Optional Discord user and role mentions, blank and invalid input, recipient restrictions OK");
        var target = new DiscordTarget(hook!,null);
        Check(await discord.Send(target,watch.Phrase,default) > TimeSpan.Zero, "retry");
        Check(watch.ShouldAlert("Test message") && await discord.Send(target,watch.Phrase,default) == TimeSpan.Zero, "success");
        watch.Delivered();
        Check(!watch.ShouldAlert("TEST message 2") && !watch.ShouldAlert("") && !watch.ShouldAlert("Test message 3"), "ignore unrelated text and single OCR misses");
        Check(!watch.ShouldAlert("") && !watch.ShouldAlert("Gone") && watch.ShouldAlert("Test message"), "rearm");
        Check(new TextWatch("Раунд окончен").Matches("Игра: РАУНД\nокончен!"),"Cyrillic and whitespace");
        Check(!new TextWatch("a.b").Matches("axb"),"literal text");
        Check(MainWindow.GameUrl("https://www.roblox.com/games/123456/Test") == MainWindow.GameUrl("123456"),"game");
        Check(PlayerLauncher.ParsePlace(" ") == 0 && PlayerLauncher.ParsePlace("https://www.roblox.com/en-us/games/12345678901/example?x=y") == 12345678901, "player arguments");
        foreach (var invalid in new[] {"0","-app","42 --flag","https://example.com/games/123","123/test","42\""})
        {
            try { PlayerLauncher.ParsePlace(invalid); throw new Exception("Invalid Place ID accepted"); }
            catch (FormatException) { }
        }
        Check(!PlayerLauncher.VerifyPlayer(typeof(MainWindow).Assembly.Location), "invalid executable");
        Check(!ProfilePlay.IsGameLaunch("roblox://experiences/start?placeId=123") &&
            !ProfilePlay.IsGameLaunch("roblox-player:1+launchmode:App") &&
            !ProfilePlay.IsGameLaunch("roblox-player:1+launchmode:play+gameinfo:+test") &&
            ProfilePlay.IsGameLaunch("roblox-player:1+launchmode:play+gameinfo:test"), "profile routing");
        Check(ProfilePlay.IsGamePage("https://www.roblox.com/en-us/games/123/Foo",123)
            && !ProfilePlay.IsGamePage("https://www.roblox.com/games/1234",123)
            && !ProfilePlay.IsGamePage("https://www.roblox.com/games/start?placeId=123",123), "game page only");
        Note("Native player input validation OK");
        Note("Discord mock, rate limits, duplicates, game URL OK");
        var data = new ProfileStore(dir);
        data.Save([]);
        var testFolder = Path.Combine(dir,Guid.NewGuid().ToString("N"));
        var saved = new MainWindow(data);
        var local = new SavedInputs(saved,testFolder);
        local.Connect();
        saved.Place.Text = "https://www.roblox.com/games/123456/Test?privateServerLinkCode=test";
        string testHook = "https://discord.com/api/webhooks/123456789098765432/" + new string('b',64);
        saved.Overlay.Hook.Password = testHook;
        local.Flush(null,EventArgs.Empty);
        var restoredInputs = new MainWindow(data);
        var restoredStore = new SavedInputs(restoredInputs,testFolder);
        restoredStore.Connect();
        Check(restoredInputs.Place.Text=="123456" && restoredInputs.Overlay.Hook.Password==testHook,"restore saved inputs");
        restoredInputs.Overlay.Hook.Clear();
        restoredInputs.Place.Clear();
        restoredStore.Flush(null,EventArgs.Empty);
        Check(!File.Exists(Path.Combine(testFolder,"inputs.dpapi")),"clear saved inputs");
        Note("DPAPI webhook and place ID restore and clear OK");
        var main = new MainWindow(data);
        var shell = main.Shell;
        shell.Background = main.Background;
        Render(shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"accounts.png"));
        main.PageClick(main.OverlayTab,new RoutedEventArgs());
        Render(shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"overlay.png"));
        Render(shell,(int)main.MinWidth,(int)main.MinHeight,Path.Combine(dir,"small.png"));
        data.Save([new(Guid.NewGuid(),"SamplePlayer","",1,"Nova"),new(Guid.NewGuid(),"ExampleTwo","",2,"Echo"),
            new(Guid.NewGuid(),"PixelPilot_03","",3,"Atlas")]);
        var rows = new MainWindow(new ProfileStore(dir));
        rows.Shell.Background = rows.Background;
        var cards = rows.Rows.Items.Cast<AccountCard>().ToArray();
        cards[0].SetStatus(PresenceState.Online);
        cards[1].SetStatus(PresenceState.InGame);
        cards[2].SetStatus(PresenceState.Offline);
        if (File.Exists(Path.Combine(dir,"public-avatar.flag")))
        {
            var sampleUsers = await PublicProfiles.Live.Names([1],default);
            Check(sampleUsers.First().Id == 1, "public name lookup");
            await PublicProfiles.Live.Avatars([cards[0]], default);
            Check(cards[0].Avatar != null, "public headshot lookup");
            Note("Public name and avatar OK");
        }
        Render(rows.Shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"list.png"));
        Render(rows.Shell,(int)rows.MinWidth,(int)rows.MinHeight,Path.Combine(dir,"list-small.png"));
        rows.LaunchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(rows.Picker.Visibility == Visibility.Collapsed && rows.PlaceHint.Text.Contains("Enter a Place ID"), "no browser on blank input");
        rows.Place.Text = "123";
        rows.LaunchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(rows.Picker.Visibility == Visibility.Visible && rows.Choices.Items.Count == 3, "explicit profile selection");
        Render(rows.Shell,(int)rows.Width,(int)rows.Height,Path.Combine(dir,"choose.png"));
        rows.Confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        rows.DesktopButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!rows.Confirm.IsDefault && rows.DialogText.Text.Contains("last account"), "desktop confirmation");
        rows.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        rows.Place.Clear();
        await TestReset(dir, rows);
        Note("Reset filters, confirmation, cancel, stale PID and two test processes OK");
        rows.Search.Text = "ExampleTwo";
        Check(rows.Rows.Items.Count == 1, "search");
        rows.Search.Text = "Atlas";
        Check(rows.Rows.Items.Count == 1, "display name search");
        rows.Search.Clear();
        Check(rows.Rows.Items.Count == 3, "clear search");
        var many = Enumerable.Range(1,12).Select(i => new Profile(Guid.NewGuid(),"SamplePlayer"+i,"Long local label for testing",i,"Long display name in a small window")).ToArray();
        data.Save(many);
        var scroll = new MainWindow(data);
        scroll.Shell.Background = scroll.Background;
        Render(scroll.Shell,(int)scroll.MinWidth,(int)scroll.MinHeight,Path.Combine(dir,"many.png"));
        Check(scroll.CardScroll.ScrollableHeight > 0, "wrapped card grid");
        Note("UI, search and profile persistence OK");
        GameWindow.List();
        Note("C++ DLL OK");
        var sample = new Border { Background = Brushes.White, Child = new TextBlock { Text="TEST 12345", FontFamily=new FontFamily("Arial"), FontSize=48, Foreground=Brushes.Black, VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center }};
        var bitmap = Render(sample,420,120,Path.Combine(dir,"ocr.png"));
        var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
        var result = await Recognition.Read(bitmap, engine);
        Note("OCR " + result);
        Check(result.Contains("12345"), "OCR");
        bitmap.Freeze();
        OverlayVerification.Preview(main.Overlay, bitmap);
        Render(shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"clients.png"));
        Render(shell,(int)main.MinWidth,(int)main.MinHeight,Path.Combine(dir,"clients-small.png"));
        Note("Stable client numbers, focus order and duplicate window handling OK");
        main.PageClick(main.ResourcesTab,new RoutedEventArgs());
        var page = main.MonitorPage;
        var sampler = new ResourceSampler();
        sampler.Read([]);
        await Task.Delay(150);
        var actual = sampler.Read([]);
        Check(actual.MemoryPercent is >=0 and <=100 && actual.Cpu is >=0 and <=100 && actual.Rows[0].Bytes>0 &&
            actual.Rows[0].Cpu is >=0 and <=100,"system counters");
        actual = actual with { Time=actual.Time-260000 };
        page.Add(actual);
        Render(shell,720,480,Path.Combine(dir,"resources-empty.png"));
        page.Eco.IsChecked = true;
        var item = main.Overlay.Clients[0];
        for (int i=0;i<80 && item.Preview != null;i++) await Task.Delay(25);
        Check(item.Preview==null && item.SavedBytes>0,"idle preview compression");
        Note($"Compressed preview saved {item.SavedBytes} bytes");
        main.PageClick(main.OverlayTab,new RoutedEventArgs());
        Check(item.Preview!=null && (await Recognition.Read(item.Preview,engine)).Contains("12345"),"restore compressed preview");
        main.PageClick(main.ResourcesTab,new RoutedEventArgs());
        page.Eco.IsChecked = false;
        main.GameLabel.Text = "2 Player windows";
        main.StateLabel.Text = "Overlay on · 1 active";
        main.Dot.Fill = Brushes.MediumAquamarine;
        var random = new Random(23);
        for (int i=0;i<=30;i++)
        {
            long used = (long)((9.2+Math.Sin(i*0.53)*0.46+random.NextDouble()*0.16)*1073741824);
            page.Add(new(actual.Time+2000*(i+1),22+9*Math.Sin(i*0.7)+random.NextDouble()*17,16L<<30,used,
               [new("RobloxTools",Environment.ProcessId,"Launcher",0.7,96L<<20),
                new("Client 1",4212,"Watching",9.6,1412L<<20,2),new("Client 2",8256,"Open",7.3,952L<<20,3)]));
        }
        page.Budget.Text="1200";
        Check(page.Warning && main.MemoryWarning.Visibility==Visibility.Visible,"threshold reached");
        Render(shell,720,480,Path.Combine(dir,"resources-small.png"));
        page.Budget.Text="4096";
        Check(!page.Warning && page.CpuGraph.Samples.Length==31,"alert cleared and history bounded");
        Render(shell,800,510,Path.Combine(dir,"resources.png"));
        page.Budget.Clear();
        page.Add(new(actual.Time+131000,null,0,0,actual.Rows));
        Check(page.CpuGraph.Samples.Length == 1 && page.CpuValue.Text == "—" && !page.Warning,"expired samples");
        Note("System and process measurements, navigation, charts and RAM warnings OK");
        CheckAutoTrim(dir);
        page.DisplayHistory(true);
        Render(shell,720,480,Path.Combine(dir,"history-empty.png"));
        page.Auto.IsChecked = true;
        var playerRow = new ProcessReading("Client 1",4212,"Watching",4.3,1700L<<20,2);
        var second = new ProcessReading("Client 2",8256,"Open",2.4,955L<<20,3);
        long now = actual.Time+260000;
        var start = now-60000;
        page.Add(new(start,null,0,0,[playerRow,second]));
        page.Trims.Complete(playerRow,start,new("Test",1700L<<20,360L<<20),true);
        for (int i=1;i<=30;i++)
        {
            long ram = i==30 ? 934 : (long)(340+20*i+Math.Sin(i*0.8)*33+random.NextDouble()*35);
            page.Add(new(start+i*2000,null,0,0,[playerRow with {Bytes=ram<<20},second]));
        }
        Check(page.ClientGraph.Samples.Length==31 && page.Minute.Text.Contains("934"),"client graph and retained savings");
        Render(shell,800,510,Path.Combine(dir,"history.png"));
        Render(shell,720,480,Path.Combine(dir,"history-small.png"));
        page.Step(1);
        Check(page.ClientName.Text.Contains("Client 2") && page.Immediate.Text=="No trims yet","switch clients");
        page.Auto.IsChecked=false;
        Note("Auto Trim startup, growth, stagger, recovery backoff, pause, PID reuse, history and settings OK");
        if (!File.Exists(Path.Combine(dir,"integration.flag"))) return;
        var multi = new MainWindow(data);
        multi.MonitorPage.Eco.IsChecked = true;
        multi.PageClick(multi.OverlayTab,new RoutedEventArgs());
        await OverlayVerification.Concurrent(multi);
        Note("Two-window OCR, shared Discord, isolated pause, detach, dedup and F8 OK");
        var test = new Window { Width = 420, Height = 150, Content = sample, Title = "RobloxTools • Capture test" };
        try
        {
            test.Show();
            await Task.Delay(350);
            var handle = new WindowInteropHelper(test).Handle;
            using var capture = new GameCapture(new GameWindow(handle, Environment.ProcessId));
            var frame = await capture.Read(Int32Rect.Empty, default);
            result = await Recognition.Read(frame,engine);
            Note("Own-window capture " + result);
            Check(result.Contains("12345"), "capture");
            sample.Background = Brushes.LightGray;
            await Task.Delay(150);
            var crop = await capture.Read(new Int32Rect(20,40,capture.Width-40,capture.Height-45),default);
            Check((await Recognition.Read(crop,engine)).Contains("12345"),"partial frame");
            Check(capture.BufferBytes == crop.PixelWidth*crop.PixelHeight*4,"only crop retained");
            Note($"Pixel buffer: {capture.Width*capture.Height*4} to {capture.BufferBytes} bytes");
            sample.Background = Brushes.LightGray;
            await Task.Delay(200);
            Check(await capture.Read(new Int32Rect(20,40,capture.Width-40,capture.Height-45),default,true) == crop,
                "Eco reuses an identical crop");
            using var accelerated = new GameCapture(new GameWindow(handle, Environment.ProcessId),watching:true);
            var rectangle = new Int32Rect(20,40,capture.Width-40,capture.Height-45);
            var secondCrop = await accelerated.Read(rectangle,default);
            var expectedPixels = new byte[rectangle.Width*rectangle.Height*4];
            var actualPixels = new byte[expectedPixels.Length];
            crop.CopyPixels(expectedPixels,rectangle.Width*4,0);
            secondCrop.CopyPixels(actualPixels,rectangle.Width*4,0);
            Check(expectedPixels.SequenceEqual(actualPixels),"capture backend pixel parity");
            Note($"Pixel parity with fallback OK, GPU region copy={accelerated.UsingStaging}");
            Note("Cropped frame OK");
        }
        finally { test.Close(); }
        var profiles = new List<ProfileWindow>();
        try
        {
            foreach (var profile in data.Items)
            {
                var window = new ProfileWindow(profile, "about:blank", _ => null);
                profiles.Add(window);
                window.Show();
                await window.Start(false, Path.Combine(dir,"test-webview"));
                Check(window.Web.CoreWebView2 != null && window.Web.CoreWebView2.Profile.ProfileName == "user_"+profile.Id.ToString("N"), "WebView2 profile " + window.Message.Text);
            }
            var handles = profiles.Select(w => new WindowInteropHelper(w).Handle).ToArray();
            Check(GameWindow.ArrangeProfiles(handles[0],handles,2),"arrange");
            Note("WebView2 profiles and C++ layout OK");
            foreach (var window in profiles) window.DeleteData();
            profiles.Clear();
        }
        finally { foreach (var window in profiles) window.Close(); }
        var bound = new TaskCompletionSource<Profile>(TaskCreationOptions.RunContinuationsAsynchronously);
        var login = new ProfileWindow(null, null, p => { bound.TrySetResult(p); return null; });
        login.Show();
        string folder = Path.Combine(dir, "test-webview");
        await login.Start(false, folder);
        int attempts = 0;
        var source = login.Web.CoreWebView2.Source;
        login.ConfigureTestIdentity = core =>
        {
            Check(core.Profile.ProfileName == login.Web.CoreWebView2.Profile.ProfileName, "wrong WebView2 profile");
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                bool signedIn = attempts > 1;
                var json = signedIn ? """{"id":9876543210,"name":"SamplePlayer","displayName":"Test"}""" : """{"errors":[]}""";
                var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
                args.Response = core.Environment.CreateWebResourceResponse(body,signedIn ? 200 : 401,
                    signedIn ? "OK" : "Unauthorized","Content-Type: application/json");
            };
            attempts++;
        };
        login.Bind.IsEnabled = true;
        login.Bind.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 180 && !login.Bind.IsEnabled; i++) await Task.Delay(100);
        Note("First attempt: " + login.Message.Text);
        Check(login.Message.Text.StartsWith("Finish signing in") && !bound.Task.IsCompleted &&
            login.Web.CoreWebView2.Source == source && login.Bind.IsEnabled, "signed-out retry");
        login.Bind.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 180 && !bound.Task.IsCompleted && !login.Bind.IsEnabled; i++) await Task.Delay(100);
        if (!bound.Task.IsCompleted) throw new Exception($"Link attempt {attempts}: {login.Message.Text}");
        var profileData = await bound.Task;
        Check(profileData.UserId == 9876543210L && profileData.DisplayName == "Test" && profileData.Label == "" && profileData.Nick == "SamplePlayer"
            && profileData.Id == login.Id && !login.IsVisible, "identity");
        Note("WebView2 retry, 64-bit identity and automatic close OK");
        await Task.Delay(250);
        var session = new RobloxSession(await RobloxSession.EnvironmentAsync(folder),profileData.Id);
        bool posted = false;
        session.ConfigureTest = core => {
            Check(core.Profile.ProfileName == RobloxSession.ProfileName(profileData.Id), "presence profile");
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) => {
                if (args.Request.Method == "POST" && args.Request.Uri == "https://presence.roblox.com/v1/presence/users") posted = true;
                var json = """{"userPresences":[{"userId":1,"userPresenceType":0},{"userId":9876543210,"userPresenceType":2}]}""";
                var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
                args.Response = core.Environment.CreateWebResourceResponse(body,200,"OK","Content-Type: application/json");
            };
        };
        Check(await session.GetPresence(profileData.UserId,default)==PresenceState.InGame && posted, "presence request");
        Check(await session.GetPresence(4444,default)==PresenceState.Unknown, "missing presence");
        Note("WebView2 presence POST and missing status OK");
        var env = await RobloxSession.EnvironmentAsync(folder);
        async Task<ProfilePlay.Outcome> TestPlay(bool switchUser, bool generic)
        {
            var launch = new ProfilePlay(env,profileData,123);
            int checks = 0;
            launch.ConfigureIdentity = view =>
            {
                Check(view.Profile.ProfileName == RobloxSession.ProfileName(profileData.Id), "selected WebView2 profile");
                view.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                view.WebResourceRequested += (_, args) =>
                {
                    if (args.Request.Uri.EndsWith("/authenticated")) checks++;
                    long activeId = switchUser && checks > 1 ? 123 : profileData.UserId;
                    var body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { id = activeId }));
                    args.Response = view.Environment.CreateWebResourceResponse(body,200,"OK","Content-Type: application/json");
                };
            };
            launch.ConfigurePage = page =>
            {
                page.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                page.WebResourceRequested += (_, args) =>
                {
                    var route = generic ? "roblox://experiences/start?placeId=123" : "roblox-player:1+launchmode:play+gameinfo:test";
                    var markup = $"""<html><title>Test</title><div id="game-details-play-button-container"><button class="btn-common-play-game-lg" onclick="window.location.href='{route}'">Play</button></div></html>""";
                    args.Response = page.Environment.CreateWebResourceResponse(
                        new MemoryStream(System.Text.Encoding.UTF8.GetBytes(markup)),200,"OK","Content-Type: text/html");
                };
                page.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
            };
            var outcome = await launch.Run(default);
            Note($"Play simulation: {outcome}, identity checks: {checks}");
            Check(checks == (generic ? 1 : 2), "identity checks on the profile route");
            return outcome;
        }
        Check(await TestPlay(false,false) == ProfilePlay.Outcome.Started, "background request");
        Check(await TestPlay(true,false) == ProfilePlay.Outcome.WrongAccount, "changed web account must block launch");
        Check(await TestPlay(false,true) == ProfilePlay.Outcome.DesktopLink, "no desktop fallback");
        Note("Profile selection, Play action and changed identity checks OK");
        var temp = new ProfileWindow(profileData,null,_ => null);
        await temp.Start(true,folder).WaitAsync(TimeSpan.FromSeconds(6));
        Note("Profile removal OK");
        Note("Finished");
    }
}
#endif

