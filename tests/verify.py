"""Use the compiled Smoke.exe against a disposable client and HTTP mirror on 127.0.0.1."""
import argparse
import hashlib
import json
import shutil
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

sys.dont_write_bytecode = True
from discovery import package
from mirror import ROOT, check_requests, mirror


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def check_ui_update(catalog, release, delete_old=False):
    item = next(i for i in catalog["items"] if i["key"] == "TankMan")
    with tempfile.TemporaryDirectory(prefix="eii-ui-") as directory:
        work = Path(directory)
        (work / "isolated-test").touch()
        exe = work / "Snapshot.exe"
        shutil.copyfile(ROOT / "out" / exe.name, exe)
        # Demo mode always reads the complete staging directory for the catalog.
        assets = work / catalog["tag"]
        assets.mkdir()
        requested = {"EnchantressII_" + name for name in ("Rancorous", "PenetrationMarker", "Reticle")}
        added = [row for row in catalog["items"] if row["key"] in requested]
        for name in (item["file"], "catalog.json", *(row["file"] for row in added)):
            shutil.copyfile(release / name, assets / name)
        # A same-release public addition appears while the original update is waiting.
        # Supply the real archive so unintended downloads are caught by the cache checks.
        extra = package(assets, "EnchantressII_TestAddon", "enchantressii.testaddon", "1.0.0",
                        "Компас", "Показывает направление движения.", "Интерфейс")
        extra.update(bundled=False, packageTag=catalog["tag"])
        refreshed = dict(catalog, items=[*catalog["items"], extra], newIds=[*catalog.get("newIds", []), extra["id"]])
        (work / "with-news.json").write_text(json.dumps(refreshed, ensure_ascii=False), encoding="utf-8")
        # A second version of the already confirmed update becomes available before exit.
        prefix, patch = item["version"].rsplit(".", 1)
        newer = package(assets, item["key"], item["id"], f"{prefix}.{int(patch) + 1}",
                        item["title"], item["description"], item["group"])
        newer.update(packageTag=catalog["tag"])
        upgraded = dict(catalog, items=[newer if row["id"] == item["id"] else row for row in catalog["items"]])
        (work / "newer-update.json").write_text(json.dumps(upgraded, ensure_ascii=False), encoding="utf-8")
        withdrawn = dict(catalog, items=[row for row in catalog["items"] if row["id"] != item["id"]])
        (work / "withdrawn.json").write_text(json.dumps(withdrawn, ensure_ascii=False), encoding="utf-8")
        # A poster is available, but its GIF is intentionally missing in this fixture.
        posters = work / "previews" / "mods"
        posters.mkdir(parents=True)
        poster = "EnchantressII_Rancorous.png"
        shutil.copyfile(ROOT / "previews" / "mods" / poster, posters / poster)
        client = work / "sandbox" / "Client"
        target = client / "mods" / catalog["game"]
        target.mkdir(parents=True)
        original = ROOT / "out" / "sandbox" / "Client"
        version_xml = (original / "version.xml").read_bytes()
        (client / "version.xml").write_bytes(version_xml)
        prior = "__EnchantressII_Camouflage_TankMan_3.0.7.wotmod"
        old = original / "mods" / catalog["game"] / prior
        if old.is_file():
            shutil.copyfile(old, target / prior)
        else:
            with zipfile.ZipFile(target / prior, "w") as fixture:
                fixture.writestr("meta.xml", f'<root><id>{item["id"]}</id><version>3.0.7</version></root>')
        old_hash = hashlib.sha256((target / prior).read_bytes()).hexdigest()
        flags = ["--delete-old"] if delete_old else []
        subprocess.run([str(exe), "--update-test", *flags], cwd=work, timeout=60, check=True)
        check((client / "version.xml").read_bytes() == version_xml and set(target.parent.iterdir()) == {target},
              "Unexpected client state after the version changed during tray wait")
        backups = list((client / "EnchantressII_Backups").rglob("*.wotmod"))
        check(not (target / prior).exists(), "Old version still active")
        if delete_old:
            check(not backups, "Tray ignored delete option")
        else:
            backup, = backups
            check(backup.name == prior and hashlib.sha256(backup.read_bytes()).hexdigest() == old_hash,
                  "Incorrect UI update backup")
        check(hashlib.sha256((target / item["file"]).read_bytes()).hexdigest() == item["sha256"],
              "Incorrect UI update package")
        check(len(added) == 3 and {p.name for p in target.iterdir()} == {item["file"], *(r["file"] for r in added)},
              "Unexpected files after selecting three mods")
        check({p.name for p in (work / "sandbox" / "cache").glob("*.pkg")}
              == {r["sha256"] + ".pkg" for r in [item, *added]}, "Unexpected downloads in UI cache")
        for row in added:
            check(hashlib.sha256((target / row["file"]).read_bytes()).hexdigest() == row["sha256"],
                  "Downloaded mod failed verification " + row["file"])
        print("OK  Selected packages installed from local mirror with matching hashes, no extra packages")
        print("OK  Timed tray update verified, delete old versions =", delete_old)


