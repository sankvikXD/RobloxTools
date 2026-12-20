using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Net.Http;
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
    internal void SetEco(bool enabled)
    {
        eco = enabled;
        UpdatePreviewStorage();
    }

    internal void UpdatePreviewStorage()
    {
        bool show = Visibility == Visibility.Visible && Window.GetWindow(this)?.WindowState != WindowState.Minimized;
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
        Update();
    }

    internal void Sync(IEnumerable<GameWindow> windows)
    {
        if (closed) return;
        var found = windows.Distinct().ToArray();
        foreach (var old in clients.Where(c => !found.Contains(c.Window)).ToArray())
        {
            bool attached = old.Attached;
            old.Detach();
            clients.Remove(old);
            if (attached) Note($"{old.Name} closed and was detached.");
        }
        foreach (var window in found)
            if (!clients.Any(c => c.Window == window))
                clients.Add(new OverlayClient(nextNumber++,window) { Eco = eco });
        if (Selected == null && clients.Count > 0) ClientList.SelectedIndex = 0;
        Update();
    }

    void Update()
    {
        int count = clients.Count(c => c.Attached);
        int running = monitors.Count;
        Count.Text = running > 0 ? $"{running} running  ·  {count} attached" : $"{count} attached";
        Ping.IsEnabled = WatchText.IsEnabled = Hook.IsEnabled = running == 0;
        StartButton.IsEnabled = running > 0 || (!picking && count > 0);
        StartButton.Content = running > 0 ? "Stop all" : "Start all";
        StartButton.Background = (Brush)FindResource(running > 0 ? "resetAccent" : "accent");
        KeyTip.Text = running > 0 && hotkey == 0 ? "F8 is in use" : "F8 stops all";
        int paused = monitors.Count(c => c.Paused);
        Report?.Invoke(running == 0 ? "Overlay off" : paused == running ? $"Overlay paused · {paused}" :
            $"Overlay on · {running - paused} active", running > 0);

        ClientList.IsEnabled = !picking;
        var client = Selected;
        Inspector.DataContext = client;
        Inspector.Visibility = client == null ? Visibility.Collapsed : Visibility.Visible;
        Guide.Visibility = client == null ? Visibility.Visible : Visibility.Collapsed;
        NoClients.Visibility = clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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

    void SelectedClient(object s, SelectionChangedEventArgs e) { UpdatePreviewStorage(); Update(); }
    void RefreshClick(object s, RoutedEventArgs e) => Sync(GameWindow.List());
    void FocusClient(object s, RoutedEventArgs e) => Selected?.Window.Focus();
    void HookChanged(object s, RoutedEventArgs e) => Hint.Visibility = Hook.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    void PingChanged(object s, TextChangedEventArgs e)
    {
        PingHint.Visibility = Ping.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool valid = DiscordPing.TryParse(Ping.Text, out var ping);
        PingType.Text = !valid ? "Invalid ID" : ping == null ? "Optional" : ping.IsRole ? "Role" : "User";
        PingType.Foreground = !valid ? Brushes.LightSalmon : (Brush)FindResource(ping == null ? "muted" : "accent");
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
        MatchLabel.Text = previewWatch == null || string.IsNullOrWhiteSpace(Recognized.Text) ? "" :
            previewWatch.Matches(Recognized.Text) ? "Match found" : "No match";
    }
    OcrEngine Engine(OverlayClient client) => OcrEngine.TryCreateFromLanguage(languages[client.LanguageIndex]) ?? throw new InvalidOperationException();

    void Note(string message, bool error = false)
    {
        Detail.Foreground = error ? Brushes.LightSalmon : (Brush)FindResource("muted");
        Detail.Text = message;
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
            var text = await Recognition.Read(image,Engine(client));
            if (clients.Contains(client)) client.UpdatePreview(image,text);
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

    async Task Pick(OverlayClient client)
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
            string text = await Recognition.Read(image,Engine(client));
            if (closed || !clients.Contains(client)) return;
            client.SetArea(shot.PixelWidth,shot.PixelHeight,area,image,text);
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

    void ReleaseKey()
    {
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
    internal void Stop()
    {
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
        if (previewWatch == null)
        {
            Note("Enter a word or phrase in Watch text first.", true);
            WatchText.Focus();
            return;
        }
        string phrase = previewWatch.Phrase;
        var hook = Discord.Parse(Hook.Password);
        if (hook == null) { Note("Enter a valid Discord webhook URL for all clients.",true); Hook.Focus(); return; }
        if (!DiscordPing.TryParse(Ping.Text, out var ping))
        {
            Note("Enter a Discord user ID, role:ID or a mention. Leave Discord ping blank for no ping.",true);
            Ping.Focus();
            return;
        }
        var destination = new DiscordTarget(hook, ping);
        if (monitors.Count == 0)
        {
            var owner = new WindowInteropHelper(Window.GetWindow(this)).Handle;
            if (owner != 0 && RegisterHotKey(owner, StopId, 0x4000, 0x77)) hotkey = owner;
        }
        Note(ping == null ? "Watching in the background. One alert per appearance, without a ping." :
            $"Watching in the background. Each alert will mention the selected {(ping.IsRole ? "role" : "user")}.");
        foreach (var client in targets)
            if (client.Attached && monitors.Add(client)) _ = RunClient(client,destination,phrase);
        if (monitors.Count == 0) ReleaseKey();
        Update();
    }

    async Task RunClient(OverlayClient client, DiscordTarget destination, string phrase)
    {
        var delivery = Discord.Live;
#if DEBUG
        delivery = TestDelivery ?? delivery;
#endif
        try { await client.Run(delivery,destination,Engine(client),phrase); }
        catch (HttpRequestException ex)
        {
            Stop();
            Note(ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "Discord rejected the shared webhook. Check the URL." : "Discord delivery failed. Check your connection.",true);
        }
        catch (Exception) { if (!closed) Note($"Could not start OCR for {client.Name}.",true); }
        finally
        {
            monitors.Remove(client);
            if (monitors.Count == 0) ReleaseKey();
            if (!closed) Update();
        }
    }
}
