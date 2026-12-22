using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace RobloxTools;

public partial class OverlayPage : UserControl
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint handle, int id);
    const int StopId = 807;
    readonly Language[] languages = OcrEngine.AvailableRecognizerLanguages.ToArray();
    readonly ObservableCollection<OverlayClient> clients = [];
    internal IReadOnlyList<OverlayClient> Clients => clients;
    bool eco;
    int delay = 950;
    internal void SetScanDelay(int milliseconds)
    {
        delay = milliseconds;
        foreach (var client in clients) client.ScanDelay = delay;
    }
    internal readonly List<ClientStats> History = [];
    internal bool Busy => picking || monitors.Count != 0 || LivePanel.Visibility!=Visibility.Visible;
    internal void SetEco(bool enabled)
    {
        eco = enabled;
        UpdatePreviewStorage();
    }

    internal void UpdatePreviewStorage()
    {
        bool show = Visibility == Visibility.Visible && Window.GetWindow(this)?.WindowState != WindowState.Minimized;
        if (!show) RegionImage.Source=null;
        foreach (var c in clients)
            c.SetStorage(eco, show && Selected == c);
    }
    readonly HashSet<OverlayClient> monitors = [];
    readonly CancellationTokenSource lifetime = new();
    OverlayClient? Selected => ClientList.SelectedItem as OverlayClient;
    int nextNumber = 1;
    nint hotkey;
    bool picking, closed;
    TextWatch? previewWatch;
    internal Action<string,bool>? Report;
#if DEBUG
    internal Discord? TestDelivery;
