# EnchantressII tests

[Русский](TESTS.md) · **English**

December 28, 2026 · Windows x64 · WoT EU 2.4.2.2

[How to repeat the tests](BUILD.en.md) · [Mods and 3D attachments](MODS.en.md) · [Camouflages](CAMO.en.md) · [Package limitations](SELECTION.en.md)

## Installer 1.3.9 and the Garage update

- Both the catalog built into the original 1.3.8 EXE and the last catalog published for that version showed 24 updates. We verified the prompt to upgrade to 1.3.9, the installer download and SHA-256 check, and the absence of a second prompt in 1.3.9.
- With an empty cache and the latest package versions for 1.3.8, the update required 24 patches totaling 2,474,545 bytes from a local HTTP server. Full downloads of the same packages total 3,045,516,817 bytes. The SHA-256 hash of each reconstructed file matched the full build. If the folder still contained Update 1.0.11, the installer needed 23 patches and one ZIP.
- We tested manual and background updates, cancellation, corrupted source files and patches, fallback to a full package, backups, repeat checks and migration after the game version changed. Manually removed mods stayed removed.
- For 23 styles, we tested script loading with a mix of old and new versions. Using 200 models of the UI tree, we checked that buttons and hit areas belonged to the Exterior screen. We also tested opening descriptions, moving the window, scaling and changing the resolution.
- For Marks of Excellence, we reproduced opening the detachment room and returning from Exterior (Внешний вид). In the event model, 1.0.19 removed the panel while 1.0.20 restored it beneath regular windows. We did not run the game client or play replays. In-game visual and focus checks remain outstanding.

## Update camouflage 1.0.12

- We measured when brightness peaked at seven points on each of six pairs of stripes. We compared each measurement with the midpoint in time between the peaks on the two sides. The difference was at most one frame of the corresponding animation for Garage textures, the player’s own vehicle and three levels of detail on other vehicles. We checked 210 points in total.
- We tested six full programs, 864 pairs of short clips, track switching and fallback loading of individual frames in a simulated engine. We did not run the game client.
- Installer 1.3.8 with the previous catalog offered only Update 1.0.12. We checked installation over 1.0.11, the backup, a clean install and a repeat check. There was no prompt to update the installer itself.

## Preparing release 1.3.8

- On an isolated client, we toggled notifications, startup and automatic updates during initialization and the catalog check. When the incoming catalog listed an already installed package, the installer added it to the profile with its actual version from the game folder.
- We deliberately delayed saving settings and tested rapid clicks, download cancellation, a write error and a retry. When the test process closed, the deferred removal waited for the settings to be saved.
- We opened previews on regular cards during checks, while waiting and during downloads. The queue stayed intact. The preview closed before the installer wrote any files.
- We tested both upgrade paths from 1.3.7 with an empty cache. With the original catalog, Marks of Excellence and Player Statistics updated. With the latest catalog, the installer downloaded nothing again.

## Catalog update for 1.3.7

- The original 1.3.7 EXE with the previous catalog detected only the Player Statistics update from 2.5.24 to 2.5.25. There was no prompt to update the installer.
- In 2.5.25, we checked Tier XI predictions using the Tier X rating from EloCalc 2.3.6 and both public Wargaming sources. We confirmed matching results for identical inputs. We tested an arena change, missing ratings and Tiers VI, VIII and X. We did not run the game client.
- In 2.5.24, we checked 1,279 vehicle types without individual entries in the reference table. For the first battle, we separately tested both Stronghold modes, hidden statistics and temporary errors. The package code processed real responses from public Wargaming services. We simulated the client’s network interface without running the game.
- In a standalone test of the 2.5.23 formula, swapping teams produced complementary win probabilities. When the teams started with equal numbers, clan ratings did not change which side was favored. We checked that the Elo adjustment stopped applying by the 120-second mark. We also tested missing data, an unrelated arena and skipping other modes. We did not run the game client.
- When upgrading from the original 1.3.7 and from 1.3.6 with an empty cache, only the changed package downloaded. We checked the backup, a repeat check with no downloads and preservation of the New arrivals list.

