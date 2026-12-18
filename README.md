# HDR Control

Current source version: **1.10.0**.

Control HDR, automate switching, and adjust SDR brightness on Windows. Formerly **HDR Context Menu**.

If you have v1.7.3 or earlier, download and run the latest HDR Control installer once to switch to installer-based in-app updates.

The desktop right-click action shows: **Enable HDR** when HDR is off and **Disable HDR** when it is on. With Nilesoft Shell, the action appears directly above **Display settings**.

The desktop entry matches the tray menu's action icons: a green check for **Enable HDR**, a yellow minus for **Disable HDR**, and a red X for **HDR: Unavailable**. Nilesoft shows the unavailable entry when no active display supports HDR. The native Windows entry stays hidden in that state.

The label follows changes made through Windows Settings, Win+Alt+B, or other apps. A background helper checks Windows display state every two seconds and starts when you sign in. Clicking the menu sets the requested state explicitly and checks that Windows applied it.

## Tray icon

The same helper also shows an HDR icon in the notification area (it may initially appear inside the hidden-icons arrow). Hover over it for current status.

When the last game using a display exits and HDR Control is about to turn HDR off, the green play arrow points left. It stays left during the exit delay and while Windows switches the display. Reopening the game during the delay restores the right-facing arrow. Once HDR is off, the icon turns yellow.

The system tray icon is **green** when HDR is on and **yellow** when HDR is off. In both states, the lower-right badge shows **play** when automatic HDR switching is on and **pause** when it is off. Hovering over the icon shows **HDR Control -** followed by the left-click menu status, for example **HDR Control - HDR: Enabled · Auto: Idle**. A **red X** means HDR is unavailable or cannot be read. With mixed displays, the icon is green and the tooltip and menu show **HDR: Mixed**.

Both menus open centered above the tray icon, shifting inward near screen edges to stay visible. The icon's position is queried each time; the cursor is a fallback only if Windows cannot locate the icon. They use a compact dark style with rounded corners, larger Segoe UI text, spacious rows, and clear hover states. Display details use the same style, and Windows high-contrast colors take precedence when enabled.

**Left-click** the icon to show or hide the controls menu. Each click toggles it, including rapid consecutive clicks. The menu contains:

- One informational row shows the current HDR state and what automatic switching is doing, for example **HDR: Disabled · Auto: Idle** or **HDR: Enabled · Auto: Enabled for game.exe**. The display name appears above it. With multiple monitors, the **Displays** submenu takes the place of the name, and the summary shows **HDR: Mixed** when HDR is enabled on some capable monitors and disabled on others. The submenu lists each monitor’s HDR state and offers a toggle for each capable monitor.
- **Enable HDR / Disable HDR**, matching the current state. With multiple displays this reads **Enable HDR on all displays / Disable HDR on all displays** and affects all HDR-capable displays. When HDR is unavailable, open **Displays** to see each connected monitor and its HDR status. With no connected monitors, **Displays** is dimmed. The HDR action reappears automatically when HDR becomes available.
- **Enable auto-switching** appears directly below the manual HDR action. Once enabled, the same row reads **Disable auto-switching**. Automatic switching starts off by default. In **Settings → Game lists**, a notice shows when game detection is paused. Choose **Enable auto-switching** there to resume detection.
- **Refresh displays** sends the number of displays added and removed since your last refresh, plus the total currently connected. The first refresh compares against the helper's first successful scan. Manual HDR changes and switching automation on or off also send a confirmation to Notification Center.

**Right-click** the icon to show or hide the settings menu. Clicking the other mouse button switches menus. The settings menu contains:

