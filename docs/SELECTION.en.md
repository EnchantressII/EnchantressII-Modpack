# Mod selection for WoT EU 2.4.2.2

[Русский](SELECTION.md) · **English**

[Release v1.1.0](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.1.0) included 21 mods, two 3D attachments and 23 camouflages. Of those 46 packages, only Enchantress Settings (Настройки Enchantress) was selected by default. You can clear the checkbox. For the current catalog, see [mods and 3D attachments](MODS.en.md) and [camouflages](CAMO.en.md).

Before each release, check the features of every new version against the [WoT EU list of prohibited modifications](https://worldoftanks.eu/en/content/guide/fair-play/prohibited-mods/). The exclusions below reflect decisions made for this modpack. We have no official assessment of individual packages.

## Excluded mods

- **Maneuvers** (Манёвры) was removed from the modpack. The installer leaves existing copies untouched.
- **Style Preview** (Примерка стилей, LocalCamouflage 1.3.9) was removed. Installing any camouflage from release 1.1.0 moves the original Style Preview file in the same folder to `EnchantressII_Backups`.
- **BattleChatFocus 1.0.0** is no longer needed as a separate mod. Enchantress Settings and Player Statistics now keep the chat input from losing focus. Installing either mod backs up the original BattleChatFocus file. For both BattleChatFocus and Style Preview, the installer [checks the file name, version, ID, size and SHA-256 hash](../SECURITY.en.md#packages-and-previews). Modified or renamed copies stay in place.
- **Informer, AntiSFACDepartment and older combined alert mods** give spoken warnings about opponents. **ArtiCamera** adds an overhead view similar to the SPG view. The author chose to exclude these features.
- **EnemyTracker, SpotChanceMarker and OnslaughtAssist** add information about opponents, firing lanes or spotting. **CleanTanks** removes 3D styles from other players’ vehicles and is excluded pending a separate review.
- **Ram 1.0.0** replaces the marker panel from client 2.4.0.0 and requires a rebuild for the new version. **SoloTraining 1.0.0** remained experimental because the server rejected the request to start a solo training session.

## Optional packages

- **Designated Target** (Злопамятный, Rancorous 2.0.6) draws the perk’s 10° sector on the ground and minimap. It follows the direction of your gun alone. The sector does not confirm that the perk has activated.
- **Penetration Indicator** (Индикатор пробития, PenetrationMarker 1.0.3) estimates the chance of penetrating armor at your aiming point. In the reticle settings, select a center marker with armor penetration indication.
- **Responsive Reticle** (Отзывчивый прицел, Reticle 1.2.3) sets the client’s aim update interval to about 1.95 ms, including when preparing a salvo or using two active barrels. The actual rate depends on client performance. The server update rate stays the same.
- **Partial Clip Warning** (Неполный магазин, LoadInfo 1.0.3) displays “Insufficient ammo!” (Нехватка боеприпасов!!!) when you start reloading a partially depleted clip that still contains shells. Press Alt+K to change the message color and position.
- **Enchantress Settings 2.0.3** combines ColorEditor and PositionController in the Alt+K panel. Their older standalone packages duplicate these components. **DistanceMarker 1.0.0** was also distributed as TankDistanceMarker.
- **CommanderCamera 1.0.1** changes the zoom-out steps of the standard camera. **InstantCameraSwitch 1.0.0** speeds up the transition between barrels on your vehicle.
- **Collect Rewards** (Сбор наград, Loot 1.2.1) automatically claims available rewards and spends earned vouchers. Select it only if you agree to both actions.
- **Player Statistics 2.5.16** and **EloCalc 2.3.4** request data from Wargaming. With Enchantress Settings installed, open **Alt+K → Player Statistics** (Статистика игроков). **Prediction** (Прогноз) shows or hides the win chance in the center of the screen. **Prediction font** (Шрифт прогноза) changes only its size. Choose 75%, 100% (default) or 125%. The team lists on the sides and the damage and win figures on the loading and Tab screens stay the same.
- **All 23 camouflages** received updates and now work without Style Preview. The **Glow** (Свечение) filter includes the 2D styles and camouflages you own in the Depot or on other vehicles. Game restrictions still apply. You need the matching in-game style to see the effect. For example, Update adds blue and red lights to the stripes and UPDATE lettering.
- **Update Broadcast Camera 1.0.2** illuminates the UPDATE lettering on the lens and viewfinder. It is a separate decorative 3D attachment under the **Glow** filter. It leaves the viewing angle unchanged.
- **Guess the Location** (Угадай место, WotGuesser 1.2.1) asks you to locate a scene from a screenshot on the minimap. A data sharing notice appears before installation. The leaderboard service on Google Apps Script receives your game ID, nickname and results, including regular games completed outside tournaments. The internal module for capturing replay frames and all calls to it have been removed.
- **DOOM Collection 1.0.4** lights up the Cacodemon’s eye and mouth. Find it under **3D Attachments** (3D-объекты) in the installer and the **Glow** filter in the game.
- **BreakageSound 1.2.7** and **ShotSound 1.0.4** work independently of the alert mods. ShotSound lets you adjust allied and enemy gunfire separately from the master volume.

## Checks after a game update

Include only packages compatible with the specified patch in the [release catalog](BUILD.en.md). When processing older profiles, the automatic updater in 1.1.0 skips Maneuvers, Style Preview and BattleChatFocus. Their absence from the catalog does not prevent other packages from migrating. If any other package in the saved selection is missing from the catalog, the entire migration is postponed.

Reticle 1.2.3 passed offline tests with the EU 2.4.2.2 scripts. In battle, check aiming as you prepare a salvo, cancel it and return to single shots. For Rancorous, check that the sector follows your gun. For PenetrationMarker, check the estimate when changing reticles.

Compare the stock game files against the versions used to build the mods. Pay particular attention to the `Init.bnk` sound bank for BreakageSound, the `dualGunPanel.swf` panel for GunHighlight 1.7.2 and the `fortBattleRoomWindow.swf` window for WotGuesser. Other mods may replace the same resources. If the underlying files have changed, check compatibility before including the package in a new release.

Checking versions, archive contents and SHA-256 hashes verifies the integrity of the build. Testing mod behavior in the game requires a separate check.