## Preparing release 1.3.7

- We tested hovering over the emblem and nickname separately, moving quickly between them, the return to purple and the gear retaining its color.
- In a test window, we opened and closed the preview and checked the button border. All 48 previews played. We checked title spacing and video availability on both 3D attachment cards.
- Upgrading from 1.3.6 with an empty cache kept all 48 packages without downloading them again. The New arrivals list and detection times stayed the same.

## Preparing release 1.3.6

- We checked consistent spacing in the bottom panels, centered text and buttons, wrapping of long preview labels and button availability during deferred installation.
- We checked all four corners and edges of the native window frame when resizing the window horizontally, minimizing it and reopening it from the tray. The title bar buttons remained accessible.
- Upgrading from 1.3.5 with an empty cache kept 48 packages without downloading them again. The installer preserved the New arrivals list and detection times.

## Preparing release 1.3.5

- In 1336×861 and 960×560 windows, we checked the hint at the bottom of Boost (Буст), consistent font size, scrolling to the buttons and the deferred installation row. Switching to Mods (Моды) hid the hint.
- After removing old installers on the test client, the current and previous game patch files and the backup remained byte-for-byte identical. The uninstaller blocked full removal while a simulated game was running. After it closed, the uninstaller removed all three copies.
- Upgrading from 1.3.4 with an empty cache kept all 48 packages without downloading them again. The New arrivals list and detection times stayed the same.

## Preparing release 1.3.4

- We tested the uninstaller with an isolated profile and copies of the EXE. It protected substituted files, the active version, activation settings and unrelated files. For full removal, we checked mods for the current and previous game patches, both backup folders, camouflages without metadata, preservation of third-party files and secondary hard links, refusal to proceed if the list changed or the game started, the cache, test registration, refusal during an active update and task ownership checks.
- At three window widths and 144 DPI, the center of the toggle was 0.5 pixels from the midpoint of the visible letters in Player Statistics (Статистика игроков).
- If the installation lock is held, the confirmed queue waits up to five seconds. In the test, the second write began after the lock was released and the installer rechecked the client.
- We checked window width at different Windows display scales, title spacing and toggle placement when text wrapped in Mods, Camouflages, 3D Attachments, New arrivals and Updates. Scrolling in either direction moved both the list and the scrollbar thumb.
- In an isolated window, we tested a manual search for new packages while waiting, a corrupt catalog, request retries, cancellation and exiting the game before a check finished. We inspected files and backups with Delete old versions (Удалить старые версии) both on and off.
- If the version changes, the installer downloads the package the user confirmed. A newer version remains available after installation or cancellation, even after a stale response arrives. A withdrawn package stops the installation.
- We checked tray icon recovery after reopening the window and after a background process failure, transferring the icon without duplicates and canceling the wait from the tray.
- Upgrading from the latest revision of 1.3.2 with an empty cache kept 48 packages without downloading them again.

## Preparing release 1.3.2

- We checked tooltips for a missing mod and three installed versions relative to the catalog version — the same, older and newer.
- In the test window, the tooltip was anchored to the title text. We checked both tooltip positions, row dimensions and preview availability on cards of different widths.
- Upgrading from 1.3.1 kept all 48 packages without downloading them again. Installer 1.3.2 passed the download test using a local mirror.

## Preparing release 1.3.1

- In a test window, we checked the focus outlines on the toggle and gear during keyboard navigation, the card’s neutral border and the tooltip on its title. Selecting and deselecting a package preserved the status colors.
- Upgrading from 1.3.0 to 1.3.1 with an empty cache kept all 48 packages in place. No packages downloaded again. The New arrivals list and detection times were preserved.
- We checked 48 package files and 23 ZIPs in previous releases. Version 1.3.1 contains two identical EXEs, the catalog and checksums.

## Preparing release 1.3.0

