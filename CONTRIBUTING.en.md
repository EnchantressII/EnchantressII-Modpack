# Contributing to EnchantressII

[Русский](CONTRIBUTING.md) · **English**

When reporting a bug, include the installer version, game region, client version, component name, expected result and steps to reproduce the problem. Remove player names, tokens, IDs and personal file paths from screenshots and logs.

To change the catalog, add the package name and a short description to `catalog/camo.json` or `catalog/mods.json`. Add the English name and description under the same key in `docs/packages.en.json`. Check the package’s origin, distribution rights, [selection criteria](docs/SELECTION.en.md), dependencies and conflicts. Keep game profiles, backups and release files out of Git.

Increase the version of each camouflage you change. Make sure the version matches in the file name, `meta.xml` and the manifest. Update the [changelog](CHANGELOG.en.md) and run the [checks](docs/BUILD.en.md) on a temporary game installation. Automated tests must never start the game or play replays.
