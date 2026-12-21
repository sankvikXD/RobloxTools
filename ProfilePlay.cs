using Microsoft.Web.WebView2.Core;
using System.Text.RegularExpressions;

namespace RobloxTools;

// One transient controller per explicit Play command. It shares only the selected
// WebView2 profile, never a browsing window or the desktop account fallback.
internal sealed class ProfilePlay(CoreWebView2Environment environment, Profile profile, ulong placeId)
{
    internal enum Outcome { Started, WrongAccount, NoGame, PageUnavailable, NoPlayAction, DesktopLink, PlayerUnavailable, TimedOut, VerificationFailed }
    internal uint PlayerError { get; private set; }
    internal int HttpStatus { get; private set; }
#if DEBUG
    internal Action<CoreWebView2>? ConfigurePage;
    internal Action<CoreWebView2>? ConfigureIdentity;
#endif
    internal static bool IsGamePage(string url, ulong id) =>
        id > 0 && Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        u.Scheme == "https" && u.IsDefaultPort && u.Host == "www.roblox.com" &&
        Regex.IsMatch(u.AbsolutePath, $@"\A/(?:[a-z]{{2}}(?:-[a-z]{{2}})?/)?games/{id}(?:/|\z)", RegexOptions.IgnoreCase);

    internal static bool IsGameLaunch(string value) =>
        value.Length < 30000 && value.StartsWith("roblox-player:1+launchmode:play+", StringComparison.OrdinalIgnoreCase) &&
        !value.Any(c => c == '"' || char.IsControl(c) || char.IsWhiteSpace(c)) &&
        Regex.IsMatch(value, @"\+gameinfo:[^+\s]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal async Task<Outcome> Run(CancellationToken token)
    {
        if (placeId == 0) return Outcome.NoGame;
        var session = new RobloxSession(environment,profile.Id);
#if DEBUG
        session.ConfigureTest = ConfigureIdentity;
#endif
        var matches = await session.CheckSignIn(profile,token);
        if (matches == null) return Outcome.VerificationFailed;
        if (!matches.Value) return Outcome.WrongAccount;
        token.ThrowIfCancellationRequested();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = RobloxSession.ProfileName(profile.Id);
        const int HwndMessage = -3;
        var controller = await environment.CreateCoreWebView2ControllerAsync(HwndMessage,options);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var finished = new TaskCompletionSource<Outcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool requested = false, handling = false;
        try
        {
            token.ThrowIfCancellationRequested();
            controller.IsVisible = false;
            controller.Bounds = new System.Drawing.Rectangle(0,0,1200,800);
            var view = controller.CoreWebView2;
            if (view.Profile.ProfileName != options.ProfileName) return Outcome.WrongAccount;
            view.Settings.AreHostObjectsAllowed = false;
            view.Settings.IsWebMessageEnabled = false;
            view.Settings.AreDefaultScriptDialogsEnabled = false;
            view.Settings.IsPasswordAutosaveEnabled = false;
            view.Settings.IsGeneralAutofillEnabled = false;
            view.PermissionRequested += (_,e) => e.State = CoreWebView2PermissionState.Deny;
            view.DownloadStarting += (_,e) => e.Cancel = true;
            view.NewWindowRequested += (_,e) => e.Handled = true;
            view.NavigationStarting += (_,e) =>
            {
                if (IsGamePage(e.Uri,placeId)) return;
                if (IsGameLaunch(e.Uri) && requested) return;
                e.Cancel = true;
                if (!handling)
                    finished.TrySetResult(e.Uri.StartsWith("roblox",StringComparison.OrdinalIgnoreCase)
                        ? Outcome.DesktopLink : Outcome.PageUnavailable);
            };
            view.LaunchingExternalUriScheme += async (_,e) =>
            {
                // Never let Windows silently fall back to another registered account.
                e.Cancel = true;
                if (handling || finished.Task.IsCompleted) return;
                if (!requested || !IsGamePage(view.Source,placeId) || !IsGameLaunch(e.Uri) ||
                    !Uri.TryCreate(e.InitiatingOrigin,UriKind.Absolute,out var origin) ||
                    origin.Scheme != "https" || !origin.IsDefaultPort || origin.Host != "www.roblox.com")
                {
                    finished.TrySetResult(Outcome.DesktopLink);
                    return;
                }
                handling = true;
                var deferral = e.GetDeferral();
                var ct = lifetime.Token;
                try
                {
                    await Task.Yield();
                    var verified = await session.CheckSignIn(profile,ct);
                    if (verified != true)
                    {
                        finished.TrySetResult(verified == false ? Outcome.WrongAccount : Outcome.VerificationFailed);
                        return;
                    }
                    ct.ThrowIfCancellationRequested();
                    if (finished.Task.IsCompleted || !IsGamePage(view.Source,placeId)) return;
#if DEBUG
                    if (ConfigurePage != null)
                    {
                        finished.TrySetResult(Outcome.Started);
                        return;
                    }
#endif
                    PlayerError = await PlayerLauncher.StartGame(e.Uri,ct);
                    finished.TrySetResult(PlayerError == 0 ? Outcome.Started : Outcome.PlayerUnavailable);
                }
                catch (Exception) { finished.TrySetResult(Outcome.PageUnavailable); }
                finally
                {
                    try { deferral.Complete(); }
                    catch (Exception) when (ct.IsCancellationRequested) { }
                }
            };
            view.DOMContentLoaded += async (_,_) =>
            {
                if (requested || finished.Task.IsCompleted || !IsGamePage(view.Source,placeId)) return;
                var ct = lifetime.Token;
                try
                {
                    for (int attempt = 0; attempt < 36; attempt++)
                    {
                        await Task.Delay(250,ct);
                        if (finished.Task.IsCompleted || requested || !IsGamePage(view.Source,placeId)) return;
                        requested = true;
                        var clicked = await view.ExecuteScriptAsync(ClickPlay);
                        if (clicked == "true" || handling) return;
                        requested = false;
                    }
                    finished.TrySetResult(Outcome.NoPlayAction);
                }
                catch (Exception) { if (!handling) finished.TrySetResult(Outcome.PageUnavailable); }
            };
            view.NavigationCompleted += (_,e) =>
            {
                if (!handling && !requested && !finished.Task.IsCompleted && (!e.IsSuccess || e.HttpStatusCode >= 400))
                {
                    HttpStatus = e.HttpStatusCode;
                    finished.TrySetResult(Outcome.PageUnavailable);
                }
            };
#if DEBUG
            ConfigurePage?.Invoke(view);
#endif
            view.Navigate($"https://www.roblox.com/games/{placeId}");
            return await finished.Task.WaitAsync(TimeSpan.FromSeconds(25),token);
        }
        catch (TimeoutException) { return Outcome.TimedOut; }
        finally
        {
            lifetime.Cancel();
            controller.Close();
        }
    }

    const string ClickPlay = """
        (() => {
          const selectors = [
            '#game-details-play-button-container button.btn-common-play-game-lg',
            '#game-details-play-button-container button[data-testid="play-button"]',
            'button.btn-common-play-game-lg',
            '#game-details-play-button-container button[aria-label="Play"]'
          ];
          const button = [...document.querySelectorAll(selectors.join(','))].find(b =>
            !b.disabled && b.getAttribute('aria-disabled') !== 'true' && b.getClientRects().length);
          if (!button) return false;
          button.click();
          return true;
        })()
        """;
}