def check_native_tray(catalog, release):
    with tempfile.TemporaryDirectory(prefix="eii-tray-") as directory:
        work = Path(directory)
        (work / "isolated-test").touch()
        exe = work / "TraySmoke.exe"
        shutil.copyfile(ROOT / "out" / exe.name, exe)
        asset = next(i for i in catalog["items"] if i["key"] == "EnchantressII_Rancorous")
        assets = work / catalog["tag"]
        assets.mkdir()
        for name in (asset["file"], "catalog.json"):
            shutil.copyfile(release / name, assets / name)
        client = work / "sandbox" / "Client"
        target = client / "mods" / catalog["game"]
        target.mkdir(parents=True)
        shutil.copyfile(ROOT / "out/sandbox/Client/version.xml", client / "version.xml")
        subprocess.run([str(exe)], cwd=work, timeout=30, check=True)
        check({p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in target.iterdir()}
              == {asset["file"]: asset["sha256"]}, "Native tray process exited without installation")
        check({p.name for p in (work / "sandbox" / "cache").glob("*.pkg")}
              == {asset["sha256"] + ".pkg"}, "Native tray downloaded more than its selection")
        print("OK  Tray process terminated, single mod SHA-256 verified")


def verify(full):
    subprocess.run([str(ROOT / "out" / "OldVersions.exe")], check=True, timeout=30)
    catalog = json.loads((ROOT / "catalog/catalog.json").read_text(encoding="utf-8"))
    release = ROOT / "out" / catalog["tag"]
    check(json.loads((release / "catalog.json").read_text(encoding="utf-8")) == catalog,
          "Release catalog differs from catalog/catalog.json")
    check_ui_update(catalog, release)
    check_ui_update(catalog, release, delete_old=True)
    check_native_tray(catalog, release)
    items = catalog["items"]
    check(all(i["bundled"] is False for i in items), "Expected a download-only catalog")
    samples = sorted((i for i in items if not i["camo"]), key=lambda item: item["size"])[:2]
    update = samples[0]
    selected = [i for i in items if full or i in samples or i["key"] == "TankMan" or i["group"] == "3D-объекты"]
    damaged = False

    def corrupt_once(handler, name, path):
        nonlocal damaged
        if damaged or name != update["file"]:
            return False
        damaged = True
        data = bytearray(path.read_bytes())
        data[-1] ^= 1
        handler.send_response(200)
        handler.send_header("Content-Length", str(len(data)))
        handler.end_headers()
        handler.wfile.write(data)
        return True

    with tempfile.TemporaryDirectory(prefix="eii-test-") as directory:
        with mirror(release, catalog, fault=corrupt_once) as (origin, hits):
            cmd = [str(ROOT / "out/Smoke.exe"), origin, directory]
            if full:
                cmd.append("--full")
            subprocess.run(cmd, check=True, cwd=directory)

        check(damaged, "No corruption injected")
        # The sample is also fetched for corruption, retry and local cache repair.
        downloads = [item.get("archive", item)["file"] for item in selected] + [update["file"]] * 3
        check_requests(hits, catalog, downloads, catalog_requests=2)
        check(not any(p.suffix in (".zip", ".part") for p in (Path(directory) / "cache").rglob("*")),
              "An archive or partial download was left in the cache")

        target = Path(directory) / "client" / "mods" / catalog["game"]
        names = {i["file"] for i in selected} | {"foreign.wotmod"}
        check({p.name for p in target.iterdir()} == names, "Unexpected installed files")
        for item in selected:
            digest = hashlib.sha256()
            with (target / item["file"]).open("rb") as stream:
                for block in iter(lambda: stream.read(1024 * 1024), b""):
                    digest.update(block)
            check(digest.hexdigest() == item["sha256"], f"Wrong installed SHA-256 for {item['file']}")
        print(f"OK  {len(selected)} packages verified, {len(hits)} loopback requests including redirects")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--full", action="store_true", help="Download and install every package in the catalog")
    verify(parser.parse_args().full)
