# Changelog

[Русский](CHANGELOG.md) · **English**

## [1.3.9](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.9) • Mod patches and Garage panels

- **Catalog update, January 2, 2027.** Marks of Excellence 1.1.4 no longer flickers when you open or minimize chat. Seasonal markers coming into view as you rotate the camera no longer cause the panel to hide and reappear. Clicks still pass through the panel. Background opacity at the center dropped from 90% to 45% in the Garage and stays at 52% in battle. The patch from 1.1.3 is 15,368 bytes. The full package is 361,640 bytes.
- **Catalog update, December 29, 2026.** Marks of Excellence 1.1.3 fixes unresponsive Garage controls. The panel leaves focus on the game’s own interface and automatically identifies new markers by the properties of their client windows. On narrow screens, long vehicle names have more room. For new Random Battle records, predictions use the EU thresholds in effect at the time of the battle. The patch from 1.1 is 53,249 bytes. The full package is 362,411 bytes.
- **Catalog update, December 29, 2026.** Version 1.1 moved the Marks of Excellence panel to the same layer as battle missions. A conflict with the main Garage window prevented clicks from registering for some players. We recommend updating to 1.1.4.
- **Catalog update, December 29, 2026.** Marks of Excellence 1.0.22 lets clicks through to the Gift Terminal and resource collection controls in the Garage. After a break of 14 days or more, the mod uses your moving average and the latest EU thresholds to predict your percentage and the damage needed to maintain or improve it. The patch from 1.0.21 is 31,896 bytes. Earlier versions require the full 356,433-byte package.
- **Catalog update, December 28, 2026.** Marks of Excellence 1.0.21 replaces the gray border with a soft shadow behind the numbers and stars. Opacity at the center of the shadow reaches 52% in battle and 90% in the Garage. The shadow appears in both battle themes, including when you hold **Alt**. The patch from 1.0.20 is 73,628 bytes. If you have 1.0.19, the installer downloads the full 354,087-byte package.
- **Catalog update, December 28, 2026.** Fixed all 23 animated camouflages. **Apply and Exit** (Применить и выйти) and style browsing work again even when the **Special Effects** (Особые эффекты) panel is already hidden. The installer remains at version 1.3.9.
- The current catalog omits a few mods from earlier releases that are no longer supported.
- Patches for the 23 camouflages from the first 1.3.9 catalog total 2.32 MB, compared with 3.05 GB for full downloads. Camouflages from the 1.3.8 catalog require full downloads.
- Patches are available for both manual and background updates. The installer checks the size and SHA-256 hash of the original file, the patch and the reconstructed package.
- If the original file is missing or differs from the expected file, or if the patch fails verification, the installer downloads the full package. Earlier installer versions can still download full packages. The activation process for private bonus codes is unchanged.
- The Special Effects buttons now appear on the Exterior and preview screens. They disappear when you open a style description. Switching screens cancels pending clicks.
- Marks of Excellence 1.0.20 stays behind regular windows, including **Skirmish** (Вылазка). The panel reappears when you return to the Garage without taking focus. Modal dialogs, full-screen sections and the ammunition loadout screen still hide it.

## [1.3.8](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.8) • Settings during downloads

- **Catalog update, December 27, 2026.** In Update camouflage 1.0.12, the light on the UPDATE emblem accelerates at the same rate as the fire on the hull. Each stripe makes one pass across the emblem every 3.2 seconds. The lights on the two sides still start at different times.

- You can toggle notifications, startup and automatic updates while the installer starts, checks the catalog, downloads files or waits for the game to close. If you click several times in quick succession, the installer saves your last choice.
- **Cancel** (Отменить) stays available while settings are being saved. If saving fails, the checkbox returns to its last saved state and an explanation appears beside it.
- You can watch a preview and see a regular mod’s version while the installer checks the catalog or downloads packages. The confirmed list of packages to install and remove stays unchanged.

## [1.3.7](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.7) • Emblem and nickname highlights, previews and 3D attachment cards

