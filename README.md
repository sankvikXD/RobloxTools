# RobloxTools

**Designed for Multi-Instance workflows, but a built-in multi-instance (mutex) unlocker is not included in the app!**

We built RobloxTools to manage Roblox accounts, organize open Player windows and send Discord alerts when text appears in a game. Each account opens in a separate WebView2 profile. We use Windows OCR to read up to four selected regions per client. You can track numbers and receive local alerts without connecting Discord.

[Download the latest stable release](https://github.com/sankvikXD/RobloxTools/releases/latest) · [Number tracking](#regions-and-earnings) · [Session reports](#session-reports) · [Quick actions](#quick-actions) · [Alert rules](#alert-rules-and-place-presets) · [Session statistics](#session-statistics-and-window-layouts) · [Appearance](#appearance)

Independent project. RobloxTools is built by the community and has no affiliation with Roblox Corporation.

![RobloxTools account cards with three example profiles](docs/accounts.png)

## Install on Windows

Open **Releases** on the repository page and choose a download under **Assets**. Both builds include the .NET 8 Desktop Runtime for Windows x64.

- **Installer** — Run `RobloxTools-1.3.1-win-x64.msi`. Choose **Next**, accept `%LOCALAPPDATA%\RobloxTools.App` or select **Change** to pick a dedicated writable folder outside the RobloxTools data directory. Choose **Next → Install → Finish**. We save the chosen location for updates and create desktop and Start menu shortcuts. Close RobloxTools before updating.
- **Uninstall** — Exit the launcher, including the tray icon. Windows Settings → Apps keeps your local data. To erase it, reopen the same installed version's MSI, choose **Remove**, check **Also permanently delete local RobloxTools data**, then confirm removal and the separate data warning. This clears local profiles, WebView2 sign-ins, webhook, settings, presets, workspaces and cached updates under `%LOCALAPPDATA%\RobloxTools`, including data shared with portable copies. Deletion cannot be undone. Exported backups and manually created Quick Launch shortcuts remain.
- **Portable ZIP** — Extract `RobloxTools-1.3.1-win-x64.zip` to a new folder. Open `RobloxTools.exe` in the extracted `RobloxTools` folder. Keep the supporting files alongside it. Both versions use the same local profiles.

You'll need Windows 10 version 2004 or later (x64) and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Install Roblox Player to launch games. The overlay also needs a Windows OCR language pack for the language you want to read.

The v1.3.1 installer and app are unsigned. To check a download, run `Get-FileHash .\RobloxTools-1.3.1-win-x64.msi -Algorithm SHA256` in PowerShell and compare the result with `SHA256SUMS.txt` from the same release.

### If setup closes or fails

1. Open `RobloxTools.exe` in your selected folder (default `%LOCALAPPDATA%\RobloxTools.App`). If the app starts, run the same MSI again and select **Repair** to restore missing shortcuts.
2. If the file is missing, check the MSI checksum above and any error shown by Windows. The installer displays the log path on the failure screen when available. If Windows Installer never starts, it may not create a log.
3. To record a retry, open Command Prompt in the folder containing the MSI and run the command below. Share only the error code when reporting a problem. Logs may contain your Windows username and private paths.

```cmd
msiexec.exe /i "RobloxTools-1.3.1-win-x64.msi" /L*V "%TEMP%\RobloxTools-setup.log"
```

## Appearance

We remember the main window’s normal size on exit and fit it to the available desktop when reopening. The size is stored in `%LOCALAPPDATA%\RobloxTools\window-size.txt`.

![Midnight theme with the Iris accent](docs/themes.png)

Select the palette icon next to Minimize. Choose **Graphite**, **Midnight**, **Dusk**, **Pine** or **Carbon**, then pick one of eight accents or enter a six-digit hex color such as `#ABA4FF`. We preview changes immediately in the launcher and any open Mini Monitor. We adjust text contrast and brighten small indicators when a dark accent would be hard to read.

Choose **Save changes** to keep your look. **Esc**, **Cancel** or switching tabs discards the preview. To get the original look back, choose **Restore defaults** and save. We store the theme name and color in `%LOCALAPPDATA%\RobloxTools\appearance.txt`.

## Manage accounts

1. Select **Add account** and sign in to Roblox in the window that opens.
2. Select **Link account**. Repeat these steps for each account.
3. Use the globe on a card to open its web profile. To join a game, choose one of the launch options below.

### Quick Launch

Open **Accounts → Quick Launch** and name a shortcut. Pick the current Place ID, a favorite or a saved private server, select one account and click **Save shortcut**. Choose **Play** here or right-click the tray icon and open **Quick Launch**. We open private invitations in the linked web profile so you can confirm on Roblox.

Choose a workspace as the destination to pin its **Restore** action. Review the saved layout and resource settings before confirming. To change the destination or account, use the pencil beside the shortcut.

Click the monitor icon beside a saved shortcut to **Create desktop shortcut**. Double-click the Windows shortcut to open RobloxTools or reuse the running launcher, including when it is in the tray. We pass only the saved entry ID to the launcher. Editing that entry updates the action behind the desktop shortcut. If you delete the entry, import it on another PC or move the portable app, create a new shortcut.

### Repair a profile

Click the circular arrow on an account card or choose **Sign in again** when it appears. In the existing WebView2 window, switch to the requested account and click **Verify account**. We check the Roblox user ID before updating the profile. Your label, groups, shortcuts and workspaces stay linked. If the ID differs, switch accounts on Roblox and retry.

### Settings backup

1. Select **Accounts → Quick Launch → Backup → Export settings**. We save the theme and accent, favorite Place IDs, groups, shortcuts and workspaces as readable JSON. Keep this file private. It can contain Roblox user IDs, server names, window positions, OCR phrases, messages and ping IDs. Sessions, Discord webhook URLs and server invite links are excluded.
2. On the destination PC, link your accounts and save private invitations under their original names. We match accounts by Roblox user ID and servers by name.
3. Choose **Import settings…** and review the counts. Import applies the theme, merges favorites and keeps existing entries with matching names in each category. Entries with missing dependencies are skipped. Link missing accounts or add servers and import the file again.

### Account groups

Open **Accounts → All accounts ▾**, enter a group name such as Main, Alts or Farm, select the members and click **Save group**. Click **Show** to filter the cards, the Play picker and the accounts opened by the globe button. An account can belong to several groups. Choose **All accounts** in Groups to clear the filter. Deleting a group keeps the linked profiles.

### Game search

Choose **Find game**, enter a title and press **Enter**. We send the submitted query to Roblox without your profile cookies. Check the creator and Place ID, especially when several games share a name. Click **Select** to fill the Place ID, **Play…** to pick an account or **☆** to save a favorite.

### Private servers

Open **Servers**, name your server and paste an HTTPS Roblox server invitation. We accept server share links and game URLs containing `privateServerLinkCode`. Choose **Save server → Select**, then click **Play…** or **Play as** on an account card. The invitation opens in that account's WebView2 window. Check the signed-in user and follow Roblox's join prompt. Click **×** beside the server name to return to the public game field.

### Workspaces

1. Select a game or saved server. Arrange the open Player windows, apply your Overlay rules and choose your resource settings. Restore minimized windows before saving.
2. Open **Accounts → Workspaces**, name the setup, choose accounts and select **Save workspace**. We save the account selection, destination, window positions and sizes, OCR regions, languages, rules, pings, number triggers and resource settings. Use the pencil and **Replace with current setup** to update a workspace.
3. Stop monitoring, then click **Restore** and review the Auto Trim setting before confirming. This filters the account cards, selects the destination, turns off Auto Grid and applies the saved settings. Launch any missing games manually and restore again to position those windows.
4. We match open windows in client order. Check that the right account is in each window. If a window is minimized, its capture size differs or an OCR language is missing, its regions may be skipped. Review each area and ping before you start monitoring manually.

### Game favorites

Open **Accounts → Favorites** after linking an account. Enter a game link or Place ID and click **Add favorite**. Select a cover to fill the Place ID or choose **Play…** to pick an account. The trash button removes the entry. We store only Place IDs in `%LOCALAPPDATA%\RobloxTools\favorites.txt`. We request game names and icons from Roblox when you open Favorites or Quick Launch. You can still select a saved ID if a cover is unavailable.

### Launch options

- For a public game, **Play as @username** uses a Place ID or a link such as `https://www.roblox.com/games/12345/Name`. RobloxTools requests Play through the linked WebView2 session in the background and sends the official launch request directly to the installed, signed `RobloxPlayerBeta.exe`. No browser window opens. Select **Cancel** or press **Esc** to stop a pending request. [Private servers](#private-servers) open in the selected web profile.
- **Play…** shows an account picker for the profiles matching your search. Choosing a profile follows the same steps as **Play as**.
- **Desktop app** directly starts `RobloxPlayerBeta.exe` after confirmation. This uses the last account in the desktop app, regardless of which web profile you opened. The C++ launcher checks the executable's signature and publisher in standard Roblox and Bloxstrap install folders.

RobloxTools checks the selected user ID before requesting Play and again before starting the game. A generic desktop link, a different account, or an unavailable game stops the launch. If Roblox requires sign-in or a prompt, use the globe on the card to review the game page. A successful launch request confirms that the client was started. Joining the game still depends on Roblox Player. Resetting processes does not sign you out.

The status bar counts visible Player windows. A repeated launch may reuse the current window or change the current game. RobloxTools leaves the Player's single-instance mechanism intact.

### Launch errors

Choose **Sign in again** if the linked account has changed or its session has expired. Use **Open game page** to review access and prompts in the selected web profile. We show the HTTP status when the game page returns an error. For temporary failures, use **Retry**. If Player is missing or fails the publisher check, **Get Roblox** opens the official download page in your browser.

### Reset Player

Select **Reset Player** in the bottom right corner of any tab. Review the process count and confirm to disconnect active games and stop the overlay. RobloxTools asks Player windows to close, then force-stops any remaining selected processes, including background instances and Player crash handlers. It only targets the current Windows session. New processes started after the confirmation opened are left alone.

Reset keeps Roblox Studio, Bloxstrap, your web profiles and saved accounts intact. To start again, click **Play as** on your chosen card.

Each card shows the Roblox avatar, display name, @username, and status. A colored dot and text identify the status. **Unknown** means Roblox did not return a usable status. If the avatar is unavailable, the card shows the first letter of the username.

Use the pencil to set a local label. **Search accounts** matches usernames, display names, and labels. The globe next to **Play…** opens the matching web profiles. The tile button arranges the open web profile windows on your screen.

Open the linked profile whenever you switch accounts. If you switch accounts on the Roblox website inside a profile, its saved label may no longer match the signed-in user.

## Watch for a phrase in Roblox

![Overlay tab with two attached clients and one shared Discord webhook](docs/overlay.png)

1. Open **Overlay**. Each detected Roblox Player window gets a client number and shows its process ID (PID). Select a client and use the arrow in its preview to bring the corresponding window forward.
2. Click **Attach** and drag a box around the text on the snapshot. **Esc** cancels selection. Exclude private chat, passwords and verification codes.
3. Check the preview and choose an OCR language for that client. Repeat for each window. Attaching alone sends nothing.
4. Enter a word or phrase in **Watch text** (up to 256 characters). The preview shows **Match found** when the phrase appears anywhere in the recognized text. The match ignores capitalization, extra spaces and line breaks.
5. For local alerts, leave the webhook blank or turn off **Use webhook** under **Overlay → Discord**. For Discord alerts, paste one URL into **Discord webhook**. Leave **Discord ping** blank for messages without mentions. To mention one user, enter a numeric Discord user ID such as `123456789012345678`. For one role, enter `role:123456789012345678`. You can also paste `<@123456789012345678>` or `<@&123456789012345678>`. Check the **User** or **Role** label before starting. The app checks the format only. Discord permissions and notification settings affect delivery.
6. Click **Start all** for attached clients or **Start client** for one. All clients share one webhook and the same set of rules. Each window tracks each phrase independently. Clients attached during a run wait for you to start them.
7. Use **Stop client** to stop one client, or **Detach** to remove its selection. **Stop all** and **F8** stop all clients and keep their selections. If F8 is busy, use the button. Stop all clients before changing the phrase, webhook or ping.

The default Balanced profile waits 950 ms between scans. Processing time adds to this delay. The first match sends an alert such as `[Client 2] Round complete`. Changes to nearby text do not trigger another message. After two consecutive checks without the phrase, its next appearance triggers a new alert. Restarting a client starts a fresh watch. Every text region requires a watch phrase. A client with only number regions can run without one.

Background windows keep sending. Minimizing a window pauses that client until restored. Resizing requires selecting its area again. Closing a window detaches it. Client numbers stay with the same window and process for this app session. RobloxTools adds no in-game HUD. Windows may show its own capture indicator.

The overlay reuses its OCR buffer and requests a GPU copy of just the selected area. When GPU region copies are unavailable, the launcher uses Windows software bitmap capture. Hidden previews resume on the next scan. The OCR image stays at full selection quality, including the existing upscaling for small areas.

### Regions and earnings

![Two selected regions with a number and a graph of sample readings](docs/regions.png)

1. Select a window in **Overlay**. For a new window, choose **Track a number** to draw the first counter directly. For additional areas, open **Regions**. Choose **+ Text** for phrase alerts or **+ Number** for a local counter. You can start here with a detached client. The regular **Attach** button creates a text region.
2. Draw a tight box around each value. For example, select only the Honey total and exclude the adjacent per-second rate. You can mix text and numbers in up to four regions per client. **Change area** redraws the selected region. **Remove** deletes just that region.
3. Choose **Done** and **Start client**. Open **Regions** again to switch between previews. We use one capture session per active window and compare each crop independently in Eco mode.
4. For a number, we show the current reading, net change since the first valid reading, estimated change per minute and per hour, and a graph of the last 120 valid samples. Rates use elapsed monitoring time and exclude minimized time. Spending or a counter reset can make the net change negative. **Reset** starts a fresh baseline on the next valid reading. Restarting monitoring resets the counters for that client.

We shorten large amounts on screen (for example, `1.48B`). Hover over the current value, net change or estimated rates for more precision. Calculations use the original readings.

If the first reading is unclear, we retry with higher contrast and a consistent text size. An unusual change stays out of the totals and graph until another scan confirms it, even in Eco mode. Large gains or purchases can therefore appear a few scans late. Repeated OCR errors can still affect estimates.

We accept grouped values such as `1,434,605,526`, decimal amounts and K, M, B or T suffixes. A single separator followed by three digits counts as a thousands separator. Unreadable values and fractions such as `27/200` leave the last valid value in place. OCR can still mistake one digit for another. Check the preview and reset the baseline if needed. Number regions stay local by default. Number triggers and scheduled reports can share readings when you enable them. We never attach a screenshot of a number region to its alerts.

### Number triggers and idle detection

![Example threshold and idle settings](docs/triggers.png)

Stop the client, open **Overlay → Regions**, select a number region and choose **Triggers**. Both settings are optional. Clear a field and choose **Apply** to disable that rule.

- **Number trigger** compares the current value with the target. For example, choose **At least** and enter `1.5B` to get an alert at 1,500,000,000 or higher. Choose **At most** for a low balance alert. The first valid reading can trigger an alert. Each target fires once per monitoring run or counter reset.
- **Idle detection** accepts 1–1440 minutes. We count time without an increase, including decreases. A gain resets the timer and rearms the alert. We exclude paused time and gaps in valid readings. A static number can signal inactivity even if the player is still moving.

Choose **Done** and start the client. We log number alerts in **Alerts**. Enable **Desktop** for Windows notifications. With **Use webhook** enabled and a valid URL, these alerts send the client, region, numeric reading and condition to Discord with the main ping if set. Leave the ping blank for no mention. Save a place preset to retain these rules.

### Alert history, desktop and screenshots

![Local alert with an example crop](docs/alerts.png)

Open **Overlay → Alerts** for local history and desktop notifications. Use **Overlay → Discord** for the webhook, mentions and image uploads. Stop monitoring before changing delivery options.

- **Desktop** requests Windows notifications for matching text. Windows notification settings can hide or group them. The local log remains available.
- **Save crops** keeps a JPEG of the matched text region with the local entry. We keep up to 50 matches and 8 MiB of compressed images in memory. Entries include the local time, client, message, phrase and delivery status. **Clear history** clears the local list. Exiting clears it too.
- **Use webhook** controls Discord delivery. Turning it off stops Player window alerts and scheduled reports too. We remember this choice with your saved inputs. You can leave the URL blank for local monitoring.
- **Send crops** attaches the matching text region to Discord as a JPEG up to 960 pixels on the longest side. **Everything inside that box can be shared.** Check every text region for private chat or codes first. Clearing local history cannot remove messages or files already sent.

Both screenshot switches and desktop notifications start off. We record matches even when no delivery option is selected. If Discord rejects a request or times out, the affected client keeps tracking locally. Check the URL and connection and restart that client to resume sending.

### System tray

Use the down arrow next to **Appearance** to send RobloxTools to the Windows tray. Monitoring continues. Double-click the icon to restore the launcher or right-click for **Show RobloxTools**, **Quick Launch**, **Stop monitoring (F8)** and **Exit**. The regular minimize button keeps the app on the taskbar. Closing the launcher exits it.

- **Quick layout** arranges existing Player windows in a grid, columns or rows. Choose a saved workspace to apply just its window positions and sizes in client order. We skip minimized windows and leave the account, OCR, Discord and resource settings alone. Detach clients before resizing. A manual layout turns off **Auto grid**.
- **Quiet mode** starts on. When the launcher is idle in the tray, we sample resources and check for windows every 10 seconds instead of every 2 seconds. OCR, scheduled reports, Mini Monitor, Auto Trim, RAM and exit alerts, or Auto grid keep the normal interval. Restoring refreshes the launcher immediately. Toggle the setting in **Session** or the tray.

### Alert rules and place presets

![Two alert rules with different messages and one role mention](docs/rules.png)

Stop monitoring and open **Overlay → Rules & presets**. Use **+ Add rule** for up to 12 distinct phrases. Each row has its own optional message, ping and cooldown in seconds (0–86400). Zero means no added delay. A reappearance during cooldown is skipped even if it stays visible after the cooldown ends. The phrase has to disappear for two checks and return again. For example, watch for `Round complete` with no ping and `Bonus` with a role mention. Leave a message blank to send the phrase itself. Choose **Apply** to use these rules for this session. The main panel shows the first rule. Reopen the editor to review all messages and mentions. **Clear rules** clears the session rules immediately.

We check the same rules independently in every text region. Each combination of client, region and rule has its own cooldown and duplicate filter. Two matches in a single frame can send two messages. Discord posts are queued one at a time across windows. Repeated matches for the same rule and client may be combined while delivery is pending. Stopping a client cancels its pending alerts.

1. Select the client whose region you want to keep. In the editor, check the **Place ID** copied from Accounts or enter a different one. We don't infer which game a window is running.
2. **Save preset** writes one local preset per Place ID. This includes the rules, messages, pings and, when available, all selected regions, their types, number triggers and the OCR language. Click again to confirm replacement. **Apply** activates the edited rules.
3. Next time, select a client and choose **Load** in the editor. Review the rules, then optionally choose **Use saved area** to replace the client’s regions immediately. The window dimensions must match and the OCR language must be installed. **Cancel** discards edits to rules only. Check the preview before starting.
4. Choose **Delete** twice to forget a saved preset. Clearing the main Place ID leaves saved presets intact.

## Session statistics and window layouts

![Session tab with sample monitoring counts and window controls](docs/session.png)

We track the time each Player window has been open since detection, its highest sampled working set, active monitoring time, OCR scans, Eco skips and phrase or number alerts. Matches include local alerts and delivery failures. Open time includes minimized windows. Monitoring time excludes pauses. Closed windows appear dimmed. **Reset stats** starts a new measurement without stopping alerts. Closing RobloxTools clears these counters.

Arrange restored Player windows on the launcher's monitor with **Grid**, **Columns** or **Rows**. **Auto grid** retiles two or more restored windows when the window list changes. It lasts until you choose a manual layout, turn it off or exit. Stop watching and detach clients before arranging them. This protects your capture selections. The separate tile button on Accounts still arranges web profiles.

### Quick actions

Open **Session → Quick actions**. Click **Set shortcut**, then press Ctrl or Alt with a letter, digit or F1–F11. Shift is optional. We reserve **F8** for emergency stop. **Escape** cancels recording and **Clear** releases a shortcut.

Shortcuts start unassigned. You can show or hide the launcher, toggle Mini Monitor, start attached clients or open Overlay. Shortcuts work globally while the app runs, including in the tray. Choose combinations that do not interfere with games. We save them in `%LOCALAPPDATA%\RobloxTools\shortcuts.txt`. A busy combination stays unavailable until you change it or restart after the other app releases it.

### Session reports

![Example session report with simulated readings](docs/report.jpg)

1. Configure the Discord webhook in **Overlay → Discord** and enable **Use webhook**.
2. Open **Session → Reports**. **Refresh preview** generates the report locally without posting. **Send test** posts the current report to Discord once with a `[TEST]` label. It leaves the schedule unchanged. Choose an interval from 1 to 1440 minutes.
3. Choose **Start reports**. The first report goes out after one interval. We skip intervals with no Player windows. Reports run in the tray and start disabled each time you launch RobloxTools.

We send session duration, window counts, system CPU and RAM usage, combined Player working set and a chart. Each monitored number region shows its current reading or status, net change since its own baseline, hourly estimate and trend. Graphs show up to 120 recent samples per line. We split more than eight counters across messages. Reports include no screenshots, OCR text, account names or pings. Reports share numeric readings even if individual triggers are off.

**Stop reports** cancels the schedule. Changing the webhook, disabling Discord, using **Stop all** or **F8**, or closing RobloxTools also stops it. Stopping one client leaves the schedule active. If Windows cannot register F8 globally, use the on-screen controls.

### Check setup and updates

Open **Session → Check setup** to check the Player signature, WebView2 Runtime and available Windows OCR languages. Use the links to install a missing component, then click **Recheck**. **Copy diagnostics** puts versions, installation type, component status and language tags on your clipboard. We exclude accounts, file paths, server links, webhook URLs and captured text.

**Check updates** compares your version with the latest stable GitHub release. Enable **Check on startup** for a notification dot on Session. **GitHub** opens the releases page for manual downloads, including portable ZIP updates.

On MSI installations, choose **Download MSI** and **Install & exit** to update manually. Alternatively, enable **Auto-update on exit** to check at startup and every six hours, download in the background and start Windows Installer when you exit. Sending RobloxTools to the tray keeps it running. Turn auto-update off before exiting to cancel a pending automatic installation.

We check the versioned x64 MSI against the size and SHA-256 digest provided by GitHub, then verify the file again before starting the installer. This checks that the file matches the release. The installer is unsigned and the check relies on the security of the GitHub repository. If verification fails or the digest is missing, we skip automatic installation.

**What's new** opens once per version on a regular launch. Reopen it from **Session** to read the full changelog and access Quick Launch, Workspaces and Settings backup. We also include `CHANGELOG.md` alongside the app.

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

Turn on **Earnings** at the bottom of Mini Monitor to show each number region's net change and estimated hourly rate under its client. For example, `R2` means Region 2. Hover over the line for the per-minute rate. This switch starts off. We remember your choice when RobloxTools closes. Hiding earnings leaves OCR and tracking active.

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

**Discord window alerts** is off by default. Enable it for the current session to send a client number and a window disappearance notice to the webhook in Overlay, without a ping. We wait for three consecutive missing samples. A normal close can trigger the same notice as a crash. Reset Player suppresses notices for the windows it resets. Turning off **Use webhook** in Overlay, changing the webhook, pressing **F8** or closing the launcher disables these alerts.

## Privacy

- We save the public Place ID and Discord webhook URL in `%LOCALAPPDATA%\RobloxTools\inputs.dpapi`, encrypted with Windows DPAPI for your current Windows user. Anyone using that Windows account may be able to use the webhook. Clear both fields before uninstalling to remove this file.
- We store groups, saved server invitations and workspaces in `%LOCALAPPDATA%\RobloxTools\library.dpapi` with the same protection. Workspaces reference saved servers and exclude screenshots and webhook URLs. Opening an invitation sends it to Roblox and may leave an entry in the profile's web history. Keep links private. Remove or update workspaces that use a server before deleting it.

- Resource readings stay in memory unless you export them. We save the monitoring profile, RAM gate, Eco mode, the RAM alert threshold, Auto Trim, its trigger and cooldown in `%LOCALAPPDATA%\RobloxTools\resources.txt` when you close it.

- RobloxTools stores the profile list and WebView2 sessions under `%LOCALAPPDATA%\RobloxTools`. Anyone using your Windows session may be able to open your linked accounts.
- While the Accounts tab is visible, the app requests names and avatar thumbnails from Roblox using linked user IDs. It checks each account's status through its own WebView2 profile about once a minute (three minutes in Eco mode). Status updates stay in memory.
- **Remove profile** deletes the local WebView2 profile and list entry. Your Roblox account stays intact.
- We process OCR locally. When Discord is enabled and a URL is set, phrase alerts contain the client number, region number for multiple regions, configured message or phrase and any explicit mention. We only upload a screenshot when **Send crops** is on. Windows may retain desktop notifications in its notification history. We restrict allowed mentions to the chosen user or role. Keep your webhook URL private.
- We share numeric readings with Discord only through enabled number alerts or session reports. The reports use generated charts. Previewing a report is local.
- We save presets only on request under `%LOCALAPPDATA%\RobloxTools\Presets`, encrypted with Windows DPAPI for your Windows user. Presets contain no screenshots or webhook URL. Unsaved rules disappear when you exit. Delete saved presets before uninstalling if you want to remove them.
- Update checks contact the public GitHub releases API with the app version. We send no profiles, tokens, webhook or OCR data to GitHub. Startup checks and automatic installation are separate opt-ins. We store preferences under `%LOCALAPPDATA%\RobloxTools` and downloaded installers in its `Updates` folder.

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

The first run downloads the WiX UI extension from NuGet. The script publishes a self-contained x64 build, checks the MSI payload and shortcuts, and writes the installer, portable ZIP and SHA-256 checksums under `Releases/v1.3.1/02-Release`.

## Verify locally

Use a dedicated test directory. Verification writes sample profiles and screenshots there. The OCR test requires the English (United States) Windows OCR pack.

```powershell
dotnet run -c Debug -- --verify obj/verify-local
Get-Content obj/verify-local/result.log
```

The default checks include group filtering, private link validation, workspace storage and sample search results. Add an empty `search.flag` file to the test directory to also query Roblox for Bee Swarm Simulator.

An optional `github.flag` in the test directory downloads and verifies the latest stable x64 MSI there without running it.

For the additional window capture and WebView2 checks, create an empty file named `integration.flag` in the test directory and run the same command again. The tests open temporary windows and use mock responses for account linking and Discord delivery. They cover workspace layout and region restoration, simultaneous OCR, multi-region crops, number tracking, local delivery, mock Discord uploads, cooldowns, delivery errors, tray restoration, minimizing, detaching and stopping all clients.

### Local overlay benchmark

Run the following command on an interactive Windows desktop with the English (United States) OCR language installed. The debug benchmark captures two test windows it creates, with changing backgrounds and a fixed phrase. It uses a local Discord mock and reports the working set of the entire test process, including both windows. Managed allocations are cumulative during the measurement.

```powershell
dotnet run -c Debug -- --benchmark obj/bench
Get-Content obj/bench/benchmark.txt
```

## Credits

- [sankvikXD](https://github.com/sankvikXD) — Project creator, design and development
- OpenAI Codex — AI-assisted development, programming and debugging
