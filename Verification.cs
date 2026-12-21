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
        Check(!view.ShowEarnings,"earnings opt-in");
        view.ShowEarnings=true;
        view.Interval.Text="59";
        Check(!view.Auto.IsEnabled,"cooldown validation");
        view.Interval.Text="180";
        view.TriggerMB.Text="1800";
        view.Auto.IsChecked=true;
        view.Save();
        var restored = new ResourcePage();
        restored.Connect(new OverlayPage(),folder);
        Check(restored.ShowEarnings,"restore earnings toggle");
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

    static async Task TestManagement(string dir)
    {
        const long mb=1048576;
        var gpu=GpuSampler.Aggregate([5,6],
            [("pid_5_luid_A_eng_1_engtype_3D",40),("pid_7_luid_A_eng_1_engtype_3D",35),("pid_5_luid_A_eng_2_engtype_Copy",50)],
            [("adapter",100),("adapter2",30)],[],[("pid_5_luid_A",10),("pid_5_luid_B",20)],[]);
        Check(gpu.System.Busy==75 && gpu.System.Dedicated==130 && gpu.System.Shared==null &&
            gpu.Processes[5].Dedicated==30 && gpu.Processes[5].Busy==50 && gpu.Processes[6].Busy==null,"GPU aggregation");
        using (var probe=new GpuSampler())
        {
            probe.Read([Environment.ProcessId]);
            await Task.Delay(1200);
            var real=probe.Read([Environment.ProcessId]);
            File.AppendAllText(Path.Combine(dir,"result.log"),$"Windows GPU counters {real?.System}\n");
        }
        var a=new ProcessReading("Client 1",15,"Open",4,1800*mb,5);
        var b=a with { Name="Client 2",Pid=16,Bytes=2000*mb };
        var tracker=new TrimTracker { PressurePercent=80 };
        tracker.Configure(1500*mb);
        ProcessReading? At(long t,long load,params ProcessReading[] rows)=>tracker.Observe(new(t*1000,null,100,load,rows));
        At(0,90,a,b);
        for (int i=2;i<=64;i+=2) Check(At(i,70,a,b)==null,"pressure guard");
        tracker.Get(a)!.Excluded=true;
        for (int i=66;i<=72;i+=2) Check(At(i,90,a,b with {Foreground=true})==null,"foreground and exclusion");
        tracker.Get(a)!.Excluded=false;
        At(74,90,a,b); At(76,90,a,b);
        Check(At(78,90,a,b)==b,"largest eligible process");
        tracker.Get(b)!.OverrideBytes=2200*mb;
        Check(At(80,90,a,b)==a && At(82,90,b)==null,"custom threshold");

        var box=new OverlayVerification.Mailbox();
        using var http=new HttpClient(box);
        var source=new OverlayPage { TestDelivery=new Discord(http) };
        var page=new ResourcePage();
        var folder=Path.Combine(dir,"prefs");
        page.Connect(source,folder);
        source.Hook.Password="https://discord.com/api/webhooks/123456789098765432/"+new string('x',64);
        page.NotifyExit.IsChecked=true;
        page.ExitChanged(page,new());
        page.ChooseProfile(page.Adaptive,new());
        for (int i=0;i<3;i++) page.Add(new(-30000+i*2000,81,100,50,[]));
        Check(page.ScanDelay==1800,"adaptive high");
        for (int i=0;i<7;i++) page.Add(new(-24000+i*2000,50,100,50,[]));
        Check(page.ScanDelay==1800,"adaptive hysteresis");
        page.Add(new(-10000,50,100,50,[]));
        Check(page.ScanDelay==950,"adaptive recovery");
        page.ChooseProfile(page.Economy,new());
        page.ChangePressure(page,new());
        page.Budget.Text="1200";
        page.Add(new(0,null,100,50,[a,b]));
        page.Add(new(2000,null,100,50,[a,b]));
        Check(page.Events.Count(e=>e.Kind=="RAM alert")==2,"threshold deduplication");
        page.Track(new(4000,null,100,50,[b]));
        page.Track(new(6000,null,100,50,[b]));
        Check(box.Posts.Count==0,"transient missing window");
        page.Track(new(8000,null,100,50,[b]));
        for(int i=0;i<20 && box.Posts.Count==0;i++) await Task.Delay(50);
        Check(box.Posts.Count==1 && box.Posts[0].Text=="[Client 1] Player window no longer detected.","window notice");
        page.SetReset(true);
        for(int i=0;i<4;i++) page.Track(new(10000+i*2000,null,100,50,[]));
        page.SetReset(false);
        source.Stop();
        Check(page.NotifyExit.IsChecked==false && box.Posts.Count==1,"reset suppression and F8");
        using var csv=new StringWriter();
        page.WriteCsv(csv);
        Check(csv.ToString().Contains("Client 1") && !csv.ToString().Contains("https"),"CSV metrics only");
        page.Save();
        var restored=new ResourcePage();
        restored.Connect(new OverlayPage(),folder);
        Check(restored.ScanDelay==1800 && restored.Trims.PressurePercent==70 && restored.Eco.IsChecked==true,
            "profile persistence");
        restored.Save();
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
        var cleanup=Path.Combine(testFolder,"cleanup");
        Directory.CreateDirectory(Path.Combine(cleanup,"WebView2","mock"));
        Directory.CreateDirectory(Path.Combine(cleanup,"Presets"));
        Directory.CreateDirectory(Path.Combine(cleanup,"Updates"));
        foreach (var name in new[]{"profiles.json","library.dpapi","inputs.dpapi","news-1.3.0","WebView2/mock/test","Presets/12.dpapi","Updates/RobloxTools-1.3.0-win-x64.msi","keep.txt"})
            File.WriteAllText(Path.Combine(cleanup,name),"test");
        Program.ClearData(cleanup);
        Check(Directory.GetFileSystemEntries(cleanup).Length==1 && File.Exists(Path.Combine(cleanup,"keep.txt")),"selective data removal");
        var saved = new MainWindow(data);
        var local = new SavedInputs(saved,testFolder);
        local.Connect();
        saved.Place.Text = "https://www.roblox.com/games/123456/Test?ref=test";
        string testHook = "https://discord.com/api/webhooks/123456789098765432/" + new string('b',64);
        saved.Overlay.Hook.Password = testHook;
        saved.Overlay.UseDiscord.IsChecked=false;
        local.Flush(null,EventArgs.Empty);
        var restoredInputs = new MainWindow(data);
        var restoredStore = new SavedInputs(restoredInputs,testFolder);
        restoredStore.Connect();
        Check(restoredInputs.Place.Text=="123456" && restoredInputs.Overlay.Hook.Password==testHook,"restore saved inputs");
        Check(restoredInputs.Overlay.UseDiscord.IsChecked==false && !restoredInputs.Overlay.Hook.IsEnabled,"local only persisted");
        restoredInputs.Overlay.Hook.Clear();
        restoredInputs.Place.Clear();
        restoredStore.Flush(null,EventArgs.Empty);
        Check(!File.Exists(Path.Combine(testFolder,"inputs.dpapi")),"clear saved inputs");
        restoredInputs.Place.Text="https://www.roblox.com/games/123?privateServerLinkCode=12345678";
        restoredStore.Flush(null,EventArgs.Empty);
        Check(!File.Exists(Path.Combine(testFolder,"inputs.dpapi")),"unsaved invites stay out of public place history");
        Note("DPAPI webhook and place ID restore and clear OK");
        var main = new MainWindow(data);
        var shell = main.Shell;
        shell.SetResourceReference(Border.BackgroundProperty,"canvas");
        Render(shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"accounts.png"));
        main.PageClick(main.OverlayTab,new RoutedEventArgs());
        Render(shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"overlay.png"));
        Render(shell,(int)main.MinWidth,(int)main.MinHeight,Path.Combine(dir,"small.png"));
        data.Save([new(Guid.NewGuid(),"SamplePlayer","",1,"Nova"),new(Guid.NewGuid(),"ExampleTwo","",2,"Echo"),
            new(Guid.NewGuid(),"PixelPilot_03","",3,"Atlas")]);
        var rows = new MainWindow(new ProfileStore(dir));
        rows.Shell.SetResourceReference(Border.BackgroundProperty,"canvas");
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
        var libraryFolder=Path.Combine(dir,"organizer");
        var libraryStore=new ProfileStore(libraryFolder);
        libraryStore.Save(cards.Select(c=>c.Account).ToArray());
        var organizer=new MainWindow(libraryStore);
        organizer.Shell.Background=organizer.Background;
        void Section(string name)=>organizer.OpenTools(new Button { Tag=name },new());
        void UseItem()=>organizer.UseEntry(new Button { DataContext=organizer.EntryRows.Items[0] },new());
        void SaveAs(string name)
        {
            organizer.EntryName.Text=name;
            organizer.SaveEntry(organizer,new());
            Check(organizer.EntryRows.Items.Count==1,organizer.ToolNote.Text);
        }
        Section("Groups");
        ((CheckBox)organizer.MemberRows.Children[1]).IsChecked=false;
        SaveAs("Farm");
        Render(organizer.Shell,720,480,Path.Combine(dir,"groups.png"));
        UseItem();
        Check(organizer.Rows.Items.Count==2,"folder filter");
        Section("Servers");
        var invite="https://www.roblox.com/share?code=example_Code1234&type=Server";
        Check(MainWindow.GameUrl(invite)==invite,"preserve private server invite");
        Check(InviteLink.Normalize("https://roblox.com/games/123/Name?privateServerLinkCode=12345678&ref=test")==
            "https://www.roblox.com/games/123?privateServerLinkCode=12345678","legacy server URL");
        foreach (var bad in new[]{invite.Replace("roblox.com","roblox.com.example.org"),invite.Replace("Server","Experience"),
            invite.Replace("https://","http://"),invite+"&code=87654321","https://www.roblox.com/games/123"})
        {
            try { InviteLink.Normalize(bad); throw new Exception("accepted invalid invite"); }
            catch (FormatException) { }
        }
        organizer.Invite.Password=invite;
        SaveAs("Bee club");
        Render(organizer.Shell,720,480,Path.Combine(dir,"servers.png"));
        UseItem();
        Check(organizer.ServerChip.Visibility==Visibility.Visible && organizer.Place.Text=="","server selected privately");
        organizer.LaunchButton.RaiseEvent(new(Button.ClickEvent));
        Check(organizer.Choices.Items.Count==2,"group picker");
        organizer.Confirm.RaiseEvent(new(Button.ClickEvent));
        organizer.Overlay.WatchText.Text="Bonus";
        organizer.MonitorPage.ChooseProfile(organizer.MonitorPage.Economy,new());
        Section("Workspaces");
        SaveAs("BSS Farm");
        Render(organizer.Shell,720,480,Path.Combine(dir,"workspaces.png"));
        var savedDesk=LibraryFile.Read(libraryFolder).First(x=>x.Desk!=null);
        Check(savedDesk.Desk!.ServerId!=null && savedDesk.Members.Length==2 &&
            !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(libraryFolder,"library.dpapi"))).Contains("example_Code1234"),"encrypted library");
        organizer.AllAccounts(organizer,new());
        Section("Games");
        var hits=MainWindow.ParseResults("""{"searchResults":[{"contentGroupType":"Game","contents":[{"rootPlaceId":1537690962,"name":"Bee Swarm Simulator","creatorName":"Onett","playerCount":14000},{"rootPlaceId":1537690962,"name":"Duplicate"}]}]}""");
        Check(hits.Length==1 && hits[0].RootPlaceId==1537690962,"search parse");
        organizer.Query.Text="Bee Swarm Simulator";
        if (File.Exists(Path.Combine(dir,"search.flag")))
        {
            hits=await MainWindow.SearchCatalog(organizer.Query.Text,default);
            Check(hits.Any(h=>h.RootPlaceId==1537690962),"Roblox search response");
            Note("Roblox public game search OK");
        }
        organizer.GameResults.ItemsSource=hits;
        Render(organizer.Shell,720,480,Path.Combine(dir,"discovery.png"));
        organizer.SelectResult(new Button { DataContext=hits.First(h=>h.RootPlaceId==1537690962) },new());
        Check(organizer.Rows.Items.Count==3 && organizer.Place.Text=="1537690962" && organizer.ServerChip.Visibility==Visibility.Collapsed,"switch to public game");
        var loaded=new MainWindow(new ProfileStore(libraryFolder));
        loaded.OpenTools(new Button {Tag="Workspaces"},new());
        loaded.UseEntry(new Button { DataContext=loaded.EntryRows.Items[0] },new());
        loaded.Confirm.RaiseEvent(new(Button.ClickEvent));
        Check(loaded.Rows.Items.Count==2 && loaded.Overlay.WatchText.Text=="Bonus" && loaded.MonitorPage.ScanDelay==1800 &&
            loaded.ServerChip.Visibility==Visibility.Visible,"restore workspace");
        Note("Groups, private links, workspace persistence, account filter and search selection OK");
        Section("Quick");
        var choices = organizer.DestinationList.Items.Cast<LaunchChoice>().ToArray();
        Check(choices.Length == 3, "place, server and workspace destinations");
        ((CheckBox)organizer.MemberRows.Children[0]).IsChecked = true;
        ((CheckBox)organizer.MemberRows.Children[1]).IsChecked = true;
        SaveAs("BSS Main");
        Render(organizer.Shell,720,480,Path.Combine(dir,"quick.png"));
        organizer.ChooseDestination(new Button { DataContext = choices.Single(x => x.Target.Restore) },new());
        organizer.EntryName.Text = "Farm layout";
        organizer.SaveEntry(organizer,new());
        var shortcuts = LibraryFile.Read(libraryFolder).Where(x => x.Quick != null).ToArray();
        Check(shortcuts.Length == 2 && shortcuts[1].Members.Single() == cards[1].Account.Id &&
            shortcuts[1].Quick?.Place == 1537690962, "one profile selected for quick play");
        var linkEntry = shortcuts[0] with { Name = "Farm: A/B" };
        var hostPath = Path.Combine(AppContext.BaseDirectory, "RobloxTools.exe");
        string shortcutFile = DesktopShortcuts.Create(dir, hostPath, linkEntry);
        string extraFile = DesktopShortcuts.Create(dir, hostPath, linkEntry);
        Check(shortcutFile != extraFile && File.Exists(shortcutFile) && File.Exists(extraFile), "unique desktop links");
        dynamic scriptShell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic savedLink = scriptShell.CreateShortcut(shortcutFile);
        string linkArgs = savedLink.Arguments;
        string linkPath = savedLink.TargetPath;
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(savedLink);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(scriptShell);
        Check(string.Equals(linkPath, hostPath, StringComparison.OrdinalIgnoreCase) && linkArgs == $"--quick {linkEntry.Id:N}",
            "desktop link target and opaque argument");
        Check(!DesktopShortcuts.Parse(["--quick", "https://example.com/"], out _) &&
            !DesktopShortcuts.Parse(["--quick", Guid.Empty.ToString("N")], out _), "reject invalid shortcut commands");
        Check(DesktopShortcuts.Parse(linkArgs.Split(' '), out var shortcutId) && shortcutId == linkEntry.Id, "parse shortcut");
        using (var stopPipe = new CancellationTokenSource())
        {
            string pipe = "RobloxTools.Test." + Guid.NewGuid().ToString("N");
            var listener = DesktopShortcuts.Listen(pipe, id => {
                var match = shortcuts.SingleOrDefault(x => x.Id == id);
                if (match == null) return false;
                organizer.RunShortcut(match);
                return true;
            }, stopPipe.Token);
            Check(!await DesktopShortcuts.Send(pipe, Guid.NewGuid()), "unknown shortcut rejected");
            Check(await DesktopShortcuts.Send(pipe, shortcutId) && organizer.DialogTitle.Text == "Restore BSS Farm?", "shortcut dispatch");
            organizer.Back.RaiseEvent(new(Button.ClickEvent));
            stopPipe.Cancel();
            await listener.WaitAsync(TimeSpan.FromSeconds(4));
        }
        organizer.ProfileFailure(cards[0].Account, ProfilePlay.Outcome.PageUnavailable, 403);
        Check(organizer.DialogText.Text.Contains("HTTP 403") && (string)organizer.Confirm.Content == "Open game page", "game page recovery");
        Render(organizer.Shell,720,480,Path.Combine(dir,"launch-error.png"));
        organizer.Back.RaiseEvent(new(Button.ClickEvent));
        organizer.PlayerFailure(191, () => throw new Exception("unexpected retry"));
        Check((string)organizer.Confirm.Content == "Get Roblox" && !organizer.Confirm.IsDefault, "player recovery");
        organizer.Back.RaiseEvent(new(Button.ClickEvent));
        bool retried = false;
        organizer.PlayerFailure(32, () => retried = true);
        organizer.Confirm.RaiseEvent(new(Button.ClickEvent));
        await Task.Delay(50);
        Check(retried && organizer.Modal.Visibility == Visibility.Collapsed, "retry after closing error");
        Note("Desktop shortcut, duplicate names, pipe dispatch and launch error actions OK");
        using (var menu = new System.Windows.Forms.ToolStripMenuItem())
        {
            organizer.PopulateShortcuts(menu);
            organizer.PopulateShortcuts(menu);
            Check(menu.DropDownItems.Count == 4 && menu.DropDownItems[1].Text!.Contains("@ExampleTwo"),"tray shortcuts");
        }
        organizer.RunShortcut(shortcuts[0]);
        Check(organizer.DialogTitle.Text == "Restore BSS Farm?", "shortcut opens workspace confirmation");
        organizer.Back.RaiseEvent(new(Button.ClickEvent));
        Section("Backup");
        Render(organizer.Shell,720,480,Path.Combine(dir,"backup.png"));
        var backupPath = Path.Combine(dir, "test-settings.json");
        (organizer.MakeBackup() with { Favorites = [123, 123, 456] }).Write(backupPath);
        var backupText = File.ReadAllText(backupPath);
        Check(!backupText.Contains("example_Code1234") && !backupText.Contains(cards[1].Account.Id.ToString()) &&
            !backupText.Contains("webhooks/"), "portable backup excludes local secrets");
        var portableBackup = SettingsBackup.Read(backupPath);
        var secondStore = new ProfileStore(Path.Combine(dir,"second-pc"));
        secondStore.Save(libraryStore.Items.Select(p => p with { Id = Guid.NewGuid(), Label = "Keep" }).ToArray());
        var destinationWindow = new MainWindow(secondStore);
        Check(destinationWindow.PlanImport(portableBackup).Missing == 2, "missing private server and dependent shortcut skipped");
        destinationWindow.OpenTools(new Button { Tag = "Servers" },new());
        destinationWindow.Invite.Password = invite;
        destinationWindow.EntryName.Text = "Bee club";
        destinationWindow.SaveEntry(destinationWindow,new());
        destinationWindow.OpenTools(new Button { Tag = "Quick" },new());
        var plan = destinationWindow.PlanImport(portableBackup);
        Check(plan.NewEntries.Length == 4 && plan.NewGames.Length == 2, "portable import preview");
        using (File.Open(Path.Combine(secondStore.Folder,"library.dpapi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try { destinationWindow.ApplyImport(plan); throw new Exception("locked import should fail"); }
            catch (IOException) { }
        }
        Check(!File.Exists(Path.Combine(secondStore.Folder,"appearance.txt")) &&
            !File.Exists(Path.Combine(secondStore.Folder,"favorites.txt")) && LibraryFile.Read(secondStore.Folder).Length == 1,
            "failed import rolls back settings");
        destinationWindow.ApplyImport(plan);
        var transferred = LibraryFile.Read(secondStore.Folder);
        Check(transferred.Single(x => x.Name == "BSS Main").Members.Single() == secondStore.Items[1].Id &&
            transferred.Single(x => x.Desk != null).Desk!.ServerId == transferred.Single(x => x.Link != null).Id &&
            destinationWindow.PlanImport(portableBackup) is { Conflicts: 4, NewGames.Length: 0 }, "remap profiles, private reference and repeat import");
        var linkedAccount = secondStore.Items[1];
        Check(destinationWindow.SaveRepair(linkedAccount with { UserId = 987 }) != null &&
            destinationWindow.SaveRepair(linkedAccount with { Label = "", Nick = "Renamed" }) == null &&
            secondStore.Items[1] == (linkedAccount with { Nick = "Renamed" }), "repair keeps label and account identity");
        cards[0].RequireSignIn(true);
        Render(rows.Shell,720,480,Path.Combine(dir,"repair.png"));
        cards[0].RequireSignIn(false);
        Note("Quick Launch, tray entries, backup portability, import conflicts and repair identity OK");
        var many = Enumerable.Range(1,12).Select(i => new Profile(Guid.NewGuid(),"SamplePlayer"+i,"Long local label for testing",i,"Long display name in a small window")).ToArray();
        data.Save(many);
        var scroll = new MainWindow(data);
        scroll.Shell.Background = scroll.Background;
        Render(scroll.Shell,(int)scroll.MinWidth,(int)scroll.MinHeight,Path.Combine(dir,"many.png"));
        Check(scroll.CardScroll.ScrollableHeight > 0, "wrapped card grid");
        Note("UI, search and profile persistence OK");
        var appearanceDir=Path.Combine(dir,"appearance-test");
        rows.Themes.Folder=appearanceDir;
        Appearance.Default.Save(appearanceDir);
        void ClickTheme(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ClickTheme(rows.ThemeButton);
        Check(rows.Themes.Visibility==Visibility.Visible,"appearance open");
        var themes=rows.Themes;
        var miniPreview=new MiniMonitor();
        foreach (Button b in themes.ThemeChoices.Children)
        {
            ClickTheme(b);
            Check(((SolidColorBrush)rows.Background).Color==(Color)ColorConverter.ConvertFromString(((Palette)b.Tag).Canvas),"theme preview");
        }
        foreach (Button b in themes.Swatches.Children)
        {
            ClickTheme(b);
            Check(themes.HexInput.Text==(string)b.Tag,"accent palette");
        }
        themes.HexInput.Text="#bad";
        Check(!themes.SaveButton.IsEnabled,"invalid accent");
        themes.HexInput.Text="#090909";
        Check(((SolidColorBrush)themes.SaveButton.Foreground).Color==Colors.White,"dark accent contrast");
        ClickTheme((Button)themes.ThemeChoices.Children[1]);
        themes.HexInput.Text="#ABA4FF";
        Check(((SolidColorBrush)miniPreview.Load.Foreground).Color==Color.FromRgb(171,164,255),"live mini accent");
        Check(((SolidColorBrush)rows.MonitorPage.OverviewButton.Background).Color==Color.FromRgb(171,164,255),"resource tab accent");
        Render(rows.Shell,800,510,Path.Combine(dir,"themes.png"));
        Render(rows.Shell,720,480,Path.Combine(dir,"themes-small.png"));
        ClickTheme(themes.SaveButton);
        var chosen=Appearance.Load(appearanceDir);
        Check(chosen.Theme.Name=="Midnight" && chosen.Hex=="#ABA4FF" && rows.AccountsPage.Visibility==Visibility.Visible,"save and return");
        Render(rows.Shell,720,480,Path.Combine(dir,"themed-accounts.png"));
        ClickTheme(rows.ThemeButton);
        themes.HexInput.Text="ABCDEF";
        rows.PageClick(rows.OverlayTab,new());
        Check(((SolidColorBrush)rows.Overlay.StartButton.Background).Color==chosen.Accent,"navigation cancels preview");
        rows.PageClick(rows.AccountsTab,new());
        miniPreview.Close();
        File.WriteAllText(Path.Combine(appearanceDir,"appearance.txt"),"corrupt");
        Check(Appearance.Load(appearanceDir)==Appearance.Default,"fallback theme");
        Appearance.Default.Apply();
        Note("All themes, accent presets, hex validation, live preview, contrast, restore and persistence OK");
        if (File.Exists(Path.Combine(dir,"catalog.flag")))
        {
            rows.favoriteRoot=Path.Combine(dir,"library");
            rows.Place.Text="https://www.roblox.com/games/1537690962/Test?private=ignored";
            rows.FavoritesClick(rows,new());
            rows.AddGame(rows,new());
            for(int i=0;i<280 && ((MainWindow.Favorite)rows.GameList.Items[0]).Cover==null;i++) await Task.Delay(100);
            Check(((MainWindow.Favorite)rows.GameList.Items[0]).Cover!=null,"cover download");
            Check(File.ReadAllLines(Path.Combine(rows.favoriteRoot,"favorites.txt")).Single()=="1537690962","ID only");
            rows.GameInput.Text="1537690962";
            rows.AddGame(rows,new());
            Check(rows.GameList.Items.Count==1,"unique favorite");
            Render(rows.Shell,720,480,Path.Combine(dir,"favorites.png"));
            var gameButton=new Button { Tag=1537690962UL };
            rows.PlayGame(gameButton,new());
            Check(rows.Place.Text=="1537690962" && rows.Picker.Visibility==Visibility.Visible,"favorite picker");
            rows.ForgetGame(gameButton,new());
            Check(rows.GameList.Items.Count==0,"remove favorite");
            Note("Favorite cover, picker, persistence and removal OK");
        }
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
        main.GameLabel.Text = "3 Player windows";
        Render(shell,(int)main.Width,(int)main.Height,Path.Combine(dir,"clients.png"));
        Render(shell,(int)main.MinWidth,(int)main.MinHeight,Path.Combine(dir,"clients-small.png"));
        var cooldown=new TextWatch("honey",10);
        cooldown.Delivered(3000);
        cooldown.ShouldAlert("",4000); cooldown.ShouldAlert("",5000);
        Check(!cooldown.ShouldAlert("Honey",6000) && !cooldown.ShouldAlert("Honey",15000),"no delayed alert");
        cooldown.ShouldAlert("",16000); cooldown.ShouldAlert("",17000);
        Check(cooldown.ShouldAlert("Honey",18000),"cooldown expires");
        Check(NumberTracker.Parse("Honey 1,434,605,526")==1434605526m &&
            NumberTracker.Parse("12 345,50")==12345.5m && NumberTracker.Parse("1.2M")==1200000m &&
            NumberTracker.Parse("33/200")==null && NumberTracker.Parse("1,234 (+5/sec)")==null &&
            NumberTracker.Parse("999999999999999999T")==null,"counter parsing");
        var numberOnly=new WatchPreset([],new(800,600,0,0,100,100,"en-US",true));
        numberOnly.Save(dir,3435);
        Check(WatchPreset.Load(dir,3435).Rules.Length==0,"numbers only preset");
        Check(NumberTracker.Parse("1 ,482, 013, 485")==1482013485m,"OCR spacing");
        Check(NumberTracker.Compact(1482013485)=="1.48B" && NumberTracker.Compact(-278273630.65m)=="-278.27M" &&
            NumberTracker.Compact(999999)=="1M","compact formatting");
        var spikes=new NumberTracker();
        spikes.Read("1,481,834,363");
        spikes.Read("9,482,013,485");
        Check(spikes.Confirming && spikes.Net==0 && spikes.Samples.Count==1,"hold spike");
        spikes.Read("1,482,013,485");
        Check(!spikes.Confirming && spikes.Net==179122 && spikes.Samples.Count==2,"drop isolated spike");
        spikes.Read("482013485");
        spikes.Read("482013490");
        Check(!spikes.Confirming && spikes.Current==482013490,"confirmed spending");
        spikes.Reset();
        for (int i=0;i<8;i++) spikes.Read((100000+i*10).ToString());
        spikes.Read("108070");
        Check(spikes.Confirming && spikes.Net==70,"unusual increase after stable gains");
        Check(NumberTracker.Parse(await Recognition.ReadNumber(bitmap,engine,true))==12345,"contrast OCR");
        spikes.Reset();
        spikes.Read("0");
        spikes.Read("100");
        spikes.Read("200");
        spikes.Read("300");
        Check(spikes.Current==300,"steadily growing new counter");
        Note("Numeric OCR, compact units, spike suppression and confirmed spending OK");
        var trackerClient=main.Overlay.Clients[0];
        var numeric=new TrackedRegion(new(30,184,420,120),bitmap,"TEST 12345",true);
        trackerClient.Regions.Add(numeric);
        var tracker=numeric.Tracker!;
        foreach (var n in new[]{"12100","12167","12167","12310","12345","?"}) tracker.Read(n);
        Check(tracker.Net==245 && tracker.Invalid && tracker.Samples.Count==5,"net change");
        tracker.Read("12345");
        trackerClient.Viewed=1;
        main.Overlay.OpenRegions(main,new());
        Render(shell,720,480,Path.Combine(dir,"regions.png"));
        main.Overlay.EditTriggers(main,new());
        main.Overlay.ThresholdValue.Text="1.5B";
        main.Overlay.IdleMinutes.Text="5";
        Render(shell,720,480,Path.Combine(dir,"triggers.png"));
        main.Overlay.ApplyTriggers(main,new());
        Check(tracker.Rule==new NumberRule(1500000000,false,5),"number editor");
        var alarm=new NumberTracker { Rule=new(100,false,1) };
        string? ReadAlarm(string value,int seconds)
        {
            alarm.Read(value);
            return alarm.CheckAlerts(TimeSpan.FromSeconds(seconds));
        }
        Check(ReadAlarm("99",0)==null && ReadAlarm("100",1)?.Contains("Target")==true &&
            ReadAlarm("100",2)==null,"threshold once");
        Check(ReadAlarm("?",55)==null && ReadAlarm("100",70)==null && ReadAlarm("100",129)?.Contains("No gain")==true &&
            ReadAlarm("100",199)==null && ReadAlarm("101",200)==null && ReadAlarm("101",260)!=null,"idle gap and rearm");
        alarm.Reset();
        alarm.Rule=new(90,true);
        Check(ReadAlarm("100",0)==null && ReadAlarm("90",1)!=null,"low trigger");
        Check(!SessionPage.ValidKey(0x277) && !SessionPage.ValidKey(0x41) && SessionPage.ValidKey(0x24D),"reserved keys");
        main.Overlay.BackToLive(main,new());
        trackerClient.Regions.Remove(numeric);
        main.Overlay.KeepImages.IsChecked=true;
        main.Overlay.Record(new MatchEntry("[Client 1 · Region 1] Round complete","12345"){Image=MatchEntry.Encode(bitmap)});
        main.Overlay.OpenAlerts(main,new());
        Render(shell,720,480,Path.Combine(dir,"alerts.png"));
        for (int i=0;i<60;i++) main.Overlay.Record(new MatchEntry($"Test {i}","test"));
        Check(main.Overlay.Matches.Items.Count==50,"bounded session");
        main.Overlay.ClearAlerts(main,new());
        main.Overlay.KeepImages.IsChecked=false;
        main.Overlay.BackToLive(main,new());
        Check(main.Overlay.Matches.Items.Count==0 && main.Overlay.AlertImage.Source==null,"clear images");
        var savedRegions=new WatchPreset([new("Honey",Cooldown:45)],new(800,600,0,0,100,100,"en-US"),
            [new(800,600,0,100,80,40,"en-US",true,tracker.Rule)]);
        savedRegions.Save(dir,3434);
        var restoredRegions=WatchPreset.Load(dir,3434);
        Check(restoredRegions.Additional![0].Trigger==tracker.Rule && restoredRegions.Additional[0].Numeric && restoredRegions.Rules[0].Cooldown==45,"multi-region preset");
        Note("Region UI, independent images, number tracking and cooldowns OK");
        Note("Stable client numbers, focus order and duplicate window handling OK");
        var rules = new WatchRule[]{ new("12345","Round complete",Cooldown:30),new("Bonus","Bonus unlocked","role:123456789012345678") };
        var preset = new WatchPreset(rules,new(800,600,20,40,420,120,"en-US"));
        preset.Save(dir,123);
        var copy = WatchPreset.Load(dir,123);
        Check(copy.Rules.SequenceEqual(rules) && copy.Region!.ForSize(800,600)==main.Overlay.Clients[0].Area,"preset round trip");
        try { copy.Region!.ForSize(799,600); throw new Exception("wrong size accepted"); } catch (FormatException) { }
        try { WatchRule.Validate([new("one Two"),new("One  TWO")]); throw new Exception("duplicate"); } catch (FormatException) { }
        main.Overlay.PresetRoot=dir;
        main.Place.Text="https://www.roblox.com/games/123/Sample";
        main.Overlay.EditRules(main,new());
        main.Overlay.LoadPreset(main,new());
        Check(main.Overlay.RuleRows.Children.Count==2,"load preset UI");
        Render(shell,800,510,Path.Combine(dir,"rules.png"));
        Render(shell,720,480,Path.Combine(dir,"rules-small.png"));
        main.Overlay.ApplyRules(main,new());
        Check(!main.Overlay.Busy && main.Overlay.WatchText.Text=="12345","apply preset");
        main.PageClick(main.SessionTab,new());
        Render(shell,800,510,Path.Combine(dir,"session.png"));
        Render(shell,720,480,Path.Combine(dir,"session-small.png"));
        await main.Session.CheckSetup();
        var report=main.Session.Diagnostics;
        Check(report.Contains("Windows OCR") && report.Contains("WebView2") && report.Contains("Roblox Player") &&
            !report.Contains('\\') && !report.Contains('/') && !report.Contains('@') && !report.Contains("http"),"local diagnostics");
        Render(shell,720,480,Path.Combine(dir,"setup-small.png"));
        main.Session.BackToSession(main,new());
        var welcome=new MainWindow(new ProfileStore(Path.Combine(testFolder,"news")));
        welcome.Shell.SetResourceReference(Border.BackgroundProperty,"canvas");
        welcome.ShowNews(true);
        Render(welcome.Shell,720,480,Path.Combine(dir,"news-small.png"));
        Check(welcome.NewsLinks.Visibility==Visibility.Visible && welcome.NewsItems.Children.Count>=64 &&
            welcome.NewsScroll.ScrollableHeight>0,"full changelog on first launch");
        ((Button)welcome.NewsLinks.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(welcome.BackupPanel.Visibility==Visibility.Visible && welcome.Pages.IsEnabled,"news link");
        welcome.CloseTools(welcome,new());
        welcome.ShowNews(true);
        Check(welcome.Modal.Visibility==Visibility.Collapsed,"news once");
        var cells = PlayerLayout.Cells(new(-1001,20,0,800),3,"Grid");
        Check(cells.Length==3 && cells[0].Right==cells[1].Left && cells[2]==new PlayerLayout.Box(-1001,410,0,800),"grid");
        Check(PlayerLayout.Cells(new(0,0,800,600),2,"Rows")[1].Top==300 &&
            PlayerLayout.Cells(new(0,0,800,600),2,"Columns")[1].Left==400,"rows/columns");
        Check(Releases.Parse("""{"tag_name":"v1.10.0","draft":false,"prerelease":false}""")>new Version(1,9,0),"version");
        try { Releases.Parse("""{"tag_name":"v2.0.0","draft":false,"prerelease":true}"""); throw new Exception("unstable update"); } catch (FormatException) { }
        Note("Preset encryption, validation, rule editor, session, layout and update versions OK");
        var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[]{1,2,3}));
        var metadata=JsonSerializer.Serialize(new { tag_name="v2.0.0",draft=false,prerelease=false,
            assets=new[]{ new {name="RobloxTools-2.0.0-win-x64.msi",size=3,digest="sha256:"+digest} } });
        var package=ReleaseInfo.Read(metadata).Installer!;
        Check(package.Matches(new MemoryStream([1,2,3])) && !package.Matches(new MemoryStream([1,2,4])) &&
            !package.Matches(new MemoryStream([1,2])) && ReleaseInfo.Read(metadata.Replace(digest,"bad")).Installer==null &&
            ReleaseInfo.Read(metadata.Replace(".msi",".exe")).Installer==null &&
            !InstallerAsset.Trusted(new Uri("https://github.com.invalid/")) && !InstallerAsset.Trusted(new Uri("http://github.com/")),"asset validation");
        var updates=new SessionPage(true);
        updates.Connect(welcome.Overlay,testFolder);
        Directory.CreateDirectory(Path.Combine(testFolder,"Updates"));
        File.WriteAllBytes(Path.Combine(testFolder,"Updates","RobloxTools-2.0.0-win-x64.msi"),[1,2,3]);
        Task<ReleaseInfo> NewVersion(CancellationToken _)=>Task.FromResult(ReleaseInfo.Read(metadata));
        await updates.CheckUpdates(NewVersion);
        Check(updates.PendingInstaller==null && updates.Download.Visibility==Visibility.Visible,"checks do not install");
        updates.InstallAuto.IsChecked=true;
        updates.IsEnabled=false;
        await updates.CheckUpdates(NewVersion);
        Check(updates.PendingInstaller==package,"auto stage during modal");
        updates.InstallAuto.IsChecked=false;
        Check(updates.PendingInstaller==null,"disable scheduled install");
        updates.Shutdown();
        await welcome.Session.CheckUpdates(NewVersion);
        Check(welcome.Session.Download.Visibility==Visibility.Collapsed && welcome.Session.PendingInstaller==null,"portable update");
        Note("Diagnostics, What's new, navigation, update opt-in and installer integrity OK");
        if (File.Exists(Path.Combine(dir,"github.flag")))
        {
            var live=await Releases.Latest(CancellationToken.None);
            await Task.Run(()=>live.Installer!.Stage(dir,CancellationToken.None));
            Note($"GitHub v{live.Version} download and SHA-256 OK");
        }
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
               [new("RobloxTools",Environment.ProcessId,"Launcher",0.7,96L<<20,1,125L<<20,new(1.3,45L<<20,18L<<20)),
                new("Client 1",4212,"Watching",9.6,1412L<<20,2,1930L<<20,new(17,530L<<20,128L<<20)),
                new("Client 2",8256,"Open",7.3,952L<<20,3,1210L<<20,new(11,410L<<20,98L<<20))],
                new(32+Math.Sin(i*0.52)*6,2100L<<20,510L<<20)));
        }
        var floating=new MiniMonitor();
        floating.Update(new(1,25,100,60,[]),main.Overlay.Clients);
        Check(floating.Load.Text=="25%" && floating.Memory.Text=="60%" && floating.Status.Text.Contains("Off"),"mini status");
        Check(floating.Graphics.Text=="—" && floating.ClientSection.Visibility==Visibility.Collapsed,"empty mini");
        var previewRows=new ProcessReading[] {
            new("RobloxTools",Environment.ProcessId,"Launcher",1,100L<<20),
            new("Client 1",4212,"Open",4,1412L<<20,2,Gpu:new(17,0,0)),
            new("Client 2",8256,"Open",2,952L<<20,3,Gpu:new(11,0,0)),
            new("Client 3",9704,"Open",3,721L<<20,4,Gpu:new(0,0,0))
        };
        var snapshot=new ResourceSample(2,25,100,60,previewRows,new(35,0,0));
        floating.Update(snapshot,main.Overlay.Clients);
        var lines=floating.ClientRows.Items.Cast<MiniMonitor.ClientLine>().ToArray();
        Check(floating.Graphics.Text=="35%" && lines.Length==3 && lines[0].Gpu=="17%" &&
            lines[1].Ram=="952 MB" && lines[2].Gpu=="0%","per-process GPU and RAM");
        floating.Surface.Measure(new Size(floating.Width,double.PositiveInfinity));
        Render(floating.Surface,(int)floating.Width,(int)Math.Ceiling(floating.Surface.DesiredSize.Height),Path.Combine(dir,"mini.png"));
        Check(lines.All(l=>l.Earnings.Length==0),"mini hides earnings by default");
        trackerClient.Regions.Add(numeric);
        floating.EarningsSwitch.IsChecked=true;
        floating.Surface.UpdateLayout();
        var extra=floating.ClientRows.Items.Cast<MiniMonitor.ClientLine>().ToArray();
        Check(extra[0].Earnings.Single().Net=="+245" && extra[1].Earnings.Length==0,"mini earnings by PID");
        floating.Surface.Measure(new Size(floating.Width,double.PositiveInfinity));
        Render(floating.Surface,(int)floating.Width,(int)Math.Ceiling(floating.Surface.DesiredSize.Height),Path.Combine(dir,"mini-earnings.png"));
        floating.EarningsSwitch.IsChecked=false;
        Check(floating.ClientRows.Items.Cast<MiniMonitor.ClientLine>().All(l=>l.Earnings.Length==0),"toggle off");
        trackerClient.Regions.Remove(numeric);
        floating.Update(snapshot with { Rows=[new("Client 2",8256,"Open",null,null)] },main.Overlay.Clients);
        Check(floating.ClientRows.Items.Count==1 && floating.ClientRows.Items[0] is MiniMonitor.ClientLine { Ram:"—",Gpu:"—" },"missing readings and closed clients");
        var manyClients=snapshot with { Rows=Enumerable.Range(1,10).Select(i=>previewRows[1] with {Pid=100001+i,Name=$"Client {i}"}).ToArray() };
        floating.Update(manyClients,main.Overlay.Clients);
        floating.Surface.UpdateLayout();
        floating.Surface.Measure(new Size(floating.Width,double.PositiveInfinity));
        Render(floating.Surface,(int)floating.Width,(int)Math.Ceiling(floating.Surface.DesiredSize.Height),Path.Combine(dir,"mini-many.png"));
        Check(floating.Scroller.ScrollableHeight>0,"scrolling mini");
        floating.Scroller.ScrollToBottom();
        floating.Surface.UpdateLayout();
        Check(floating.Scroller.VerticalOffset>0,"mini scroll works");
        Note("Mini Monitor GPU, RAM, missing data, client removal and scrolling OK");
        floating.Close();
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
        await TestManagement(dir);
        Note("GPU counters, gates, alerts, profile persistence and CSV OK");
        page.ChangeRange(page,new());
        Check(page.CpuGraph.Samples.Length>31,"long history");
        page.ChangeRange(page,new());
        page.ChangeRange(page,new());
        page.DisplayHistory(true);
        Render(shell,720,480,Path.Combine(dir,"history-empty.png"));
        page.Auto.IsChecked = true;
        var playerRow = new ProcessReading("Client 1",4212,"Watching",4.3,1700L<<20,2,1920L<<20,new(21,512L<<20,65L<<20));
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
        page.ChangeMetric(page,new());
        Check(page.ClientValue.Text.Contains("920"),"private commit chart");
        for (int i=0;i<5;i++) page.ChangeMetric(page,new());
        page.Section(page.ManageButton);
        page.ChooseProfile(page.Adaptive,new());
        page.ChangePressure(page,new());
        page.PolicyInput.Text="1600";
        page.ApplyPolicy(page,new());
        Check(page.Trims.Limit(playerRow)==1600L<<20,"trigger policy");
        Render(shell,720,480,Path.Combine(dir,"manage-small.png"));
        Render(shell,800,510,Path.Combine(dir,"manage.png"));
        page.Section(page.EventButton);
        Render(shell,720,480,Path.Combine(dir,"events.png"));
        page.DisplayHistory(true);
        page.Step(1);
        Check(page.ClientName.Text.Contains("Client 2") && page.Immediate.Text=="No trims yet","switch clients");
        page.Auto.IsChecked=false;
        Check(item.Stats.PeakBytes >= 1700L<<20,"session peak");
        main.Overlay.Sync(main.Overlay.Clients.Take(2).Select(c=>c.Window).ToArray());
        item.Stats.Scans=310;
        item.Stats.Alerts=4;
        item.Stats.Skips=57;
        main.Overlay.Clients[1].Stats.Scans=222;
        main.Overlay.Clients[1].Stats.Alerts=2;
        main.Overlay.Clients[1].Stats.Skips=45;
        main.Session.AutoGrid.IsChecked=true;
        main.Session.UpdateWindows();
        Check(main.Session.LayoutNote.Text.Contains("paused"),"pause layout on attachment");
        main.PageClick(main.SessionTab,new());
        Render(shell,800,510,Path.Combine(dir,"session.png"));
        Render(shell,720,480,Path.Combine(dir,"session-small.png"));
        main.Session.OpenActions(main,new());
        Render(shell,720,480,Path.Combine(dir,"actions.png"));
        main.Session.BackToSession(main,new());
        main.Session.ReportTick(snapshot);
        main.Session.OpenReports(main,new());
        Render(shell,720,480,Path.Combine(dir,"reports.png"));
        main.Session.ToggleReports(main,new());
        Check(!main.Session.Scheduled,"reports need a webhook");
        main.Session.BackToSession(main,new());
        var exampleReport=new SessionReport("01:15:40  ·  2 windows  ·  2 monitoring","CPU 18%   ·   RAM 47%   ·   Player RAM 874 MB",
            [20,10,50,24,31,26,34,18],[new("Client 1   /   R2","1.48B","2.36M","278.27M",[100,120,128,130,148]),
            new("Client 2   /   R1","13.52M","518K","1.25M",[0,0,18,18,26,40])]);
        File.WriteAllBytes(Path.Combine(dir,"report.jpg"),MatchEntry.Encode(exampleReport.Draw(0)));
        Check((exampleReport with { Lines=Enumerable.Repeat(exampleReport.Lines[0],9).ToArray() }).Pages==2,"report pages");
        Note("Number triggers, idle suppression, presets, shortcut validation, report preview and pagination OK");
        Note("Auto Trim startup, growth, stagger, recovery backoff, pause, PID reuse, history and settings OK");
        if (!File.Exists(Path.Combine(dir,"integration.flag"))) return;
        var trayWindow=new MainWindow(new ProfileStore(Path.Combine(dir,"tray-test")));
        var sizeFolder=Path.Combine(dir,"size-test");
        trayWindow.RememberSize(sizeFolder);
        trayWindow.Width=780;
        trayWindow.Height=500;
        trayWindow.Show();
        try
        {
            trayWindow.ConnectTray();
            using var layouts=new System.Windows.Forms.ToolStripMenuItem();
            trayWindow.PopulateLayouts(layouts);
            Check(layouts.DropDownItems.Count==3,"tray layouts");
            trayWindow.Place.Text = "123";
            trayWindow.OpenTools(new Button { Tag = "Quick" },new());
            trayWindow.DestinationButton.RaiseEvent(new(Button.ClickEvent));
            await Task.Delay(150);
            Check(trayWindow.DestinationPopup.IsOpen && trayWindow.DestinationList.ActualWidth > 200 &&
                trayWindow.DestinationList.Items.Count == 1,"Quick Launch destination menu");
            trayWindow.CloseTools(trayWindow,new());
            var hwnd=new WindowInteropHelper(trayWindow).Handle;
            trayWindow.Session.RegisterActions(hwnd);
            int actionIndex=-1;
            trayWindow.Session.ActionRequested=i=>actionIndex=i;
            trayWindow.Session.Assign(1,0x758);
            bool triggered=false;
            trayWindow.Session.OnShortcut(hwnd,0x312,892,0,ref triggered);
            Check(triggered && actionIndex==1,"registered quick action");
            trayWindow.Session.Assign(1,0);
            triggered=false;
            trayWindow.Session.OnShortcut(hwnd,0x312,892,0,ref triggered);
            Check(!triggered,"removed shortcut");
            trayWindow.TrayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(180);
            Check(!trayWindow.IsVisible && trayWindow.Overlay.DesktopNotify!=null,"minimize to tray");
            Check(trayWindow.QuietIdle,"idle tray");
            trayWindow.Session.Quiet.IsChecked=false;
            Check(!trayWindow.QuietIdle,"quiet disabled");
            trayWindow.Session.Quiet.IsChecked=true;
            trayWindow.MonitorPage.Budget.Text="1300";
            Check(!trayWindow.QuietIdle,"RAM alerts keep sampling active");
            trayWindow.MonitorPage.Budget.Text="";
            trayWindow.RestoreTray();
            await Task.Delay(180);
            Check(trayWindow.IsVisible && trayWindow.WindowState==WindowState.Normal,"restore tray");
        }
        finally { trayWindow.Close(); }
        var reopened=new MainWindow(data);
        reopened.RememberSize(sizeFolder);
        Check(reopened.Width==Math.Min(780,Math.Max(reopened.MinWidth,SystemParameters.WorkArea.Width)) &&
            reopened.Height==Math.Min(500,Math.Max(reopened.MinHeight,SystemParameters.WorkArea.Height)),"restore window size");
        Note("Window size restored OK");
        Check(trayWindow.Overlay.DesktopNotify==null,"dispose tray");
        Note("Minimize, restore and dispose Windows tray icon OK");
        var background=new ResourcePage();
        background.Connect(new OverlayPage(),null);
        var host=new Window { Content=background,WindowState=WindowState.Minimized,ShowInTaskbar=false };
        host.Show();
        try
        {
            background.MiniButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var panel=Application.Current.Windows.OfType<MiniMonitor>().Single(w=>w.IsVisible);
            background.Visibility=Visibility.Collapsed;
            for (int i=0;i<3;i++)
            {
                background.Sample();
                await Task.Delay(1300);
            }
            Check(panel.IsVisible && panel.Load.Text!="—","minimized launcher updates mini");
            Note("Minimized launcher · live GPU "+panel.Graphics.Text);
            background.Add(snapshot);
            await Task.Delay(150);
            Check(panel.Graphics.Text=="35%" && panel.ClientRows.Items.Count==3 && panel.ActualHeight>=130,"floating panel growth");
            background.Add(manyClients);
            await Task.Delay(250);
            Check(panel.ActualHeight is >210 and <260 && panel.Scroller.ScrollableHeight>0,"six visible rows and scrolling");
            background.Sample();
            await Task.Delay(150);
            Check(panel.ActualHeight<100,"floating panel shrink");
        }
        finally { background.Save(); host.Close(); }
        var multi = new MainWindow(data);
        multi.MonitorPage.Eco.IsChecked = true;
        multi.PageClick(multi.OverlayTab,new RoutedEventArgs());
        multi.Overlay.PresetRoot=dir;
        await OverlayVerification.Concurrent(multi);
        Note("Two-window OCR, multiple regions, desktop callback, multipart crops, delivery failures, private counters, isolated pause, detach, dedup and F8 OK");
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
        Profile? repaired = null;
        var repair = new ProfileWindow(profileData,null,_ => throw new Exception("unexpected new profile"));
        repair.BeginRepair(p => { repaired = p; return null; });
        repair.Show();
        await repair.Start(false,folder);
        long repairId = 123;
        repair.ConfigureTestIdentity = core => {
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_,args) => {
                var body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { id = repairId, name = "SamplePlayer" }));
                args.Response = core.Environment.CreateWebResourceResponse(body,200,"OK","Content-Type: application/json");
            };
        };
        repair.Bind.IsEnabled = true;
        repair.Bind.RaiseEvent(new(Button.ClickEvent));
        for (int i=0; i<180 && !repair.Bind.IsEnabled; i++) await Task.Delay(100);
        Check(repair.IsVisible && repaired == null && repair.Message.Text.Contains("Switch to"), "repair rejects wrong ID");
        repairId = profileData.UserId;
        repair.Bind.RaiseEvent(new(Button.ClickEvent));
        for (int i=0; i<180 && repair.IsVisible; i++) await Task.Delay(100);
        Check(!repair.IsVisible && repaired?.Id == profileData.Id && repaired.UserId == repairId, "repair reuses verified WebView2 profile");
        Note("WebView2 sign-in repair and mismatch retry OK");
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
        async Task<ProfilePlay.Outcome> TestPlay(bool switchUser, bool generic, int status = 200)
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
                        new MemoryStream(System.Text.Encoding.UTF8.GetBytes(markup)),status,status == 200 ? "OK" : "Forbidden","Content-Type: text/html");
                };
                page.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
            };
            var outcome = await launch.Run(default);
            Note($"Play simulation: {outcome}, identity checks: {checks}");
            Check(checks == (generic || status != 200 ? 1 : 2), "identity checks on the profile route");
            if (status != 200) Check(launch.HttpStatus == status, "HTTP error captured");
            return outcome;
        }
        Check(await TestPlay(false,false) == ProfilePlay.Outcome.Started, "background request");
        Check(await TestPlay(true,false) == ProfilePlay.Outcome.WrongAccount, "changed web account must block launch");
        Check(await TestPlay(false,true) == ProfilePlay.Outcome.DesktopLink, "no desktop fallback");
        Check(await TestPlay(false,false,403) == ProfilePlay.Outcome.PageUnavailable, "HTTP 403 page failure");
        Note("Profile selection, Play action and changed identity checks OK");
        var temp = new ProfileWindow(profileData,null,_ => null);
        await temp.Start(true,folder).WaitAsync(TimeSpan.FromSeconds(6));
        Note("Profile removal OK");
        Note("Finished");
    }
}
#endif

