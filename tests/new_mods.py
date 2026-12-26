"""Exercise the two new hangar mods in the production catalog on an isolated client."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
from stage import dump, inspect, read, sha, validate_package_tags
from mirror import check_requests, mirror

PREVIOUS, CURRENT = "1.0.2", "1.0.3"


def empty_client(test, game):
    client = test / "sandbox/Client"
    (client / "mods" / game).mkdir(parents=True)
    shutil.copyfile(ROOT / "out/sandbox/Client/version.xml", client / "version.xml")
    return client


def verify_upgrade(work, source, release, catalog, rows):
    """Run the actual updater against the two previous packages on loopback."""
    with tempfile.TemporaryDirectory(dir=work / "out", prefix="upgrade-") as directory:
        test = Path(directory)
        (test / "isolated-test").touch()
        for name in ("Snapshot.exe", "Patch.exe"):
            shutil.copyfile(work / "out" / name, test / name)
        client = empty_client(test, catalog["game"])
        target = client / "mods" / catalog["game"]
        (test / catalog["tag"]).mkdir()
        shutil.copyfile(release / "catalog.json", test / catalog["tag"] / "catalog.json")
        previous = {}
        for row in rows:
            stem = f"{row['key']}_{PREVIOUS}"
            package = source / stem / (stem + ".wotmod")
            old = inspect(package, row["key"], row["title"], row["description"], row["group"], {})
            if old["id"] != row["id"] or old["version"] != PREVIOUS or row["version"] != CURRENT:
                raise ValueError(f"Unexpected upgrade path for {row['key']}")
            previous[old["file"]] = old["sha256"]
            shutil.copyfile(package, target / old["file"])

        def run(*cmd):
            subprocess.run(cmd, check=True, cwd=test, timeout=60)

        run(test / "Snapshot.exe", "--inventory", client)
        snapshot = read(test / "sandbox" / f"installed-{catalog['game']}.json")
        if snapshot != {r["id"]: PREVIOUS for r in rows}:
            raise ValueError("Installer did not recognize both previous packages")
        shutil.copyfile(test / "screens/updates-installed.png", work / "out/screens/updates-current.png")
        with mirror(release, catalog) as (origin, hits):
            run(test / "Patch.exe", origin, "enable-feed")
            run(test / "Patch.exe", origin, str(len(rows)))
            run(test / "Patch.exe", origin, "0")
        current = {r["file"]: r["sha256"] for r in rows}
        check_requests(hits, catalog, list(current), catalog_requests=3)
        saved = list((client / "EnchantressII_Backups").rglob("*.wotmod"))
        if (len(saved) != len(previous) or {p.name: sha(p) for p in saved} != previous
                or {p.name: sha(p) for p in target.iterdir()} != current):
            raise ValueError("Installed or backed-up package differs from the original")
        print(f"OK  Both actual {PREVIOUS} packages upgraded to {CURRENT}, backups intact, no repeat downloads")


def exercise(release, source):
    catalog = read(release / "catalog.json")
    validate_package_tags(catalog)
    tag = catalog["tag"]
    rows = [r for r in catalog["items"] if r["id"] in catalog["newIds"]]
    if (catalog != read(ROOT / "catalog/catalog.json") or len(rows) != 2 or
            {r["key"] for r in rows} != {"EnchantressII_EquipmentTransfer", "EnchantressII_ExteriorTransfer"}):
        raise ValueError("Expected both transfer mods in the current News tab")
    work = ROOT
    screens = ROOT / "out/screens"
    screens.mkdir(exist_ok=True)
    # Discovery.exe uses an isolated WPF window and the local package feed.
    previews = (release if (release / "previews").is_dir() else work) / "previews"
    for exe, screen in (("Discovery.exe", "news-current.png"), ("DiscoveryBaseline.exe", "news-remote.png")):
        with tempfile.TemporaryDirectory(dir=work / "out", prefix="news-") as directory:
            test = Path(directory)
            (test / "isolated-test").touch()
            shutil.copyfile(work / "out" / exe, test / "Discovery.exe")
            empty_client(test, catalog["game"])
            (test / tag / "previews/mods").mkdir(parents=True)
            shutil.copyfile(release / "catalog.json", test / tag / "catalog.json")
            for row in rows:
                shutil.copyfile(release / row["file"], test / tag / row["file"])
                for name in (row["key"] + ".gif", "mods/" + row["key"] + ".png"):
                    shutil.copyfile(previews / name, test / tag / "previews" / name)
            # The temporary feed checks version detection only. Never fetch these test rows.
            simulated = []
            for row in rows:
                prefix, patch = row["version"].rsplit(".", 1)
                version = f"{prefix}.{int(patch) + 1}"
                simulated.append(dict(row, version=version, file=f"{row['key']}_{version}.wotmod"))
            dump(test / "next.json", dict(catalog, items=[r for r in catalog["items"] if r not in rows] + simulated))
            subprocess.run([test / "Discovery.exe", "--current-news"], cwd=test, check=True, timeout=60)
            target = test / "sandbox/Client/mods" / catalog["game"]
            installed = {f.name: sha(f) for f in target.iterdir()}
            if installed != {r["file"]: r["sha256"] for r in rows}:
                raise ValueError("Unexpected test installation")
            shutil.copyfile(test / screen, screens / screen)
    if source:
        verify_upgrade(work, source, release, catalog, rows)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--release", type=Path, default=ROOT / "out" / read(ROOT / "catalog/catalog.json")["tag"])
    cli.add_argument("--source", type=Path, help="Also test upgrade from both local 1.0.2 projects")
    args = cli.parse_args()
    exercise(args.release.resolve(), args.source.resolve() if args.source else None)