- **Catalog update, December 27, 2026.** Marks of Excellence 1.0.19 uses the personal average in your service record to calculate the damage needed to maintain your mark. The mod uses EU thresholds to calculate percentage changes in battle and reconstruct a missing or corrupted average. An ≈ next to the average in the Garage indicates a reconstructed value. At 100%, the prediction accounts for your margin above the final threshold.

- **Catalog update, December 27, 2026.** Marks of Excellence 1.0.18 reads the percentage from your service record again when you return to the Garage. In battle, the percentage changes as you deal damage and earn assistance. Fixed predictions for high damage and for crossing a mark threshold. Restored EU threshold downloads and added a fallback source.

- **Catalog update, December 27, 2026.** Player Statistics 2.5.25 uses Division X Elo ratings for predictions in Tier XI 7v7 Skirmishes. This works with EloCalc installed or with ratings downloaded in the background.

- **Catalog update, December 27, 2026.** Player Statistics 2.5.24 automatically selects benchmarks for new tanks based on game client data. If EloCalc is absent, the mod fetches public clan ratings from the Wargaming website in the background and uses them only to predict the chance of winning.

- **Catalog update, December 27, 2026.** Player Statistics 2.5.23 gives more weight to numerical superiority in 7v7 Skirmishes. At the start of a Tier VIII battle, the mod also factors in clan ratings from EloCalc if they support the prediction based on individual players. The installer and settings are unchanged.

- **Catalog update, December 27, 2026.** Player Statistics 2.5.22 reuses data for unchanged rows and performs fewer checks when drawing the panel. The refresh rate, panel appearance and settings remain the same. Only the mod needs updating.

- In the header, only the item under the pointer turns orange, either the emblem or the **EnchantressII** nickname. The gear keeps its original color. The highlight disappears when you move the pointer away or switch windows.
- Closing a video no longer leaves a blue outline around the preview button. When you navigate with **Tab**, the outline shows the selected button.
- Removed decorative icons from 3D attachment cards. Names now start immediately after the toggles, and the video buttons remain on the right.

## [1.3.6](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.6) • Bottom bar spacing and rounded corners

- Lists, the **Boost** (Буст) tab and previews now use the same bottom bar spacing. Text and buttons are centered vertically. The bar grows taller to accommodate long messages.
- The main window and uninstaller now have slightly rounded corners. They stay rounded when you resize the window or restore it from the system tray.

## [1.3.5](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.5) • Bottom bar and tip on the Boost tab

- On the **Boost** tab, the tip about GitHub downloads and checksum verification now stays at the bottom of the window as you scroll through cards.
- Increased the font size for the tip and status line. All bottom bars now use the same font size.

## [1.3.4](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.4) • Checking for updates while waiting

- The window is 200 pixels wider when the screen allows it. Cards now have consistent top padding, and the toggle lines up with the first line of the title. Size and status stay at the bottom, level with the gear.
- The scroll thumb widens when you hover over it. You can drag it by its edges or click the track above or below it to scroll one page at a time.
- Open **Windows Settings → Apps → Installed apps** and choose **Wot Modpack by EnchantressII → Uninstall**. A separate window lets you remove just the old versions or the entire modpack. A full uninstall deletes all recognized EnchantressII mods from the selected client, including old versions and backups.
- While the modpack waits for the game to close, click **Updates → Check** (Обновления → Проверить). New packages appear under **New arrivals** (Новинки). Your mod selection and the state of **Delete old versions** (Удалить старые версии) stay intact.
- If another version of a selected mod comes out, it appears under **Updates** after you complete or cancel the installation. If a package is withdrawn, installation stops until you review your selection.
- With **Start with Windows** (Автозапуск) enabled, the tray icon returns when you reopen the modpack or after the background process stops.

## [1.3.2](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.2) • Version number on hover

- In **Double-Barrel Highlight 1.8.6**, open **Alt+K → Salvo / Double-Barreled Guns** (Залп / два орудия). You can hide the second aiming point, change its size and transparency, choose a fixed color or keep automatic coloring based on penetration chance. The second point defaults to 75% transparency.
- Hover over a **mod name** to see its version immediately to the right of the name, or above it when space is limited.
- Installed mods show their installed version. Other mods show the catalog version. If an update is available, both numbers appear, for example **v1.0.2 → 1.0.3**.

