"""Verify the WPF installer and the resulting files on a disposable EU client."""
import hashlib
import json
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path

from mirror import ROOT


def inventory(folder):
    return {f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in folder.rglob("*.wotmod")}


def exercise(work):
    catalog = json.loads((ROOT / "catalog/catalog.json").read_bytes())
    items = {item["key"]: item for item in catalog["items"]}
    release = ROOT / "out" / catalog["tag"]
    home = work / "sandbox"
    client = home / "Client"
    target = client / "mods" / catalog["game"]
    target.mkdir(parents=True)
    (client / "version.xml").write_text(
        f"<version.xml><version>v.{catalog['game']} #1018</version><meta><realm>EU</realm></meta></version.xml>")
    (work / "isolated-test").touch()
    exe = work / "RemovalUI.exe"
    shutil.copyfile(ROOT / "out" / exe.name, exe)
    origin = work / catalog["tag"]
    origin.mkdir()
    shutil.copyfile(release / "catalog.json", origin / "catalog.json")
    camera = items["EnchantressII_InstantCameraSwitch"]
    shutil.copyfile(release / camera["file"], origin / camera["file"])
    removed = {}
    for key in ("Enchantress_Settings", "__EnchantressII_DOOM_Collection", "TankMan"):
        row = items[key]
        shutil.copyfile(release / row["file"], target / row["file"])
        removed[row["file"]] = row["sha256"]
    marker = items["EnchantressII_Marker"]
    prior = target / (marker["key"] + "_0.9.9.wotmod")
    with zipfile.ZipFile(prior, "x") as archive:
        archive.writestr("meta.xml", f"<root><id>{marker['id']}</id><version>0.9.9</version></root>")
    foreign = target / "foreign.wotmod"
    with zipfile.ZipFile(foreign, "x") as archive:
        archive.writestr("meta.xml", "<root><id>example.foreign</id><version>1.0</version></root>")
    expected = {k: v for k, v in inventory(target).items() if k not in removed}
    removed[camera["file"]] = camera["sha256"]
    subprocess.run([exe], cwd=work, check=True, timeout=90)
    assert inventory(target) == expected
    backups = client / "EnchantressII_Backups"
    assert inventory(backups) == removed and len(list(backups.rglob("*.wotmod"))) == len(removed)
    for name in ("remove-selection.png", "remove-confirm.png"):
        shutil.copyfile(work / name, ROOT / "out" / name)
    assert {p.name for p in (home / "cache").glob("*.pkg")} == {camera["sha256"] + ".pkg"}
    assert not list(home.rglob("*.part"))
    print("OK  All original backups, untouched older and unrelated files, one new cached package")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-removal-ui-") as directory:
        exercise(Path(directory))
