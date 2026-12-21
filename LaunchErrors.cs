using System.Diagnostics;
using System.Windows;

namespace RobloxTools;

public partial class MainWindow
{
    void RecoveryDialog(string title, string message, string label, Action recovery)
    {
        Dialog(title, message, label, () =>
        {
            Dispatcher.InvokeAsync(() => {
                if (!lifetime.IsCancellationRequested) recovery();
            });
            return Task.FromResult(true);
        });
        Confirm.IsDefault = false;
    }

    internal void PlayerFailure(uint code, Action retry)
    {
        string message = code switch
        {
            2 or 3 => "Install Roblox Player, then try launching the game again.",
            191 => "The installed Player failed the Roblox publisher check. Install a fresh copy from Roblox.",
            5 => "Windows denied access to Roblox Player. Check the installation folder permissions.",
            32 or 33 => "The Player file is in use. Wait for any update to finish and retry.",
            _ => $"Windows could not start Roblox Player (error {code})."
        };
        if (code is 2 or 3 or 191)
        {
            RecoveryDialog(code == 191 ? "Player verification failed" : "Player not found", message, "Get Roblox", () => {
                try
                {
                    using var browser = Process.Start(new ProcessStartInfo("https://www.roblox.com/download") { UseShellExecute = true });
                }
                catch (Exception) { Dialog("Open Roblox in your browser", "Visit https://www.roblox.com/download to install Player."); }
            });
        }
        else RecoveryDialog("Could not start Player", message, "Retry", retry);
    }

    internal void ProfileFailure(Profile profile, ProfilePlay.Outcome outcome, int httpStatus = 0, uint playerError = 0)
    {
        void Retry() => StartProfile(profile);
        if (outcome == ProfilePlay.Outcome.PlayerUnavailable)
        {
            PlayerFailure(playerError, Retry);
            return;
        }
        if (outcome == ProfilePlay.Outcome.WrongAccount)
        {
            cards[profile.Id].RequireSignIn(true);
            RecoveryDialog("Check your account", $"Sign in as {profile.Handle} and verify the account before playing.",
                "Sign in again", () => RepairProfile(profile));
            return;
        }
        if (outcome == ProfilePlay.Outcome.VerificationFailed || httpStatus == 429 || httpStatus >= 500)
        {
            string reason = httpStatus switch
            {
                429 => "Roblox is limiting requests (HTTP 429). Wait a minute before retrying.",
                >= 500 => $"Roblox returned HTTP {httpStatus}. Try again in a few minutes.",
                _ => $"Could not verify {profile.Handle}. Check your connection and WebView2, then retry."
            };
            RecoveryDialog("Launch interrupted", reason, "Retry", Retry);
            return;
        }
        string message = outcome switch
        {
            ProfilePlay.Outcome.DesktopLink => "Roblox offered a desktop link that could use a different account.",
            ProfilePlay.Outcome.NoPlayAction => "The Play button was unavailable. Check the experience page for a prompt or restrictions.",
            ProfilePlay.Outcome.TimedOut => "Roblox did not return a Play request within 25 seconds.",
            _ when httpStatus == 403 => "Roblox denied access to the game page (HTTP 403). Check access for this account.",
            _ when httpStatus == 404 => "Roblox could not find this game page (HTTP 404). Check the Place ID.",
            _ when httpStatus >= 400 => $"Roblox returned HTTP {httpStatus} while opening this game.",
            _ => "The game page could not load. Check the Place ID and your connection."
        };
        RecoveryDialog("Launch stopped · " + profile.Handle, message, "Open game page", async () =>
        {
            try { await Open(profile); }
            catch (Exception) { Dialog("Could not open game page", "Check WebView2 and your connection."); }
        });
    }
}