#endif

    public OverlayPage()
    {
        InitializeComponent();
        ClientList.ItemsSource = clients;
        Matches.ItemsSource=matches;
        DeliveryChanged(this,new());
        Update();
    }

    internal void Sync(IEnumerable<GameWindow> windows)
    {
        if (closed) return;
        var found = windows.Distinct().ToArray();
        foreach (var old in clients.Where(c => !found.Contains(c.Window)).ToArray())
        {
            bool attached = old.Attached;
            old.Stats.Open.Stop();
            old.Detach();
            clients.Remove(old);
            if (attached) Note($"{old.Name} closed and was detached.");
        }
        foreach (var window in found)
            if (!clients.Any(c => c.Window == window))
            {
                var client = new OverlayClient(nextNumber++,window) { Eco = eco, ScanDelay = delay };
                clients.Add(client);
                History.Add(client.Stats);
            }
        if (Selected == null && clients.Count > 0) ClientList.SelectedIndex = 0;
        Update();
    }

    void Update()
    {
        int count = clients.Count(c => c.Attached);
        int running = monitors.Count;
        Count.Text = running > 0 ? $"{running} running  ·  {count} attached" : $"{count} attached";
        WatchText.IsEnabled = running == 0;
        Hook.IsEnabled = Ping.IsEnabled = running==0 && UseDiscord.IsChecked==true;
        RulesButton.IsEnabled = !picking && running == 0;
        StartButton.IsEnabled = running > 0 || (!picking && count > 0);
        StartButton.Content = running > 0 ? "Stop all" : "Start all";
        if (running>0)
        {
            StartButton.Background=(Brush)FindResource("resetAccent");
            StartButton.Foreground=Brushes.Black;
        }
        else
        {
            StartButton.ClearValue(BackgroundProperty);
            StartButton.ClearValue(ForegroundProperty);
        }
        KeyTip.Text = running > 0 && hotkey == 0 ? "F8 is in use" : "F8 stops all";
        int paused = monitors.Count(c => c.Paused);
        Report?.Invoke(running == 0 ? "Overlay off" : paused == running ? $"Overlay paused · {paused}" :
            $"Overlay on · {running - paused} active", running > 0);

        ClientList.IsEnabled = !picking;
        var client = Selected;
        Inspector.DataContext = client;
        Inspector.Visibility = Show(client?.Attached == true);
        Guide.Visibility = Show(client?.Attached != true);
        Guide.IsEnabled = client != null && !picking;
        MonitorContent.Visibility = Show(clients.Count > 0);
        StartButton.Visibility = KeyTip.Visibility = Show(clients.Count > 0 || running > 0);
        NoClients.Visibility = clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RegionsButton.IsEnabled=client!=null && !picking;
        DeliverySettings.IsEnabled=running==0;
        DeliverySettings.Opacity=running>0 ? .55 : 1;
        if (RegionsPanel.Visibility==Visibility.Visible && IsVisible) RefreshRegions();
        if (client == null) return;
        EmptyRegion.Visibility = client.Attached ? Visibility.Collapsed : Visibility.Visible;
        Select.Content = client.Attached ? $"Change · {client.Area.Width} × {client.Area.Height}" : "Attach & select area";
        Select.IsEnabled = !picking && !client.Running;
        LanguageButton.IsEnabled = !picking && !client.Running && languages.Length > 1;
        string name = "No OCR languages";
        if (languages.Length > 0)
        {
            string tag = languages[client.LanguageIndex].LanguageTag;
            try { name = CultureInfo.GetCultureInfo(tag).EnglishName; }
            catch (CultureNotFoundException) { name = tag; }
        }
        LanguageButton.Content = languages.Length > 1 ? name + "   ↻" : name;
        Single.Content = client.Running ? "Stop client" : "Start client";
        Single.IsEnabled = !picking && client.Attached;
    }

    void SelectedClient(object s, SelectionChangedEventArgs e) { UpdatePreviewStorage(); Update(); ShowMatch(); }
    void GoToAccounts(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow main) main.PageClick(main.AccountsTab, e);
    }

    async void PickNumber(object sender, RoutedEventArgs e)
    {
        if (Selected is { Attached: false } client) await Pick(client, true, 0);
    }

    void OpenDiscord(object sender, RoutedEventArgs e)
    {
        LivePanel.Visibility = Visibility.Collapsed;
        DiscordPanel.Visibility = Visibility.Visible;
        DeliveryChanged(sender, e);
    }

    void RefreshClick(object s, RoutedEventArgs e) => Sync(GameWindow.List());
    void FocusClient(object s, RoutedEventArgs e) => Selected?.Window.Focus();
    void HookChanged(object s, RoutedEventArgs e) => Hint.Visibility = Hook.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    void PingChanged(object s, TextChangedEventArgs e)
    {
        PingHint.Visibility = Ping.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool valid = DiscordPing.TryParse(Ping.Text, out var ping);
        PingType.Text = !valid ? "Invalid ID" : ping == null ? "Optional" : ping.IsRole ? "Role" : "User";
        if (!valid) PingType.Foreground=Brushes.LightSalmon;
        else PingType.SetResourceReference(ForegroundProperty,ping==null ? "muted" : "accent");
    }
    void WatchChanged(object s, TextChangedEventArgs e)
    {
        WatchHint.Visibility = WatchText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        previewWatch = string.IsNullOrWhiteSpace(WatchText.Text) ? null : new TextWatch(WatchText.Text);
        ShowMatch();
    }

    void PreviewChanged(object s, TextChangedEventArgs e) => ShowMatch();
    void ShowMatch()
    {
        MatchLabel.Text = Selected?.Regions.FirstOrDefault()?.Numeric==true || previewWatch == null || string.IsNullOrWhiteSpace(Recognized.Text) ? "" :
            previewWatch.Matches(Recognized.Text) || extras.Any(r => new TextWatch(r.Phrase).Matches(Recognized.Text)) ? "Match found" : "No match";
    }
    OcrEngine Engine(OverlayClient client) => OcrEngine.TryCreateFromLanguage(languages[client.LanguageIndex]) ?? throw new InvalidOperationException();

    void Note(string message, bool error = false)
    {
        Detail.Foreground = error ? Brushes.LightSalmon : (Brush)FindResource("muted");
        Detail.Text = message;
        if (RegionsPanel.Visibility==Visibility.Visible) RegionNote.Text=message;
    }

    async void NextLanguage(object s, RoutedEventArgs e)
    {
        if (Selected is not { Running: false } client || languages.Length < 2 || picking) return;
        client.LanguageIndex = (client.LanguageIndex + 1) % languages.Length;
        picking = true;
        Update();
        try
        {
            if (client.Preview is not { } image) return;
            var engine=Engine(client);
            var text = client.Regions[0].Numeric ? await Recognition.ReadNumber(image,engine) : await Recognition.Read(image,engine);
            foreach (var region in client.Regions.Skip(1).ToArray())
                if (region.Preview is {} extra) region.Text=region.Numeric ? await Recognition.ReadNumber(extra,engine) : await Recognition.Read(extra,engine);
            if (clients.Contains(client) && client.Attached) client.UpdatePreview(image,text);
        }
        catch (Exception) { Note("Could not read the selection. Check your Windows OCR languages.",true); }
        finally { picking = false; Update(); }
    }

    async void AttachClick(object s, RoutedEventArgs e)
    {
        if (picking || ((Button)s).DataContext is not OverlayClient client) return;
        ClientList.SelectedItem = client;
        if (!client.Attached) { await Pick(client); return; }
        client.Detach();
        Note($"{client.Name} detached.");
        Update();
    }

    async void PickClick(object s, RoutedEventArgs e)
    {
        if (Selected != null) await Pick(Selected);
    }

    async Task Pick(OverlayClient client,bool numeric=false,int? index=null)
    {
        if (picking || client.Running || closed) return;
        if (languages.Length == 0) { Note("Install a Windows OCR language pack first.",true); return; }
        var game = client.Window;
        if (!game.Exists) { Sync(GameWindow.List()); return; }
        picking = true;
        Update();
        Note($"Preparing {client.Name} · {client.Pid}…");
        var token = lifetime.Token;
        try
        {
            if (game.Minimized) { game.Focus(); await Task.Delay(500,token); }
            BitmapSource shot;
            using (var capture = new GameCapture(game)) shot = await capture.Read(Int32Rect.Empty,token);
            if (closed || !clients.Contains(client)) return;
            var picker = new Selection(shot) { Owner = Window.GetWindow(this) };
            picker.TitleText.Text = $"{client.Name} · {client.Pid}   —   Select the area to watch. Esc cancels.";
            picker.Owner.Activate();
            if (picker.ShowDialog() != true) { Note("Selection canceled."); return; }
            if (closed || !clients.Contains(client) || !game.Exists) return;
            var area = picker.Area;
            // Copy the region once so a small preview never retains the full screenshot.
            var image = new WriteableBitmap(new CroppedBitmap(shot,area));
            image.Freeze();
            bool number=index==null ? client.Regions.FirstOrDefault()?.Numeric==true : numeric;
            string text = number ? await Recognition.ReadNumber(image,Engine(client)) : await Recognition.Read(image,Engine(client));
            if (closed || !clients.Contains(client)) return;
            if (!client.Window.Exists) return;
            if (index==null) client.SetArea(shot.PixelWidth,shot.PixelHeight,area,image,text);
            else
            {
                if (client.Attached && (shot.PixelWidth!=client.Width || shot.PixelHeight!=client.Height))
                { Note("The window changed size. Detach and select the regions again.",true); return; }
                var list=Selections(client);
                var selection=new TrackedRegion(area,image,text,numeric);
                if (index<list.Count && selection.Tracker!=null && list[index.Value].Tracker is {} old)
                    selection.Tracker.Rule=old.Rule;
                if (index==list.Count) list.Add(selection);
                else list[index.Value]=selection;
                client.ReplaceRegions(shot.PixelWidth,shot.PixelHeight,list);
                client.Viewed=index.Value;
            }
            Note(text.Length == 0 ? "No text detected yet. Check the area and language." :
                $"{client.Name} attached. Review the preview before starting. Background windows are included.");
        }
        catch (Exception) { if (!closed) Note($"Could not capture {client.Name}. Restore the game in windowed mode and retry.",true); }
        finally { picking = false; Update(); }
    }

    internal nint Messages(nint h, int message, nint id, nint param, ref bool handled)
    {
        if (message == 0x312 && id == StopId) { handled = true; Stop(); }
        return 0;
    }

    internal Action? StopWindowAlerts;
    internal Action? StopReports;
    internal void StartAttached()
    {
        if (!Busy && !closed) Start(clients.Where(c=>c.Attached).ToArray());
    }
    internal Discord Sender
    {
        get
        {
#if DEBUG
            if (TestDelivery!=null) return TestDelivery;
#endif
            return Discord.Live;
        }
    }
    bool alertKey,reportKey;
    internal bool RequestReportKey(bool enabled)
    {
        reportKey=enabled;
        if (enabled) AcquireKey();
        else if (monitors.Count==0) ReleaseKey();
        return hotkey!=0;
    }
    internal bool RequestAlertKey(bool enabled)
    {
        alertKey=enabled;
        if (enabled) AcquireKey();
        else if (monitors.Count==0) ReleaseKey();
        return hotkey!=0;
    }

    void AcquireKey()
    {
        if (hotkey!=0 || Window.GetWindow(this) is not {} window) return;
        var owner = new WindowInteropHelper(window).Handle;
        if (owner != 0 && RegisterHotKey(owner, StopId, 0x4000, 0x77)) hotkey = owner;
    }

    void ReleaseKey()
    {
        if ((alertKey || reportKey) && !closed) return;
        if (hotkey != 0) UnregisterHotKey(hotkey, StopId);
        hotkey = 0;
    }

    internal void Shutdown()
    {
        closed = true;
        lifetime.Cancel();
        Stop();
        ReleaseKey();
    }
    internal void Stop(bool includeWindowAlerts=true)
    {
        StopReports?.Invoke();
        if (includeWindowAlerts) StopWindowAlerts?.Invoke();
        foreach (var client in monitors.ToArray()) client.Stop();
        if (monitors.Count > 0 && !closed) Note("Sending stopped for all clients.");
    }

    void StartClick(object s, RoutedEventArgs e)
    {
        if (monitors.Count > 0) Stop();
        else Start(clients.Where(c => c.Attached).ToArray());
    }
    void SingleClick(object s, RoutedEventArgs e)
    {
        if (Selected is not { } client) return;
        if (client.Running) { client.Stop(); Note($"{client.Name} stopped."); }
        else Start([client]);
    }

    void Start(OverlayClient[] targets)
    {
        if (picking || closed || targets.Length == 0) return;
        bool phrases=targets.Any(c=>c.Regions.Any(r=>!r.Numeric));
        if (phrases && previewWatch == null)
        {
            Note("Enter a word or phrase in Watch text first.", true);
            WatchText.Focus();
            return;
        }
        WatchRule[] rules;
        try { rules = !phrases ? [] : WatchRule.Validate([new(previewWatch!.Phrase,firstMessage,Ping.Text,firstCooldown),..extras]); }
        catch (FormatException ex) { Note(ex.Message,true); return; }
        Uri? hook=null;
        bool triggers=targets.Any(c=>c.Regions.Any(r=>r.Tracker?.Rule.Enabled==true));
        DiscordPing? numberPing=null;
        if (triggers && !DiscordPing.TryParse(Ping.Text,out numberPing)) { Note("Check the Discord ping for number alerts.",true); return; }
        if ((phrases || triggers) && UseDiscord.IsChecked==true && !string.IsNullOrWhiteSpace(Hook.Password))
        {
            hook=Discord.Parse(Hook.Password);
            if (hook==null) { OpenDiscord(this,new()); AlertsNote.Text="Check the Discord URL or turn off Use webhook."; Hook.Focus(); return; }
        }
        var options=new AlertOptions(KeepImages.IsChecked==true,hook!=null && UploadImages.IsChecked==true,
            Desktop.IsChecked==true ? DesktopNotify : null,Record,numberPing);
        AcquireKey();
        Note(!phrases && triggers ? (hook==null ? "Local number alerts on." : "Number alerts on · Discord text only.") :
            !phrases ? "Tracking numbers locally. Open Regions for earnings." :
            $"Watching {rules.Length} rule(s) per text region · {(hook==null ? "Local only" : options.UploadCrop ? "Discord with screenshots" : "Discord text only")}.");
        foreach (var client in targets)
            if (client.Attached && monitors.Add(client)) _ = RunClient(client,hook,rules,options);
        if (monitors.Count == 0) ReleaseKey();
        Update();
    }

    async Task RunClient(OverlayClient client, Uri? hook, WatchRule[] rules,AlertOptions options)
    {
        try { await client.Run(Sender,hook,Engine(client),rules,options); }
        catch (Exception) { if (!closed) Note($"Could not start OCR for {client.Name}.",true); }
        finally
        {
            monitors.Remove(client);
            if (monitors.Count == 0) ReleaseKey();
            if (!closed) Update();
        }
    }
}
