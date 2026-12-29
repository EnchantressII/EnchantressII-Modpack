# Enchantress II • Modpack for World of Tanks EU

[Русский](README.md) · **English**

## [Download EnchantressII_v1.3.9.exe · 4.23 MB](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.3.9/EnchantressII_v1.3.9.exe)

[Version 1.3.9](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.9) · WoT EU 2.4.2.2 · Windows x64 · .NET Framework 4.8 · [SHA-256](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.3.9/SHA256SUMS.txt)

The **48 packages** in the catalog include [23 mods](docs/MODS.md), [23 camouflages](docs/CAMO.md) and [two 3D attachments](docs/objects.png).

The installer is in Russian. This guide gives the Russian button labels alongside their English translations. Screenshots and linked project documents are in Russian.

**What’s new in 1.3.9** · [Changelog](CHANGELOG.md)

- **Smaller mod updates.** First [upgrade the installer](#upgrading-to-139), then open **Updates → Check** (Обновления → Проверить). The installer automatically [selects patches for eligible versions](#when-the-installer-downloads-a-patch) during both manual and background updates.
- **All 23 camouflages.** After you select an animated style, you can once again browse other styles and use **Apply and Exit** (Применить и выйти). The **Special Effects** (Особые эффекты) panel no longer covers the **Skirmish** (Вылазка) window. If you already have installer 1.3.9, go to **Updates → Check** and update your installed camouflages.
- **Marks of Excellence 1.1.3.** This fixes an issue introduced in 1.1 that blocked clicks in the Garage. Clicks now pass through the panel, and the numbers appear over the resource and Gift Terminal icons. The mod identifies icons using game data, so it works even when seasonal objects change names. Chat and the Skirmish window open above the panel.

**Double-Barrel Highlight 1.8.6** is available under **Updates → Check**. In the game, press **Alt+K** and select **Salvo / Double-Barreled Guns** (Залп / два орудия). You can hide the second aiming point, change its size and transparency, or choose a fixed color. By default, the color reflects penetration chance and transparency is set to 75%.

Installer version 1.2.7 and later can load new mods, camouflages and 3D attachments directly from the GitHub catalog. To check for new packages manually, select **Updates → Check**.

### Two Garage mods

You can install these mods separately on the **Mods** (Моды) tab.

- **[Return Equipment to the Depot](previews/EnchantressII_EquipmentTransfer.gif) · 1.0.3** lets you demount equipment from one vehicle or all eligible vehicles at once. Requires free demounting through WoT Plus.
- **[Return Camouflages and 3D Attachments to the Depot](previews/EnchantressII_ExteriorTransfer.gif) · 1.0.3** enables the **On other vehicles** (На другой технике) filter. **Remove from all** (Снять со всех) returns every available copy to the Depot, including identical 3D attachments on the same vehicle.

If there are no spare copies in the Depot, left-click an item and select a vehicle or **Remove from all**. The selection screen stays open. Equip the item from the Depot as usual. [How removal works](docs/TRANSFERS.md)

## Installation

You can skip releases. The installer uses the latest catalog to find the current version of each package. Just before downloading, it checks the game folder again and skips packages that have already updated in the background.

The EXE includes the interface, uninstaller, catalog and camouflage thumbnails. Mod thumbnails load as their cards appear. Package downloads from GitHub start after you confirm installation. For full downloads of the 23 large packages, the installer checks the archive and the extracted `.wotmod` file separately. It deletes the temporary ZIP after extraction, on cancellation or if an error occurs.

1. Check the WoT EU folder. The installer looks for the folder used for automatic updates, the last folder you selected or the default `Games\World_of_Tanks_EU` folder on your system drive. To change it, click **Game folder** (Папка игры) and select the folder containing `version.xml` and `mods`.
2. Search for a package by name. **Preview** (Предпросмотр) plays a GIF before you install anything. Use **Pause** (Пауза), **Resume** (Продолжить) and **Restart** (Сначала) to control playback. Press **Esc** to close the preview.
3. Check the packages you want. Installed packages are already checked. On your first install, **Enchantress Settings** (Настройки Enchantress) 2.0.4 is selected by default. **Select all** (Выбрать все) and **Deselect all** (Снять все) apply to the current tab only. **Reset** (Сбросить) discards unsaved changes across all tabs.
4. Click **Install** (Установить), check the package count and destination folder, then confirm. You need an internet connection to get new files. The installer reuses verified files from the cache.

### Configuring a mod

1. Close the game and open the **Mods** tab. Install the mod you want and wait for **Installed** (Установлено) to appear.
2. Click the gear on the left below the toggle. It becomes available after installation. Packages without their own options, including **Enchantress Settings**, have no gear.
3. Choose your settings and click **Save** (Сохранить). For colors, use the palette or enter a hex code such as `#89D67C`.

**Reticle Distance** (Расстояние в прицеле) lets you set separate colors for proximity spotting, the range limit based on shell velocity (Правило 6 скоростей) and potential detection. **Gunfire Sound** (Звук выстрелов) has separate volume controls for allies and enemies.

Install **Enchantress Settings** for shared color and interface options. To [move a panel in the game](previews/Enchantress_Settings.gif), press **Alt+K**, hold **Shift** and drag the panel.

### Boost

The modpack checks your CPU configuration. The Boost tab requires two groups of eight cores with 96 MiB and 32 MiB of L3 cache respectively, with all 32 threads available, as on the Ryzen 9 9950X3D. If the modpack cannot confirm compatibility, it hides the entire tab, including the NVIDIA setting.

Open **Boost** (Буст). If the **CPU profile** (Профиль процессора) card says **Compatible** (Совместимо), click **Download and enable boost** (Скачать и включить буст). Once the status reads **Waiting for game** (Ожидание игры), launch WoT through Game Center. BoostFPS assigns the game to the eight cores that share 96 MiB of L3 cache.

The profile stays active when the window is minimized to the system tray. To restore the original core selection, click **Disable boost** (Отключить буст) or choose **Exit** (Выход) from the tray icon menu. Enable the profile again the next time you start the modpack.

To change the **NVIDIA FPS limit** (Лимит FPS в NVIDIA), close the game and confirm the change separately. The limit applies to all game installations in this profile and persists after you exit the modpack. Removing the cap can increase heat and power consumption.

Clicking the download button fetches the tools from a [separate release](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/boost-tools-1.0.0). The modpack checks each file’s size and SHA-256 hash before running it.

### Cleaning up old mods

Close the game and open [Updates](docs/updates-idle.png) (Обновления). If you’ve already selected an update, finish it or click **Reset** first. Click **Remove old mods** (Удалить старые моды). The installer looks for recognized packages in folders for past WoT versions and in backups. Check the paths. By default, only previous patch folders are selected. **Deleting backups removes your ability to roll back from them.** Click **Delete** (Удалить) to permanently delete the selected files.

### Removing a package

Uncheck an installed mod, camouflage or 3D attachment in the main list. Its card will show **Marked for removal** (К удалению) in red. Click **Apply** (Применить), review the list and confirm the changes. If the game is running, you can choose **After the game closes** (После закрытия игры).

To keep the package, check it again. **Deselect all** also marks installed packages in the current selection for removal. On the **Updates** tab, unchecking a package only cancels its update.

The installer moves removed packages to `EnchantressII_Backups` in the game folder and keeps your settings. Automatic updates and migration to a new game patch skip removed packages. **Delete old versions** (Удалить старые версии) applies only to files replaced during an update.

![Selecting camouflages](docs/installer.png)

[All 23 styles](docs/styles-full.png) · [Update list](docs/updates.png) · [Mods](docs/mods-full.png) · [Sample New arrivals tab](docs/news.png)

**Sample previews** · [Player Statistics](docs/preview-statistics.png) · [Flame](docs/preview-camo.png) · [DOOM Collection](docs/preview-doom.png)

All 48 packages have GIF previews. Mod previews illustrate how the features work. The 3D attachment previews use the creator’s materials, and the camouflage previews come from the archives. The Update preview shows the package’s lighting effects on a 3D tank model. Pattern placement varies by vehicle. The current game client may look different. You need the corresponding in-game style to see a camouflage effect.

The **3D Attachments** (3D-объекты) tab offers the DOOM Collection and the Update broadcast camera 1.0.4. Install the camera separately from the camouflage of the same name. In the game, look for it under the **Glow** (Свечение) filter.

Before selecting everything, read the [features and limitations](docs/SELECTION.md). **Collect Rewards** (Сбор наград) spends the vouchers you’ve earned. **Guess the Location** (Угадай место) sends your game ID, nickname and results to a leaderboard service, including results from regular completed games.

## If the game is running

- **After the game closes** (После закрытия игры) keeps the installer open. It waits until you quit the game, then applies your changes. Click **Cancel** (Отменить) to stop waiting. After a successful installation, the window stays where you left it. It reopens if an error occurs.
- **Install now** (Установить сейчас) or **Apply now** (Применить сейчас) starts the operation immediately. Restart the game for the changes to take effect. If a file is in use, the installer will offer to wait until the game closes.
- **Cancel** (Отмена) returns you to the package list.

![Installation options while the game is running](docs/install-choice.png)

## Removing the modpack or old installers

After running version 1.3.9, open **Windows Settings → Apps → Installed apps**. Choose **Wot Modpack by EnchantressII → Uninstall**. You can also run `%LOCALAPPDATA%\EnchantressII\Modpack\EnchantressII_Uninstall.exe`.

- **Old versions** (Старые версии). Select the files you no longer need. The latest version and the active background copy are protected. The uninstaller checks Downloads, the Desktop, the launch folder and the modpack’s working folders. You can add another folder manually. Mods for all game patches and their backups stay in place.
- **Remove completely** (Удалить полностью). Finish or cancel any pending installation, disable Boost and select **Exit** from the tray icon menu. Close the game. Check the client path and file count. This removes every recognized EnchantressII mod, camouflage and 3D attachment from all patch folders for that client, including copies in `mods\_backup` and `EnchantressII_Backups`. The uninstaller also removes the listed installers, background tasks, notifications, modpack settings, cache and Windows app entry.

Check the paths before confirming. **Deleted files bypass the Recycle Bin.** Third-party mods, game files and activations are preserved. If the uninstaller cannot find the game, select it using **Game folder**. You must select a client to remove its mods.

## Upgrading to 1.3.9

In installer versions **1.1.0–1.3.8**, go to **Updates → Check → Update installer** (Обновления → Проверить → Обновить установщик). If you’ve already deferred an installation, wait for it to finish. To discard a selection, click **Reset**. Your installed files stay in place. Once you confirm, the program downloads the new EXE alongside the previous one, launches it and closes the old window.

Version **1.0.2** also has an update button. For compatibility, the release includes an identical copy named `EnchantressII.exe`. If you’re using an earlier version, [download installer 1.3.9 manually](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.3.9/EnchantressII_v1.3.9.exe).

## Updating mods

The update count includes the installer itself. **Update installer** downloads it separately. If a mod download fails, click **Retry** (Повторить). The installer reuses verified packages from the cache.

On the **Updates** tab, the installer compares the mods, 3D attachments and camouflages in the current game version’s folder against the catalog. The installed version appears on the left and the available version on the right. Click **Check** to refresh the list. Select the updates you want and click **Update** (Обновить). If you’ve also selected new packages, the button reads **Install**. If you’ve marked packages for removal, click **Apply** and review both lists before confirming.

When you select an update, a red [**Delete old versions**](docs/delete-old-versions.png) checkbox appears at the bottom. It’s off by default, so previous files remain available for [recovery](#recovery). Enable it only if you’re willing to give up that backup. The setting applies to one manual installation, including any time spent waiting in the system tray.

### When the installer downloads a patch

The installer checks the version, size and SHA-256 hash of each original file. If the file qualifies, it downloads a patch, reconstructs the complete `.wotmod` in the cache and verifies the result before replacing the original.

Patching all 23 camouflages from the first 1.3.9 catalog takes **2.32 MB** of downloads, compared with **3.05 GB** for full packages. Updating Marks of Excellence from 1.1 to 1.1.3 takes **53.25 KB** compared with **362.41 KB**. The installer downloads full packages for camouflages from the 1.3.8 catalog and for Marks of Excellence 1.0.22 or earlier.

The installer downloads the full package on first installation. It also falls back to the full package if the original file doesn’t match or if it can’t download or verify the patch. Installers older than 1.3.9 always download full packages. Private bonus codes continue to work as before.

### Camouflages in the Garage

Virtual cards and the **Effect Preview** (Предпросмотр эффектов) tab have been removed. The **Glow** filter shows animated 2D styles and camouflages you own in the Depot or on another vehicle, subject to the game’s restrictions. **Special Effects** and the **Animated camouflages** (Анимированные камуфляжи) setting remain available. You can preview a GIF of any style in the installer before installing it.

### Configuring the win chance display

Install **Enchantress Settings** and **Player Statistics** (Статистика игроков). Click the gear on the Player Statistics card. Adjust **Show win chance** (Показывать шанс победы) and **Prediction font size** (Размер шрифта прогноза), then save your changes.

You can also change these settings in battle. Close chat, press **Alt+K** and select **Player Statistics**.

- Under **Prediction** (Прогноз), select **Off** (Выкл.) to hide the prediction in the center of the screen. Select **On** (Вкл.) to bring it back.
- Under **Prediction font** (Шрифт прогноза), choose **75%**, **100%** or **125%**. The prediction is on by default at **100%**. The team lists on the sides and the statistics on the loading and Tab screens stay the same.

### What happens to older mods

Since version 1.1.0, the installer has skipped three discontinued mods when moving packages after a game patch.

- **Maneuvers** (Манёвры) stays in the folder where you installed it.
- **Style Preview** (Примерка стилей) 1.3.9 moves to `EnchantressII_Backups` when you install any updated camouflage in the same folder.
- **BattleChatFocus** 1.0.0 moves there when you install the new Settings or Statistics package. Both now keep the chat input from losing focus.

The installer checks that Style Preview and BattleChatFocus files match the originals. Modified or renamed copies stay in place.

## New arrivals and automatic updates

The **Updates** tab has three independent options. All three are off in a new profile. After the first successful installation, the installer offers to turn on notifications.

- **Notify me of updates** (Уведомлять об обновлениях) shows silent Windows notifications for new installer versions, mod updates and new packages. Click **Open** (Открыть) to go to Updates or **Remind me later** (Напомнить позже) to see the reminder at the next check if it still applies.
- **Start with Windows** (Автозапуск) adds a tray icon when you sign in. Left-click once to open the window or right-click for the menu. The tray app runs an additional check when the game version changes.
- **Update mods automatically and move them after a patch** (Обновлять моды автоматически и переносить после патча) keeps your saved selection up to date in one game folder. After a game patch, the installer waits for a release matching your exact WoT EU version, then moves your selected packages to `mods/<version>`. If the entire old folder is gone, it uses your saved list.

**Minimize** (Свернуть) keeps the window on the taskbar. Clicking the X or pressing **Alt+F4** hides it in the tray even when startup is disabled. Click the tray icon to return to your selection. **Exit** closes the window, removes the icon and cancels any pending installation.

With any of these options enabled, the installer checks for updates **every two hours** and two minutes after you sign in to Windows. If the game is running, the background check waits until you close it. For notifications alone, select just the first option. Without a tray icon, the background process exits after the check. [More about background tasks](docs/BACKGROUND.md)

**If automatic updates were already enabled**, launching 1.3.9 updates the background task and preserves your package list. You can leave the checkbox on.

The open installer checks the catalog and its own version at startup, then every two hours while you have no pending manual selections. New mods, styles and 3D attachments appear under **New arrivals** (Новинки) for 24 hours after your Windows profile first detects them. Restarting, installing a package or changing its version doesn’t extend that period. When the last new item expires, the tab disappears. If it was open, the installer switches to **Mods**. All packages remain in their usual categories.

## Recovery

Before replacing a package, the installer checks its size, SHA-256 hash, ID and version. By default, it moves previous files from the active folder to `EnchantressII_Backups` in the game’s root folder. If replacement fails, the installer tries to restore the originals.

With **Delete old versions** enabled, the installer first verifies the new files, then deletes only the replaced packages with lower version numbers from the latest backup. Files that are in use or have changed stay in the backup. Existing backups, folders for other game versions and archives of discontinued mods are preserved. Background updates always keep backups, regardless of the checkbox.

To roll back manually, disable automatic updates and close the game. Move the newer package out of `mods/<game version>` into a separate folder. Restore the backup for the same client version, preserving the subfolders. Keep only one version of each package active at a time.

After closing the installer, you can clear the cache at `%LOCALAPPDATA%\EnchantressII\Modpack\cache`. The installer will download missing files again during the next installation.

## About the project

The interface is based on WoT Replay Analyzer. Click the **EnchantressII** icon or name to open the [GF1R3 clan page](https://eu.wargaming.net/clans/wot/500185545/). This is an independent project. File integrity checks do not guarantee that each mod is compatible with the client or approved by Wargaming.

[Build instructions](docs/BUILD.md) · [Tests](docs/TESTS.md) · [Version history](CHANGELOG.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Credits and rights](NOTICE.md)
