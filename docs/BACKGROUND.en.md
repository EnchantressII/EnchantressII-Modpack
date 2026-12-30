# EnchantressII background tasks

[Русский](BACKGROUND.md) · **English**

The **Updates** (Обновления) tab has three independent settings. All three are off in a new profile. After the first successful installation, the installer offers to turn on notifications. If you install from the system tray, the prompt appears the next time you open the window.

| Setting | What it does |
|---|---|
| Notify me of updates (Уведомлять об обновлениях) | Shows a silent Windows notification for new installer versions, updates to installed mods and new packages. **Open** (Открыть) takes you to the **Updates** tab. **Remind me later** (Напомнить позже) repeats the reminder at the next check if it still applies. |
| Start with Windows (Автозапуск) | Shows a tray icon when you sign in to Windows. Left-click to open the installer or bring its existing window to the front. Right-click for the menu. **Exit** (Выход) removes the icon and closes the window. Clear the checkbox to turn off automatic startup permanently. |
| Update mods automatically and move them after a patch (Обновлять моды автоматически и переносить после патча) | Automatically installs your saved selection in the game folder you chose. Enabling this option requires separate confirmation. Upgrading the background app preserves your existing profile. |

All three checkboxes remain available while the installer downloads and checks for updates. If you toggle a setting several times, the modpack saves your last choice. The installer waits for the settings to be saved before writing game files or launching a new version. You can still cancel package downloads and pending installations.

**Schedule.** Enabling any of the settings schedules a check under your Windows account. The first check runs after two minutes and repeats every two hours. A separate trigger runs a check two minutes after you sign in to Windows. Overlapping runs merge into a single check. If the game is running, the check waits for the game process to exit before contacting the catalog server. The tray app also monitors `version.xml` and runs a check when the game client version changes. The installer window checks the catalog at startup and then every two hours if you haven’t made a manual selection.

The tray icon is purple by default. It turns orange when updates or new packages are available or the installer is waiting for a compatible build. It turns turquoise after installation and red on error. **Minimize** (Свернуть) keeps the window on the taskbar. Clicking the X or pressing **Alt+F4** hides it in the tray.

With **Start with Windows** enabled, the tray icon stays visible even when the window is open. If you choose **Exit**, the icon returns the next time you start the modpack manually. If the background process stops unexpectedly, the window temporarily provides its own icon so you can still cancel the wait. The background process takes over the icon when it restarts. The automatic update schedule stays in place.

With **Start with Windows** disabled, a temporary icon appears only when you hide the window in the tray. It disappears when you restore the window.

**After the game closes** (После закрытия игры) leaves the window open. Click the X to hide it in the tray. You can cancel the wait from the window or the tray icon menu. After a successful installation, the window stays in the state you chose. If an error occurs, the installer displays the window with an error message.

When [upgrading the modpack](../README.en.md#upgrading-to-139), run the new installer. If automatic updates are already enabled, the installer updates the Windows Task Scheduler task for you. To turn off background checks completely, clear all three checkboxes. Installed mods stay in the game folder.

Notifications use the latest public catalog. A standalone check skips package and preview downloads. The installer never follows links in notification text. Windows launches the saved copy of the app with one of two fixed commands. The automatic update module continues to manage bonus subscriptions. Notifications contain no codes, private package names or file paths.

## Tests on Windows

Prepare a [release build](BUILD.en.md#building-a-release) with `-Tests` and the complete set of packages in the release folder. For measurements with `usage.py`, the public GitHub catalog must match the release under test.

```powershell
$tag = (Get-Content 'catalog/catalog.json' -Raw -Encoding UTF8 | ConvertFrom-Json).tag
$installer = "out/$tag/EnchantressII_$tag.exe"
py -3 -B tests/background.py
py -3 -B tests/catalog_cache.py
.\out\ResidentTray.exe
.\out\UpdateNotice.exe
.\out\Scheduler.exe $installer
py -3 -B tests/usage.py $installer
```

- `background.py` uses a simulated future version, a local server, a separate client and a test stub for notification delivery. It checks all three settings, two window sizes, game patch changes, repeat checks, snoozed reminders, resuming a check after a test process exits and the absence of mod downloads without separate consent.
- `catalog_cache.py` measures HTTP requests with two redirects. A subsequent 304 response is usable only with a matching cache. A dropped connection counts as a failed check. Only notifications use the version snapshot based on file attributes. Installation checks the actual archives.
- `ResidentTray.exe` creates a temporary tray icon and tests all four colors, sizes from 16 to 48 pixels, the menu, switching the monitored folder, handing over the icon without duplicates and recovery after a crash.
- `tests/verify.py` runs `TraySmoke.exe` in a separate profile. It tests reopening the installer manually after exiting, losing the background icon while waiting, canceling installation and retaining the automatic startup setting.
- `ResidentTray.exe` and `TraySmoke.exe` check the icon size at the current system scale and verify that the window owning the menu uses PerMonitorV2. On a monitor set to 150% scaling, also check the menus of the background process and the hidden window. In both cases, Windows should render text at 144 DPI. While the installer waits for the game to close, the full cancel command should fit in the menu.
- `UpdateNotice.exe` temporarily registers separate test IDs for the app and actions, then checks both commands and cleanup. The `--send` switch also sends one silent system notification and verifies it in Windows notification history.
- `Scheduler.exe` checks the XML from the specified build and creates temporary tasks using its own test program without elevation. A timer triggers the accelerated check. The test manually invokes the tray icon action through Task Scheduler. It skips actual Windows sign-in and sign-out.
- `usage.py` copies the full set of packages to a temporary folder. It measures the specified EXE’s memory use and runtime in a separate profile while retrieving the public catalog over HTTPS. Allow extra disk space for the copy.

Run tests that install mods one at a time because they share a write lock.
