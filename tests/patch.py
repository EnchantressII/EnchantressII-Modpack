"""Reproduce patch migration and in-place updates without a real client or network access."""
import copy
import hashlib
import io
import json
import shutil
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

sys.dont_write_bytecode = True
from mirror import ROOT, mirror

CHAT = "EnchantressII_BattleChatFocus"
TANK = "TankMan"
DOOM = "__EnchantressII_DOOM_Collection"
MARKER = "EnchantressII_Marker"
REMOVED = "Enchantress_Loot"


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def inventory(folder):
    if not folder.exists():
        return {}
    return {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in folder.iterdir()}


def bump(version):
    prefix, _, suffix = version.rpartition(".")
    return f"{prefix}.{int(suffix) + 1}"


def new_package(row):
    """Make a tiny, non-executable update in memory. No real mod or release file is modified."""
    version = bump(row["version"])
    data = io.BytesIO()
    with zipfile.ZipFile(data, "w") as archive:
        archive.writestr("meta.xml", f'<root><id>{row["id"]}</id><version>{version}</version></root>')
        archive.writestr("res/fixture.txt", "test")
    content = data.getvalue()
    row.update(version=version, file=f'{row["key"]}_{version}.wotmod',
               size=len(content), sha256=hashlib.sha256(content).hexdigest())
    return content