- **Boost.** On a compatible CPU, we checked hardware detection, file reuse, navigation between sections and protection against launching an unsuitable file. BoostFPS started with a test game path, entered the waiting state and stopped normally. Driver settings were only read.
- We opened all 48 previews in a test window. With both the current and previous built-in catalogs, the two mods in New arrivals (Новинки) could be installed separately. Relaunching detected only mod changes.
- **Settings.** We tested all 13 × 13 profile combinations in `SettingsTests.exe`. Changing one mod’s settings left the others intact. We also checked that the gear became active after installation, tested the color palette and HEX input, and canceled edits.
- **Cards.** In New arrivals, mods and camouflages each occupy one of two columns, while 3D attachments span the entire row. In Updates (Обновления), a configurable mod has a toggle and a preview but no gear.
- **Clean installation.** During `verify.py --full`, all 48 packages installed from a local mirror. We recorded 108 HTTP requests including redirects.
- **Upgrading from 1.2.9.** We ran `upgrade.py --current` with the original catalog, the revision with Marks of Excellence 1.0.16 and the updated catalog with 1.0.17. In the first two cases, 33 packages updated. In the last case, all 48 packages were already up to date and no packages downloaded.
- Tests passed for new package detection, installer updates, package removal and release contents. The upload plan listed four assets — two EXEs, the catalog and checksums. The Boost tab tools are hosted separately in `boost-tools-1.0.0`.

## Installer 1.2.9

- Using a local mirror, the published 1.2.9 EXE detected 33 updates, including 9 mods, all 23 camouflages and the Update camera. It did not prompt for an installer upgrade. A repeat check required no package downloads.
- We checked 48 GIFs and 46 PNGs, changes to the description and both images without a package version change, reopening from cache, recovery of a corrupted file and rejection on a SHA-256 mismatch.
- A new offline process recovered the saved description and GIF hash. We checked that the EXE could load the Enchantress Settings tutorial from GitHub and from the cache. It has 96 frames and shows the Shift key in step three.

## Installer 1.2.8

- We tested the catalog update from Marks 1.0.15 to 1.0.16 with the published EXE. The program offered only the mod update and kept both new arrivals. A repeat check required no downloads.

- On an isolated client, we tested selecting files from older patches, separate confirmation for backups, cancellation and rechecking changed files. Cleanup was blocked while the game was running. We checked button placement at a width of 960 pixels.
- We tested activation with a test code, rejection of a second device, signing in again from the first device, SHA-256 verification and revocation. We also checked regular promo codes and background updates.
- The two new mods from release 1.2.7 stayed in New arrivals. We checked all 48 animations and selective installation from a local mirror.

## Installer 1.2.7

- Installer 1.2.6 recognized two new IDs in the 1.2.7 catalog. All 46 existing entries matched the latest 1.2.6 catalog.
- We also tested a build with the same version number, 1.2.7, and 46 built-in entries. Both new arrivals appeared after synchronization. Previews loaded from the main branch. The installer did not prompt for a program upgrade. We installed all 48 packages from a local mirror and verified their SHA-256 hashes.
- A clean profile opened [New arrivals with two cards](news.png). We checked the illustrations and animations, selection in both sections and installation of each mod separately on a temporary client.
- Both mods updated from 1.0.2 to 1.0.3 with backups preserved. We verified the SHA-256 hashes and confirmed there were no repeat downloads. Changing only the mod versions within the same release did not trigger a prompt to upgrade the program.

## Installer 1.2.6

