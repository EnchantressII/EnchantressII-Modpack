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
CLOCK = "EnchantressII_HangarClock"
AURORA = "Aurora"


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


def new_package(row, version=None):
    """Make a tiny, non-executable update in memory. No real mod or release file is modified."""
    version = version or bump(row["version"])
    key = row["key"]
    prefix = "__EnchantressII_Camouflage_" if row["camo"] else ""
    data = io.BytesIO()
    with zipfile.ZipFile(data, "w") as archive:
        archive.writestr("meta.xml", f'<root><id>{row["id"]}</id><version>{version}</version></root>')
        archive.writestr(f"res/{key}.txt", "test")
    content = data.getvalue()
    row.update(version=version, file=f'{prefix}{key}_{version}.wotmod',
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

    def run(operation, remote, files=None, expect_catalog=True, before_download=None):
        # Refuse any unexpected package request, including requests for large non-selected assets.
        allowed = files or {}
        payload = json.dumps(remote, ensure_ascii=False).encode("utf-8")

        def serve(handler, name, path):
            if name == "catalog.json":
                if operation == "unavailable":
                    handler.send_error(503)
                    return True
                body = payload
            elif name not in allowed:
                handler.send_error(404)
                return True
            elif allowed[name] is None:
                return False  # Serve the staged package in place.
            else:
                body = allowed[name]
                if before_download:
                    # The worker has read the profile and client, but cannot apply a file yet.
                    before_download()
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
    clock = dict(id="enchantressii.hangarclock", key=CLOCK, title="Часы в ангаре",
                 description="Показывает местное время в ангаре.", group="Ангар",
                 camo=False, preview="", bundled=False)
    aurora = dict(id="enchantressii.camouflage.aurora", key=AURORA, title="Северное сияние",
                  description="По корпусу движутся зелёные и синие волны света.", group="Камуфляжи",
                  camo=True, preview="previews/Aurora.png", bundled=False)
    clock_data = new_package(clock, "1.0.0")
    aurora_data = new_package(aurora, "1.0.0")
    patch["items"].extend([clock, aurora])

    # A running game must defer patch migration before scanning away a selection or fetching metadata.
    profile = work / "sandbox" / "auto.json"
    running = work / "sandbox" / "client-running"
    original_profile = profile.read_bytes()
    running.touch()
    run("running", patch, expect_catalog=False)
    check(not current.exists() and inventory(old) == originals and profile.read_bytes() == original_profile,
          "Running game changed migration state or created the patch folder")
    running.unlink()
    print("OK  Open game postponed patch migration without a catalog request")

    incomplete = copy.deepcopy(patch)
    incomplete["items"] = [i for i in incomplete["items"] if i["key"] != DOOM]
    for rejected in (catalog, incomplete):
        run("reject", rejected)
        check(not inventory(current) and inventory(old) == originals, "Partial patch applied")
    print("OK  Incompatible and incomplete releases rejected without partial installation")

    current.mkdir(exist_ok=True)
    shutil.copyfile(old / "foreign.wotmod", current / "foreign.wotmod")
    run(3, patch, {items[key]["file"]: None for key in (CHAT, TANK, DOOM)})
    expected = {"foreign.wotmod": originals["foreign.wotmod"]}
    expected.update({items[key]["file"]: items[key]["sha256"] for key in (CHAT, TANK, DOOM)})
    check(inventory(current) == expected, "Patch did not restore exactly the recorded selections")
    run(0, patch)
    check(inventory(current) == expected, "Patch replay changed installed packages")
    print(f"OK  WoT EU {before} -> {after}, mod, camouflage and 3D object restored once, removed Loot stayed absent")

    # Neither new item was selected by a catalog refresh. Account for an installed new mod
    # when enabling automatic updates and an installed style selected later in the UI.
    (current / clock["file"]).write_bytes(clock_data)
    run("enable-feed", patch)
    run("record-feed", patch)
    tracked = json.loads(profile.read_text(encoding="utf-8-sig"))["versions"]
    check(clock["id"] in tracked and aurora["id"] not in tracked, "Profile ignored installation state")
    (current / aurora["file"]).write_bytes(aurora_data)
    run("record-feed", patch)
    expected.update({i["file"]: i["sha256"] for i in (clock, aurora)})

    put(current, MARKER)
    expected[items[MARKER]["file"]] = items[MARKER]["sha256"]
    update = copy.deepcopy(patch)
    update["tag"] = bump(patch["tag"])
    rows = {r["key"]: r for r in update["items"]}
    chat = new_package(rows[CHAT])
    clock_update = new_package(rows[CLOCK])
    new_package(rows[MARKER])  # Installed but not opted in. It must not be downloaded.
    # An omitted ID in one release must not erase the selection or block other same-client updates.
    partial = dict(update, items=[r for r in update["items"] if r["key"] != AURORA])
    run(2, partial, {rows[CHAT]["file"]: chat, rows[CLOCK]["file"]: clock_update})
    prior = items[CHAT]["file"]
    backups = list((client / "EnchantressII_Backups").glob("*/" + prior))
    check(len(backups) == 1 and hashlib.sha256(backups[0].read_bytes()).hexdigest() == expected.pop(prior),
          "Same-client update did not preserve the prior package")
    expected[rows[CHAT]["file"]] = rows[CHAT]["sha256"]
    expected.pop(clock["file"])
    expected[rows[CLOCK]["file"]] = rows[CLOCK]["sha256"]
    check(inventory(current) == expected, "Partial catalog lost an installed item or changed an untracked mod")
    update["tag"] = bump(update["tag"])
    aurora_update = new_package(rows[AURORA])
    run(1, update, {rows[AURORA]["file"]: aurora_update})
    expected.pop(aurora["file"])
    expected[rows[AURORA]["file"]] = rows[AURORA]["sha256"]
    run(0, update)
    check(inventory(current) == expected, "Same-client update changed unrelated packages")
    print("OK  Same-client upgrade, byte-for-byte backup and untracked mod preserved")

    changed = copy.deepcopy(update)
    next(i for i in changed["items"] if i["key"] == CHAT)["sha256"] = "0" * 64
    run("reject", changed)
    check(inventory(current) == expected, "Same-version replacement accepted")
    # Reconciliation must find the new IDs in the previous directory on a patch.
    removed = items[DOOM]["file"]
    (current / removed).unlink()
    expected.pop(removed)
    previous = current
    next_game = bump(after)
    set_game(next_game)
    current = client / "mods" / next_game
    update.update(game=next_game, tag=bump(update["tag"]))
    run(4, update)
    check(inventory(previous) == expected, "Migration changed the previous client directory")
    expected = {rows[key]["file"]: rows[key]["sha256"] for key in (CHAT, TANK, CLOCK, AURORA)}
    check(inventory(current) == expected, "Patch dropped an ID that was not embedded in the installer")
    print("OK  Future mod and style tracked only after installation, updated and migrated from an older client")

    # A launcher may remove the entire previous directory after a manual removal was recorded.
    removed = rows[AURORA]["file"]
    (current / removed).unlink()
    expected.pop(removed)
    run(0, update)
    current.rename(work / "retired")
    check(inventory(work / "retired") == expected, "Old client changed")
    next_game = bump(next_game)
    set_game(next_game)
    current = client / "mods" / next_game
    update.update(game=next_game, tag=bump(update["tag"]))
    run(3, update)
    check(inventory(current) == expected, "Lost stored selection when old version folder vanished")
    print("OK  Recreated missing mods folder from cache, remembered manual removal and checked saved hashes")

    # Fail before any requests when the worker cannot recover a valid opt-in.
    saved = profile.read_bytes()
    state = json.loads(saved.decode("utf-8-sig"))
    profile.unlink()
    run(0, update, expect_catalog=False)
    check(not profile.exists(), "Missing profile was silently recreated")
    chat_id = rows[CHAT]["id"]
    versions, hashes = state["versions"], state["hashes"]
    invalid_fields = [
        {"revision": ""}, {"game": "2.4"}, {"versions": None}, {"hashes": None},
        {"versions": {**versions, chat_id: "1.invalid.0"}},
        {"versions": {**versions, "": "1.0.0"}},
        {"hashes": {**hashes, chat_id: "z" * 64}},
        {"hashes": {**hashes, "enchantressii.untracked": "1" * 64}},
    ]
    invalid_profiles = [b'{"versions":', b' ' * 65537]
    invalid_profiles.extend(json.dumps(dict(state, **change)).encode("utf-8") for change in invalid_fields)
    for bad in invalid_profiles:
        profile.write_bytes(bad)
        run("bad-profile", update, expect_catalog=False)
        check(profile.read_bytes() == bad and inventory(current) == expected,
              "Worker modified a damaged profile or installed files")
    profile.write_bytes(saved)
    run("unavailable", update)
    check(profile.read_bytes() == saved and inventory(current) == expected,
          "Unavailable catalog changed the saved selection or client")
    print("OK  Missing, truncated, oversized and invalid profiles, catalog unavailable (503)")

    # Invalidate the user selection, then the target client, during independent transfers.
    # Use distinct fixture versions so the second request cannot be satisfied by the first cache hit.
    pending = copy.deepcopy(update)
    change = next(row for row in pending["items"] if row["key"] == CHAT)
    backups = client / "EnchantressII_Backups"
    prior_backups = {p.relative_to(backups) for p in backups.rglob("*")}
    pending["tag"] = bump(pending["tag"])
    data = new_package(change)
    run(0, pending, {change["file"]: data}, before_download=profile.unlink)
    check(not profile.exists() and inventory(current) == expected, "Worker ignored opt-out during download")
    profile.write_bytes(saved)

    pending["tag"] = bump(pending["tag"])
    data = new_package(change)
    newer = bump(next_game)
    run("client-changed", pending, {change["file"]: data}, before_download=lambda: set_game(newer))
    check(profile.read_bytes() == saved and inventory(current) == expected and
          not (client / "mods" / newer).exists(), "Stale package applied after a second game patch")
    check({p.relative_to(backups) for p in backups.rglob("*")} == prior_backups and
          not list((work / "sandbox").rglob("*.part")), "Aborted check left uncommitted changes")
    set_game(next_game)
    run(1, pending)
    expected.pop(rows[CHAT]["file"])
    expected[change["file"]] = change["sha256"]
    check(inventory(current) == expected, "Retry after interrupted download failed")
    run(0, pending)
    print("OK  Profile removal and version switch during download, safe retry from verified cache")

    # Open the simulated client only after the package request reaches the mirror.
    # While it stays open, even a verified cache hit must not trigger installation.
    installed_chat = change["file"]
    prior_hash = expected[installed_chat]
    saved = profile.read_bytes()
    prior_backups = {p.relative_to(backups) for p in backups.rglob("*")}
    pending["tag"] = bump(pending["tag"])
    data = new_package(change)
    run("opened-during-download", pending, {change["file"]: data}, before_download=running.touch)
    cached = work / "sandbox" / "cache" / (change["sha256"] + ".pkg")
    check(cached.read_bytes() == data, "Completed download missing from verified cache")
    run("running", pending, expect_catalog=False)
    check(profile.read_bytes() == saved and inventory(current) == expected and inventory(old) == originals and
          config.read_bytes() == b'{"keep":true}' and
          {p.relative_to(backups) for p in backups.rglob("*")} == prior_backups and
          not list((work / "sandbox").rglob("*.part")), "Open game did not preserve files and profile")
    running.unlink()
    run(1, pending)  # Only the catalog is allowed, so a second download fails this test.
    expected.pop(installed_chat)
    expected[change["file"]] = change["sha256"]
    archived, = backups.glob("*/" + installed_chat)
    check(inventory(current) == expected and hashlib.sha256(archived.read_bytes()).hexdigest() == prior_hash and
          json.loads(profile.read_text(encoding="utf-8-sig"))["hashes"][chat_id] == change["sha256"],
          "Update after game exit did not preserve the old package or save the new one")
    run(0, pending)
    check(inventory(current) == expected, "Repeated check after game exit changed installed packages")
    print("OK  Game opened during transfer, update deferred and installed once from cache after exit")

    # Removing a package in the game folder while its replacement is in transit is an opt-out.
    installed_chat = change["file"]
    pending["tag"] = bump(pending["tag"])
    data = new_package(change)
    run(0, pending, {change["file"]: data}, before_download=(current / installed_chat).unlink)
    expected.pop(installed_chat)
    check(inventory(current) == expected, "A manually removed package was reinstalled during transfer")
    run(0, pending)
    check(inventory(current) == expected and
          chat_id not in json.loads(profile.read_text(encoding="utf-8-sig"))["versions"],
          "A manually removed package was still tracked on the next check")
    print("OK  Manual removal during a download persists after the next check")

    run("disable", pending, expect_catalog=False)
    pending["tag"] = bump(pending["tag"])
    new_package(next(row for row in pending["items"] if row["key"] == CLOCK))
    run(0, pending, expect_catalog=False)
    check(inventory(current) == expected and inventory(old) == originals, "Client files unexpectedly changed")
    check(config.read_bytes() == b'{"keep":true}', "User settings changed")
    print("OK  Disabled profile skipped network and installation, previous version and config intact")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-patch-") as directory:
        exercise(Path(directory))
