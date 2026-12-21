using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace RobloxTools;

public partial class ProfileWindow : Window
{
    const string HomeUrl = "https://www.roblox.com/home";
    readonly Guid id;
    string start;
    Func<Profile, string?>? repair;
    readonly Func<Profile, string?> save;
    Profile? account;
    bool closed, checking, deleting;
    ulong navigation;
    bool verifyingLaunch;
    readonly CancellationTokenSource lifetime = new();
#if DEBUG
    internal Action<CoreWebView2>? ConfigureTestIdentity;
#endif
    public Guid Id => id;
    internal bool Repairing => repair != null;

    public ProfileWindow(Profile? profile, string? game, Func<Profile, string?> save)
    {
        InitializeComponent();
        this.save = save;
        account = profile;
        id = profile?.Id ?? Guid.NewGuid();
        start = profile == null ? "https://www.roblox.com/login" : game ?? HomeUrl;
        Title = profile == null ? "Sign in to Roblox  ·  RobloxTools" : profile.Handle + "  ·  RobloxTools";
        Bind.Visibility = profile == null ? Visibility.Visible : Visibility.Collapsed;
        Closed += (_, _) => {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            if (account == null && !deleting && Web.CoreWebView2 != null)
            {
                try { Web.CoreWebView2.Profile.Delete(); } catch (Exception) { }
            }
            Web.Dispose();
        };
    }

    internal async Task Start(bool deleteOnly = false, string? folder = null)
    {
        deleting = deleteOnly;
        try
        {
            if (deleteOnly)
            {
                // WebView2 creates its controller only once the WPF host has loaded.
                Opacity = 0;
                ShowActivated = false;
                ShowInTaskbar = false;
                Show();
            }
            var env = await RobloxSession.EnvironmentAsync(folder);
            if (closed) return;
            var options = env.CreateCoreWebView2ControllerOptions();
            options.ProfileName = RobloxSession.ProfileName(id);
            await Web.EnsureCoreWebView2Async(env, options);
            if (closed) return;
            var browser = Web.CoreWebView2;
            if (deleteOnly) { DeleteData(); return; }
            browser.Settings.IsPasswordAutosaveEnabled = false;
            browser.Settings.IsGeneralAutofillEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
            browser.NavigationStarting += (_, e) => {
                if (!Allowed(e.Uri))
                {
                    if (!ProfilePlay.IsGameLaunch(e.Uri))
                    {
                        e.Cancel = true;
                        if (Player(e.Uri)) BlockDesktopLink();
                    }
                    return;
                }
                navigation = e.NavigationId;
                Info.Text = new Uri(e.Uri).Host;
                Notice.Visibility = Visibility.Collapsed;
                Bind.IsEnabled = false;
            };
            browser.NewWindowRequested += (_, e) => {
                e.Handled = true;
                if (Allowed(e.Uri)) browser.Navigate(e.Uri);
            };
            browser.LaunchingExternalUriScheme += CheckLaunch;
            browser.NavigationCompleted += LoadedPage;
            if (folder == null) browser.Navigate(start);
        }
        catch (Exception)
        {
            if (deleteOnly) throw;
            if (!closed) Warn("Could not start WebView2. Check that Microsoft Edge WebView2 Runtime is installed, then reopen this window.");
        }
    }

    internal void DeleteData()
    {
        deleting = true;
        Web.CoreWebView2.Profile.Delete();
        Close();
    }

    static bool Player(string value) => value.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("roblox:", StringComparison.OrdinalIgnoreCase);

    // Let WebView2 hand the official Play action to Windows unchanged. Generic
    // desktop links carry no profile context and can reuse a previous login.
    void BlockDesktopLink() => Warn("Launch blocked. Roblox offered a desktop link that could use the previous account. Use the game page’s Play button or switch accounts in Player first.");

    async void CheckLaunch(object? sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e)
    {
        e.Cancel = true;
        if (closed || verifyingLaunch || account == null || repair != null) return;
        if (!Allowed(e.InitiatingOrigin) || !ProfilePlay.IsGameLaunch(e.Uri))
        {
            if (Player(e.Uri)) BlockDesktopLink();
            return;
        }
        var deferral = e.GetDeferral();
        verifyingLaunch = true;
        var expected = account;
        var current = navigation;
        var token = lifetime.Token;
        try
        {
            await Task.Yield();
            if (closed) return;
            bool matches = await MatchesWindowAccount(token);
            if (closed || current != navigation || repair != null) return;
            if (!matches)
            {
                Warn($"Launch blocked. Sign in as {expected.Handle} in this profile and try again.");
                return;
            }
            e.Cancel = false;
            Info.Text = $"Verified {expected.Handle} · Confirm the Roblox prompt to play.";
        }
        catch (Exception)
        {
            if (!closed) Warn("Launch blocked. Could not verify the current account. Check your connection and try again.");
        }
        finally
        {
            verifyingLaunch = false;
            try { deferral.Complete(); }
            catch (Exception) when (closed) { }
        }
    }