- We checked the [top panel](start.png) at 150% Windows display scaling. At the minimum window width, we also checked the layout at 100%, 125%, 150%, 175% and 200%. The button kept its position and width when its label switched from Select all (Выбрать все) to Deselect all (Снять все).
- Resizing by dragging the edges, minimizing to the taskbar, closing to the tray and restoring with one click all worked. Double-clicking the title bar and using the system Maximize command left the window size unchanged.
- The emblem highlight completes a full cycle in eight seconds. We checked that it paused and resumed correctly when minimizing, hiding the window in the tray and opening the preview window.
- The [check result](updates-idle.png) appears next to the Check (Проверить) button. A catalog download failure cleared the previous success indicator. It returned after connectivity was restored and the check ran again.
- A temporary profile with a local 1.2.6 build received the release’s background EXE when the tray was enabled. Relaunching left the identical file in place. With background features disabled, the program left the file unchanged.
- For the original 1.2.6 release, we tested installation of all 46 packages from a local mirror. After the catalog update, we tested upgrading Marks from 1.0.2 and 1.0.3 to 1.0.4. One mod changed. No installer upgrade was required. The package checksum matched and there was no need to reinstall.

## Installer 1.2.5

We ran these tests on Windows in temporary profiles without launching the game.

- With startup both on and off, minimizing kept the window on the taskbar. Clicking the X hid it in the tray. After several restore cycles, the selected tab, checkboxes and expanded window state were preserved.
- Left-clicking the tray icon opened the window. Right-clicking left it hidden. In a separate test, the persistent tray icon and window ran in two processes. The Exit (Выход) command terminated both.
- At 150% Windows display scaling, we checked the menus of the background process and hidden window, including while waiting to install or change packages. All four menus worked in PerMonitorV2 mode at 144 DPI. We tested icon sizes from 16 to 48 pixels.
- We tested exiting during a download, canceling the wait, scheduling it again, closing the test process, a file in use, a game version change and another installer instance updating a package. On successful completion, the window retained the state the user chose.
- We checked the Start with Windows (Автозапуск) label, the absence of a search box and the scope of Select all and Deselect all. All 46 packages installed from a local mirror with SHA-256 verification.
- When upgrading from the latest 1.2.4 catalog to 1.2.5, the installer preserved the selection and mod files. Even with an empty cache, no packages downloaded again.

## Responsive Reticle in 1.2.4

We tested Reticle 1.2.3 in a standalone environment with scripts from EU client 2.4.2.2 #1018. We did not launch the game. An in-battle check remains outstanding.

- All 14 core tests and 8 salvo scenarios passed. We reproduced preparing a salvo, canceling it, firing and returning to single shots on both a standard and a British double-barreled tank.
- At 60, 144 and 320 frames per second, the marker position updated every frame. The client checked the trajectories of both barrels. The rate of data transmission to the server did not increase.
- Outside salvo mode, we compared 2,074 simulated frames with Reticle 1.2.2. Reticle positions and aiming angles matched.
- When upgrading the modpack from 1.2.3 on a temporary installation with an empty cache, only `EnchantressII_Reticle_1.2.3.wotmod` downloaded. We checked the backup, a repeat check and migration to the next patch. The other 45 packages and 23 ZIPs kept their checksums.

## Partial Clip Warning and settings in 1.2.3

The tests passed in a standalone environment without launching the game.

- LoadInfo 1.0.3 passed 43 tests. We checked warnings for autoloaders, autoreloaders and salvo fire, the absence of a warning for empty and full clips, and text delivery to Flash. The SWF file matches version 1.0.2.
- At 100%, 125%, 150% and 200% scaling, the data for the Settings 2.0.3 color panel and drag frame contained the full warning “Нехватка боеприпасов!!!” (Insufficient ammo!!!).
- On a test installation of 1.2.2 with an empty cache, only LoadInfo 1.0.3 and Settings 2.0.3 downloaded. We checked backups, a repeat check and migration to the next patch. The remaining 44 packages and 23 archives kept their checksums.
- We checked 46 GIFs, 44 PNGs and downloading the installer from a local HTTP server.

## Installer 1.2.2

We tested a full installation of 46 packages on a local HTTP test server. The tests used neither the game nor the user’s regular profile.

