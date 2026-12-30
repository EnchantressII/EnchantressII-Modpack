# Security

[Русский](SECURITY.md) · **English**

Report possible vulnerabilities to the project owner through a private channel. Never post tokens, account information or unredacted logs.

## Installer

Download files from the [project’s releases page](https://github.com/EnchantressII/EnchantressII-Modpack/releases). Installation requires no game password, GitHub sign-in or access token. Installer 1.1.0 does not carry a digital publisher signature.

Use the file name and checksum from the same release. For version 1.3.9, use [SHA256SUMS.txt from release 1.3.9](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.3.9/SHA256SUMS.txt) and substitute the file name `EnchantressII_v1.3.9.exe`. The example below is for 1.1.0. Open PowerShell in your download folder and check the file.

```powershell
Get-FileHash -LiteralPath .\EnchantressII_v1.1.0.exe -Algorithm SHA256
```

Compare `Hash` with the entry for that file in [SHA256SUMS.txt](https://github.com/EnchantressII/EnchantressII-Modpack/releases/download/v1.1.0/SHA256SUMS.txt). The copy named `EnchantressII.exe` for compatibility with 1.0.2 should have the same SHA-256 hash. Checksums help detect file corruption. Both files and checksums are hosted in the same repository, so their integrity depends on the security of the author’s account.

To download a new installer, click **Update installer** (Обновить установщик) and confirm. Before launching the new copy, the program checks its SHA-256 hash and version against the release. The previous EXE stays in place. The background task updates packages only.

## Packages and previews

The EXE contains no `.wotmod` files or GIFs. When you select a standard mod, the installer may request a static PNG from GitHub. **Preview** (Предпросмотр) downloads a GIF from the `main` branch. The installer builds the path from a validated package key. For both GIFs and PNGs, it checks the SHA-256 hash against the catalog, limits the file size and verifies the format. Images are cached in `cache/previews`. The mod may look different in the current game client.

During manual installation, package downloads start after you confirm. If you choose **After the game closes** (После закрытия игры), the installer waits in the system tray until you exit the game. If you choose **Install now** (Установить сейчас), restart the game to apply the changes. If files are locked, wait until the game closes.

Before installation, the program checks the file size and SHA-256 hash against the catalog, along with the ID and version in `meta.xml`. It saves previous files in `EnchantressII_Backups` in the game’s root folder.

When updating the folder for the current client version, installer 1.1.0 also backs up two older packages under specific conditions.

- Installing any updated camouflage moves the original Style Preview (Примерка стилей) 1.3.9 file, `__EnchantressII_LocalCamouflage_1.3.9.wotmod`, to the backup if it is directly in `mods/<game version>`.
- Installing Enchantress Settings (Настройки Enchantress) 2.0.2 or Player Statistics (Статистика игроков) 2.5.16 moves the original BattleChatFocus 1.0.0 to the backup.

In both cases, the file name, version, ID, size and SHA-256 hash must all match. Modified or renamed copies stay in place. Existing installations of Maneuvers (Манёвры) remain untouched. The installer skips all three discontinued packages when migrating mods to a new game patch.

If a version, file name or checksum differs, stop the installation and check the release. See [Recovery](README.en.md#recovery) to restore your previous selection. The [selection criteria](docs/SELECTION.en.md) describe which mods contact external services.

## Local data

The installer stores its cache and the new package history file `discovery.json` in `%LOCALAPPDATA%\EnchantressII\Modpack`. Enabling automatic updates creates a scheduled task for the current user without elevated privileges. Its copy of the program is in `worker/<tag>`. The `auto.json` profile stores the game path, game version, package list and known checksums. The profile stays on your computer.

Background updates wait until the game closes. If the profile is damaged or the package selection changes during a download, the program stops that installation attempt. Clearing the automatic updates checkbox removes the task and profile.
