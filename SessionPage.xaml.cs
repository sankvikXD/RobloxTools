using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace RobloxTools;

public partial class SessionPage : UserControl
{
    OverlayPage overlay = null!;
    string? preferences;
    readonly System.Windows.Threading.DispatcherTimer updateTimer=new() { Interval=TimeSpan.FromHours(6) };
    InstallerAsset? offer, ready;
    readonly bool msi;
    bool checking;
    bool installRequested;
    CancellationTokenSource? transfer;
    readonly Stopwatch elapsed = Stopwatch.StartNew();
    readonly CancellationTokenSource lifetime = new();
    internal Action<bool>? NewRelease;

    public SessionPage() : this(InstallerAsset.InstalledByMsi) { }

    internal SessionPage(bool installed)
    {
        InitializeComponent();
        VersionNote.Text=UpdateNote.Text=$"RobloxTools v{Releases.Installed}";
        msi=installed;
        InstallAuto.IsEnabled=msi;
        UpdateHelp.Text=msi
            ? "Auto-update checks GitHub at startup and every 6 hours. The unsigned MSI is checked against GitHub’s SHA-256 and installed when you exit."
            : "Portable build · use GitHub for ZIP updates. Automatic installation requires the MSI version.";
    }

    internal void Connect(OverlayPage page,string? root)
    {
        overlay=page;
        overlay.StopReports=StopReports;
        overlay.Hook.PasswordChanged+=(_,_)=>StopReports();
        overlay.UseDiscord.Unchecked+=(_,_)=>StopReports();
        InitActions(root);
        IsVisibleChanged+=(_,_)=>{ if (!IsVisible) CancelRecording(); };
        if (root == null) return;
        preferences=root;
        Quiet.IsChecked=!File.Exists(Path.Combine(root,"quiet-disabled"));
        InstallAuto.IsChecked=msi && File.Exists(Path.Combine(root,"auto-install"));
        Automatic.IsChecked=InstallAuto.IsChecked==true || File.Exists(Path.Combine(root,"check-updates"));
        Automatic.IsEnabled=InstallAuto.IsChecked!=true;
        updateTimer.Tick+=async (_,_)=>await CheckUpdates();
        if (InstallAuto.IsChecked==true) updateTimer.Start();
        if (Automatic.IsChecked == true) _ = CheckUpdates();
    }

    internal void Shutdown()
    {
        StopReports();
        updateTimer.Stop();
        UnregisterActions();
        lifetime.Cancel();
    }

    internal void BackToSession(object sender,RoutedEventArgs e)
    {
        CancelRecording();
        ReportImages.Children.Clear();
        SetupPanel.Visibility=ReportsPanel.Visibility=ActionsPanel.Visibility=Visibility.Collapsed;
        Summary.Visibility=Visibility.Visible;
        Refresh();
    }