| Scenario | Result |
|---|---|
| Compression threshold | Files of 19,999,999 and 20,000,000 bytes downloaded directly. A file of 20,000,001 bytes was packaged as a ZIP |
| Installer window | The Update 3D camera showed 1.4 MB. Only the ZIP was available on the test server. The installed file was 29,535,077 bytes and had the original SHA-256 hash |
| Clean installation | 23 archives and 23 regular packages. All 46 files matched their expected sizes and SHA-256 hashes. No ZIPs or partial downloads remained in the cache |
| Package download traffic excluding retries | 3,825,764,840 bytes compared with 4,243,180,692, saving 417,415,852 bytes |
| Marks of Excellence 1.0.2 | In a standalone environment, we checked pixel-by-pixel symmetry on both axes and smooth transitions along all edges and corners in two themes, with and without Alt. Tests passed for 288 battle panel layouts, 432 Garage layouts, 37 calculation checks and compatibility with Settings 2.0.2 |
| Removal in the interface | We tested filtering, switching tabs, reselecting, resetting and canceling at the confirmation step. Clearing a checkbox in Updates cancels only the update |
| Applying the selection | We tested removal without downloads, simultaneous installation and removal, and waiting in the tray. We checked backups, preservation of a third-party mod and the selection after a restart |
| Removal safeguards | A file modified while waiting was preserved. A file lock or profile save error triggered a rollback. Removed packages were skipped during migration to a new patch |
| Errors and cancellation | The installer rejected 17 invalid archive descriptions. We tested 15 failure cases, including an invalid path, extra files, corruption, an unavailable server and cancellation. Temporary archives were deleted |
| Upgrading from 1.2.1 | With the latest package set and an empty cache, only Marks of Excellence 1.0.2 downloaded. Upgrading from the original set at tag 1.2.1 also required Collect Rewards 1.3.0 |
| Next release | Unchanged ZIPs reuse their previous tag. The local plan for 1.2.2 included Marks 1.0.2, 23 archives and four support files |

## Installer 1.2.1

- Using a local mirror, the original 1.2.0 installer showed a **1.2.0 → 1.2.1** banner with an enabled update button. We checked the downloaded copy’s name, version and SHA-256 hash. A test handler replaced the launch of the new copy. The 1.2.0 file stayed in place.
- Upgrading from 1.2.0 with an empty cache did not download installed packages again in the test environment. All 46 catalog entries matched 1.2.0. We verified the URLs, sizes and SHA-256 hashes of the files from release 1.1.0.
- We tested enabling the three settings independently, waiting for the test process to exit, repeating a reminder and recovering from a network error. [Background check, notification and tray scenarios](BACKGROUND.en.md).
- We downloaded all four assets from the draft GitHub release. The checksums matched the local build.

## Installer 1.2.0

- All 46 packages matched 1.1.3 by name, version, size and SHA-256 hash. We verified the file URLs and checksums in release 1.1.0.
- The publication plan included two identical EXEs, the catalog and a checksum list. All four files uploaded successfully to a local server.

## Installer 1.1.3

We ran these tests in an isolated environment with a local HTTP server, without launching the game. In 1.1.3, the versions and SHA-256 hashes of all 46 packages match those in 1.1.1.

| Scenario | Result |
|---|---|
| Upgrading the full 1.1.1 set to 1.1.3 with an empty cache | Version 1.1.1 prompted for an installer upgrade. In 1.1.3 all packages were up to date. There were no requests for mod files |
| Skipping a release with a single mod change | In the test environment, we changed the Settings version in 1.1.2 and the Player Statistics version in 1.1.3. Both manual and background updates fetched exactly one file from each release. The other 44 files kept their SHA-256 hashes, file IDs and modification times |
| One of two packages updated after selection | Only the other package downloaded. If all selected packages update while the installer waits in the tray, the window closes without any downloads |
| One of two files unavailable or corrupt | Packages install only after the entire selection passes verification. Only the affected file needs another request |
| Deleting old versions | By default, the backup retained both previous versions. With deletion enabled, the installer deleted those two files after installation. A repeat check offered no updates |
| Clean installation | We checked 46 packages, including sizes, IDs, versions and SHA-256 hashes. We tested cancellation, a dropped connection, manual retry, backups and rollback |