## [1.3.1](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.1) • Card highlights

- Hovering over a card now lightens its background slightly. The bright purple border is gone.
- Clicking a toggle or gear no longer leaves an outline around it. The active control still stands out when you navigate with Tab.
- Hover over a package name to see its version. The tooltip now uses the modpack’s color scheme.

## [1.3.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.3.0) • Settings on mod cards and the Boost tab

- After installation, 13 mods offer settings through the gear below the toggle. The settings window opens faster. Choose colors from the palette or enter a hex code. You can still reposition panels in the game.
- The Boost tab appears only on compatible CPUs, such as the Ryzen 9 9950X3D. The BoostFPS profile stays active until you disable it or exit the modpack completely. Changing the NVIDIA FPS limit requires separate confirmation and persists after you exit.
- Installed packages have a mint background. Packages selected for installation have a lime highlight and show the download size. The red **Marked for removal** (К удалению) label appears only when you switch off an installed package.
- The New arrivals tab uses standard catalog cards. On the Updates tab, toggles are centered vertically in each row and the gears have been removed. Video previews remain available after installation.
- The catalog includes all 48 packages from the updated 1.2.9 release, including Marks of Excellence 1.0.17. Installed packages that are already up to date stay in place without another download.

## [1.2.9](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.9) • Refreshed tooltips and previews

- When you prepare a salvo in Double-Barrel Highlight 1.8.4, the second aiming point shows the second shell’s chance of penetration. You can turn the point off in Alt+K. Penetration Indicator 1.0.4 places the label on the same side as the active barrel.
- Updated all 23 camouflages and the Update broadcast camera. Retribution (Воздаяние) 3.0.24 prepares transition frames faster.
- Updated Enchantress Settings, Marks of Excellence, Player Statistics, Elo Rating, Reticle Distance, Gunfire Sound and Destruction Sounds.
- [Marks of Excellence 1.0.16](previews/EnchantressII_Marks.gif) shows the average combined damage needed for the next mark below the predicted battle count. A crown represents the 100% target. The Garage panel now has a symmetrical border. The lines beside the stars stay white in both battle themes.
- Checking the catalog refreshes descriptions, thumbnails and GIFs for mods the installer already knows about. Changes to cards do not trigger package reinstallation.
- The installer verifies image checksums and stores the images for offline viewing.
- The [settings guide](previews/Enchantress_Settings.gif) shows how to press Alt+K, then hold Shift and drag a panel.

## [1.2.8](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.8) • Bonus codes and old mod cleanup

- **Single-use bonus codes.** Click **Promo code** (Промокод) and enter 8 characters. The first activation links the code to this computer and Windows profile. You can update or reinstall the mod on the same device. Regular 25-character promo codes still work.
- **Cleaning up old mods.** On the Updates tab, click **Remove old mods** (Удалить старые моды) to the left of **Update** (Обновить). Review the file list and sizes. You can select backups separately. The current game folder stays intact.
- The installer retains all 48 packages, including both new arrivals from release 1.2.7.
- [Marks of Excellence 1.0.15](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.8/EnchantressII_Marks_1.0.15.wotmod) takes up less space in battle. Both themes keep the same font size, use even spacing around stars and add shadows to icons. In the Garage, the prediction numbers are the same size, and the background follows the beveled edges of the frame.
- The [settings guide](previews/Enchantress_Settings.gif) now has a separate step showing how to hold Shift and drag a panel after pressing Alt+K.

## [1.2.7](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.7) • Returning items to the Depot

