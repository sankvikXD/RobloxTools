# RobloxTools

**Designed for Multi-Instance workflows, but a built-in multi-instance (mutex) unlocker is not included in the app!**

We built RobloxTools to manage Roblox accounts, organize open Player windows and send Discord alerts when text appears in a game. Each account opens in a separate WebView2 profile. Our optional overlay reads a region you select using Windows OCR.

[Download the latest stable release](https://github.com/sankvikXD/RobloxTools/releases/latest) · [Alert rules](#alert-rules-and-place-presets) · [Session statistics](#session-statistics-and-window-layouts) · [Appearance](#appearance)

Independent project. RobloxTools is built by the community and has no affiliation with Roblox Corporation.

![RobloxTools account cards with three example profiles](docs/accounts.png)

## Install on Windows

Open **Releases** on the repository page and choose a download under **Assets**. Both builds include the .NET 8 Desktop Runtime for Windows x64.

- **Installer** — Run `RobloxTools-1.2.0-win-x64.msi`. Choose **Next → Install**, wait for the completion screen and select **Finish**. Open RobloxTools from the Start menu or desktop. The wizard installs for your Windows user under `%LOCALAPPDATA%\RobloxTools.App` and adds shortcuts to the desktop and Start menu. Close RobloxTools before updating. To uninstall, use **Settings → Apps**. Removing the application keeps local profiles and sign-in sessions. Use **Remove profile** first if you want to erase them.
- **Portable ZIP** — Extract `RobloxTools-1.2.0-win-x64.zip` to a new folder. Open `RobloxTools.exe` in the extracted `RobloxTools` folder. Keep the supporting files alongside it. Both versions use the same local profiles.

You'll need Windows 10 version 2004 or later (x64) and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Install Roblox Player to launch games. The overlay also needs a Windows OCR language pack for the language you want to read.

The v1.2.0 installer and app are unsigned. To check a download, run `Get-FileHash .\RobloxTools-1.2.0-win-x64.msi -Algorithm SHA256` in PowerShell and compare the result with `SHA256SUMS.txt` from the same release.

### If setup closes or fails

1. Press **Win + R** and enter `%LOCALAPPDATA%\RobloxTools.App\RobloxTools.exe`. If the app starts, run the same MSI again and select **Repair** to restore missing shortcuts.
2. If the file is missing, check the MSI checksum above and any error shown by Windows. The installer displays the log path on the failure screen when available. If Windows Installer never starts, it may not create a log.
3. To record a retry, open Command Prompt in the folder containing the MSI and run the command below. Share only the error code when reporting a problem. Logs may contain your Windows username and private paths.

```cmd
msiexec.exe /i "RobloxTools-1.2.0-win-x64.msi" /L*V "%TEMP%\RobloxTools-setup.log"
```

## Appearance

![Midnight theme with the Iris accent](docs/themes.png)

Select the palette icon next to Minimize. Choose **Graphite**, **Midnight**, **Dusk**, **Pine** or **Carbon**, then pick one of eight accents or enter a six-digit hex color such as `#ABA4FF`. We preview changes immediately in the launcher and any open Mini Monitor. We adjust text contrast and brighten small indicators when a dark accent would be hard to read.

Choose **Save changes** to keep your look. **Esc**, **Cancel** or switching tabs discards the preview. To get the original look back, choose **Restore defaults** and save. We store the theme name and color in `%LOCALAPPDATA%\RobloxTools\appearance.txt`.

## Manage accounts

1. Select **Add account** and sign in to Roblox in the window that opens.
2. Select **Link account**. Repeat these steps for each account.
3. Use the globe on a card to open its web profile. To join a game, choose one of the launch options below.

### Game favorites

Open **Accounts → Favorites** after linking an account. Enter a game link or Place ID and click **Add favorite**. Select a cover to fill the Place ID or choose **Play…** to pick an account. The trash button removes the entry. We store only Place IDs in `%LOCALAPPDATA%\RobloxTools\favorites.txt`. We request game names and icons from Roblox when you open favorites. You can still select a saved ID if a cover is unavailable.

### Launch options

- **Play as @username** requires a Place ID or a game link such as `https://www.roblox.com/games/12345/Name`. RobloxTools requests Play through the linked WebView2 session in the background and sends the official launch request directly to the installed, signed `RobloxPlayerBeta.exe`. No browser window opens. Select **Cancel** or press **Esc** to stop a pending request.
- **Play…** shows an account picker for the profiles matching your search. Choosing a profile follows the same steps as **Play as**.
- **Desktop app** directly starts `RobloxPlayerBeta.exe` after confirmation. This uses the last account in the desktop app, regardless of which web profile you opened. The C++ launcher checks the executable's signature and publisher in standard Roblox and Bloxstrap install folders.

RobloxTools checks the selected user ID before requesting Play and again before starting the game. A generic desktop link, a different account, or an unavailable game stops the launch. If Roblox requires sign-in or a prompt, use the globe on the card to review the game page. A successful launch request confirms that the client was started. Joining the game still depends on Roblox Player. Resetting processes does not sign you out.

The status bar counts visible Player windows. A repeated launch may reuse the current window or change the current game. RobloxTools leaves the Player's single-instance mechanism intact.

### Reset Player

Select **Reset Player** in the bottom right corner of any tab. Review the process count and confirm to disconnect active games and stop the overlay. RobloxTools asks Player windows to close, then force-stops any remaining selected processes, including background instances and Player crash handlers. It only targets the current Windows session. New processes started after the confirmation opened are left alone.

Reset keeps Roblox Studio, Bloxstrap, your web profiles and saved accounts intact. To start again, click **Play as** on your chosen card.

Each card shows the Roblox avatar, display name, @username, and status. A colored dot and text identify the status. **Unknown** means Roblox did not return a usable status. If the avatar is unavailable, the card shows the first letter of the username.

Use the pencil to set a local label. **Search accounts** matches usernames, display names, and labels. **Open web profiles** opens the matching profiles. The tile button arranges the open web profile windows on your screen. Game links are reduced to a Place ID, so private server parameters are discarded.

Open the linked profile whenever you switch accounts. If you switch accounts on the Roblox website inside a profile, its saved label may no longer match the signed-in user.

## Watch for a phrase in Roblox

![Overlay tab with two attached clients and one shared Discord webhook](docs/overlay.png)

1. Open **Overlay**. Each detected Roblox Player window gets a client number and shows its process ID (PID). Select a client and use the arrow in its preview to bring the corresponding window forward.
2. Click **Attach** and drag a box around the text on the snapshot. **Esc** cancels selection. Exclude private chat, passwords and verification codes.
3. Check the preview and choose an OCR language for that client. Repeat for each window. Attaching alone sends nothing.
4. Enter a word or phrase in **Watch text** (up to 256 characters). The preview shows **Match found** when the phrase appears anywhere in the recognized text. The match ignores capitalization, extra spaces and line breaks.
5. Paste one URL into **Discord webhook**. Leave **Discord ping** blank for messages without mentions. To mention one user, enter a numeric Discord user ID such as `123456789012345678`. For one role, enter `role:123456789012345678`. You can also paste `<@123456789012345678>` or `<@&123456789012345678>`. Check the **User** or **Role** label before starting. The app checks the format only. Discord permissions and notification settings affect delivery.
6. Click **Start all** for attached clients or **Start client** for one. All clients share one webhook and the same set of rules. Each window tracks each phrase independently. Clients attached during a run wait for you to start them.
7. Use **Stop client** to stop one client, or **Detach** to remove its selection. **Stop all** and **F8** stop all clients and keep their selections. If F8 is busy, use the button. Stop all clients before changing the phrase, webhook or ping.

The default Balanced profile waits 950 ms between scans. Processing time adds to this delay. The first match sends an alert such as `[Client 2] Round complete`. Changes to nearby text do not trigger another message. After two consecutive checks without the phrase, its next appearance triggers a new alert. Restarting a client starts a fresh watch. An empty phrase cannot start a watch.

Background windows keep sending. Minimizing a window pauses that client until restored. Resizing requires selecting its area again. Closing a window detaches it. Client numbers stay with the same window and process for this app session. RobloxTools adds no in-game HUD. Windows may show its own capture indicator.

The overlay reuses its OCR buffer and requests a GPU copy of just the selected area. When GPU region copies are unavailable, the launcher uses Windows software bitmap capture. Hidden previews resume on the next scan. The OCR image stays at full selection quality, including the existing upscaling for small areas.

### Alert rules and place presets

![Two alert rules with different messages and one role mention](docs/rules.png)

Stop monitoring and open **Overlay → Rules & presets**. Use **+ Add rule** for up to 12 distinct phrases. Each row has its own optional message and ping. For example, watch for `Round complete` with no ping and `Bonus` with a role mention. Leave a message blank to send the phrase itself. Choose **Apply** to use these rules for this session. The main panel shows the first rule. Reopen the editor to review all messages and mentions. **Clear rules** clears the session rules immediately.

We check all rules against the same OCR result. Two matches in a single frame can send two messages. Discord posts are queued one at a time across windows. Repeated matches for the same rule and client may be combined while delivery is pending. Stopping a client cancels its pending alerts.

1. Select the client whose region you want to keep. In the editor, check the **Place ID** copied from Accounts or enter a different one. We don't infer which game a window is running.
2. **Save preset** writes one local preset per Place ID. This includes the rules, messages, pings and, when available, the selected region and OCR language. Click again to confirm replacement. **Apply** activates the edited rules.
3. Next time, select a client and choose **Load** in the editor. Review the rules, then optionally choose **Use saved area** to attach that region immediately. The window dimensions must match and the OCR language must be installed. **Cancel** discards edits to rules only. Check the preview before starting.
4. Choose **Delete** twice to forget a saved preset. Clearing the main Place ID leaves saved presets intact.

## Session statistics and window layouts

![Session tab with sample monitoring counts and window controls](docs/session.png)

We track the time each Player window has been open since detection, its highest sampled working set, active monitoring time, OCR scans, Eco skips and successful Discord alerts. Open time includes minimized windows. Monitoring time excludes pauses. Closed windows appear dimmed. **Reset stats** starts a new measurement without stopping alerts. Closing RobloxTools clears these counters.

Arrange restored Player windows on the launcher's monitor with **Grid**, **Columns** or **Rows**. **Auto grid** retiles two or more restored windows when the window list changes. It lasts until you choose a manual layout, turn it off or exit. Stop watching and detach clients before arranging them. This protects your capture selections. The separate tile button on Accounts still arranges web profiles.

### Check for updates

In **Session**, click **Check updates** or enable **Check on startup**. We compare your version with the latest stable GitHub release. When a newer version is available, a dot appears on Session. Choose **View release** to open GitHub and download the installer or ZIP yourself. The launcher never runs an update automatically.

## Manage resources

![Resources tab with example client readings](docs/resources.png)

Open **Resources → Overview** for CPU, RAM, GPU and video memory. Select **1 min ↻** to cycle between 1, 5 and 15 minutes. The launcher samples every two seconds. Each Player process appears once and uses the same client numbers as **Overlay**. CPU is the share of total CPU time since the previous sample. A dash means a reading is unavailable or still warming up. RAM is the working set, including shared pages. Separate WebView2 processes are excluded from the launcher row. The total for Player working sets can count shared pages more than once.

We collect GPU counters on a background thread while Resources is visible or Mini Monitor is open. GPU readings can lag by one sample. The system chart shows the busiest engine across adapters. The process column shows that process's busiest engine. These percentages need not add up. VRAM is dedicated GPU memory. Shared GPU memory is reported separately. We show a dash when a driver or Windows counter provides no data.

- **Player RAM alert** sets a warning threshold in MB for each Player. A highlighted row and a dot on the tab indicate high usage. Clear the field to turn alerts off. Alerts never trigger a trim or a Discord message.
- **Eco mode** skips OCR when the selected pixels stay unchanged, compresses eligible hidden, stopped previews in memory and checks account presence less often. We check for changes at the selected profile cadence. The savings estimate covers pixel buffers and compressed previews only. No Windows settings change.
- **Trim RAM** asks Windows to [reduce the working set](https://learn.microsoft.com/en-us/windows/win32/api/psapi/nf-psapi-emptyworkingset) of the chosen RobloxPlayerBeta process once. Memory may return quickly and the game may stutter.

### Mini Monitor

![Mini Monitor with three sample Player processes](docs/mini.png)

Choose **Resources → Mini** to open a draggable, always-on-top panel. The top row shows system CPU, RAM and GPU usage. Each Player row shows its working set in MB and GPU usage in percent. We group windows that share a process and leave the launcher out of the list. Scroll to see more than six processes.

We refresh the panel and OCR status every two seconds, even when the launcher is minimized or another tab is open. A dash means a reading is pending or unavailable. Use **Hide** or the panel's close button to dismiss it. Closing RobloxTools closes the panel.

### Monitoring profiles and client settings

![Manage tab with per-client settings](docs/manage.png)

In **Resources → Manage**, choose how often we check for new text. The profiles control the launcher. They leave game graphics, Windows power plans and CPU priority alone. Changing profiles leaves Auto Trim as configured.

| Profile | Delay after each scan | Eco when selected |
| --- | --- | --- |
| Performance | 550 ms for quicker alerts | Off |
| Balanced | 950 ms | On |
| Economy | 1,800 ms for less frequent scans | On |
| Adaptive | 950 or 1,800 ms depending on system load | On |

Adaptive slows down after three consecutive readings at or above 80% CPU or 85% physical RAM. It resumes the shorter delay after eight consecutive readings below both 65% CPU and 78% RAM. Slower scans can miss short messages. You can switch Eco separately.

Use the arrows on **Manage** to choose a client. **Exclude from Auto Trim** protects it for this process session. Enter a **Custom trigger** in MB and click **Apply** to override the global threshold. Clear the field and apply again to inherit the global trigger. These overrides follow a PID and process start time. They expire when the process or launcher exits.

We skip the active Player window for automatic trims and prioritize the largest eligible working set. **RAM gate** can restrict automatic requests to times when system RAM usage reaches 70%, 80% or 90%. It starts off. Manual trim still works during these holds, subject to cooldown.

### Client history and Auto Trim

![Example of a Player working set before and after a trim, using simulated readings](docs/ram-history.png)

Select **Clients** or click a Player's RAM value. Use the arrows to switch clients. Click **RAM ↻** to cycle through working set, private commit, CPU, GPU, dedicated and shared GPU memory. Private commit measures private memory committed to the process. A working set drop after trimming can leave private commit unchanged. **Last trim** compares the working set before the request with its immediate size and the first available reading 60–65 seconds later. If the app misses that window, it shows **No reading**.

**Auto Trim** starts off. Set **Trigger** (default 1500 MB) and **Cooldown** (default 120 seconds, range 60–3600), then switch it on. It monitors all detected clients even when you change tabs. Each Player must reach the threshold for three consecutive samples. The app checks RAM again immediately before requesting a trim. The cooldown applies separately to each process and covers both automatic and manual trims. Switch Auto Trim off to edit settings. After a denied request, automatic retries pause for that client until you toggle Auto Trim or successfully trim it manually.

Auto Trim waits one minute after first detecting each process. A jump of 128 MB or more between nearby readings delays automatic requests for 15 seconds. The launcher leaves at least 12 seconds between a successful trim and the next automatic request across clients. Manual trims use the normal per-client cooldown.

If a minute after an automatic trim the working set is back to 90% or more of its pre-trim size, the automatic cooldown doubles. Two consecutive quick returns pause automatic trims for that process. Switch Auto Trim off and back on to reset the pause. The Clients view shows the wait time or pause reason.

### Session events and exports

![Local resource event history](docs/events.png)

**Events** keeps the latest 250 entries in memory, including window changes, RAM threshold crossings, adaptive profile changes, trims and their follow-up readings. **Export CSV** saves the selected range of numeric samples and process identifiers to a location you choose. It excludes account names, webhook URLs, OCR text and screenshots.

**Discord window alerts** is off by default. Enable it for the current session to send a client number and a window disappearance notice to the webhook in Overlay, without a ping. We wait for three consecutive missing samples. A normal close can trigger the same notice as a crash. Reset Player suppresses notices for the windows it resets. Changing the webhook, pressing **F8** or closing the launcher disables these alerts.

## Privacy

- RobloxTools saves the Place ID and Discord webhook URL in %LOCALAPPDATA%\RobloxTools\inputs.dpapi, encrypted with Windows DPAPI for your current Windows user. Anyone using that Windows account may be able to use the webhook. Game link parameters are discarded. Clear a field to forget its value. Clear both before uninstalling to remove the saved file.

- Resource readings stay in memory unless you export them. We save the monitoring profile, RAM gate, Eco mode, the RAM alert threshold, Auto Trim, its trigger and cooldown in `%LOCALAPPDATA%\RobloxTools\resources.txt` when you close it.

- RobloxTools stores the profile list and WebView2 sessions under `%LOCALAPPDATA%\RobloxTools`. Anyone using your Windows session may be able to open your linked accounts.
- While the Accounts tab is visible, the app requests names and avatar thumbnails from Roblox using linked user IDs. It checks each account's status through its own WebView2 profile about once a minute (three minutes in Eco mode). Status updates stay in memory.
- **Remove profile** deletes the local WebView2 profile and list entry. Your Roblox account stays intact.
- Captured images and OCR previews stay on your PC. Discord receives the client number, your configured message or phrase and any explicit mention. We restrict allowed mentions to the chosen user or role. Keep your webhook URL private.
- We save presets only on request under `%LOCALAPPDATA%\RobloxTools\Presets`, encrypted with Windows DPAPI for your Windows user. Presets contain no screenshots or webhook URL. Unsaved rules disappear when you exit. Delete saved presets before uninstalling if you want to remove them.
- Update checks contact the public GitHub releases API with the app version. We send no profiles, tokens, webhook or OCR data to GitHub. Startup checks are off by default. We remember your opt-in in `%LOCALAPPDATA%\RobloxTools\check-updates`.

## Build from source

Install the .NET 8 SDK and a 64-bit MinGW-w64 toolchain with `g++` on your `PATH`. From the project root, run the following command in PowerShell.

```powershell
dotnet publish -c Release -o Ready
```

MSBuild compiles `RobloxCore.cpp` into `RobloxCore.dll` and includes it with the WPF app in `Ready`. This development build uses the installed .NET 8 Desktop Runtime.

### Package a release

From the project root in PowerShell 7.2 or newer, install the WiX CLI once and run the packaging script.

```powershell
dotnet tool install wix --version 5.0.2 --tool-path obj/wix
./installer/Build.ps1 -Wix .\obj\wix\wix.exe
```

The first run downloads the WiX UI extension from NuGet. The script publishes a self-contained x64 build, checks the MSI payload and shortcuts, and writes the installer, portable ZIP and SHA-256 checksums under `Releases/v1.2.0/02-Release`.

## Verify locally

Use a dedicated test directory. Verification writes sample profiles and screenshots there. The OCR test requires the English (United States) Windows OCR pack.

```powershell
dotnet run -c Debug -- --verify obj/verify-local
Get-Content obj/verify-local/result.log
```

For the additional window capture and WebView2 checks, create an empty file named `integration.flag` in the test directory and run the same command again. The tests open temporary windows and use mock responses for account linking and Discord delivery. They cover simultaneous OCR, client numbering, independent duplicate filtering, minimizing, detaching, and stopping all clients.

### Local overlay benchmark

Run the following command on an interactive Windows desktop with the English (United States) OCR language installed. The debug benchmark captures two test windows it creates, with changing backgrounds and a fixed phrase. It uses a local Discord mock and reports the working set of the entire test process, including both windows. Managed allocations are cumulative during the measurement.

```powershell
dotnet run -c Debug -- --benchmark obj/bench
Get-Content obj/bench/benchmark.txt
```

## Credits

- [sankvikXD](https://github.com/sankvikXD) — Project creator, design and development
- OpenAI Codex — AI-assisted development, programming and debugging