Two parallel runs of the New arrivals test timed out. The installer allows only one operation to write mods at a time. When run sequentially, all three tests passed, including a restart after 23 hours and 59 minutes and expiration after one day.

The intermediate 1.1.2 release and both mod version changes were used only in the test environment. We did not publish them on GitHub.

## Installer 1.1.1

The names, versions, sizes and SHA-256 hashes of all 46 packages match 1.1.0. We did not run the game client for this patch.

- We tested downloading all 46 packages from a local HTTP mirror. The catalog was available under tag 1.1.1 and the mod files only under tag 1.1.0. We compared sizes and SHA-256 hashes with the GitHub assets. We simulated a release with no new mods, a change to one mod, a rebuild and the addition of a new mod. The upload plans included 0, 1, 1 and 1 `.wotmod` files respectively.
- In an isolated environment, we tested both states of the [red checkbox](delete-old-versions.png), switching tabs, cancellation and waiting in the tray for the game to close. By default, the installer keeps a byte-for-byte copy. Deletion occurs after verifying the new files and applies to one installation.
- We tested a corrupt archive, a locked file, the client starting during replacement and rollback on failure. If another process is using a backup, the installer preserves it. Copies with the same version number, previous archives, third-party mods and folders for other patches remain in place.
- We tested upgrades from 1.1.0 in the same folder and after a game version change. Installed packages that were up to date did not download again. We tested downloading the EXE, verifying its version and checksum, rejecting a substituted file and preserving the original installer.

## Release 1.1.0 tests

We tested 46 packages in the test environment. The client loaded 45 release packages in two replays and in the Garage. We left out Collect Rewards to avoid spending vouchers. We did not enter a battle or send messages.

### In-game tests

| Location | Result |
|---|---|
| TS-54, Himmelsdorf | The center of the screen showed a 79.1% win prediction at the start of the replay. We could not confirm opening the editor from the keyboard |
| EBR 75, Ghost Town | A simulated Alt+K event triggered the regular settings handler. In the editor, we used the mouse to switch from 100% → 125% → 75%, hide the prediction, select 100%, show the prediction again and restore 125%. The changes were visible in the interface. Changing the font while the prediction was hidden did not bring the text back. The side panels kept their size. The test XML saved the final two values |
| Controls and chat | External key presses did not reach the registered handlers. The physical Alt+K shortcut remains unconfirmed. During replay playback, the client disabled battle chat input (`enabled=0`). Seven separate focus handling tests passed. Live input was not tested |
| Garage, EBR 75 FL 10 | The Glow (Свечение) list matched the styles available for this vehicle. Styles absent from the account and virtual cards did not appear |
| Effect buttons in the Garage | We turned Update (Апдейт) off and on. For Harbinger (Предвестник), we tested 150%, disabling the effect, 75% and returning to 150%. Canceling the preview restored Update. We did not test Flame (Пламень) in this run |
| Restoration | Before each launch, we verified that `scriptsPreferences/soundPrefs/masterVolume` was zero. After each exit, the SHA-256 hashes of the profile, mod files and settings files matched the originals and the volume was restored. System volume stayed unchanged. Diagnostic packages were confined to the test folders |

### Observations

- At 125% in a 1536 × 864 window with the editor open, the compact prediction overlapped the Low ammo (Мало снарядов) example. We could not confirm any overlap outside the editor.
- During the EBR 75 replay, the client reported 1,728 missing `_hd.dds` files for the Update 1.0.5 camouflage. These belong to a separate set of battle textures. We tested the effect buttons only in the Garage.
- In both replays, the Marks mod switched to polling Alt after an `InputHandler` import error. During the EBR 75 replay, one WGSH request timed out. Both ratings appeared.

### Individual package tests