- Starting with 1.2.7, the installer picks up new mods, camouflages and 3D attachments from the GitHub catalog without requiring an installer upgrade. To check manually, open **Updates → Check** (Обновления → Проверить).
- **[Return Equipment to the Depot](previews/EnchantressII_EquipmentTransfer.gif) · 1.0.3** lets you demount equipment from one vehicle or all eligible vehicles at once. Requires free demounting through WoT Plus.
- **[Return Camouflages and 3D Attachments to the Depot](previews/EnchantressII_ExteriorTransfer.gif) · 1.0.3** enables the **On other vehicles** (На другой технике) filter. **Remove from all** (Снять со всех) returns every available copy to the Depot, including identical 3D attachments on the same vehicle.
- Both mods appear in New arrivals for 24 hours after the installer first detects them. They remain under **Mods** (Моды) afterward. All 46 earlier packages are unchanged.

## [1.2.6](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.6) • Dark title bar and New arrivals tab

- The window title and version number now share a single bar. Maximizing the window is disabled. Drag the title bar to move the window or drag its edges to resize it.
- The New arrivals tab appears only when there are new packages. If the list is empty, the installer opens on Mods. When the installer finds new arrivals in the background, the current tab stays open.
- The **Select all** (Выбрать все) icon distinguishes partial and full selections. The **All mods are up to date** (Все моды обновлены) message now appears next to **Check** (Проверить).
- The background is darker. The blurred emblem’s lighting changes smoothly and pauses while the window is hidden in the tray, minimized or showing a preview.
- [Marks of Excellence 1.0.4](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.6/EnchantressII_Marks_1.0.4.wotmod) refreshes the EU thresholds for 65%, 85%, 95% and 100% once a day when you enter the Garage. In battle, the mod uses a local table. The three stars now have an orange and purple glint along their edges without an outer glow. The other 45 packages and the installer are unchanged.
- Version 1.0.3 refined the estimated number of battles needed for each mark and for 100%, using EU thresholds and your results in the selected vehicle.

## [1.2.5](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.5) • System tray and deferred installation

- **Minimize** (Свернуть) keeps the window on the taskbar. Clicking the X or pressing Alt+F4 hides it in the tray. Left-click the icon once to restore the window. To close the program completely, right-click the icon and select **Exit** (Выход).
- The tray menu now respects display scaling. Text is sharper, and the icon size matches your Windows settings.
- Selecting **After the game closes** (После закрытия игры) leaves the installer window open. You can cancel the wait from the window or the tray icon. Preview rendering pauses while the window is hidden.
- Removed the search box. The option to launch at Windows sign-in is now labeled **Start with Windows** (Автозапуск). The interval between background checks remains two hours.
- All 46 packages in the latest 1.2.4 catalog and in 1.2.5 are identical. There’s no need to reinstall mods.

## [1.2.4](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.4) • Holiday rewards and salvo aiming

- [Collect Rewards 1.4.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.4/Enchantress_Loot_1.4.0.wotmod) collects 1,200 daily resources and 200 from each of your two selected Best Friends when you enter the Garage. The Gift Terminal spends all available tokens one at a time without making purchases.
- If you have no Best Friends, the mod skips that collection step. Other features continue to work after Holiday Ops ends.
- [Responsive Reticle 1.2.3](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.4/EnchantressII_Reticle_1.2.3.wotmod) keeps the marker refreshing frequently while you prepare a salvo and when both barrels are active on British double-barreled tanks.
- When you switch modes, the client immediately checks both barrels’ trajectories. The rate at which it sends data to the server is unchanged.
- In installer 1.2.4, open **Updates → Check** and select **Collect Rewards** (Сбор наград). If you’re upgrading from 1.2.3, an update for **Responsive Reticle** (Отзывчивый прицел) is also available. The other 44 packages are unchanged.

## [1.2.3](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.3) • Partial Clip Warning

- [Partial Clip Warning 1.0.3](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.3/EnchantressII_LoadInfo_1.0.3.wotmod) now displays **“Low ammunition!!!”** (Нехватка боеприпасов!!!) above the reticle. The trigger conditions, sound and animation are unchanged. Updated the [preview](previews/EnchantressII_LoadInfo.gif) and thumbnail.
- [Enchantress Settings 2.0.3](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.3/Enchantress_Settings_2.0.3.wotmod) gets the label for repositioning the warning directly from the mod. The text is identical in the editor and in battle.
- When upgrading from 1.2.2, select these two packages on the **Updates** tab if you have them installed. The other 44 packages are unchanged.