- **Settings** opens one window with **SDR brightness**, **Game lists**, and **Profiles and shortcuts** tabs. Settings reopens on the tab that was active when you closed it.
- Clear **Show notifications** at the bottom of **Settings** to turn off background notifications from HDR Control. The app saves this preference immediately and still shows the instructions when you choose **Add running game**.
- In **Settings → SDR brightness**, **Windows HDR settings** opens the Windows HDR page. The button is directly below **Windows HDR Calibration**.
- In **Settings**, **Game lists** shows **Auto-detected**, **Installed**, and **Custom** sections, including exclusions and whether each entry is being watched. On all three tabs, the three-dot menu offers **Enable game** or **Disable game**, **Launch with HDR**, and **Create shortcut**. Choose **Add running game** and follow the notification. Left-click the game's window to open **Game HDR settings** for its executable. Right-click anywhere or press **Esc** to cancel. For manual entry, choose **Custom > Add game**.
- Each **Game lists** tab remembers its sort column and direction when you reopen Settings. New tabs default to **Executable**, A–Z. Only the active sort column shows an arrow. Click just to the right of the header checkbox to show checked games first. Click there again to show unchecked games first. The checkbox toggles every game in the current tab. A dash means some games are enabled. **Executable**, **Status**, and **First detected** also sort in either direction.
- In **Auto-detected**, **Installed**, and **Custom**, rows load as you scroll. Sorting, keyboard search, and the header checkbox apply to the whole tab.
- In **Settings → Game lists**, **Use community app list** is on by default. Turn it off to watch only games on your custom list. Changes save immediately.
- In **Game lists**, **Update community list** downloads the latest list from our repository without updating or restarting the app. Your custom additions and exclusions are preserved.
- Check or uncheck a game (or press **Space** on its row) to enable or disable automatic HDR for that game without losing its settings. Right-click a row to open the same menu as the three-dot button. After you remove a local entry, an installed community game returns to **Installed**. Uncheck it to stop watching it.
- In **Game lists**, **Add game** appears only on the **Custom** tab. On all three tabs, click the pencil or double-click a game to edit it. Click the trash icon to confirm removal of local settings, exclusions, and detection history. The icon is disabled for community games with no local entry.
- In **Settings**, **Profiles and shortcuts** edits the default exit behavior, monitor aliases, display presets, and global keyboard shortcuts.
- **Start with Windows**, at the bottom of **Settings**, registers HDR Control in your Windows Startup folder. Windows decides when to show its built-in startup notification. When you turn startup off, HDR Control confirms that it will no longer start at sign-in. Your preference survives updates.
- **About** shows the installed version and mouse controls. Select **Check for updates** to check for a stable release. If a newer version is available, click its Windows notification or select **Install update** in About to download and validate that version, run the installer, and restart the tray. Windows may request administrator approval. After a successful upgrade, HDR Control sends an **Update complete** notification with the installed version. An up-to-date notification opens About. Failed installations attempt to restore the previous version and retain startup preferences.
- Select **Check daily for updates** in About to let the tray check automatically every 24 hours. It is off by default. The tray checks when first enabled and remembers the next check across restarts. If the tray was closed when a check was due, it checks when it next runs. Background checks notify you only when a newer release is available.
- An available update adds a red dot to the tray icon, its version to the tooltip, and an **Update available** entry in the right-click menu that opens About. The badge survives restarts and temporary connection failures, and clears once that version is installed or a successful check confirms there is no newer release.
- **Copy diagnostics**, at the bottom-left of **Profiles and shortcuts** on every tab, copies Windows/app versions, current display capabilities, and the last 80 local diagnostic events. A brief **Copied to clipboard** message confirms success.
- **Exit**, which closes the helper. Automatic desktop label refresh also stops until the helper is restarted (at the next sign-in if startup is enabled).

**Middle-click** (press the mouse wheel) to toggle HDR directly, using the current Windows display state. Further clicks are ignored while a change is in progress. As with the menu command, this affects all active HDR-capable displays.

Open **HDR Control** from the Start menu (or run **Start-Tray.vbs**) to restart it without signing out. Only one helper runs per session. Transient display disconnects show an unavailable status and recover automatically. Status updates every two seconds and whenever the left-click menu opens. The HDR shortcut uses `ms-settings:display-hdr`.

## SDR content brightness

Open **Settings** from the right-click tray menu and choose a display on the **SDR brightness** tab. The **Display** picker lists each HDR-capable monitor. The panel shows the current Windows level and a 0-100% slider. Release the slider to change brightness on the selected monitor. Keyboard adjustments save after a brief pause. This adjusts SDR desktop content while HDR is active, not hardware backlight brightness or HDR peak luminance. With HDR off, the slider stays visible and disabled at the last known brightness for that monitor. The percentage shows a dash if no level is known. Turn HDR on to adjust the level.