| Change | How we tested it |
|---|---|
| Player Statistics 2.5.16 | All 189 tests passed. The 75%, 100% and 125% sizes apply to both the large prediction at the start of the battle and the compact line. Field sizes, positions and widths stayed the same for both teams. Turning off the prediction hides both versions and the arrow |
| Alt+K | We loaded Python 2.7 modules from Settings 2.0.2 and Player Statistics 2.5.16. We checked the Prediction (Прогноз) and Prediction font (Шрифт прогноза) options, toggling, saving to XML, restoration on restart and rollback after a failed write. We simulated communication with the interface |
| 23 camouflages | We verified names, versions, manifests, SHA-256 hashes and CRCs. Compared with the local build before the fix, 161,828 archive entries stayed unchanged. The update removed virtual cards and raised all 23 version numbers, including Tiny Tanks (Танчики) to 3.0.9 and Update to 1.0.5 |
| Glow filter | We tested the counting methods from `scripts.pkg` with a test inventory. The count covered the Depot, bindings and styles on other vehicles. We checked an empty inventory, a Store offer and missing data. The installer’s selection of packages is independent of the account |
| Load order | We tested all 23 camouflages separately and each of the 23 packages first in the load order. With DOOM 1.0.4 and the Update camera 1.0.2, 92 combinations of individual styles and eight full-set load orders passed |
| Update broadcast camera 1.0.2 | We tested 11 ways of loading the filter, the card under 3D Attachments, GIF playback and the moving glint on the EBR 75 FL 10. We measured frame rates at 5120 × 2160 from the same camera angle, first without the mod and then with it. The client recorded 58.97 and 58.97 FPS in the Garage and 199.59 and 199.82 FPS in the Ghost Town replay. This test covers the separate camera package |
| [Gallery](../tools/review.py) | [All 23 styles](styles-full.png) appear at the bottom of the full list. Illustrations of stripes, a sword and a helmet replace three tank stills. Animations have separate files |
| [Update list](updates.png) | The installer recognized 45 of 46 packages in the client. All 26 updates matched between the installer and the local gallery, including Guess the Location 1.2 → 1.2.1, Settings, Player Statistics and 23 styles. We checked the versions against `meta.xml`. The broadcast camera was already current and Range Above Tanks (Расстояние над танками) was absent. Both were excluded from updates. Selecting all 26 did not download any packages |
| Previous GitHub releases | After two mods were withdrawn, we checked 46 catalog entries and checksums in four public releases. The old URLs for the removed files returned HTTP 404. The original 1.0.2 EXE’s sync module retrieved 46 entries in place of its 48 built-in entries, then downloaded and verified Barrel Switch (Смена ствола) |

## Remaining checks

- Confirm the physical **Alt+K** shortcut and chat focus in a mode where the client accepts input. Check text placement at 125% and requests for HD textures.
- Before every client launch, verify that the game profile’s volume is set to zero. Leave the system volume unchanged. Restore and verify the original settings afterward.

## Installer

| Test | Result |
|---|---|
| [Main screen](start.png) | With no new arrivals, Mods opens first. Only Enchantress Settings (Настройки Enchantress) is selected by default. Reset works. We checked how the gear appeared in the normal and light blue variants of the icon. The icon and nickname passed the same GF1R3 link to the handler. The test did not open a browser |
| [Mods](preview-statistics.png), [camouflages](preview-camo.png), [3D](preview-doom.png) | In WPF, we checked that all buttons were centered and all 46 GIFs played. For each, we checked frame changes, preservation of the selection and closing the preview. For three examples, we tested pause, resume and replay. Hovering sends no GIF request. Selecting a regular mod loads only the PNG |
| HTTP previews | The local server received 95 requests. The installer downloaded and verified 46 GIFs and 44 PNGs. It rejected a corrupt GIF, a truncated GIF, a redirect, an excessive file size and HTTP 503. It rejected a path outside the directory before sending a request |
| Packages and checksums | All 46 packages passed name, version and SHA-256 checks and installed in the test environment. Version checks covered both `meta.xml` and the catalog. The full mirror test made 104 HTTP requests including redirects |
| [Game running](install-choice.png) | We reproduced immediate installation, waiting, cancellation, a file in use and the client starting during a download. We checked the Windows tray icon, timer-triggered installation after the game exited, icon removal and installer exit. When the version changed, the window reappeared with an error and the original files stayed intact |
| Updates | We tested profiles 0.2.0, 1.0.0, 1.0.1 and 1.0.2, migration after a simulated patch, rejection of an incomplete catalog, recovery from the cache and archiving the original BattleChatFocus and Style Preview files when installing replacements. We checked that modified and renamed copies and Maneuvers stayed in place. Automatic migration works only when explicitly enabled. No test task was registered in Windows |
| Detection | The local catalog added [three new packages](news.png). We tested restarting after 23 hours and 59 minutes and [the tab disappearing after 24 hours](news-empty.png). At expiration, New arrivals switched to Mods, while Camouflages stayed selected if already open. We set the test time programmatically |
| Transfer failure | We checked 10 scenarios including cancellation, interrupted transfer, incorrect length and corruption. We tested downloading again, rollback, backups and preservation of third-party mods |
| Program update | Using a local server, we checked the EXE’s version and SHA-256 hash, file reuse, cancellation and rejection of a corrupt copy. We simulated launching the downloaded program |
| Release contents | The local transfer of 50 assets succeeded. The EXE resources contain the catalog, XAML and 25 PNGs. GIFs and `.wotmod` files are excluded from the EXE. The two installer copies are identical |