## [1.2.2](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.2) • Package removal and compressed downloads

- **Marks of Excellence 1.0.2.** In battle, the panel background fades smoothly around all edges. The fade width stays the same when you hold Alt.
- To [remove a package](README.en.md#removing-a-package), uncheck it in the main list and click **Apply** (Применить). Once you confirm, the installer backs up the file and excludes the package from automatic updates and migration to new game patches. On the **Updates** tab, unchecking a package only cancels its update.
- Packages larger than 20 MB now download as ZIP archives. The total download size dropped from 4.24 to 3.83 GB. Individual cards and the overall total show download sizes.
- The installer checks the archive and the extracted mod separately. It removes the temporary ZIP after extraction, on cancellation or if an error occurs.
- Of the 46 packages in the latest 1.2.1 catalog, only Marks of Excellence changed. You can reuse the other installed mods and verified packages in the cache without downloading them again.

## [1.2.1](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.1) • Windows notifications and tray icon

- The **Updates** tab lets you enable [notifications, the tray icon and automatic mod installation](README.en.md#new-arrivals-and-automatic-updates) independently. All three are off in a new profile.
- Windows checks for updates two minutes after sign-in and every two hours. If the game is running, the background check waits until it closes. The tray app also watches for changes to the WoT EU version.
- A silent notification lets you open the update list or ask for a reminder later. Repeat checks use the catalog cache. Notifications work even when the installer window is closed.
- When [upgrading from 1.2.0 (in Russian)](https://github.com/EnchantressII/EnchantressII-Modpack/blob/v1.2.1/README.md#как-перейти-на-121), the installer updates the background task if you previously enabled it and keeps your selected packages. One of the 46 packages for WoT EU 2.4.2.2 was updated.
- [Collect Rewards 1.3.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.2.1/Enchantress_Loot_1.3.0.wotmod) claims today’s and yesterday’s free Advent Calendar gifts when you enter the Garage. The mod spends no resources on missed days.

## [1.2.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.0)

You can now get bonus content through the installer.

## [1.1.3](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.1.3) • Package checks before downloading

- Before downloading, the installer checks your selection against the game folder. It skips mods that have updated in the background, including while you were waiting with the installer in the tray. If the game version changes, it prompts you to check for updates.
- Missing and damaged files now trigger separate messages. When you retry, the installer keeps downloads it has already verified.
- You can upgrade directly from 1.1.1. All 46 packages retain their versions and checksums. This release has no new `.wotmod` files.

## [1.1.1](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.1.1) • Downloading packages from previous releases and removing old versions

- **Update the installer before downloading mods.** In 1.1.0, open **Updates → Check** (Обновления → Проверить), click **Update installer** (Обновить установщик) and confirm the download. You can also [download EnchantressII_v1.1.1.exe](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.1.1/EnchantressII_v1.1.1.exe) manually. If you used automatic updates, [enable them again in 1.1.1 (in Russian)](https://github.com/EnchantressII/EnchantressII-Modpack/blob/v1.1.1/README.md#новинки-и-автообновление).
- Only new and changed packages are uploaded with each release. The `packageTag` field in the full catalog identifies the release containing each file. All 46 packages for WoT EU 2.4.2.2 remain in 1.1.0. Their versions and checksums are unchanged, so there’s no need to reinstall them.
- Release 1.1.1 has four assets. They include the installer, an identical `EnchantressII.exe` for compatibility with 1.0.2, the complete `catalog.json` and `SHA256SUMS.txt` with checksums for both EXEs and the catalog.
- Selecting an update now shows a red **Delete old versions** (Удалить старые версии) checkbox. It’s off by default. Your choice stays in effect until installation finishes or you cancel it, including any time spent waiting in the tray.
- The installer verifies the new files before deleting replaced packages with lower version numbers. Existing backups and archives of discontinued mods are preserved. The checkbox has no effect on automatic background updates.

## [1.1.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.1.0) • Package previews and selection for WoT EU 2.4.2.2

- **Preview** (Предпросмотр) opens a GIF for each of the 46 packages. You can pause, resume, restart or press Esc to close it. Previews for regular mods use illustrations.
- New packages automatically appear in **New arrivals**, even on the first launch of a new version with no previous history. They stay there for 24 hours after the installer first detects them. Updating a package doesn’t extend that period.
- When you open **Updates**, the installer rescans the installed mods, camouflages and 3D attachments in the active game folder and shows available updates. It remembers your selected game folder even with automatic updates disabled.
- Update, Flame and Harbinger now have flat thumbnails matching the other camouflages. New arrivals and Updates group styles together at the end of the list. The white gear icon lights up blue on hover. The author’s icon and name open the GF1R3 clan page.
- The **3D Attachments** (3D-объекты) tab now includes the Update broadcast camera 1.0.2. You can install it separately from the camouflage.
- Checkboxes control package selection. For a manual installation, downloads start after you confirm or, if you choose to wait in the tray, after you quit the game.
- **Enchantress Settings 2.0.2** is selected by default. In **Player Statistics 2.5.16**, open **Alt+K → Player Statistics** (Статистика игроков) to show or hide the win prediction and adjust its size (75%, 100% by default or 125%). This setting affects only the prediction in the center of the screen. The team lists stay the same.
- Updated the versions of all 23 camouflages. Removed the Effect Preview tab and cards from the Garage. The **Glow** (Свечение) filter takes into account the styles and camouflages available on your account. Style Preview and Maneuvers are no longer in the catalog. Installing an updated camouflage moves the original Style Preview 1.3.9 in the same folder to a backup. Installed copies of Maneuvers stay in place.
- Enchantress Settings and Player Statistics now keep the chat input from losing focus. Installing either mod moves the original BattleChatFocus 1.0.0 to a backup. Modified and renamed copies of BattleChatFocus and Style Preview stay in place.
- The catalog contains 21 mods, 23 camouflages and two 3D attachments. When moving packages to a new game patch, the installer skips Maneuvers, Style Preview and BattleChatFocus in older profiles.
- The main installer is [EnchantressII_v1.1.0.exe](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.1.0/EnchantressII_v1.1.0.exe). An identical copy named `EnchantressII.exe` supports the update button in 1.0.2. GIFs and illustrations for regular mods download separately from GitHub.

## [1.0.2](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.0.2) • Installation from the tray and installer updates for WoT EU 2.4.2.2

- Selecting **After the game closes** (После закрытия игры) minimizes the installer to the system tray. Once you quit the game, it installs the selected packages and closes. If an error occurs, the window reopens. The tray icon menu offers **Open** (Открыть), **Cancel installation** (Отменить установку) and **Exit** (Выход).
- The installer checks for a newer version of itself at startup and every 15 minutes while no selection is pending. The **Updates** tab includes it in the count. **Update installer** asks for confirmation before downloading. After checking the SHA-256 hash and version, the program launches the new EXE saved alongside the previous one. Your installed mods and profile are preserved.
- To upgrade from 0.2.0, 1.0.0 or 1.0.1, [download the EXE manually](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.0.2/EnchantressII.exe) once. All 48 packages are unchanged. If you’ve enabled automatic mod updates, [update the background task (in Russian)](https://github.com/EnchantressII/EnchantressII-Modpack/blob/v1.0.2/README.md#переход-с-020-100-и-101).

## [1.0.1](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.0.1) • Installing while the game is running on WoT EU 2.4.2.2

- For manual installation, choose **Install now** (Установить сейчас), **After the game closes** (После закрытия игры) or **Cancel** (Отмена). By default, the installer waits for you to quit the game and automatically resumes installation if you leave its window open.
- If you select **Install now**, changes take effect after you restart the client. If files are in use, the installer leaves them in place and offers to wait. Background updates always wait until the game closes.
- All 48 `.wotmod` files have the same versions and SHA-256 hashes as in releases 0.2.0 and 1.0.0. To [upgrade to 1.0.1 (in Russian)](https://github.com/EnchantressII/EnchantressII-Modpack/blob/v1.0.1/README.md#переход-с-020-и-100), download the [new installer](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.0.1/EnchantressII.exe) manually.

## [1.0.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.0.0) • Installer patch for WoT EU 2.4.2.2

- All 48 `.wotmod` files have the same versions and SHA-256 hashes as in release 0.2.0. There’s no need to reinstall mods.
- The installer version now appears in Windows file properties.
- If the game is running when you confirm, the installer waits for you to close it. Click **Reset** (Сбросить) or close the window to stop waiting. Background installation is deferred until the next check after you quit the game.
- The installer rejects outdated catalogs and stops automatic updates if the profile is corrupted. Changing your mod selection during a download cancels the current background installation.
- Before installing WotGuesser, the installer warns that the mod sends your game ID, nickname and results to a leaderboard service.

[How to upgrade from 0.2.0 to 1.0.0 (in Russian)](https://github.com/EnchantressII/EnchantressII-Modpack/blob/v1.0.0/README.md#переход-с-020)

## [0.2.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v0.2.0) • Stable release for WoT EU 2.4.2.2

- The [Windows x64 installer](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v0.2.0/EnchantressII.exe) includes the interface, catalog and previews. All 48 packages are available for download from GitHub based on your selection. Reinstalling uses the verified cache.
- The [New arrivals tab](docs/news-demo.png) groups all package types together. Each new ID remains there for 24 hours after it first appears in your Windows profile. The count disappears when the list is empty.
- The installer finds new mods, camouflages and 3D attachments in the release catalog. Their cards show a **New** (Новинка) label. After installation, these packages are included in automatic updates and migration after game patches.
- On the [Updates tab](docs/updates.png), you can enable automatic checks every 15 minutes. After a WoT EU patch, the installer waits for a compatible release and reinstalls your saved selection while the game is closed.
- The installer checks all known packages against the GitHub catalog, including those whose version numbers stayed the same when the game version changed.
- The DOOM Collection moved to the **3D Attachments** tab. This release includes [24 regular mods and one 3D attachment](docs/MODS.en.md) and [23 camouflages](docs/CAMO.en.md). Added Update 1.0.0.
- Removed the internal replay frame capture module and all calls to it from Guess the Location (WotGuesser 1.2.1). The protocol and leaderboard code remain in place. For daily rankings, the service receives the player ID, nickname and results of regular completed games.
- Added the `--game` and `--hardlink` options to the [build tool](docs/BUILD.en.md). A new test, `tests/patch.py`, checks package migration after a game patch.

## 0.1.2 • Local build, December 21, 2026

- The installer now uses the WoT Replay Analyzer visual style. Removed internal labels and moved package versions to the [Updates tab](docs/updates.png). GIFs now have a play icon.
- Clicking **EnchantressII** opens the [GF1R3 clan page](https://eu.wargaming.net/clans/wot/500185545/). The background emblem is embedded in the application.
- Added older versions of six packages to the test environment to check updates. The release contents are unchanged. All 25 mods and 22 camouflages remain the same.

## 0.1.1 • Local build, December 21, 2026

- Added three optional mods. Designated Target (Rancorous 2.0.6) shows the perk’s sector in the direction your gun is pointing. Penetration Indicator (PenetrationMarker 1.0.3) estimates penetration chance at the aiming point. Responsive Reticle (Reticle 1.2.2) increases the aiming refresh rate in the client.
- This build had 25 mods. The installer included 24 packages and downloaded WotGuesser separately. All 22 camouflages and their versions stayed the same.

## 0.1.0 • Local build, December 21, 2026

- Prepared 22 regular mods and 22 standalone camouflages for testing with the EU 2.4.2.2 client.
- Camouflages have their own page with an option to select all styles, a search box, previews and descriptions. Added two archived GIFs.
- Added selective downloads, SHA-256 verification, caching, version comparisons and restoration of previous files if installation fails.
- Added a separate test environment for checking installation without the game. [Results](docs/TESTS.en.md)

Build 0.1.0 kept the original mods and their version numbers unchanged.