The brightness tab shows a single slider in **Manual** mode. Automatic modes show the current brightness above separate **Day** and **Night** cards, each with its own percentage and slider. Use **−** and **+** beside any slider to adjust brightness by one percentage point. Each monitor retains its own settings. **Custom schedule** switches between separate Day and Night levels at the chosen local Windows times (initially 08:00 and 18:00). **Follow Windows Night Light** uses the current Night Light state when its known Windows data format can be read, with your schedule as the fallback. The brightness readout names the active source, including fallback. Night Light is checked at most every ten seconds; schedules use the existing tray refresh cycle and handle midnight and resume by evaluating the current local time.

Day and Night start times use rounded 24-hour fields. Select the hours or minutes, then type a value or adjust it with the **+ / −** buttons or Up/Down keys; adjustments wrap through midnight. **Sunrise & sunset (location)** selects Day brightness at sunrise and Night brightness at sunset. It uses Windows location services and calculates approximate solar times locally using the [NOAA solar equations](https://gml.noaa.gov/grad/solcalc/solareqns.PDF), with local time-zone and daylight-saving conversion for the preview. Polar day and night keep the appropriate brightness even when there is no sunrise or sunset that day.

Location mode shows today's estimated sunrise/sunset, a **Refresh location** button, and a shortcut to **Windows location settings**. After the app accesses location, Windows lists **HDR Control** under **Let desktop apps access your location**. Location requests run in the background, respect Windows permissions, and time out after 12 seconds. Successful readings are refreshed after 30 minutes; failures retry after five minutes, and readings older than one hour are not used. Coordinates are kept only in memory; the app makes no IP-location or external solar-service request. If Windows location is disabled, denied, stale, or unavailable, the saved Day/Night start times remain the fallback and the brightness readout says so.

Day and Night both start from the current Windows value, or your existing saved level. Existing preferences migrate to Manual mode without enabling new automation. Changes to brightness, switching mode, schedule times, and restoration options save automatically. When HDR is active, the monitor uses the current level for the selected mode. If a requested brightness write fails, previous preferences are preserved. With HDR disabled, already-initialized schedule preferences can be saved for later. No arbitrary brightness is applied when the current level cannot be read.

Under **Restore brightness**, **When HDR turns on** is optional and off by default. It applies the Manual, Day, or Night level once after HDR becomes active, including startup/reconnect when HDR is already active. **After brightness is changed elsewhere** checks at most every 15 seconds and restores the active mode's level after an external adjustment. With that option off, manual Windows adjustments remain until the next scheduled Day/Night transition or opted-in HDR restoration. Opening brightness settings pauses automatic writes to that monitor while the window is open. Explicit monitor presets take priority until the next Day/Night transition, settings change, or HDR activation. Turning restoration off leaves current brightness unchanged unless you also apply a different level.

**Windows HDR Calibration** launches the installed calibration app, or opens its Microsoft Store listing if it is not installed. If Microsoft Store is unavailable, it opens the listing in your browser. **Night Light settings** opens the Windows settings page. Time fields use 24-hour HH:mm format. Equal start times are rejected. Drag any edge or corner of Settings to change its size. All tabs share a minimum size, so switching tabs keeps the window at the size you chose. If the screen itself is smaller, the page scrolls. Settings remembers its width, height, and position when closed.

Brightness operations share the HDR command queue and wait for HDR changes and app updates. A failed automatic restoration retries at most three times, at least 30 seconds apart. Preferences are stored per user under `HKCU\Software\HdrContextMenu\SdrBrightness`, keyed by a hash of the monitor device path, and survive app updates and session target-ID changes. Windows can assign a different device path after changing ports or drivers; in that case, opt in again. Displays with missing or ambiguous device paths do not automatically restore. Uninstall removes these preferences.

Reading brightness uses Windows' documented SDR white-level query. Writing uses a private Windows operation whose availability can vary by Windows build or driver; errors do not disable HDR controls. There is no fallback that changes other monitors. The slider uses the conventional 1000-6000 white-level range; unsupported or out-of-range readings disable adjustment. The displayed percentage is rounded, but an untouched current value is preserved exactly.

Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File tests\Brightness.Tests.ps1` for simulated display and persistence tests without changing real brightness. `tests\BrightnessSchedule.Tests.ps1` covers schedule boundaries, Night Light fallback, opt-in enforcement, and preset priority. `tests\BrightnessUi.Tests.ps1` checks panel layout and the native structure sizes without writing to a display. The day/night feature and best-effort Night Light integration were inspired by [HDR SDR Brightness](https://github.com/yinjunonly/hdr-sdr-brightness).

## Automatic HDR switching

When HDR Control turns HDR on after detecting a running game, the Windows notification says “HDR turned on automatically.” If HDR Control turns HDR off after the game exits and its exit delay expires, the notification says “HDR turned off automatically.” Each change is announced once, even if multiple monitors switch. A monitor that stays in its current HDR state does not trigger a notification.

Choose **Enable auto-switching** in the left-click controls menu to turn HDR on for listed apps and restore the previous HDR state after the last one exits. Your explicit choice is saved across restarts and updates. This controls Windows HDR for listed apps; it does not enable Windows Auto HDR or convert SDR games to HDR.

When enabled, the helper checks running apps in your Windows session every two seconds. For matched games, a process-exit notification triggers an immediate recheck. The regular scan also catches exits when Windows denies access to a game process. By default a match enables all active HDR-capable displays and returns them to SDR after the last matching app exits. **Profiles and shortcuts** lets you choose **Restore previous state** instead. Restoration remembers each monitor separately and only restores monitors the helper changed. Game rules can select monitors, set a startup delay (0-300 seconds), an exit delay (0-300 seconds, default 0), and override the default exit behavior. With the default delay, the helper requests restoration as soon as it detects the last matching process has exited. Set **After exit (s)** to a positive value if a launcher needs time to hand off to another process. No monitor selection means all active HDR-capable displays. Overlapping games keep a monitor enabled until their delays end; if their exit policies disagree, Return to SDR wins for that shared session. With no matching app session, automatic switching leaves HDR alone.

Recognition uses executable names, not inspection of a game's graphics or HDR setting. We maintain [HdrApps.community.txt](HdrApps.community.txt) in this repository, initially based on [noahz123/HDR-Auto](https://github.com/noahz123/HDR-Auto/blob/main/games_default.txt), retrieved November 1, 2026, with duplicates and the generic `Launcher.exe` entry removed. The source's MIT notice is retained in the file. **Update community list** fetches that file from this repository's `main` branch on GitHub and validates it before replacing the local cache. Downloads run in the background; failed or invalid downloads leave the previous list intact. The bundled list works offline from first installation, and successful downloads are cached as `HdrApps.community.cache.txt` in `%LocalAppData%\HDR Control` for future offline use. The cache survives app updates; a missing or damaged cache falls back to the bundle. Changes apply on the next monitoring cycle, normally within two seconds. There are no automatic network checks for the list. The shared list is restricted to games with evidence of native PC HDR. Auto HDR, RTX HDR, and mod-only support are not inclusion criteria. Each active entry links to HDR evidence; inherited entries that could not be confirmed are preserved as inactive review comments, not treated as proof that those games lack HDR. Executable matching still cannot identify the installed edition or verify in-game settings; add missing games or exclude false matches. Some games still require HDR enabled in their own settings, or before they start; use **Launch with HDR** for the latter.

**Launcher and store independent:** detection watches the running game's executable in your Windows session. It works when a game is opened directly from its `.exe`, a desktop shortcut, a GOG offline installation, or through Steam, Epic, GOG Galaxy, or another launcher. The helper does not require a store client, account, store manifest, particular install folder, or internet connection for detection. Store links in the community list are research references, not runtime dependencies. This does not change any launcher or DRM requirements imposed by the game itself.

Different editions or storefronts can use different executable names. Each verified name can have its own community entry. A name containing `Steam` is just that version's filename. If your edition uses a different name, choose **Add running game** or **Custom > Add game**. We do not guess aliases by stripping store suffixes, since that can match unrelated programs.

In **Game HDR settings**, enter the actual game process name in **Executable to watch**, with or without `.exe`. Names are case insensitive. To add an exclusion, clear **Enable this game** before choosing **Save**.

While automatic HDR and the community list are enabled, known HDR games seen running are saved under **Auto-detected** in **Game lists**, with their executable name and first detection time. **Installed** shows other community games whose executables were found in registered Windows install folders, App Paths, Epic install folders, or running processes. Open Settings or click **Refresh** to scan again. **Custom** shows personal entries and exclusions that don't appear in either of the other tabs, including portable games. Each game appears once. Edit or disable an installed or detected game in its own tab.

Custom-only matches are not recorded as verified HDR games. Detection history is local (`HdrApps.detected.json`), works offline, survives app updates, and is never uploaded. It records matches to the list and does not inspect HDR output. History does not keep a removed community entry active or bypass exclusions or a disabled community list.

To maintain the community list, edit `HdrApps.community.txt` and publish it to `main`; no app release is required. Preserve the format header and license notice, and use one executable filename ending in `.exe` per line. Blank lines and `#` comments are allowed. Paths, wildcards, exclusions, empty lists, and the generic `Launcher.exe` are rejected. Custom exclusions belong in the personal list.

Game settings are saved in `HdrProfiles.json` in `%LocalAppData%\HDR Control`. Existing additions and exclusions from `HdrApps.custom.txt` remain editable in Game lists. Both files survive updates.

The two automatic-switching preferences are stored per user. A manual tray change or an observed external HDR change releases automatic control of the affected monitor for the rest of its current app session, including exit restoration. A later session takes a fresh baseline. Choosing **Disable auto-switching** or exiting the helper stops monitoring and leaves the current HDR setting unchanged. A command already in progress is allowed to finish. Display reconnects and temporary failures are retried; failed HDR commands retry at most once every 30 seconds.

Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File tests\Automation.Tests.ps1` for simulated app lifecycle tests without changing real HDR settings.

## Profiles and launch shortcuts

Upgrading preserves your startup and automatic HDR preferences. Existing app-list entries continue to work without profiles.

In **Game lists**, choose **Custom > Add game** or double-click an existing game on any tab. Next to **Executable to watch**, choose **Browse...** to pick the game's `.exe` or type its filename. Browsing leaves **Launch with HDR** unchanged. If **Exact path** is already filled in, it updates to the selected file. Leave it blank to match by filename across installations.

Unchecking **Enable this game** excludes it. Saved editor rules take precedence over the community and text lists. A process whose exact path cannot be read suspends automatic decisions until the scan succeeds.

**Launch with HDR:** save the program path, arguments, and optional working directory in Game settings. Use the launch button or create a `.lnk` shortcut in a location you choose. The helper resolves the selected monitors, enables HDR through its normal queue, verifies the result, and only then starts the program. Failure to prepare HDR within 45 seconds cancels the launch. For a launcher, set the watched executable to the actual game; the helper waits up to 45 seconds for that executable to appear. It never kills or restarts games. Explicit launches also work while automatic detection is off. If a game exits before its configured startup delay, ordinary detection does not turn HDR on afterward.

In **Profiles and shortcuts**, choose **Add preset** on the **Presets** tab or **Add shortcut** on the **Keyboard shortcuts** tab. Press **Insert** to add an entry in either table or in **Game lists > Custom**. In all game, preset, and shortcut tables, **F2** edits the selected row and **Delete** requests removal when available.

**Presets:** under **Profiles and shortcuts > Presets**, create named combinations such as Gaming or Evening. Select a monitor, then choose **Leave unchanged**, **Turn HDR off**, or **Turn HDR on**. With multiple monitors, **Set all** lets you change them together. When turning HDR on, you can drag the slider, use **−** and **+**, or enter an SDR brightness from 0 to 100%. Choose **Keep current** or clear the field to leave brightness unchanged. To apply a preset, double-click its name, press Enter with it selected, or use an assigned hotkey. All selected monitors must be available before any change starts. Failures attempt to restore the previous HDR/brightness settings and report incomplete recovery. Presets share the display queue with manual commands and automation.

**Keyboard shortcuts:** create Enable, Disable, Toggle, or Apply preset bindings with Ctrl/Alt/Shift/Win modifiers. Action bindings can target selected monitors; no selection means all active HDR-capable displays. Duplicate bindings are rejected. Keys reserved by Windows or another program are reported and remain inactive. Removing a preset also removes its shortcut bindings. No hotkeys are registered by default.

**Monitor aliases and persistence:** aliases and profile targets use a hash of the monitor device path, so session target-ID changes do not redirect a profile. Disconnected monitors remain editable. Missing or ambiguous monitor identities never redirect a selected action to another display. A port/driver change may require selecting the monitor again. Profiles are stored in `HdrProfiles.json` in `%LocalAppData%\HDR Control` and retained during updates and uninstall, like the custom app list. Profile/launch files are local and never uploaded.

**Diagnostics and refresh:** `HdrDiagnostics.log` rotates after approximately 256 KB, keeping one previous file. It records decisions, executable names, command outcomes, and errors; inspect copied diagnostics before sharing. Device paths and launch arguments are omitted from the normal report. A failed display query shows **HDR: Temporarily unreadable**. Display-change and resume notifications trigger three quick rereads, while the existing two-second poll remains the recovery path. No idle polling interval has been increased.

For local verification, run the scripts in `tests` with Windows PowerShell 5.1 and `-STA`. `Profiles.Tests.ps1`, `LaunchPreset.Tests.ps1`, and `ProfilesUi.Tests.ps1` cover the new policy, queue, launch, persistence, and editor behavior with simulated display writes. Real monitor switching still needs local hardware testing.

## Acknowledgments

Ideas for this project were inspired by:

- [HDR-Auto](https://github.com/noahz123/HDR-Auto) by noahz123: automatically enabling HDR when listed games/apps start and disabling it when they exit, with community and custom app lists. Its community game list is also bundled with this project, as described above.
- [HDRTray](https://github.com/res2k/HDRTray) by res2k: showing HDR status in a system tray icon and providing quick access to HDR toggling.

## Install

Download **HDR-Control-VERSION-Setup.exe** from the [latest release](https://github.com/notuxius/hdr-control/releases/latest) and run it. Accept the Windows administrator prompt using your current account.

On **Select Destination Location**, keep the suggested folder or click **Browse**. The default is `%ProgramFiles%\HDR Control`. Choose a new or empty folder on a local NTFS or ReFS drive, such as `D:\HDR Control`. Setup creates missing folders and checks that existing parent folders are protected against changes by other users. It rejects links and unrelated folders that already contain files.

Run the installer again to update or move the app. Setup suggests the current folder and in-app updates keep it. If you move the app, recreate any game shortcuts you saved that point to the old folder. Setup can restart Explorer when Nilesoft is installed, which may close open folder windows. If the restart cannot be confirmed, setup finishes and records a warning in its log.

For a silent installation, pass `/DIR="D:\HDR Control"` to the installer to choose a folder. From the source directory, use `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Setup.ps1 -Action Install -InstallDir "D:\HDR Control"`.

- Windows 10/11, Windows PowerShell 5.1, Windows Script Host, and an active HDR-capable display are required.
- Tested on Windows 11 with Nilesoft Shell 1.9.17. No monitor model restriction.
- Nilesoft is optional and is not downloaded or installed by this package. It is detected at `%SystemRoot%\nilesoft`; for another location, run `Setup.ps1 -NilesoftPath "D:\Tools\Shell"`.
- Without Nilesoft, the native entry appears in the classic desktop menu (Windows 11: **Show more options**). Exact placement above Display settings requires Nilesoft and an English Display settings caption.
- The action affects all active HDR-capable displays. If any are off, the next action is Enable HDR. If all are on, it is Disable HDR. With no capable display, the Nilesoft action is disabled and the native entry is hidden.
- Setup itself does not change HDR. After installation, the restarted helper applies automatic HDR if a listed game/app is already running and automatic switching is enabled.

This package serves one interactive user per PC. Run setup as the signed-in administrator from the Windows desktop. Profiles, lists, and logs stay in `%LocalAppData%\HDR Control` across upgrades and folder changes. The native menu and the limited `HdrSdrMenu-Label-<username>` task run for that account.

## Uninstall

Open **Settings → Apps → Installed apps → HDR Control → Uninstall**. You can also run **Uninstall.cmd** from the extracted source. Uninstall removes the desktop menu, Start menu shortcut, logon helper, program files, and startup and automatic-switching preferences. Custom lists and profiles stay in `%LocalAppData%\HDR Control`. Configuration and upgrade backups stay in `%ProgramData%\HDR Control\backups`.

## How it works

`HdrSdrMenu.ps1` calls the Windows DisplayConfig APIs directly. Newer Windows versions use the HDR-specific API; older versions fall back to advanced-color support. `Toggle-HdrSdr.vbs` launches the helper without a console window. No third-party executable or network connection is needed to operate HDR.

`HdrTray.ps1` provides the Windows Forms tray menu inside the existing helper. The HDR command runs in a hidden child process so the menu remains responsive while Windows changes display mode. Run `powershell.exe -NoProfile -STA -File tests\Tray.Tests.ps1` for tray behavior tests using simulated displays; these tests do not change HDR.

Per-monitor commands use the selected display's identity, including its device path, rather than its name or position in the list. If that monitor disconnects, the command fails instead of falling back to all displays. All HDR buttons are disabled while a change or app update is running. Run `powershell.exe -NoProfile -File tests\Display.Tests.ps1` to test targeting, verification, and failure recovery using simulated displays.

Run this command from the installation folder to inspect state without changing it.

```powershell
powershell.exe -NoProfile -File .\HdrSdrMenu.ps1 -Action Status
```

`Status` includes a `DisplayId` for each active monitor. Pass that value to `-DisplayId` with `-Action On`, `Off`, or `Toggle` to change just that monitor. Omitting `-DisplayId` retains the all-monitor behavior. Read a fresh ID after reconnecting a display or restarting Windows.

The public source contains no machine-specific user paths, credentials, or display IDs.

## Versioned releases

`VERSION` is the installed and displayed MAJOR.MINOR.PATCH version. Increment the patch for fixes, the minor for backward-compatible features, and the major for incompatible changes. Update checks compare version numbers numerically, never commit IDs, and never offer equal or older versions. Preview releases are excluded.

To publish an update, commit the new `VERSION` and changes, then push an annotated `vMAJOR.MINOR.PATCH` tag matching `VERSION`. GitHub Actions tests the tagged source and publishes the installer and its checksum in an immutable release. The in-app updater checks the release status and verifies the installer's size and SHA-256 digest before running it.

The Windows workflow runs every `tests/*.Tests.ps1` script in a separate Windows PowerShell 5.1 process. It runs the live mouse and keyboard checks in `RunningApps.Tests.ps1` on the isolated GitHub runner. Releases require at least 28 scripts and all must pass. New test scripts are picked up automatically.

To build an installer locally, install Inno Setup 6 and run `powershell.exe -NoProfile -File installer\Build-Installer.ps1 -SourceCommit (git rev-parse HEAD)`. Outputs are written to `dist`. Use `-SourceRoot` to build an installer for an older extracted release without changing its source. Run silent setup in the signed-in administrator's session with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`. Add `/NoRestartShell=1` to keep Explorer running and `/LOG="C:\Path\HDR-Control-Setup.log"` to choose the log location. Setup returns a nonzero exit code if installation fails, including when the tray fails to start and setup rolls back.

Run `powershell.exe -NoProfile -STA -File tests\Update.Tests.ps1` to verify version ordering, installer validation, installation, and cancellation using isolated files and mocked installers.

## License

HDR Control’s original code is available under the [MIT License](LICENSE). The bundled [HDR app list](HdrApps.community.txt) retains the upstream MIT notice.