Microsoft Defender with definitions 1.467.109.0 detected no threats in the build folder. The installer has no digital publisher signature. This result applies to the tested files and does not establish that the game developer approves the mods.

## Previous in-game test

These results cover the previous build with Player Statistics 2.5.15, Style Preview, Maneuvers and the Update 1.0.4 camouflage. We checked two replays and the Garage. The client loaded 47 packages in all five runs. We left out Collect Rewards to preserve vouchers. Before each launch, we verified that `scriptsPreferences/soundPrefs/masterVolume` was zero. The system volume stayed unchanged. We restored the original profile after exiting. At the end, the SHA-256 hashes matched for the profile and all 100 original mod and configuration files.

| Test | What we observed |
|---|---|
| TS-54, Himmelsdorf | Both gun indicators, distances, statistics, colored names and the win prediction appeared. We checked replay segments at 100%, 75% and 125% |
| Two additional TS-54 playbacks in the same window | We set 75% and 125% in a test copy of the settings. The initial prediction and the compact line both changed size. Both labels fit in full in the frames we reviewed |
| EBR 75, Ghost Town | Distances, markers and win chance changed as the vehicle moved. Both teams’ ratings appeared |
| Garage, EBR 75 | We checked the Marks indicator, the Glow filter and previews of Update, Flame and Harbinger. We tested modes with and without animation, the effect levels for Flame and the glow for Harbinger. We canceled the previews and restored the original appearance |

We did not enter a battle. We tested the camouflage buttons in the game client only in the Garage. All packages installed successfully in the test environment. Confirming that a package loads in the client does not mean we exercised all of its in-game functions.

### Observations from the previous build

- **Chat and Alt+K.** Automated tests covered key handling, focus retention and cycling through font sizes. During replay playback, we could not open the editor with Alt+K or confirm that pressing Enter placed the cursor in the battle chat input. We sent no messages.
- **Elo 2.3.4.** The log recorded four network request timeouts across four playbacks. Both ratings appeared eventually in each case. When WGSH times out, the mod queries the EU clan portal. The rating reflects the time of the request and may change when the replay is played again.
- **Update 1.0.4.** During the EBR 75 replay, the client requested 1,152 HD stripe frames and 576 HD emblem frames with the `_hd.dds` suffix. The package has no separate HD copies. We checked all 1,728 standard DDS files and the references to them in seven animations. In the Garage, this effect uses different resources. We did not visually inspect every frame on the vehicle in the replay.
- **Test coverage.** We checked both 3D models and the remaining camouflages as packages and through the installer’s animations. We did not try every combination on tanks in the Garage. Audio could not be assessed at zero volume. Mirium Power (На мириумной тяге) 3.0.2 was a test version.
