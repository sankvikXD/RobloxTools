# Changelog

## 1.3.1

- Updated navigation with icons, a sliding tab highlight and consistent spacing across all four tabs.
- Added a welcome screen, F1 help for each page and Enter to choose an account from the game field.
- Updated Accounts with game selection above profiles, a shortcut to clear filters and a sidebar for all six account tools.
- Updated Overlay with direct number tracking and a dedicated Discord page for the webhook, mentions and screenshot delivery.
- Updated Resources and Session with navigation that moves above the dashboard in smaller windows.
- Updated Graphite, account cards, session statistics and shared controls.
- Added short transitions for pages, dialogs, buttons and switches that respect the Windows animation setting.

## 1.3.0

### Accounts and game search

- Added **Account groups**. An account can belong to several groups. Selecting a group filters the cards, the Play picker and the web profiles opened by the globe button.
- Added a **Sign-in** status on cards when the linked session has expired or belongs to a different Roblox user.
- Added **Repair profile** and **Verify account**. Signing in again with the original Roblox user ID preserves the local label, groups, workspaces and shortcuts.
- Added **Find game** to search Roblox by title without using linked account cookies. Results list up to 30 unique games with the creator, Place ID and player count when available. Sponsored results are excluded.
- Added **Play…**, **Select** and **Add to favorites** directly to search results.
- Added **Private servers** for named Roblox share links and game invitations. Invitations open in the selected account's WebView2 window for confirmation on Roblox.
- Updated the Place ID field and Favorites to keep private invitations out of saved public game IDs.

### Quick Launch and launch recovery

- Added **Quick Launch** in Accounts and the Windows tray. Pin a Place ID, favorite or private server to a specific account, or pin a workspace to its Restore action.
- Added **Create desktop shortcut**. Windows shortcuts reference a saved entry ID, so editing the entry updates the action without exposing an invitation link in the shortcut.
- Added support for opening shortcuts in the running launcher, including when it is hidden in the tray.
- Added **Edit link**, **Retry**, **Sign in again**, **Open game page** and **Get Roblox** actions for common launch failures.
- Added specific messages for HTTP 403, 404, 429 and server errors, Play request timeouts, missing or unverified Player installations, locked files and Windows access errors.
- Updated launch checks to distinguish an account mismatch from a temporary verification failure. A network error stops the launch and offers a retry.

### Workspaces and settings backup

- Added **Workspaces** to save selected accounts, a game or private server, window positions and sizes, resource preferences, OCR regions, languages, rules, pings and number triggers.
- Added a **Restore** confirmation showing the destination, account count, window slots and Auto Trim state. Restore matches open Player windows in client order and leaves monitoring off.
- Added **Replace with current setup** to update a saved workspace. Missing windows can be positioned by restoring again after launch.
- Added dependency checks before deleting servers or workspaces used by another saved entry. Deleting a group keeps its linked profiles.
- Added local Windows DPAPI protection for the library of groups, invitations, workspaces and Quick Launch entries.
- Added **Export settings** for the theme, accent, favorite Place IDs, groups, workspaces and shortcuts. The readable JSON can contain user IDs, rule text and ping IDs. It excludes sign-in sessions, webhook URLs and private invitation links.
- Added **Import settings** with a preview. Import matches accounts by Roblox ID and servers by name, merges favorites, keeps existing entries with matching names and reports skipped dependencies.

### Overlay and earnings

- Added **Regions** with up to four text or number areas per Player window. Each area has its own preview and can be redrawn or removed independently.
- Updated capture to share one session across all regions in a window. Eco mode checks each crop separately and skips unchanged regions.
- Added number-only monitoring without a watch phrase or Discord webhook.
- Added an **Earnings tracker** for each number region with the current value, net change, per-minute and hourly estimates, and a graph of the last 120 valid readings. Rates exclude time spent minimized.
- Added **Reset** to start a new baseline for one counter. Spending and other decreases count toward net change.
- Added recognition of grouped numbers, decimals and K, M, B and T suffixes. Large values use compact labels with precise readings on hover.
- Updated numeric OCR to retry unclear crops with higher contrast and consistent text height. Unreadable values and fractions keep the last valid reading. Sudden jumps need confirmation before entering totals or charts.
- Added an optional **Earnings** switch in **Mini Monitor**. It shows net change and hourly estimates by client and region, with per-minute rates on hover. The switch starts off and remembers its setting.
- Updated encrypted **Place presets** to save multiple areas, region types, OCR language, number triggers and cooldowns. Existing single-region presets still load.

