using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        TabPill.RenderTransform = tabOffset;
        foreach (FrameworkElement view in new FrameworkElement[] {
            Empty, Library, Session.Summary, Session.SetupPanel, Session.ActionsPanel, Session.ReportsPanel, Themes, DialogCard, SavedList, EntryEditor, FavoritesPanel, Nothing,
            Overlay.Guide, Overlay.NoClients, Overlay.DiscordPanel, Overlay.Inspector, Overlay.RegionsPanel, Overlay.AlertsPanel, Overlay.RulesPanel,
            MonitorPage.SystemGraphs, MonitorPage.ProcessList, MonitorPage.RamPanel,
            MonitorPage.ManagePanel, MonitorPage.EventPanel
        }) view.IsVisibleChanged += Reveal;
        InitLibrary();
        if (data==null) RememberSize(ProfileStore.Root);
        Themes.Folder=data==null ? ProfileStore.Root : null;
        Themes.Done=()=>PageClick(returnTab ?? AccountsTab,new RoutedEventArgs());
        MonitorPage.AlertChanged = warning => {
            MemoryWarning.Visibility = ShowIf(warning);
            ResourcesTab.ToolTip = warning ? "Player RAM threshold reached" : null;
        };
        MonitorPage.Connect(Overlay,data == null ? ProfileStore.Root : null);
        favoriteRoot=store.Folder;
        Overlay.CurrentPlace = () => Place.Text;
        Overlay.PresetRoot = data == null ? ProfileStore.Root : null;
        Session.NewRelease = available => {
            UpdateDot.Visibility = ShowIf(available);
            SessionTab.ToolTip = available ? "New version available" : null;
        };
        Session.Connect(Overlay,Overlay.PresetRoot);
        Session.ShowNews=()=>ShowNews(false);
        Session.ConfirmInstall=(version,install)=>Dialog($"Install v{version}?",
            "RobloxTools will exit and stop all monitoring. Windows Installer will start the verified download. The MSI is unsigned.",
            "Install & exit",()=>{ install(); Dispatcher.InvokeAsync(Close); return Task.FromResult(true); });
        Session.ActionRequested=QuickAction;
        MonitorPage.ReportTick=Session.ReportTick;
        if (data == null) new SavedInputs(this,ProfileStore.Root).Connect();
        Refresh();
        Overlay.Report = (message, active) => {
            StateLabel.Text = message;
            if (active) Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"accent");
            else Dot.Fill=Brushes.Gray;
        };
        StateChanged += (_, _) => {
            Overlay.UpdatePreviewStorage();
            Shell.Margin = WindowState == WindowState.Maximized ? new Thickness(8) : new Thickness(0);
            MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximize";
        };
        SizeChanged+=(_,_)=>ResizeNews();
        SourceInitialized += (_, _) => {
            if (data==null) ConnectTray();
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle).AddHook(Overlay.Messages);
            if (data==null) Session.RegisterActions(handle);
            UpdateGame();
            MonitorPage.Sample();
            timer.Tick += (_, _) => RefreshLauncher();
            timer.Start();
        };
        Loaded += (_, _) => UpdateCards();
        Closing += (_, _) => {
            timer.Stop();
            Session.Shutdown();
            MonitorPage.Save();
            lifetime.Cancel();
            Overlay.Shutdown();
            DisposeTray();
            foreach (var window in windows.Values.ToList()) window.Close();
        };
    }

    internal void RememberSize(string folder)
    {
        var path=System.IO.Path.Combine(folder,"window-size.txt");
        try
        {
            if (System.IO.File.Exists(path))
            {
                var parts=System.IO.File.ReadAllLines(path);
                if (parts.Length==2 && int.TryParse(parts[0],out int w) && int.TryParse(parts[1],out int h)
                    && w>=MinWidth && h>=MinHeight)
                {
                    Width=Math.Min(w,Math.Max(MinWidth,SystemParameters.WorkArea.Width));
                    Height=Math.Min(h,Math.Max(MinHeight,SystemParameters.WorkArea.Height));
                }
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        Closing+=(_,_)=>{
            var bounds=RestoreBounds;
            double w=WindowState==WindowState.Normal ? ActualWidth : bounds.Width;
            double h=WindowState==WindowState.Normal ? ActualHeight : bounds.Height;
            if (!(w>=MinWidth && h>=MinHeight)) return;
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                System.IO.File.WriteAllLines(path+".new",[Math.Round(w).ToString(),Math.Round(h).ToString()]);
                System.IO.File.Move(path+".new",path,true);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        };
    }

    int idleTicks;
    internal bool QuietIdle=>!IsVisible && Session.Quiet.IsChecked==true && !launching && MonitorPage.CanIdle &&
        !Overlay.Clients.Any(c=>c.Running) && !Session.Scheduled && Session.AutoGrid.IsChecked!=true;

    void RefreshLauncher()
    {
        if (QuietIdle && ++idleTicks<5) return;
        idleTicks=0;
        UpdateGame();
        MonitorPage.Sample();
        UpdateCards();
    }

    void UpdateGame()
    {
        var players = GameWindow.List();
        Overlay.Sync(players);
        Session.UpdateWindows();
        if (IsVisible) Session.Refresh();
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
                Overlay.Stop(false);
                MonitorPage.SetReset(true);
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
                finally { MonitorPage.SetReset(false); Back.IsEnabled = true; }
            });
        Confirm.IsDefault = false;
        Confirm.Background = (Brush)FindResource("resetAccent");
        Confirm.Foreground=Brushes.Black;
    }

    void LaunchDesktop(object s, RoutedEventArgs e)
    {
        if (launching) return;
        if (selectedServer!=null || InviteLink.LooksPrivate(Place.Text))
        { Dialog("Private server","Use Play on a linked account to open this invitation."); return; }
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
        AccountsPage.IsEnabled = DesktopButton.IsEnabled = ResetButton.IsEnabled = false;
        GameLabel.Text = "Starting Player · desktop account";
        try
        {
            uint error = await Task.Run(() => PlayerLauncher.Start(placeId, token), token);
            if (error != 0)
            {
                PlayerFailure(error, () => StartDesktop(placeId));
                return;
            }
            for (int attempt = 0; attempt < 24; attempt++)
            {
                await Task.Delay(500,token);
                if (PlayerLauncher.CountPlayerWindows() > before) return;
            }
            if (before == 0 && !PlayerLauncher.HasPlayerProcess())
            {
                RecoveryDialog("Player closed", "Player exited before a window appeared. Check for Roblox updates and try again.",
                    "Retry", () => StartDesktop(placeId));
                return;
            }
            GameLabel.Text = before > 0 ? "Launch requested · check Player" : "Player running · waiting for a window";
            showLaunchResultUntil = DateTime.UtcNow.AddSeconds(12);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { RecoveryDialog("Launch failed", "Check your Roblox Player installation and try again.", "Retry", () => StartDesktop(placeId)); }
        finally
        {
            launching = false;
            AccountsPage.IsEnabled = DesktopButton.IsEnabled = ResetButton.IsEnabled = true;
            UpdateGame();
        }
    }
    void QuickAction(int index)
    {
        if (lifetime.IsCancellationRequested || !IsEnabled) return;
        switch (index)
        {
            case 0:
                if (!IsVisible || WindowState==WindowState.Minimized || !IsActive) RestoreTray();
                else if (tray!=null) ToTray(this,new());
                else WindowState=WindowState.Minimized;
                break;
            case 1: MonitorPage.ToggleMini(this,new()); break;
            case 2: Overlay.StartAttached(); break;
            case 3:
                if (!Pages.IsEnabled) return;
                RestoreTray();
                PageClick(OverlayTab,new());
                break;
        }
    }

    void Minimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;
    void Exit(object s, RoutedEventArgs e) => Close();
    static Visibility ShowIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    Button? returnTab;
    void OpenThemes(object sender,RoutedEventArgs e)
    {
        if (Themes.Visibility==Visibility.Visible) { Themes.Done?.Invoke(); return; }
        returnTab=new[] { AccountsTab, OverlayTab, ResourcesTab, SessionTab }.FirstOrDefault(b=>b.Tag!=null);
        Themes.Begin();
        PageClick(ThemeButton,e);
    }

    readonly TranslateTransform tabOffset = new();
    int selectedTab;

    static DoubleAnimation Transition(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds)) {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    static void Reveal(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) AnimateView((FrameworkElement)sender);
    }

    static void AnimateView(FrameworkElement view)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var offset = new TranslateTransform();
        view.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.YProperty, Transition(7, 0, 210));
        view.BeginAnimation(OpacityProperty, Transition(.35, 1, 160));
    }

    void PositionTabs(object sender, SizeChangedEventArgs e) => MoveTab(false);

    void MoveTab(bool animate)
    {
        TabPill.Visibility = ShowIf(selectedTab >= 0);
        if (selectedTab < 0) return;
        double width = TabStrip.ActualWidth / 4;
        TabPill.Width = Math.Max(0, width - 6);
        double start = tabOffset.X;
        tabOffset.X = selectedTab * width;
        tabOffset.BeginAnimation(TranslateTransform.XProperty,
            animate && SystemParameters.ClientAreaAnimation ? Transition(start, selectedTab * width, 235) : null);
    }

    internal void PageClick(object s, RoutedEventArgs e)
    {
        if (Themes.Visibility==Visibility.Visible && s!=ThemeButton) Themes.Revert();
        Themes.Visibility=ShowIf(s==ThemeButton);
        ThemeButton.SetResourceReference(ForegroundProperty,s==ThemeButton ? "accent" : "muted");
        Button[] tabs = [AccountsTab, OverlayTab, ResourcesTab, SessionTab];
        foreach (var tab in tabs) tab.Tag = s == tab ? "on" : null;
        int previous = selectedTab;
        selectedTab = Array.FindIndex(tabs, tab => tab == s);
        MoveTab(previous >= 0 && previous != selectedTab);
        Session.Visibility = ShowIf(s == SessionTab);
        Session.Refresh();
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
        bool home=ToolsPanel.Visibility!=Visibility.Visible && FavoritesPanel.Visibility!=Visibility.Visible;
        Empty.Visibility = ShowIf(empty && home);
        Library.Visibility = ShowIf(!empty && home);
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
        var filter=entries.FirstOrDefault(e=>e.Id==filterId);
        GroupButton.Content=(filter?.Name??"All accounts")+"  ▾";
        var rows = store.Items.Where(p => filter==null || filter.Members.Contains(p.Id)).Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Nick.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Label.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(p => cards[p.Id]).ToList();
        Count.Text=filter==null ? store.Items.Length.ToString() : $"{rows.Count}/{store.Items.Length}";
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
            var presence = UpdatePresence(targets, details, token);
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

    async Task UpdatePresence(AccountCard[] targets, bool checkIdentity, CancellationToken token)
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
                try
                {
                    var state = await session.GetPresence(card.Account.UserId, token);
                    card.SetStatus(state);
                    if (checkIdentity || card.NeedsSignIn || state == PresenceState.Unknown)
                    {
                        var matches = await session.CheckSignIn(card.Account, token);
                        if (matches.HasValue && !windows.ContainsKey(card.Account.Id)) card.RequireSignIn(!matches.Value);
                    }
                }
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
        NewsLinks.Visibility=Visibility.Collapsed;
        NewsScroll.Visibility=Visibility.Collapsed;
        DialogCard.Width=438;
        Picker.Visibility = Visibility.Collapsed;
        Choices.ItemsSource = null;
        Confirm.Visibility = Visibility.Visible;
        DialogTitle.Text = title;
        DialogText.Text = body;
        Confirm.Content = ok;
        Confirm.IsDefault = true;
        Confirm.ClearValue(BackgroundProperty);
        Confirm.ClearValue(ForegroundProperty);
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
        if (Session.CaptureShortcut(e)) return;
        if (e.Key == Key.F1 && Pages.IsEnabled)
        {
            ShowGuide(s, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Modal.IsVisible) Cancel(s, e);
        else if (e.Key==Key.Escape && Themes.IsVisible) Themes.Done?.Invoke();
        else if (e.Key==Key.Escape && EntryEditor.IsVisible && EntryRows.HasItems) CancelEntry(s,e);
        else if (e.Key==Key.Escape && ToolsPanel.IsVisible) CloseTools(s,e);
        else if (e.Key==Key.Escape && FavoritesPanel.IsVisible) HideFavorites(s,e);
        else if (e.Key == Key.Escape) playAttempt?.Cancel();
        if (e.Key == Key.F8) Overlay.Stop();
    }
    void Cancel(object s, RoutedEventArgs e)
    {
        if (busy) return;
        NewsLinks.Visibility=Visibility.Collapsed;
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
    void GameKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ChooseProfile(sender, e);
    }

    void OpenSection(object sender, RoutedEventArgs e)
    {
        Button tab = ((Button)sender).Tag switch {
            "Overlay" => OverlayTab, "Resources" => ResourcesTab, _ => SessionTab
        };
        PageClick(tab, e);
        tab.Focus();
    }

    void ShowGuide(object sender, RoutedEventArgs e)
    {
        if (Overlay.IsVisible)
            Dialog("Watch a Roblox window",
                "Select a running window on the left.\n\nFor text alerts, enter a phrase in Watch text and click Attach to draw around the text.\n\nFor a counter, choose Track a number and select just the digits. Click Start client. Use Regions to add more areas. F8 stops all monitoring.");
        else if (MonitorPage.IsVisible)
            Dialog("Check performance",
                "Overview shows system usage and open Roblox windows. Use Clients to inspect one window over time.\n\nMini keeps a small monitor on top while you play. Eco mode skips text scans when the image stays the same.");
        else if (Session.IsVisible)
            Dialog("Review your session",
                "Open time shows how long each window has been open. OCR scans count text readings. Matches count detected phrases.\n\nUse Reports to review sessions or Quick actions to access common tasks.");
        else if (Themes.IsVisible)
            Dialog("Customize RobloxTools", "Choose a background theme and an accent color. The accent highlights buttons and the active tab.");
        else if (FavoritesPanel.IsVisible)
            Dialog("Favorite games", "Choose a saved game to use it with a linked account. Find more games from the Accounts page.");
        else if (ToolsPanel.IsVisible)
            Dialog("Account tools", "Quick Launch pairs a game with an account. Workspaces save a setup for later. Groups filter your account cards.\n\nPress Esc to return to your accounts.");
        else HowTo(sender, e);
    }

    void HowTo(object s, RoutedEventArgs e) => Dialog("Play with a linked account",
        "1. Click “Add account”, sign in to Roblox, then click “Link account”.\n\n2. Click “Find game” or paste a game link. Press Enter to choose an account, or click “Play as” on a card. “Web” opens its Roblox profile.\n\n3. “Desktop app” uses the last account signed in to Player. Only choose it if you want that desktop session.");
    string? SaveNew(Profile p)
    {
        if (store.Items.Any(a => a.UserId == p.UserId)) return "This account is already linked.";
        try { store.Save([p, ..store.Items]); }
        catch (Exception) { return "Could not save your profile list."; }
        filterId=null;
        Search.Clear();
        Refresh();
        CardScroll.ScrollToTop();
        nextPresence = nextDetails = DateTime.MinValue;
        return null;
    }
    internal string? SaveRepair(Profile verified)
    {
        var existing = store.Items.FirstOrDefault(p => p.Id == verified.Id);
        if (existing == null || existing.UserId <= 0 || existing.UserId != verified.UserId)
            return "This sign-in does not match the linked profile.";
        var updated = verified with { Label = existing.Label };
        store.Save(store.Items.Select(p => p.Id == verified.Id ? updated : p).ToArray());
        Refresh();
        cards[verified.Id].RequireSignIn(false);
        cards[verified.Id].SetStatus(PresenceState.Checking);
        nextPresence = DateTime.MinValue;
        GameLabel.Text = "Verified " + updated.Handle;
        showLaunchResultUntil = DateTime.UtcNow.AddSeconds(6);
        return null;
    }

    void RepairCard(object sender, RoutedEventArgs e) =>
        RepairProfile(((AccountCard)((Button)sender).DataContext).Account);

    async void RepairProfile(Profile profile)
    {
        if (!cards.ContainsKey(profile.Id)) return;
        if (profile.UserId <= 0)
        {
            Dialog("Missing account ID", "This older profile has no verified Roblox ID. Use Add account to link it again.");
            return;
        }
        try { await Open(profile, true); }
        catch (Exception) { Dialog("Repair unavailable", "Reopen the profile and try again."); }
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
        if (InviteLink.LooksPrivate(input)) return InviteLink.Normalize(input);
        var id = PlayerLauncher.ParsePlace(input);
        return id == 0 ? null : "https://www.roblox.com/games/" + id;
    }
    void InvalidPlace() => RecoveryDialog("Check the game link",
        "Enter a numeric Place ID, a Roblox game link or a valid private server invitation.", "Edit link", () =>
        {
            PageClick(AccountsTab, new());
            Place.Focus();
            Place.SelectAll();
        });

    bool TryGame(out ulong placeId)
    {
        placeId = 0;
        if (selectedServer!=null) return true;
        try
        {
            if (InviteLink.LooksPrivate(Place.Text)) { InviteLink.Normalize(Place.Text); return true; }
            placeId = PlayerLauncher.ParsePlace(Place.Text);
        }
        catch (FormatException) { InvalidPlace(); return false; }
        if (placeId > 0) return true;
        Place.Focus();
        if (SystemParameters.ClientAreaAnimation)
        {
            var nudge = new TranslateTransform();
            PlaceField.RenderTransform = nudge;
            nudge.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 4, TimeSpan.FromMilliseconds(85)) {
                AutoReverse = true, FillBehavior = FillBehavior.Stop
            });
        }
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
        Dialog("Choose an account",selectedServer!=null || InviteLink.LooksPrivate(Place.Text)
            ? "Open the private invitation in this account’s WebView2 window. Confirm joining on Roblox."
            : "RobloxTools will verify the signed-in user before opening the game.", "Cancel");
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
        if (selectedServer!=null || InviteLink.LooksPrivate(Place.Text))
        {
            try { await Open(profile); }
            catch (Exception) { RecoveryDialog("Could not open invitation","Check the link and the account sign-in.", "Retry", () => StartProfile(profile)); }
            return;
        }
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
            if (outcome == ProfilePlay.Outcome.Started)
            {
                cards[profile.Id].RequireSignIn(false);
                GameLabel.Text = $"Launch sent to Player · {profile.Handle}";
                showLaunchResultUntil = DateTime.UtcNow.AddSeconds(8);
            }
            else ProfileFailure(profile, outcome, launch.HttpStatus, launch.PlayerError);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                RecoveryDialog("Could not start the game", "Check WebView2, your connection and your Roblox sign-in.", "Retry", () => StartProfile(profile));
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

    async Task Open(Profile? p, bool repair = false)
    {
        string? target;
        try { target = p == null || repair ? null : selectedServer?.Link ?? GameUrl(Place.Text); }
        catch (FormatException) { Dialog("Check the game link", "Enter a numeric Place ID or a link like https://www.roblox.com/games/12345."); return; }
        if (p != null && windows.TryGetValue(p.Id, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            if (repair) existing.BeginRepair(SaveRepair);
            else if (target != null && !existing.Repairing) existing.Browse(target);
            return;
        }
        var view = new ProfileWindow(p, target, SaveNew);
        if (repair) view.BeginRepair(SaveRepair);
        windows.Add(view.Id, view);
        view.Closed += (_, _) => {
            windows.Remove(view.Id);
            if (p == null || view.Repairing) Activate();
            if (p != null) nextDetails = nextPresence = DateTime.MinValue;
        };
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