    static string Time(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";

    internal void Refresh()
    {
        if (Visibility != Visibility.Visible) return;
        var history=overlay.History;
        Duration.Text=Time(elapsed.Elapsed);
        Players.Text=overlay.Clients.Count.ToString();
        Scans.Text=history.Sum(s=>s.Scans).ToString("N0");
        Alerts.Text=history.Sum(s=>s.Alerts).ToString("N0");
        Empty.Visibility=history.Count==0 ? Visibility.Visible : Visibility.Collapsed;
        StatsRows.ItemsSource=history.Select(s=>new {
            Name=s.Name, Status=s.Open.IsRunning ? "Open" : "Closed",
            Opacity=s.Open.IsRunning ? 1 : .6,
            Open=Time(s.Open.Elapsed), Peak=s.PeakBytes == 0 ? "—" : $"{s.PeakBytes/1048576d:N0} MB",
            Time=Time(s.Clock.Elapsed),s.Scans,s.Skips,s.Alerts
        }).ToArray();
    }

    internal void ResetStats(object sender,RoutedEventArgs e)
    {
        overlay.History.RemoveAll(s=>!s.Open.IsRunning);
        foreach (var s in overlay.History) s.Reset();
        elapsed.Restart();
        Refresh();
    }

    GameWindow[] lastWindows = [];

    internal void UpdateWindows()
    {
        if (AutoGrid.IsChecked != true) return;
        if (overlay.Busy || overlay.Clients.Any(c=>c.Attached))
        {
            LayoutNote.Text="Auto grid paused · detach clients to resume";
            lastWindows=[];
            return;
        }
        var targets=overlay.Clients.Select(c=>c.Window).Where(w=>w.Exists && !w.Minimized).ToArray();
        if (targets.Length < 2)
        {
            lastWindows=[];
            LayoutNote.Text="Waiting for two restored Player windows";
            return;
        }
        if (targets.SequenceEqual(lastWindows)) return;
        lastWindows=targets;
        LayoutNote.Text=PlayerLayout.Arrange(new WindowInteropHelper(Window.GetWindow(this)).Handle,targets,"Grid");
    }

    void AutoChanged(object sender,RoutedEventArgs e)
    {
        lastWindows=[];
        LayoutNote.Text="Use this monitor · minimized windows stay put";
        UpdateWindows();
    }

    void Tile(object sender,RoutedEventArgs e)=>Arrange((string)((Button)sender).Tag);

    internal string Arrange(string mode)
    {
        if (overlay.Busy || overlay.Clients.Any(c=>c.Attached))
        {
            return LayoutNote.Text="Stop monitoring and detach clients before resizing.";
        }
        AutoGrid.IsChecked=false;
        var found=GameWindow.List().ToHashSet();
        var targets=overlay.Clients.Select(c=>c.Window).Where(w=>found.Contains(w) && !w.Minimized).ToArray();
        return LayoutNote.Text=PlayerLayout.Arrange(new WindowInteropHelper(Window.GetWindow(this)).Handle,targets,mode);
    }

    async void CheckClick(object sender,RoutedEventArgs e) => await CheckUpdates();

    internal async Task CheckUpdates(Func<CancellationToken,Task<ReleaseInfo>>? fetch=null)
    {
        if (checking || transfer!=null || lifetime.IsCancellationRequested) return;
        checking=true;
        Download.IsEnabled=CheckButton.IsEnabled=false;
        UpdateNote.Text="Checking GitHub…";
        try
        {
            var latest=await (fetch ?? Releases.Latest)(lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            bool newer=latest.Version>Releases.Installed;
            offer=newer && msi ? latest.Installer : null;
            if (ready!=offer) ready=null;
            Download.Visibility=offer!=null ? Visibility.Visible : Visibility.Collapsed;
            Download.Content=ready!=null ? "Install & exit" : "Download MSI";
            NewRelease?.Invoke(newer);
            VersionNote.Text=newer ? $"v{latest.Version} available · Check setup" : $"RobloxTools v{Releases.Installed}";
            UpdateNote.Text=newer ? $"v{latest.Version} available · "+(offer==null ? "Open GitHub to update manually." : $"installed v{Releases.Installed}") :
                $"v{Releases.Installed} · No newer stable release";
            if (offer!=null && InstallAuto.IsChecked==true) await StageUpdate(offer);
        }
        catch (Exception) { UpdateNote.Text=$"v{Releases.Installed} · GitHub check failed. Try later."; }
        finally { checking=false; Download.IsEnabled=CheckButton.IsEnabled=true; }
    }

    async Task StageUpdate(InstallerAsset asset)
    {
        if (preferences==null || transfer!=null) return;
        Download.IsEnabled=CheckButton.IsEnabled=false;
        UpdateNote.Text=$"Downloading and verifying v{asset.Version}…";
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        transfer=cancel;
        try
        {
            await Task.Run(()=>asset.Stage(preferences,cancel.Token));
            cancel.Token.ThrowIfCancellationRequested();
            ready=asset;
            Download.Content="Install & exit";
            UpdateNote.Text=$"v{asset.Version} · SHA-256 verified. "+(InstallAuto.IsChecked==true ? "Will install on exit." : "Ready to install.");
        }
        catch (Exception)
        {
            ready=null;
            Download.Content="Download MSI";
            UpdateNote.Text=cancel.IsCancellationRequested ? "Download cancelled." : "Download or verification failed. Nothing will install.";
        }
        finally { transfer=null; Download.IsEnabled=CheckButton.IsEnabled=true; }
    }

    async void DownloadClick(object sender,RoutedEventArgs e)
    {
        if (ready!=null) ConfirmInstall?.Invoke(ready.Version,()=>installRequested=true);
        else if (offer!=null) await StageUpdate(offer);
    }

    internal InstallerAsset? PendingInstaller=>installRequested || InstallAuto.IsChecked==true ? ready : null;

    internal void InstallOnExit()
    {
        if (PendingInstaller is not {} pending || preferences==null) return;
        try { pending.Install(preferences); }
        catch (Exception) { MessageBox.Show("Could not verify or start the update. Check GitHub releases.","RobloxTools"); }
    }

    bool SetFlag(string name,bool value)
    {
        if (preferences==null) return true;
        var path=Path.Combine(preferences,name);
        try
        {
            if (value) { Directory.CreateDirectory(preferences); File.WriteAllText(path,"on"); }
            else File.Delete(path);
            return true;
        }
        catch (Exception) { VersionNote.Text=UpdateNote.Text="Could not save your preference."; return false; }
    }

    internal void ToggleQuiet(object sender,RoutedEventArgs e)
    {
        if (!SetFlag("quiet-disabled",Quiet.IsChecked!=true)) Quiet.IsChecked=Quiet.IsChecked!=true;
    }

    void ToggleAuto(object sender,RoutedEventArgs e)
    {
        if (!SetFlag("check-updates",Automatic.IsChecked==true)) Automatic.IsChecked=Automatic.IsChecked!=true;
    }

    async void ToggleInstall(object sender,RoutedEventArgs e)
    {
        bool enabled=InstallAuto.IsChecked==true;
        if (!SetFlag("auto-install",enabled)) { InstallAuto.IsChecked=!enabled; return; }
        Automatic.IsEnabled=!enabled;
        Automatic.IsChecked=enabled || (preferences!=null && File.Exists(Path.Combine(preferences,"check-updates")));
        if (enabled)
        {
            updateTimer.Start();
            await CheckUpdates();
        }
        else
        {
            transfer?.Cancel();
            updateTimer.Stop();
            UpdateNote.Text="Automatic installation off.";
        }
    }

    void OpenRelease(object sender,RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Releases.Page) { UseShellExecute=true }); }
        catch (Exception) { UpdateNote.Text="Open the RobloxTools releases page on GitHub."; }
    }
}