def exercise(work):
    catalog = json.loads((ROOT / "catalog/catalog.json").read_text(encoding="utf-8"))
    release = ROOT / "out" / catalog["tag"]
    before = catalog["game"]
    after = bump(before)
    items = {i["key"]: i for i in catalog["items"]}
    client = work / "sandbox" / "Client"
    old = client / "mods" / before
    current = client / "mods" / after
    old.mkdir(parents=True)
    exe = work / "Patch.exe"
    shutil.copyfile(ROOT / "out" / exe.name, exe)
    (work / "isolated-test").touch()
    config = client / "mods" / "configs" / "user.json"
    config.parent.mkdir()
    config.write_bytes(b'{"keep":true}')

    def set_game(version):
        (client / "version.xml").write_text(
            f"<version.xml><version> v.{version} #1018 </version><meta><realm> EU </realm></meta></version.xml>",
            encoding="utf-8")

    def put(folder, key):
        name = items[key]["file"]
        shutil.copyfile(release / name, folder / name)

    def run(operation, remote, files=None, expect_catalog=True):
        # Refuse any unexpected package request, including requests for large non-selected assets.
        allowed = files or {}
        payload = json.dumps(remote, ensure_ascii=False).encode("utf-8")

        def serve(handler, name, path):
            if name == "catalog.json":
                body = payload
            elif name not in allowed:
                handler.send_error(404)
                return True
            elif allowed[name] is None:
                return False  # Serve the staged package in place.
            else:
                body = allowed[name]
            handler.send_response(200)
            handler.send_header("Content-Length", str(len(body)))
            handler.end_headers()
            handler.wfile.write(body)
            return True

        with mirror(release, remote, fault=serve) as (origin, hits):
            subprocess.run([str(exe), origin, str(operation)], cwd=work, check=True, timeout=30)
        downloads = sorted(h.removeprefix("/assets/") for h in hits
                           if h.startswith("/assets/") and h != "/assets/catalog.json")
        check(downloads == sorted(allowed), f"Unexpected downloads for {operation}: {hits}")
        if expect_catalog:
            check("/assets/catalog.json" in hits, f"Catalog not requested for {operation}")
        else:
            check(not hits, f"Unexpected network access during {operation}: {hits}")

    set_game(before)
    put(old, CHAT)
    put(old, TANK)
    put(old, REMOVED)
    with zipfile.ZipFile(old / "foreign.wotmod", "w") as archive:
        archive.writestr("meta.xml", "<root><id>third.party</id><version>1.0</version></root>")
    run(0, catalog, expect_catalog=False)
    run("enable", catalog, expect_catalog=False)
    (old / items[REMOVED]["file"]).unlink()
    put(old, DOOM)
    run("record", catalog, expect_catalog=False)
    put(old, MARKER)  # Known but added outside the modpack after the last recorded selection.
    originals = inventory(old)

    set_game(after)
    patch = copy.deepcopy(catalog)
    patch.update(game=after, tag=bump(catalog["tag"]))
    incomplete = copy.deepcopy(patch)
    incomplete["items"] = [i for i in incomplete["items"] if i["key"] != DOOM]
    for rejected in (catalog, incomplete):
        run("reject", rejected)
        check(not inventory(current) and inventory(old) == originals, "Partial patch applied")
    print("OK  Incompatible and incomplete releases rejected without partial installation")

    current.mkdir(exist_ok=True)
    shutil.copyfile(old / "foreign.wotmod", current / "foreign.wotmod")
    run(3, patch, {items[TANK]["file"]: None})
    expected = {"foreign.wotmod": originals["foreign.wotmod"]}
    expected.update({items[key]["file"]: items[key]["sha256"] for key in (CHAT, TANK, DOOM)})
    check(inventory(current) == expected, "Patch did not restore exactly the recorded selections")
    run(0, patch)
    check(inventory(current) == expected, "Patch replay changed installed packages")
    print(f"OK  WoT EU {before} -> {after}, mod, camouflage and 3D object restored once, removed Loot stayed absent")

    put(current, MARKER)
    expected[items[MARKER]["file"]] = items[MARKER]["sha256"]
    update = copy.deepcopy(patch)
    update["tag"] = bump(patch["tag"])
    rows = {r["key"]: r for r in update["items"]}
    chat = new_package(rows[CHAT])
    new_package(rows[MARKER])  # Installed but not opted in. It must not be downloaded.
    run(1, update, {rows[CHAT]["file"]: chat})
    prior = items[CHAT]["file"]
    backups = list((client / "EnchantressII_Backups").glob("*/" + prior))
    check(len(backups) == 1 and hashlib.sha256(backups[0].read_bytes()).hexdigest() == expected.pop(prior),
          "Same-client update did not preserve the prior package")
    expected[rows[CHAT]["file"]] = rows[CHAT]["sha256"]
    run(0, update)
    check(inventory(current) == expected, "Same-client update changed unrelated packages")
    print("OK  Same-client upgrade, byte-for-byte backup and untracked mod preserved")

    changed = copy.deepcopy(update)
    next(i for i in changed["items"] if i["key"] == CHAT)["sha256"] = "0" * 64
    run("reject", changed)
    check(inventory(current) == expected, "Same-version replacement accepted")
    # A launcher may remove the *whole* old directory before the worker gets to see a new patch.
    # First remove the object manually and let an ordinary check remember that change.
    removed = items[DOOM]["file"]
    (current / removed).unlink()
    expected.pop(removed)
    run(0, update)
    current.rename(work / "retired")
    check(inventory(work / "retired") == expected, "Old client changed")
    next_game = bump(after)
    set_game(next_game)
    current = client / "mods" / next_game
    update.update(game=next_game, tag=bump(update["tag"]))
    run(2, update)
    expected = {rows[key]["file"]: rows[key]["sha256"] for key in (CHAT, TANK)}
    check(inventory(current) == expected, "Lost stored selection when old version folder vanished")
    print("OK  Recreated missing mods folder from cache, remembered manual removal and checked saved hashes")

    run("disable", update, expect_catalog=False)
    update["tag"] = bump(update["tag"])
    new_package(rows[CHAT])
    run(0, update, expect_catalog=False)
    check(inventory(current) == expected and inventory(old) == originals, "Client files unexpectedly changed")
    check(config.read_bytes() == b'{"keep":true}', "User settings changed")
    print("OK  Disabled profile skipped network and installation, previous version and config intact")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-patch-") as directory:
        exercise(Path(directory))