### Triggers, alerts and Discord

- Added **At least** and **At most** number triggers. Each target can fire on the first valid reading and fires once per monitoring run or counter reset.
- Added **Idle detection** for 1–1,440 minutes without a gain. Pauses and gaps in valid readings are excluded. A new gain resets the timer and rearms the alert.
- Added per-phrase cooldowns from 0 to 86,400 seconds. Duplicate filtering and cooldowns run separately for each client, region and rule.
- Added **Alerts** with timestamps, client and region details, messages and delivery status. History holds up to 50 entries and 8 MiB of compressed images in memory. Clear it manually or exit the launcher.
- Added optional Windows **Desktop** notifications and local alerts without a webhook.
- Added separate **Save crops** and **Send crops** switches. Both start off. Discord attachments contain only the matching text region, scaled to at most 960 pixels on the longest side. Number alerts send values without screenshots.
- Added a remembered **Use webhook** switch. Turning it off keeps the saved URL and stops scheduled reports and Discord window alerts.
- Updated Discord delivery to retry rate-limited alerts while OCR continues. Stopping a client cancels its pending alerts.
- Updated Discord messages to identify the region when a client has multiple areas. Number and idle alerts use the optional main ping.
- Fixed an issue where a Discord delivery failure stopped local monitoring. The affected client keeps tracking locally and shows how to resume sending.

### Session reports and controls

- Added **Session → Reports** with Discord delivery every 1–1,440 minutes. Reports run in the tray, skip intervals without Player windows and start disabled each session.
- Added report charts for CPU and earnings, plus session duration, window counts, system RAM and combined Player memory usage. Each number region includes its reading, net change and hourly estimate. Reports split after eight counters per page.
- Added **Refresh preview** for a local preview and **Send test** for a single Discord report marked `[TEST]` without changing the schedule. Reports exclude screenshots, recognized phrases, account names and mentions.
- Added **Stop reports**. Changing the webhook, disabling Discord, using **Stop all** or pressing **F8** also cancels the schedule.
- Added **Quick actions** with configurable global shortcuts to show or hide the launcher, toggle Mini Monitor, start attached clients and open Overlay. Shortcuts start unassigned. **F8** remains reserved for emergency stop.
- Updated Session statistics to count phrase and number matches, including local alerts and failed deliveries.

### Tray, layouts and preferences

- Added **Minimize to tray**. Monitoring continues in the background. Double-click the icon to restore the launcher or right-click to launch a shortcut, arrange windows, stop monitoring or exit.
- Added **Quick layout** to the tray for Grid, Columns, Rows and saved workspace positions. A saved layout applies just window sizes and positions. Minimized windows stay put. Detach clients before resizing.
- Added **Quiet mode**, enabled by default. Idle tray sampling changes from every 2 seconds to every 10 seconds. OCR, reports, Mini Monitor, Auto Trim, RAM alerts, window alerts and Auto grid keep the normal interval.
- Added automatic restoration of the main window size within the available desktop area.
- Fixed a risk of losing resource preferences during shutdown. Settings now save to a temporary file before replacing the previous copy.

### Setup and updates

- Added a folder picker to the MSI installer. Updates reuse the selected location.
- Added an optional local data wipe under **Remove** in the installed version's MSI. It requires separate confirmation and affects portable copies sharing the same profiles. Standard removal and upgrades keep local data.

- Added **Session → Check setup** to verify the Roblox Player signature, detect the WebView2 Runtime and list usable Windows OCR languages. Open the relevant download or language settings and select **Recheck**.
- Added **Copy diagnostics** for app and Windows versions, installation type, component status and OCR language tags. The copied text excludes accounts, paths, invitation links, webhook URLs and captured text.
- Added **Download MSI** and **Install & exit** for MSI installations. Portable ZIP users can open GitHub to update manually.
- Added opt-in **Auto-update on exit** for MSI installations. It checks stable GitHub releases at startup and every six hours, downloads in the background and starts Windows Installer on exit. Sending the launcher to the tray keeps it running.
- Added file size and SHA-256 checks against GitHub release metadata after download and again before installation. Missing or invalid verification data prevents automatic installation. The installer remains unsigned.
- Added **What's new** with the full scrollable changelog on the first regular launch of each version. Reopen it from Session to review changes and access Quick Launch, Workspaces and Settings backup.
