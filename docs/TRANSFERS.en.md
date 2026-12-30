# Returning items to the Depot

[Русский](TRANSFERS.md) · **English**

In [installer 1.2.7](https://github.com/EnchantressII/EnchantressII-Modpack/releases/tag/v1.2.7), open [New arrivals](news.png) (Новинки) or **Mods** (Моды). Select the packages you want and click **Install** (Установить). The two mods work independently on the standard item selection screens in the Garage.

Left-click the item card. If there are no spare copies and you can remove the item for free, a small menu opens. **The purple Remove from all (Снять со всех) button returns every available copy of the selected item to the Depot.** For equipment, the button shows how many vehicles are available. For exterior items, it shows how many copies are available.

| Command | What goes back to the Depot |
|---|---|
| Remove from all (3) | Equipment from three available vehicles. Vehicles in battle are excluded from the count. |
| Remove from all (4) | Four copies of an exterior item, even if several identical 3D attachments are mounted on one vehicle. |
| Remove from all (2 of 3) | Two available copies of an exterior item. The third stays on its vehicle, for example if that vehicle is in battle. |
| Remove from T-44 | One copy from the T-44. |
| Remove from IS-3 (1 of 2) | One of the two copies on the IS-3. The other stays on the vehicle. |

Vehicles appear in the same order as in the carousel. Scroll through a long list with the mouse wheel or the scroll bar on the right. **Remove from all** stays at the top. Vehicles in battle are unavailable. Choosing a command closes the menu and leaves the selection screen open. Wait for the Depot count to update, then equip the item as usual.

When a transfer is available, right-clicking the card won’t open the installation menu. The card returns to normal as soon as a copy becomes available in the Depot.

## [Return Equipment to the Depot](../previews/EnchantressII_EquipmentTransfer.gif)

Only equipment eligible for free demounting through WoT Plus is available. The mod checks both loadouts on each vehicle. If both use the same copy, the vehicle counts once. When removing equipment from multiple vehicles, the mod waits for the game to respond and pauses before sending the next request. If the equipment is already in the Depot or in the selected vehicle’s second loadout, the card works as usual.

If the equipment is available only in another vehicle’s alternate loadout, the mod temporarily activates that loadout, removes the equipment and restores the previous loadout. Wait for the operation to finish before exiting the game. If you lose your connection, check that vehicle’s active loadout and the Depot.

## [Return Camouflages and 3D Attachments to the Depot](../previews/EnchantressII_ExteriorTransfer.gif)

When you open **Exterior** (Внешний вид), the mod enables the **On other vehicles** (На другой технике) filter. Select a camouflage, style or 3D attachment. If a vehicle has several identical 3D attachments, each click on **Remove from…** (Снять с …) removes one copy in mounting slot order. You can still preview items and equip them from the Depot as usual.
