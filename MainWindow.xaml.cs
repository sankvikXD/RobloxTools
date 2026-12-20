using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobloxTools;

public partial class MainWindow : Window
{
    readonly ProfileStore store;
    readonly Dictionary<Guid, ProfileWindow> windows = [];
    readonly Dictionary<Guid, AccountCard> cards = [];
    readonly CancellationTokenSource lifetime = new();
    bool updatingCards;
    DateTime nextPresence, nextDetails;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    Func<Task<bool>>? action;
    bool busy;
    bool launching;
    CancellationTokenSource? playAttempt;
    DateTime showLaunchResultUntil;

    public MainWindow(ProfileStore? data = null)
    {
        store = data ?? new ProfileStore();
        InitializeComponent();
        MonitorPage.AlertChanged = warning => {
            MemoryWarning.Visibility = ShowIf(warning);
            ResourcesTab.ToolTip = warning ? "Player RAM threshold reached" : null;
        };
        MonitorPage.Connect(Overlay,data == null ? ProfileStore.Root : null);
        if (data == null) new SavedInputs(this,ProfileStore.Root).Connect();
        Refresh();
        Overlay.Report = (message, active) => {
            StateLabel.Text = message;
            Dot.Fill = active ? (Brush)FindResource("accent") : Brushes.Gray;
        };
        StateChanged += (_, _) => {
            Overlay.UpdatePreviewStorage();
            Shell.Margin = WindowState == WindowState.Maximized ? new Thickness(8) : new Thickness(0);
            MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximize";
        };
        SourceInitialized += (_, _) => {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle).AddHook(Overlay.Messages);
            UpdateGame();
            MonitorPage.Sample();
            timer.Tick += (_, _) => { UpdateGame(); MonitorPage.Sample(); UpdateCards(); };
            timer.Start();
        };
        Loaded += (_, _) => UpdateCards();
        Closing += (_, _) => {
            timer.Stop();
            MonitorPage.Save();
            lifetime.Cancel();
            Overlay.Shutdown();
            foreach (var window in windows.Values.ToList()) window.Close();
        };
    }

    void UpdateGame()
    {
        var players = GameWindow.List();
        Overlay.Sync(players);
        if (launching || DateTime.UtcNow < showLaunchResultUntil) return;
        var count = players.Length;
        GameLabel.Text = count switch {
            0 => PlayerLauncher.HasPlayerProcess() ? "Player running · no visible window" : "Roblox is not running",
            1 => "1 Player window",
            _ => $"{count} Player windows"
        };
    }

    void ResetPlayer(object sender, RoutedEventArgs e)
    {
        if (launching || busy) return;
        try { ShowReset(PlayerReset.Find()); }
        catch (Exception) { Dialog("Reset unavailable", "Windows could not list the running Roblox Player processes. Please try again."); }
    }

    internal void ShowReset(PlayerReset.Snapshot snapshot)
    {
        var count = snapshot.Targets.Length;
        if (count == 0)
        {
            showLaunchResultUntil = DateTime.MinValue;
            UpdateGame();
            if (snapshot.Inaccessible > 0) Dialog("Reset unavailable", "Windows denied access to the running Player processes.");
            else Dialog("Nothing to reset", "No Roblox Player processes are running in this Windows session.");
            return;
        }
        var description = count == 1 ? "1 Roblox Player process" : $"{count} Roblox Player processes";
        var warning = snapshot.Inaccessible > 0 ? $" Windows denied access to {snapshot.Inaccessible} additional processes." : "";
        Dialog("Reset Roblox Player?",
            $"This will close {description} and disconnect any active games. Processes that do not exit will be stopped by force.{warning}\n\nYour saved accounts and Roblox Studio will stay intact.",
            "Reset Player", async () =>
            {
                Overlay.Stop();
                Confirm.Content = "Closing…";
                Back.IsEnabled = false;
                try
                {
                    int failed = await PlayerReset.CloseAsync(snapshot.Targets);
                    var remaining = PlayerReset.Find();
                    if (remaining.Targets.Length != 0 || remaining.Inaccessible != 0)
                    {
                        var reason = failed > 0 || remaining.Inaccessible > 0 ?
                            "Windows could not close or check every Player process." :
                            "A Player process started after the confirmation opened.";
                        Dialog("Reset incomplete", reason + " Check the running processes and try again.");
                        return false;
                    }
                    GameLabel.Text = "Player reset · all processes closed";
                    showLaunchResultUntil = DateTime.UtcNow.AddSeconds(5);
                    nextPresence = DateTime.MinValue;
                    return true;
                }
                catch (Exception)
                {
                    Dialog("Reset incomplete", "Windows could not verify that all Player processes closed. Please try again.");
                    return false;
                }
                finally { Back.IsEnabled = true; }
            });
        Confirm.IsDefault = false;
        Confirm.Background = (Brush)FindResource("resetAccent");
    }

    void LaunchDesktop(object s, RoutedEventArgs e)
    {
        if (launching) return;
        ulong placeId;
        try { placeId = PlayerLauncher.ParsePlace(Place.Text); }
        catch (FormatException) { InvalidPlace(); return; }
        var target = placeId == 0 ? "the desktop app" : $"place {placeId}";
        Dialog("Use the desktop account?",
            $"This opens {target} with the last account used in Roblox Player. It ignores linked profiles. To use a linked account, cancel and choose Play as on its card.",
            "Use desktop account", () =>
            {
                Dispatcher.InvokeAsync(() => StartDesktop(placeId));
                return Task.FromResult(true);
            });
        Confirm.IsDefault = false;
    }

    async void StartDesktop(ulong placeId)
    {
        if (launching || lifetime.IsCancellationRequested) return;
        var token = lifetime.Token;
        uint before = PlayerLauncher.CountPlayerWindows();
        showLaunchResultUntil = DateTime.MinValue;
        launching = true;
        ResetButton.IsEnabled = LaunchButton.IsEnabled = false;
        GameLabel.Text = "Starting Player · desktop account";
        try
        {
            uint error = await Task.Run(() => PlayerLauncher.Start(placeId, token), token);
            if (error != 0)
            {
                Dialog("Could not start Player", error switch {
                    2 => "RobloxPlayerBeta.exe was not found. Install or update Roblox Player or Bloxstrap first.",
                    191 => "The installed executable could not be verified as Roblox Corporation software. Update Roblox Player and retry.",
                    _ => $"Windows could not launch Roblox Player (error {error})."
                });
                return;
            }
            for (int attempt = 0; attempt < 24; attempt++)
            {
                await Task.Delay(500,token);
                if (PlayerLauncher.CountPlayerWindows() > before) return;
            }
            GameLabel.Text = before > 0 ? "Launch requested · no additional Player window detected" :
                PlayerLauncher.HasPlayerProcess() ? "Player running · waiting for a window" : "Player exited before a window appeared";
            showLaunchResultUntil = DateTime.UtcNow.AddSeconds(12);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Dialog("Launch failed", "Check your Roblox Player installation and try again."); }
        finally
        {
            launching = false;
            ResetButton.IsEnabled = LaunchButton.IsEnabled = true;
            UpdateGame();
        }
    }
    void Minimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;
    void Exit(object s, RoutedEventArgs e) => Close();
    static Visibility ShowIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    internal void PageClick(object s, RoutedEventArgs e)
    {
        foreach (var tab in new[] { AccountsTab, OverlayTab, ResourcesTab }) tab.Tag = s == tab ? "on" : null;
        Overlay.Visibility = ShowIf(s == OverlayTab);
        AccountsPage.Visibility = ShowIf(s == AccountsTab);
        MonitorPage.Visibility = ShowIf(s == ResourcesTab);
        Overlay.UpdatePreviewStorage();
        if (s == ResourcesTab) MonitorPage.RefreshView();
        if (s == AccountsTab) UpdateCards();
    }

    void Refresh()
    {
        bool empty = store.Items.Length == 0;
        Count.Text = store.Items.Length.ToString();
        Empty.Visibility = ShowIf(empty);
        Library.Visibility = ShowIf(!empty);
        var ids = store.Items.Select(p => p.Id).ToHashSet();
        foreach (var id in cards.Keys.Where(id => !ids.Contains(id)).ToArray()) cards.Remove(id);
        foreach (var p in store.Items)
        {
            if (cards.TryGetValue(p.Id, out var existing)) existing.SetProfile(p);
            else cards.Add(p.Id, new AccountCard(p));
        }
        FilterCards();
    }

    void FilterCards()
    {
        string q = Search.Text.Trim().TrimStart('@');
        var rows = store.Items.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Nick.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Label.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(p => cards[p.Id]).ToList();
        Nothing.Visibility = ShowIf(store.Items.Length > 0 && rows.Count == 0);
        Rows.ItemsSource = rows;
        SearchHint.Visibility = ShowIf(Search.Text.Length == 0);
    }
    void Filter(object s, TextChangedEventArgs e) { FilterCards(); CardScroll.ScrollToTop(); }

    async void UpdateCards()
    {
        if (updatingCards || !IsVisible || WindowState == WindowState.Minimized || !AccountsPage.IsVisible ||
            cards.Count == 0 || DateTime.UtcNow < nextPresence || lifetime.IsCancellationRequested) return;

        updatingCards = true;
        var token = lifetime.Token;
        nextPresence = DateTime.MaxValue;
        bool details = DateTime.UtcNow >= nextDetails;
        if (details) nextDetails = DateTime.UtcNow.AddMinutes(10);
        try
        {
            var targets = cards.Values.Where(c => c.Account.UserId > 0).ToArray();
            var presence = UpdatePresence(targets, token);
            foreach (var batch in targets.Chunk(50))
            {
                if (token.IsCancellationRequested) break;
                var missing = batch.Where(c => details || c.Avatar == null).ToArray();
                await Task.WhenAll(details ? UpdateNames(batch, token) : Task.CompletedTask,
                    missing.Length > 0 ? UpdateImages(missing, token) : Task.CompletedTask);
            }
            await presence;
        }
        finally
        {
            if (nextPresence == DateTime.MaxValue) nextPresence = DateTime.UtcNow.AddMinutes(MonitorPage.Eco.IsChecked == true ? 3 : 1);
            updatingCards = false;
        }
    }

    static async Task UpdateImages(AccountCard[] batch, CancellationToken token)
    {
        try { await PublicProfiles.Live.Avatars(batch, token); }
        catch (Exception) { /* Initials remain usable offline. */ }
    }

    async Task UpdateNames(AccountCard[] batch, CancellationToken token)
    {
        try
        {
            var names = await PublicProfiles.Live.Names(batch.Select(c => c.Account.UserId).ToArray(), token);
            if (token.IsCancellationRequested) return;
            // Merge with current records so a request cannot undo a local edit or removal.
            var next = store.Items.Select(p => {
                var user = names.FirstOrDefault(u => u.Id == p.UserId);
                if (user == null) return p;
                string label = p.DisplayName == null && p.Label == user.DisplayName ? "" : p.Label;
                return p with { Nick = user.Name, DisplayName = user.DisplayName, Label = label };
            }).ToArray();
            if (next.SequenceEqual(store.Items)) return;
            store.Save(next);
            Refresh();
        }
        catch (Exception) { /* Keep saved names if the public lookup or write fails. */ }
    }

    async Task UpdatePresence(AccountCard[] targets, CancellationToken token)
    {
        if (targets.Length == 0) return;
        try
        {
            var env = await RobloxSession.EnvironmentAsync();
            foreach (var card in targets)
            {
                if (token.IsCancellationRequested || !AccountsPage.IsVisible || WindowState == WindowState.Minimized)
                {
                    nextPresence = DateTime.MinValue;
                    return;
                }
                if (!cards.ContainsKey(card.Account.Id)) continue;
                var session = new RobloxSession(env, card.Account.Id);
                try { card.SetStatus(await session.GetPresence(card.Account.UserId, token)); }
                catch (Exception) { card.SetStatus(PresenceState.Unknown); }
            }
        }
        catch (Exception)
        {
            foreach (var card in targets) card.SetStatus(PresenceState.Unknown);
        }
    }
    void PlaceChanged(object s, TextChangedEventArgs e)
    {
        PlaceHint.Text = "Game link or Place ID";
        PlaceHint.Visibility = ShowIf(Place.Text.Length == 0);
    }

    void Dialog(string title, string body, string ok = "OK", Func<Task<bool>>? accept = null, Profile? edit = null)
    {
        Picker.Visibility = Visibility.Collapsed;
        Choices.ItemsSource = null;
        Confirm.Visibility = Visibility.Visible;
        DialogTitle.Text = title;
        DialogText.Text = body;
        Confirm.Content = ok;
        Confirm.IsDefault = true;
        Confirm.ClearValue(BackgroundProperty);
        Error.Visibility = Visibility.Collapsed;
        Fields.Visibility = ShowIf(edit != null);
        Back.Visibility = ShowIf(accept != null);
        action = accept;
        Modal.Visibility = Visibility.Visible;
        Pages.IsEnabled = false;
        if (edit != null)
        {
            Nick.Text = edit.Nick;
            LabelInput.Text = edit.Label;
            LabelInput.Focus();
            LabelInput.SelectAll();
        }
        else if (accept != null) Back.Focus();
        else Confirm.Focus();
    }
    void KeyPressed(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Modal.IsVisible) Cancel(s, e);
        else if (e.Key == Key.Escape) playAttempt?.Cancel();
        if (e.Key == Key.F8) Overlay.Stop();
    }
    void Cancel(object s, RoutedEventArgs e)
    {
        if (busy) return;
        Pages.IsEnabled = true;
        Modal.Visibility = Visibility.Collapsed;
        action = null;
    }
    async void Accept(object s, RoutedEventArgs e)
    {
        if (busy) return;
        bool done = false;
        try
        {
            busy = true;
            Confirm.IsEnabled = false;
            done = action == null || await action();
        }
        catch (Exception)
        {
            Error.Text = "Could not update this profile. Check WebView2 and make sure you can write to the app data folder.";
            Error.Visibility = Visibility.Visible;
        }
        finally { busy = false; Confirm.IsEnabled = true; }
        if (done) Cancel(s, e);
    }
    void HowTo(object s, RoutedEventArgs e) => Dialog("How to add an account",
        "1. Click “Add account”, sign in to Roblox, then click “Link account”.\n\n2. Enter a Place ID and click “Play as” on the account you want. Use the globe to browse games or renew your sign-in.\n\n3. “Desktop app” uses the last account signed in to Player. Only choose it if you want that desktop session.");
    string? SaveNew(Profile p)
    {
        if (store.Items.Any(a => a.UserId == p.UserId)) return "This account is already linked.";
        try { store.Save([p, ..store.Items]); }
        catch (Exception) { return "Could not save your profile list."; }
        Search.Clear();
        Refresh();
        CardScroll.ScrollToTop();
        nextPresence = nextDetails = DateTime.MinValue;
        return null;
    }
    void Edit(object s, RoutedEventArgs e)
    {
        var p = ((AccountCard)((Button)s).DataContext).Account;
        Dialog("Edit account label", "Only RobloxTools shows this label.", "Save", () => {
            store.Save(store.Items.Select(x => x.Id == p.Id ? x with { Label = LabelInput.Text.Trim() } : x).ToArray());
            Refresh();
            return Task.FromResult(true);
        }, p);
    }
    void Remove(object s, RoutedEventArgs e)
    {
        var p = ((AccountCard)((Button)s).DataContext).Account;
        Dialog("Remove profile?", "This will close the window for " + p.Handle + " and delete its WebView2 data from this PC. Your Roblox account will stay intact.", "Remove", async () => {
            if (windows.TryGetValue(p.Id, out var open)) open.DeleteData();
            else
            {
                var temp = new ProfileWindow(p, null, SaveNew);
                try { await temp.Start(true); }
                catch { temp.Close(); throw; }
            }
            store.Save(store.Items.Where(x => x.Id != p.Id).ToArray());
            Refresh();
            return true;
        });
    }

    internal static string? GameUrl(string input)
    {
        var id = PlayerLauncher.ParsePlace(input);
        return id == 0 ? null : "https://www.roblox.com/games/" + id;
    }
    void InvalidPlace() => Dialog("Check the game link", "Enter a numeric Place ID or a link like https://www.roblox.com/games/12345.");

    bool TryGame(out ulong placeId)
    {
        placeId = 0;
        try { placeId = PlayerLauncher.ParsePlace(Place.Text); }
        catch (FormatException) { InvalidPlace(); return false; }
        if (placeId > 0) return true;
        Place.Focus();
        PlaceHint.Text = "Enter a Place ID or game link to play";
        GameLabel.Text = "Choose a game first";
        showLaunchResultUntil = DateTime.UtcNow.AddSeconds(6);
        return false;
    }

    void ChooseProfile(object s, RoutedEventArgs e)
    {
        if (!TryGame(out _)) return;
        var options = Rows.Items.Cast<AccountCard>().ToArray();
        if (options.Length == 0) { Dialog("No matching accounts", "Clear the search and try again."); return; }
        Dialog("Choose an account", "RobloxTools will verify the signed-in user before opening the game.", "Cancel");
        Choices.ItemsSource = options;
        Picker.Visibility = Visibility.Visible;
    }
    void ChooseCard(object s, RoutedEventArgs e)
    {
        var card = (AccountCard)((Button)s).DataContext;
        Cancel(s, e);
        StartProfile(card.Account);
    }
    void PlayProfile(object s, RoutedEventArgs e) => StartProfile(((AccountCard)((Button)s).DataContext).Account);

    void CancelPlay(object sender, RoutedEventArgs e) => playAttempt?.Cancel();

    async void StartProfile(Profile profile)
    {
        if (launching || !cards.ContainsKey(profile.Id) || !TryGame(out var placeId)) return;
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        playAttempt = attempt;
        var token = attempt.Token;
        launching = true;
        AccountsPage.IsEnabled = DesktopButton.IsEnabled = ResetButton.IsEnabled = false;
        StopPlay.Visibility = Visibility.Visible;
        GameLabel.Text = "Starting game as " + profile.Handle + "…";
        showLaunchResultUntil = DateTime.MinValue;
        try
        {
            var env = await RobloxSession.EnvironmentAsync().WaitAsync(token);
            token.ThrowIfCancellationRequested();
            var launch = new ProfilePlay(env,profile,placeId);
            var outcome = await launch.Run(token);
            token.ThrowIfCancellationRequested();
            switch (outcome)
            {
                case ProfilePlay.Outcome.Started:
                    GameLabel.Text = $"Launch sent to Player · {profile.Handle}";
                    showLaunchResultUntil = DateTime.UtcNow.AddSeconds(8);
                    break;
                case ProfilePlay.Outcome.WrongAccount:
                    Dialog("Check your account", $"Open the globe on this card, sign in as {profile.Handle}, then try again.");
                    break;
                case ProfilePlay.Outcome.DesktopLink:
                    Dialog("Launch stopped","Roblox offered a link that could use the previous desktop account. No other session was started.");
                    break;
                case ProfilePlay.Outcome.PlayerUnavailable:
                    Dialog("Player unavailable","Could not start a verified RobloxPlayerBeta.exe. Check your Roblox Player or Bloxstrap installation.");
                    break;
                default:
                    Dialog("Game did not start", $"Check the Place ID and your connection. If Roblox needs confirmation, use the globe on {profile.Handle} to review the game page.");
                    break;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) Dialog("Could not start the game", "Check WebView2, your connection and your Roblox sign-in.");
        }
        finally
        {
            playAttempt = null;
            launching = false;
            StopPlay.Visibility = Visibility.Collapsed;
            AccountsPage.IsEnabled = DesktopButton.IsEnabled = ResetButton.IsEnabled = true;
            UpdateGame();
        }
    }

    async Task Open(Profile? p)
    {
        string? target;
        try { target = p == null ? null : GameUrl(Place.Text); }
        catch (FormatException) { Dialog("Check the game link", "Enter a numeric Place ID or a link like https://www.roblox.com/games/12345."); return; }
        if (p != null && windows.TryGetValue(p.Id, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            if (target != null) existing.Browse(target);
            return;
        }
        var view = new ProfileWindow(p, target, SaveNew);
        windows.Add(view.Id, view);
        view.Closed += (_, _) => { windows.Remove(view.Id); if (p == null) Activate(); };
        view.Show();
        await view.Start();
    }
    async void Add(object s, RoutedEventArgs e) => await Open(null);
    async void OpenProfile(object s, RoutedEventArgs e) => await Open(((AccountCard)((Button)s).DataContext).Account);
    void OpenAll(object s, RoutedEventArgs e)
    {
        try { GameUrl(Place.Text); }
        catch (FormatException) { Dialog("Check the game link", "Enter a numeric Place ID or a Roblox game link."); return; }
        var items = Rows.ItemsSource.Cast<AccountCard>().Select(c => c.Account).ToList();
        if (items.Count == 0) return;
        Dialog("Open all matching profiles?", $"Profiles to open: {items.Count}. Click Play on the game page in each window. Roblox controls how many game clients can run at once.", "Open", async () => {
            var openings = items.Select(profile => Open(profile)).ToList();
            await Task.WhenAll(openings);
            return true;
        });
    }
    void Tile(object s, RoutedEventArgs e)
    {
        var handles = windows.Values.Select(w => new WindowInteropHelper(w).Handle).ToArray();
        if (handles.Length == 0) Dialog("No profile windows open", "Open at least one account first.");
        else if (!GameWindow.ArrangeProfiles(new WindowInteropHelper(this).Handle, handles, handles.Length))
            Dialog("Could not tile windows", "Make sure the profile windows are still open and try again.");
    }
}