    internal async Task<bool> MatchesWindowAccount(CancellationToken token)
    {
        var expected = account;
        if (closed || expected == null) return false;
        var view = Web.CoreWebView2;
        if (view.Profile.ProfileName != RobloxSession.ProfileName(expected.Id)) return false;
        var session = new RobloxSession(view.Environment, id);
#if DEBUG
        session.ConfigureTest = ConfigureTestIdentity;
#endif
        return await session.Matches(expected, token);
    }

    internal void Browse(string url)
    {
        start = url;
        Web.CoreWebView2?.Navigate(url);
    }

    internal void BeginRepair(Func<Profile, string?> onVerified)
    {
        if (account == null || checking || closed) return;
        repair = onVerified;
        Title = $"Repair {account.Handle}  ·  RobloxTools";
        Bind.Visibility = Visibility.Visible;
        Bind.Content = "Verify account";
        Bind.IsEnabled = false;
        Browse("https://www.roblox.com/login");
    }

    static bool Allowed(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort &&
        (u.Host == "roblox.com" || u.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase));

    void Warn(string message)
    {
        Message.Text = message;
        Notice.Visibility = Visibility.Visible;
    }

    void Previous(object sender, RoutedEventArgs e) { if (Web.CoreWebView2?.CanGoBack == true) Web.GoBack(); }
    void Reload(object sender, RoutedEventArgs e) { Web.CoreWebView2?.Reload(); }
    void Home(object sender, RoutedEventArgs e) => Browse(HomeUrl);
    void LoadedPage(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (closed || args.NavigationId != navigation) return;
        Bind.IsEnabled = !checking;
        if (!args.IsSuccess)
        {
            if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                Warn("Could not load the page. Check your connection and click Reload.");
            return;
        }
        Info.Text = repair != null ? $"Sign in as {account!.Handle}, then click “Verify account”." :
            account == null ? "Sign in to Roblox, then click “Link account”." :
            account.Handle + "   /   " + new Uri(Web.CoreWebView2.Source).Host;
    }

    async void Link(object sender, RoutedEventArgs e)
    {
        if (checking || closed || (account != null && repair == null) || Web.CoreWebView2 == null) return;
        checking = true;
        Bind.IsEnabled = false;
        Bind.Content = repair == null ? "Linking…" : "Verifying…";
        Notice.Visibility = Visibility.Collapsed;
        try
        {
            var current = navigation;
            var (status, profile) = await CheckIdentity(lifetime.Token);
            if (closed || current != navigation) return;
            if (profile == null)
            {
                Warn(status switch
                {
                    401 when repair != null => $"Finish signing in as {account!.Handle}, then verify again.",
                    401 => "Finish signing in to Roblox, then click “Link account” again.",
                    429 => "Roblox received too many requests. Wait a minute and try again.",
                    200 => "Roblox returned an unexpected account response. Please try again.",
                    _ => $"Roblox could not verify this account (HTTP {status}). Please try again."
                });
                return;
            }
            if (repair != null && account!.UserId != profile.UserId)
            {
                Warn($"Signed in as {profile.Handle}. Switch to {account.Handle} on Roblox, then verify again.");
                return;
            }
            var error = (repair ?? save)(profile);
            if (error != null) { Warn(error); return; }
            account = profile;
            Close();
        }
        catch (TimeoutException) { if (!closed) Warn("Roblox took too long to respond. Please try again."); }
        catch (Exception ex)
        {
#if DEBUG
            if (ConfigureTestIdentity != null) { Warn(ex.ToString()); return; }
#endif
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            if (!closed) Warn("Could not verify this account. Check your connection and try again.");
        }
        finally
        {
            checking = false;
            if (!closed)
            {
                Bind.Content = repair == null ? "Link account" : "Verify account";
                Bind.IsEnabled = true;
            }
        }
    }

    async Task<(int Status, Profile? User)> CheckIdentity(CancellationToken token)
    {
        var browser = Web.CoreWebView2;
        var session = new RobloxSession(browser.Environment, id);
#if DEBUG
        session.ConfigureTest = ConfigureTestIdentity;
#endif
        var (status, user) = await session.GetIdentity(token);
        if (status != 200 || user.ValueKind != JsonValueKind.Object ||
            !user.TryGetProperty("id", out var key) || key.ValueKind != JsonValueKind.Number ||
            !key.TryGetInt64(out long userId) || userId <= 0 ||
            !user.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
            !ProfileStore.ValidNick(name.GetString()))
            return (status, null);
        string nick = name.GetString()!;
        string displayName = user.TryGetProperty("displayName", out var display) && display.ValueKind == JsonValueKind.String
            ? display.GetString()! : nick;
        return (status, new Profile(id, nick, "", userId, displayName));
    }
}
