- [sankvikXD](https://github.com/sankvikXD) — Project creator, design and development
- OpenAI Codex — Programming, environment design and debugging

**Designed for Multi-Instance workflows, but a built-in mutex unlocker is not included in the app!**

# RobloxTools

RobloxTools is a Windows desktop app for managing Roblox accounts and getting Discord alerts when a phrase appears in a game. Each account opens in a separate WebView2 profile. The optional overlay reads a region you select using Windows OCR.

Independent project. RobloxTools is built by the community and has no affiliation with Roblox Corporation.

![RobloxTools account cards with three example profiles](docs/accounts.png)

## Install on Windows

Open **Releases** on the repository page and choose a download under **Assets**. Both builds include the .NET 8 Desktop Runtime for Windows x64.

- **Installer** — Run `RobloxTools-1.0.0-win-x64.msi`. It installs for your Windows user under `%LOCALAPPDATA%\RobloxTools.App` and adds shortcuts to the desktop and Start menu. Close RobloxTools before updating. To uninstall, use **Settings → Apps**. Removing the application keeps local profiles and sign-in sessions. Use **Remove profile** first if you want to erase them.
- **Portable ZIP** — Extract `RobloxTools-1.0.0-win-x64.zip` to a new folder. Open `RobloxTools.exe` in the extracted `RobloxTools` folder. Keep the supporting files alongside it. Both versions use the same local profiles.

You'll need Windows 10 version 2004 or later (x64) and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Install Roblox Player to launch games. The overlay also needs a Windows OCR language pack for the language you want to read.

The v1.0.0 installer and app are unsigned. To check a download, run `Get-FileHash .\RobloxTools-1.0.0-win-x64.msi -Algorithm SHA256` in PowerShell and compare the result with `SHA256SUMS.txt` from the same release.

## Manage accounts

1. Select **Add account** and sign in to Roblox in the window that opens.
2. Select **Link account**. Repeat these steps for each account.
3. Use the globe on a card to open its web profile. To join a game, choose one of the launch options below.

### Launch options

- **Play as @username** requires a Place ID or a game link such as `https://www.roblox.com/games/12345/Name`. RobloxTools requests Play through the linked WebView2 session in the background and sends the official launch request directly to the installed, signed `RobloxPlayerBeta.exe`. No browser window opens. Select **Cancel** or press **Esc** to stop a pending request.
- **Play…** shows an account picker for the profiles matching your search. Choosing a profile follows the same steps as **Play as**.
- **Desktop app** directly starts `RobloxPlayerBeta.exe` after confirmation. This uses the last account in the desktop app, regardless of which web profile you opened. The C++ launcher checks the executable's signature and publisher in standard Roblox and Bloxstrap install folders.

RobloxTools checks the selected user ID before requesting Play and again before starting the game. A generic desktop link, a different account, or an unavailable game stops the launch. If Roblox requires sign-in or a prompt, use the globe on the card to review the game page. A successful launch request confirms that the client was started. Joining the game still depends on Roblox Player. Resetting processes does not sign you out.

The status bar counts visible Player windows. A repeated launch may reuse the current window or change the current game. RobloxTools leaves the Player's single-instance mechanism intact.

### Reset Player

Select **Reset Player** in the bottom right corner of either tab. Review the process count and confirm to disconnect active games and stop the overlay. RobloxTools asks Player windows to close, then force-stops any remaining selected processes, including background instances and Player crash handlers. It only targets the current Windows session. New processes started after the confirmation opened are left alone.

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
6. Click **Start all** for attached clients or **Start client** for one. All clients share the same phrase, webhook and optional mention. They track matches independently. Clients attached during a run wait for you to start them.
7. Use **Stop client** to stop one client, or **Detach** to remove its selection. **Stop all** and **F8** stop all clients and keep their selections. If F8 is busy, use the button. Stop all clients before changing the phrase, webhook or ping.

Each client checks its area about once a second. The first match sends an alert such as `[Client 2] Round complete`. Changes to nearby text do not trigger another message. After two consecutive checks without the phrase, its next appearance triggers a new alert. Restarting a client starts a fresh watch. An empty phrase cannot start a watch.

Background windows keep sending. Minimizing a window pauses that client until restored. Resizing requires selecting its area again. Closing a window detaches it. Client numbers stay with the same window and process for this app session. RobloxTools adds no in-game HUD. Windows may show its own capture indicator.

## Privacy

- RobloxTools stores the profile list and WebView2 sessions under `%LOCALAPPDATA%\RobloxTools`. Anyone using your Windows session may be able to open your linked accounts.
- While the Accounts tab is visible, the app requests names and avatar thumbnails from Roblox using linked user IDs. It checks each account's status through its own WebView2 profile about once a minute. Status updates stay in memory.
- **Remove profile** deletes the local WebView2 profile and list entry. Your Roblox account stays intact.
- Captured images and the full OCR preview stay on your PC. Discord receives the client number, the phrase you entered and the optional mention. The phrase cannot trigger extra mentions. The app forgets the phrase, URL and ping when you close it. Keep the URL private.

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

The script publishes a self-contained x64 build, checks the MSI payload and shortcuts, and writes the installer, portable ZIP and SHA-256 checksums under `Releases/v1.0.0/02-Release`.

## Verify locally

Use a dedicated test directory. Verification writes sample profiles and screenshots there. The OCR test requires the English (United States) Windows OCR pack.

```powershell
dotnet run -c Debug -- --verify obj/verify-local
Get-Content obj/verify-local/result.log
```

For the additional window capture and WebView2 checks, create an empty file named `integration.flag` in the test directory and run the same command again. The tests open temporary windows and use mock responses for account linking and Discord delivery. They cover simultaneous OCR, client numbering, independent duplicate filtering, minimizing, detaching, and stopping all clients.
