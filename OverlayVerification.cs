#if DEBUG
using System.IO;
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
    sealed class Mailbox : HttpMessageHandler
    {
        public readonly List<(Uri Hook, string Text, JsonElement Mentions)> Posts = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
            Posts.Add((req.RequestUri!,json.RootElement.GetProperty("content").GetString()!,
                json.RootElement.GetProperty("allowed_mentions").Clone()));
            return new HttpResponseMessage(HttpStatusCode.OK);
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
            await Task.Delay(1300);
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
            wins[1].Width += 80;
            await Task.Delay(350);
            page.Single.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>!pair[1].Attached && pair[1].Error.Contains("resized"), "resize requires reattachment");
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
