"""Exercise legacy migrations and verify incremental package updates across releases."""
import argparse
import hashlib
import json
import shutil
import subprocess
import sys
import tempfile
import zipfile
from functools import lru_cache
from pathlib import Path

sys.dont_write_bytecode = True
from mirror import ROOT, check_requests, mirror

CHAT = "enchantressii.battlechatfocus"
MANEUVERS = "enchantressii.maneuvers"
PREVIEW = "enchantressii.local_camouflage"
RETIRED = {MANEUVERS, PREVIEW, CHAT}
CAMERA = "enchantressii.update.camera"
BASELINE = "v1.1.0"
LOOT_RELEASE = "v1.2.1"
# The live v1.2.1 catalog received Loot 1.3.0 after the original Git tag.
LOOT_REFRESH = "ee007ec9a9f56748661db6dea35a470ce2fb0649"
MARKS_RELEASE = "v1.2.2"
LOAD_RELEASE = "v1.2.3"
RETICLE_RELEASE = "v1.2.4"
REFRESHES = {LOOT_RELEASE: LOOT_REFRESH, RETICLE_RELEASE: "556e90143cffa418cac53d8e9930bfd670d7f068"}
PREVIOUS = "v1.2.5"
MARKS_REFRESH = "v1.2.6"
REFRESHES[MARKS_REFRESH] = "1da26327c03131a6336e797d3ad979c6c0530eaf"
TRANSFER_RELEASE = "v1.2.7"
TRAY_RELEASE = "v1.2.8"
PACKAGE_RELEASE = "v1.2.9"
GUN_RELEASE = "v1.3.2"
# The tag embeds GunHighlight 1.8.4. The published v1.3.2 catalog includes 1.8.6.
GUN_REFRESH = "8d06e376b71f9e7889f8ce74663f37527caf59fe"
POST_REFRESH_INSTALLERS = ("v1.3.4", "v1.3.5", "v1.3.6")
LAST_INSTALLER = POST_REFRESH_INSTALLERS[-1]
INSTALLER_RELEASE = "v1.3.7"
UPDATE_RELEASE = "v1.3.8"
# The live v1.3.7 catalog received Statistics and Marks after the installer shipped.
REFRESHES[INSTALLER_RELEASE] = "6cfdb7a380455a95933e09d28c47dac8f3be19e0"
PREVIOUS_INSTALLERS = ("v1.3.0", "v1.3.1", GUN_RELEASE, *POST_REFRESH_INSTALLERS)
# The 1.2.9 installer shipped with Marks 1.0.15. Its catalog later received 1.0.16.
REFRESHES[PACKAGE_RELEASE] = "8fe06fdcb2f0df8d58cba0038512261bd214919b"
WITH_TRANSFERS = (TRANSFER_RELEASE, TRAY_RELEASE, PACKAGE_RELEASE, *PREVIOUS_INSTALLERS, INSTALLER_RELEASE, UPDATE_RELEASE)
ADDED = {"enchantressii.equipment_transfer": "EnchantressII_EquipmentTransfer",
         "enchantressii.exterior_transfer": "EnchantressII_ExteriorTransfer"}
SAME_IDS = ("v1.1.1", "v1.1.3", "v1.2.0", LOOT_RELEASE, MARKS_RELEASE, LOAD_RELEASE, RETICLE_RELEASE, PREVIOUS, MARKS_REFRESH)
LOOT = "Enchantress_Loot"
MARKS = "EnchantressII_Marks"
LOAD_INFO = "EnchantressII_LoadInfo"
SETTINGS = "Enchantress_Settings"
RETICLE = "EnchantressII_Reticle"
GUN = "EnchantressII_GunHighlight"
PENETRATION = "EnchantressII_PenetrationMarker"
PRIOR_TAGS = {LOOT_REFRESH: {LOOT: LOOT_RELEASE}}
PRIOR_TAGS[MARKS_RELEASE] = {**PRIOR_TAGS[LOOT_REFRESH], MARKS: MARKS_RELEASE}
PRIOR_TAGS[LOAD_RELEASE] = {**PRIOR_TAGS[MARKS_RELEASE], LOAD_INFO: LOAD_RELEASE, SETTINGS: LOAD_RELEASE}
# The original v1.2.4 tag predates the in-place Loot 1.4.0 update.
PRIOR_TAGS[RETICLE_RELEASE] = {**PRIOR_TAGS[LOAD_RELEASE], RETICLE: RETICLE_RELEASE}
PACKAGE_TAGS = {**PRIOR_TAGS[RETICLE_RELEASE], LOOT: RETICLE_RELEASE}
PRIOR_TAGS[REFRESHES[RETICLE_RELEASE]] = PACKAGE_TAGS
PRIOR_TAGS[PREVIOUS] = PACKAGE_TAGS
PRIOR_TAGS[MARKS_REFRESH] = PACKAGE_TAGS
PACKAGE_TAGS = {**PACKAGE_TAGS, MARKS: MARKS_REFRESH}
PRIOR_TAGS[REFRESHES[MARKS_REFRESH]] = PACKAGE_TAGS
PRIOR_TAGS[TRANSFER_RELEASE] = PRIOR_TAGS[TRAY_RELEASE] = PACKAGE_TAGS
PRIOR_TAGS[PACKAGE_RELEASE] = {**PACKAGE_TAGS, MARKS: TRAY_RELEASE}
PRIOR_TAGS[REFRESHES[PACKAGE_RELEASE]] = {**PACKAGE_TAGS, MARKS: PACKAGE_RELEASE}
CAMERA_KEY = "__EnchantressII_Update_Camera"
STYLE_VERSIONS = {
    "Agate": "3.0.7", "AmberArmor": "1.0.14", "AnomalyScars": "3.0.8", "Conventional": "3.0.8",
    "Cunning": "3.0.8", "Enlightenment": "3.0.6", "FestiveGarland": "3.0.6", "GlacierPulse": "3.0.6",
    "Light": "3.0.6", "Lightning": "3.0.6", "Mirium": "3.0.6", "PartyPopper": "3.0.6",
    "Phoenix": "3.0.6", "Plamen": "1.0.13", "Predvestnik": "1.0.11", "Reaper": "3.0.8",
    "RubyArmor": "3.0.8", "Shamrock": "3.0.8", "SteelStillLife": "3.0.7", "TankMan": "3.0.13",
    "ToxicEnvironment": "3.0.8", "Update": "1.0.11", "Vozdayanie": "3.0.24",
}
MOD_VERSIONS = {
    SETTINGS: "2.0.4", GUN: "1.8.4", MARKS: "1.0.17", "EnchantressII_Statistics": "2.5.17",
    "EnchantressII_BreakageSound": "1.2.8", "EnchantressII_DistanceChecker": "1.0.7",
    "EnchantressII_EloCalc": "2.3.6", PENETRATION: "1.0.4",
    "EnchantressII_ShotSound": "1.0.5",
}
ROLLOUT = {**STYLE_VERSIONS, **MOD_VERSIONS, CAMERA_KEY: "1.0.4"}
PACKAGE_TAGS = {**PACKAGE_TAGS, **dict.fromkeys(ROLLOUT, PACKAGE_RELEASE)}
UPDATED = {LOOT: "1.4.0", LOAD_INFO: "1.0.3", RETICLE: "1.2.3", **ROLLOUT}
SAMPLE = (set(UPDATED) - set(STYLE_VERSIONS) - {CAMERA_KEY}) | {
    "TankMan", "Update", "EnchantressII_InstantCameraSwitch", "__EnchantressII_DOOM_Collection"}


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()


def inventory(folder):
    return {f.name: digest(f) for f in folder.iterdir()}


def increment(version):
    prefix, number = version.rsplit(".", 1)
    return f"{prefix}.{int(number) + 1}"


@lru_cache(maxsize=None)
def released_catalog(revision):
    return json.loads(subprocess.check_output(
        ["git", "show", revision + ":catalog/catalog.json"], cwd=ROOT))


def verify_catalog(prior, current, tag, revision, installer_only):
    """Verify historical changes through the catalog embedded in the v1.3.2 installer."""
    reviewed = {i["id"]: i for i in released_catalog(REFRESHES[PACKAGE_RELEASE])["items"]}
    check(prior["tag"] == tag and current["tag"] in (PACKAGE_RELEASE, GUN_RELEASE),
          "Unexpected release tag")
    if installer_only:
        check(tag in (PACKAGE_RELEASE, *PREVIOUS_INSTALLERS) and dict(prior, tag=GUN_RELEASE) == current,
              "Installer-only update changed packages, media, catalog order or news")
    check(prior["game"] == current["game"] and prior["repo"] == current["repo"], "Unexpected game or repository")
    old = {i["id"]: i for i in prior["items"]}
    latest = {i["id"]: i for i in current["items"]}
    legacy = tag not in (BASELINE, *SAME_IDS, *WITH_TRANSFERS)
    retired = RETIRED if legacy else set()
    added = set() if tag in WITH_TRANSFERS else set(ADDED)
    check(set(old) - set(latest) == retired and set(latest) - set(old) == added | ({CAMERA} if legacy else set()),
          "Unexpected package IDs")
    check(current["newIds"] == list(ADDED), "Only the new hangar mods belong in News")
    for uid, key in ADDED.items():
        row = latest[uid]
        check(row["key"] == key and row["version"] == "1.0.3" and row["packageTag"] == TRANSFER_RELEASE
              and row["group"] == "Ангар" and not row["camo"], "Unexpected transfer mod: " + uid)
    def display_fields(row):
        # Older tags predate the reviewed 1.2.9 descriptions and media hashes.
        target = reviewed[row["id"]]
        result = row.copy()
        if row["key"] == SETTINGS:
            check("Shift" in target["description"], "Missing drag hint")
        if row["key"] in (GUN, PENETRATION):
            text = latest[row["id"]]["description"]
            hint = "залпа" if row["key"] == GUN else "активного ствола"
            check(hint in text.casefold() and text != target["description"], "Missing hint for " + row["key"])
            result["description"] = text
        else:
            result["description"] = target["description"]
        for field in ("pngSha256", "gifSha256"):
            if field in target:
                result[field] = target[field]
        return result

    refresh_keys = set() if installer_only else set(ROLLOUT)
    if not installer_only and (revision == REFRESHES[MARKS_REFRESH] or tag in WITH_TRANSFERS):
        original = next(row for row in prior["items"] if row["key"] == GUN)
        patch = latest[original["id"]]
        check(original["version"] == "1.7.2" and original["packageTag"] == BASELINE and
              patch["file"] == GUN + "_" + ROLLOUT[GUN] + ".wotmod" and patch["description"] != original["description"]
              and "залп" in patch["description"].casefold(), "Unexpected GunHighlight version, source or hint")
        original_marks = next(row for row in prior["items"] if row["key"] == MARKS)
        marks_version = {PACKAGE_RELEASE: "1.0.15", REFRESHES[PACKAGE_RELEASE]: "1.0.16"}.get(revision, "1.0.4")
        check(original_marks["version"] == marks_version and
              original_marks["packageTag"] == PRIOR_TAGS[revision][MARKS],
              "Unexpected original Marks version or source")
        expected = []
        for row in prior["items"]:
            item = display_fields(row)
            if row["key"] in refresh_keys:
                for field in ("file", "version", "size", "sha256", "packageTag"):
                    item[field] = latest[row["id"]][field]
                item.pop("archive", None)
                if "archive" in latest[row["id"]]:
                    item["archive"] = latest[row["id"]]["archive"]
            expected.append(item)
        check(current["items"] == expected + [latest[uid] for uid in ADDED if uid in added],
              "Changed an unrelated package or reordered the catalog")
        if tag in WITH_TRANSFERS:
            check(dict(prior, tag=current["tag"], items=expected) == current,
                  "Same-release patch changed catalog metadata or news")
    check(all(item.get("packageTag") == PACKAGE_TAGS.get(item["key"], BASELINE)
              for uid, item in latest.items() if uid not in ADDED),
          "Unexpected package sources for " + current["tag"])
    prior_tags = PRIOR_TAGS.get(revision, {})
    if tag == BASELINE:
        check(prior["newIds"] == [CAMERA], "Unexpected news in the baseline release")
    if tag in SAME_IDS:
        check(prior["newIds"] == [] and all(i.get("packageTag") == prior_tags.get(i["key"], BASELINE)
                                             for i in old.values()),
              f"Unexpected news or package sources in {tag}")
    check(len(current["items"]) == len(latest) == 48 and sum(i["camo"] for i in latest.values()) == 23
          and sum(i["group"] == "3D-объекты" for i in latest.values()) == 2, "Unexpected package counts")
    check(latest[CAMERA]["group"] == "3D-объекты" and not latest[CAMERA]["camo"], "Camera must be a separate object")
    changed = {uid for uid in old.keys() & latest.keys() if latest[uid]["sha256"] != old[uid]["sha256"]}
    changed_keys = {latest[uid]["key"] for uid in changed}
    styles = {i["key"] for i in latest.values() if i["camo"]}
    check(styles == set(STYLE_VERSIONS) and len(ROLLOUT) == 33, "Expected 23 styles, 9 mods and one 3D object")
    if legacy:
        check(changed_keys == set(UPDATED) - {CAMERA_KEY}, f"Unexpected changes since {tag}: {changed_keys}")
    elif installer_only:
        check(not changed_keys, "Installer-only release changed a package")
    else:
        # Marks changes again in the same tag. Comparing source tags alone would miss this update.
        expected_changes = refresh_keys | {key for key, source in PACKAGE_TAGS.items() if prior_tags.get(key) != source}
        check(changed_keys == expected_changes, f"Unexpected updates since {revision}: {changed_keys}")
    if revision in (REFRESHES[RETICLE_RELEASE], PREVIOUS, REFRESHES[MARKS_REFRESH], *WITH_TRANSFERS,
                    REFRESHES[PACKAGE_RELEASE]):
        check(changed_keys == refresh_keys, "Unexpected packages changed during the catalog refresh")
        check(all(latest[uid] == display_fields(row) for uid, row in old.items() if row["key"] not in refresh_keys),
              "Unrelated package changed during the catalog refresh")
    if tag in (MARKS_RELEASE, LOAD_RELEASE, RETICLE_RELEASE, PREVIOUS, MARKS_REFRESH, *WITH_TRANSFERS):
        check(all(item.get("archive") == old[uid].get("archive")
                  for uid, item in latest.items() if uid in old and uid not in changed),
              "An unchanged package received a different ZIP since " + tag)
    check({i["key"]: i["version"] for i in latest.values() if i["key"] in UPDATED} == UPDATED,
          "Unexpected package versions for " + current["tag"])
    for uid, item in latest.items():
        if item["key"] in ROLLOUT:
            prefix = "__EnchantressII_Camouflage_" if item["camo"] else ""
            check(item["file"] == prefix + item["key"] + "_" + item["version"] + ".wotmod",
                  "Unexpected filename for " + uid)
            check(("archive" in item) == (item["size"] > 20_000_000), "Wrong ZIP policy for " + uid)
            if "archive" in item:
                archive = item["archive"]
                check(archive["tag"] == PACKAGE_RELEASE and archive["file"] == item["file"] + ".zip" and
                      (uid not in changed or archive["sha256"] != old[uid].get("archive", {}).get("sha256")),
                      "Wrong ZIP source, name or unchanged digest for " + uid)
        if uid in added or (legacy and uid == CAMERA):
            continue
        if uid in changed:
            check(tuple(map(int, item["version"].split("."))) > tuple(map(int, old[uid]["version"].split("."))),
                  "Version did not increase for " + uid)
        else:
            check(all(item[k] == old[uid][k] for k in ("key", "version", "size", "file")), "Package changed: " + uid)
    return changed


def verify_gun_refresh(embedded, current):
    """Only GunHighlight changed after the v1.3.2 installer was published."""
    uid = "sergey.duppel.gunhighlight"
    before, = (i for i in embedded["items"] if i["id"] == uid)
    after, = (i for i in current["items"] if i["id"] == uid)
    check(before["key"] == GUN and before["version"] == "1.8.4" and before["packageTag"] == PACKAGE_RELEASE,
          "Unexpected embedded GunHighlight")
    check(after["sha256"] != before["sha256"] and len(bytes.fromhex(after["sha256"])) == 32
          and 0 < after["size"] <= 20_000_000 and "залпа" in after["description"].casefold()
          and "Alt+K" in after["description"],
          "Invalid GunHighlight digest, size or hint")
    expected = dict(before, file=GUN + "_1.8.6.wotmod", version="1.8.6", packageTag=GUN_RELEASE,
                    size=after["size"], sha256=after["sha256"], description=after["description"])
    check(current == dict(embedded, items=[expected if i["id"] == uid else i for i in embedded["items"]]),
          "Wrong GunHighlight update or unrelated change to the v1.3.2 catalog")
    return uid


def verify_installer_refresh(embedded, current):
    """Only Statistics and Marks have changed since the v1.3.7 installer shipped."""
    statistics_id = "sergey.enchantress.statistics"
    before, = (i for i in embedded["items"] if i["id"] == statistics_id)
    check(before["version"] == "2.5.17" and before["packageTag"] == PACKAGE_RELEASE,
          "Unexpected embedded Statistics version")
    statistics = dict(before, file="EnchantressII_Statistics_2.5.25.wotmod", version="2.5.25",
                      packageTag=INSTALLER_RELEASE, size=645284,
                      sha256="0255d53828949cba8a1dc4093362fdd5931fa4ed34820e71d96793341ded4e35")
    marks_id = "sergey.enchantressii.marks"
    prior, = (i for i in embedded["items"] if i["id"] == marks_id)
    check(prior["key"] == MARKS and prior["version"] == "1.0.17" and prior["packageTag"] == PACKAGE_RELEASE,
          "Unexpected embedded Marks version")
    marks = dict(prior, file=MARKS + "_1.0.19.wotmod", version="1.0.19",
                 packageTag=INSTALLER_RELEASE, size=327575,
                 sha256="721c418cfb70320031d2ac12d245b591b2756239d78f52b65526107a1b9f39c6")
    expected = {statistics_id: statistics, marks_id: marks}
    check(current == dict(embedded, items=[expected.get(row["id"], row) for row in embedded["items"]]),
          "Wrong Statistics or Marks package or unrelated catalog changes in v1.3.7")
    return set(expected)


def verify_update_refresh(embedded, current):
    """Only Update and its ZIP changed after the v1.3.8 installer shipped."""
    uid = "enchantressii.camouflage.update"
    before, = (i for i in embedded["items"] if i["id"] == uid)
    check(before["version"] == "1.0.11" and before["packageTag"] == PACKAGE_RELEASE,
          "Unexpected embedded Update version")
    name = "__EnchantressII_Camouflage_Update_1.0.12.wotmod"
    archive = dict(file=name + ".zip", tag=UPDATE_RELEASE, size=170729363,
                   sha256="33140ec81503151c3affcc6124d8ed3d3014c9e35a53bf15c07fe5793f78c09f")
    after = dict(before, file=name, version="1.0.12", packageTag=UPDATE_RELEASE, size=284308624,
                 sha256="6125654c64128d0442481f140e4d0df0ef730208a63d7ae4074872788ccc7bb8", archive=archive)
    check(current == dict(embedded, items=[after if i["id"] == uid else i for i in embedded["items"]]),
          "Wrong Update package or unrelated catalog changes in v1.3.8")
    return uid


def exercise(work, tag, direct=False, custom=False, mods_only=False, refreshed=False,
             installer_only=False, fixtures=(), full=False):
    revision = REFRESHES[tag] if refreshed else tag
    current = json.loads((ROOT / "catalog/catalog.json").read_bytes())
    embedded = released_catalog(GUN_RELEASE)
    published = released_catalog(GUN_REFRESH)
    gun_id = verify_gun_refresh(embedded, published)
    original = released_catalog(INSTALLER_RELEASE)
    check(original == dict(published, tag=INSTALLER_RELEASE),
          "Installer-only update changed packages, media, catalog order or news since published v1.3.2")
    live = released_catalog(REFRESHES[INSTALLER_RELEASE])
    refresh_ids = verify_installer_refresh(original, live)
    shipped = released_catalog(UPDATE_RELEASE)
    check(shipped == dict(live, tag=UPDATE_RELEASE),
          "Original v1.3.8 installer must preserve the published v1.3.7 catalog")
    update_id = verify_update_refresh(shipped, current)
    prior = (json.loads((ROOT / "out" / tag / "catalog.json").read_bytes())
             if installer_only and tag in (PACKAGE_RELEASE, GUN_RELEASE) else released_catalog(revision))
    if tag == UPDATE_RELEASE:
        changed = set()
    elif tag in (*POST_REFRESH_INSTALLERS, INSTALLER_RELEASE):
        # These installers already include the published GunHighlight refresh.
        expected = live if refreshed else original
        check(prior["tag"] == tag and len(prior["items"]) == 48 and prior["newIds"] == list(ADDED)
              and expected == dict(prior, tag=INSTALLER_RELEASE),
              f"{tag} -> {INSTALLER_RELEASE} must preserve all 48 packages, their sources and news")
        changed = set()
    elif installer_only and tag == GUN_RELEASE:
        check(prior == published, "Local v1.3.2 catalog differs from the published GunHighlight refresh")
        revision = GUN_REFRESH
        changed = set()
    else:
        changed = verify_catalog(prior, embedded, tag, revision, installer_only or tag == GUN_RELEASE)
        changed.add(gun_id)
    # Clients that fetched the published v1.3.7 catalog already have both updated mods.
    if revision not in (REFRESHES[INSTALLER_RELEASE], UPDATE_RELEASE):
        changed.update(refresh_ids)
    changed.add(update_id)
    if work is None:
        print(f"OK  {revision} -> {current['tag']}, {len(changed)} package updates")
        return
    old = {i["id"]: i for i in prior["items"]}
    latest = {i["id"]: i for i in current["items"]}
    legacy = tag not in (BASELINE, *SAME_IDS, *WITH_TRANSFERS)
    retired = RETIRED if legacy else set()
    styles = set(STYLE_VERSIONS)
    # Keep older migrations compact. Exercise all 48 packages for both previous 1.2.9 catalogs.
    sample = SAMPLE - styles if mods_only else SAMPLE
    if not legacy:
        sample = sample | {latest[CAMERA]["key"]}
    if tag in WITH_TRANSFERS:
        sample = sample | set(ADDED.values())
    if full:
        sample = {i["key"] for i in prior["items"]}
    selected = [i for i in prior["items"] if i["key"] in sample or i["id"] in retired]
    check(len(selected) == len(sample) + len(retired), "Missing sample package")
    retained = [latest[i["id"]] for i in selected if i["id"] not in retired]
    changed.intersection_update(i["id"] for i in retained)
    expected = {i["file"]: i["sha256"] for i in retained}
    downloads = {latest[uid].get("archive", latest[uid])["file"] for uid in changed}
    if legacy:
        chat = old[CHAT]["file"]
        preview = old[PREVIEW]["file"]
        maneuvers = old[MANEUVERS]["file"]
    renamed = "local-style-preview.wotmod"
    release = ROOT / "out" / current["tag"]
    exe = work / "Patch.exe"
    shutil.copyfile(ROOT / "out" / exe.name, exe)
    (work / "isolated-test").touch()
    home = work / "sandbox"
    client = home / "Client"
    target = client / "mods" / prior["game"]
    target.mkdir(parents=True)
    cache = home / "cache"
    cache.mkdir()
    empty_cache = tag in (LOOT_RELEASE, MARKS_RELEASE, LOAD_RELEASE, RETICLE_RELEASE, PREVIOUS, MARKS_REFRESH,
                          *WITH_TRANSFERS) and not direct
    sources = [ROOT / "out" / version for version in
               dict.fromkeys((tag, LAST_INSTALLER, PACKAGE_RELEASE, TRAY_RELEASE, TRANSFER_RELEASE, MARKS_REFRESH, LOAD_RELEASE,
                              RETICLE_RELEASE, PREVIOUS, "v1.0.2", BASELINE, current["tag"]))]
    sources.extend(fixtures)
    for row in selected:
        # Reuse a byte-identical local release if an earlier build directory was pruned.
        source = next((p for p in (folder / row["file"] for folder in sources)
                       if p.is_file() and digest(p) == row["sha256"]), None)
        if source is None and row["id"] == MANEUVERS:
            # A fresh checkout need not contain the withdrawn Maneuvers payload.
            with zipfile.ZipFile(target / row["file"], "w") as archive:
                archive.writestr("meta.xml", f'<root><id>{row["id"]}</id><version>{row["version"]}</version></root>')
                archive.writestr("res/local.txt", "keep")
            continue
        check(source is not None, "Missing previous package fixture: " + row["file"])
        shutil.copyfile(source, target / row["file"])
        if not empty_cache:
            shutil.copyfile(target / row["file"], cache / (row["sha256"] + ".pkg"))
    if custom:
        # A renamed stock preview and a locally edited copy must both survive.
        shutil.copyfile(target / preview, target / renamed)
        for name in (chat, preview):
            with zipfile.ZipFile(target / name, "a") as archive:
                archive.writestr("res/local.txt", "keep")
    originals = inventory(target)

    def set_client(game):
        (client / "version.xml").write_text(
            f"<version.xml><version>v.{game}</version><meta><realm>EU</realm></meta></version.xml>",
            encoding="utf-8")

    def run(catalog, count, allowed=(), expect_request=True):
        def serve(handler, name, path):
            if name in allowed:
                return False
            if name != "catalog.json":
                handler.send_error(404)
                return True
            data = json.dumps(catalog).encode()
            handler.send_response(200)
            handler.send_header("Content-Length", str(len(data)))
            handler.end_headers()
            handler.wfile.write(data)
            return True

        with mirror(release, catalog, fault=serve) as (origin, hits):
            subprocess.run([str(exe), origin, str(count)], cwd=work, check=True, timeout=360 if full else 60)
        check_requests(hits, catalog, allowed, catalog_requests=int(expect_request))
        paths = sorted(p.removeprefix("/assets/") for p in hits if p.startswith("/assets/"))
        check(paths == (sorted(["catalog.json", *allowed]) if expect_request else []) and
              len(hits) == (3 + 2 * len(allowed) if expect_request else 0),
              f"Unexpected downloads or repeated requests for {tag}: {hits}")

    set_client(prior["game"])
    versions = {i["id"]: i["version"] for i in selected}
    profile = home / "auto.json"
    profile.write_text(json.dumps(dict(root=str(client), game=prior["game"], revision="1" * 32,
                                      versions=versions, hashes={i["id"]: i["sha256"] for i in selected})),
                       encoding="utf-8")
    history = home / "discovery.json"
    seen = {i["id"]: None for i in prior["items"]}
    seen[selected[0]["id"] if legacy else CAMERA] = "2026-12-21T18:00:00.0000000Z"
    # Existing users have already seen both transfer mods. Updating a
    # package must not reset their news timers.
    if tag in WITH_TRANSFERS:
        for uid in prior["newIds"]:
            seen[uid] = "2026-12-22T09:00:00.0000000Z"
    history.write_text(json.dumps(seen), encoding="utf-8")
    timestamps = {p.name: p.stat().st_mtime_ns for p in target.iterdir()}
    def check_profile(game):
        state = json.loads(profile.read_text(encoding="utf-8-sig"))
        check(state["game"] == game and state["root"] == str(client), "Wrong client in saved profile")
        check(state["versions"] == {i["id"]: i["version"] for i in retained} and
              state["hashes"] == {i["id"]: i["sha256"] for i in retained},
              "Lost a selection or retained a withdrawn package in the profile")
        observed = json.loads(history.read_bytes())
        for uid in (CAMERA, *ADDED):
            if uid not in seen:
                check(isinstance(observed.get(uid), str) and observed[uid].endswith("Z"),
                      "Missing first discovery time for " + uid)
                seen[uid] = observed[uid]
        check(observed == seen, "Discovery times changed during upgrade")

    if not direct:
        run(current, len(changed), downloads)
        check_profile(prior["game"])
        active = dict(expected)
        if legacy:
            active[maneuvers] = originals[maneuvers]
            if custom or mods_only:
                active[preview] = originals[preview]
            if custom:
                active[renamed] = originals[renamed]
                active[chat] = originals[chat]
        check(inventory(target) == active, "Unexpected files after in-place upgrade")
        for name in set(timestamps) & set(active):
            check((target / name).stat().st_mtime_ns == timestamps[name], "Reinstalled " + name)
        backups = client / "EnchantressII_Backups"
        archived = {old[uid]["file"] for uid in changed}
        if legacy and not custom:
            archived.add(chat)
            if not mods_only:
                archived.add(preview)
        saved = list(backups.rglob("*.wotmod"))
        check(sorted(f.name for f in saved) == sorted(archived) and
              all(digest(f) == originals[f.name] for f in saved), "Missing or unexpected upgrade backup")
        run(current, 0)
        check(inventory(target) == active, "Repeated check changed the upgraded client")
        if empty_cache:
            check({p.name for p in cache.iterdir()} == {latest[uid]["sha256"] + ".pkg" for uid in changed},
                  "A cold upgrade should cache only the changed packages")
            print(f"OK  {revision} -> {current['tag']}, empty cache, downloaded: {', '.join(sorted(downloads)) or 'nothing'}")
            # The separate game patch scenario below starts with a warm cache.
            for row in retained:
                cached = cache / (row["sha256"] + ".pkg")
                if not cached.exists():
                    shutil.copyfile(target / row["file"], cached)
        print(f"OK  {tag} in-place upgrade, verified backups, custom={custom}, mods_only={mods_only}")

    # Direct migration from a legacy release starts with withdrawn IDs in the profile and cache.
    before_patch = inventory(target)
    updated = dict(current, game=increment(current["game"]), tag=increment(current["tag"]))
    set_client(updated["game"])
    run(updated, len(retained), downloads if direct else ())
    new = target.parent / updated["game"]
    check(inventory(new) == expected and inventory(target) == before_patch, "Game patch changed the wrong files")
    check_profile(updated["game"])
    run(updated, 0)
    check(inventory(new) == expected, "Repeated patch check restored a retired mod")
    print(f"OK  {tag} patch migration, direct={direct}, cache reused, no withdrawn package downloaded or moved")

    # An existing folder emptied by the user is different from a missing version directory.
    for row in retained:
        (new / row["file"]).unlink()
    updated = dict(current, game=increment(updated["game"]), tag=increment(updated["tag"]))
    set_client(updated["game"])
    run(updated, 0, expect_request=False)
    check(not json.loads(profile.read_bytes())["versions"] and not (target.parent / updated["game"]).exists(),
          "Manually removed selection was restored")
    print("OK  Removing every package before a patch is respected")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fixtures", type=Path, action="append", default=[],
                        help="Additional folder with previously published packages, verified by SHA-256")
    scope = parser.add_mutually_exclusive_group()
    scope.add_argument("--current", action="store_true", help="Run the full 1.2.9 and 1.3.x migrations only")
    scope.add_argument("--latest", action="store_true", help="Upgrade from v1.3.7 and the original v1.3.8 catalog")
    parser.add_argument("--catalog-only", action="store_true", help="Verify catalog deltas without installing packages")
    args = parser.parse_args()
    previous = released_catalog(TRANSFER_RELEASE)
    embedded = released_catalog(TRAY_RELEASE)
    check(dict(previous, tag=TRAY_RELEASE) == embedded,
          "Original installer-only update must keep all previous packages and news")

    def run(source, **options):
        if args.catalog_only:
            exercise(None, source, **options)
            return
        with tempfile.TemporaryDirectory(prefix="eii-upgrade-") as directory:
            exercise(Path(directory), source, fixtures=args.fixtures, **options)

    run(UPDATE_RELEASE, full=True)
    run(INSTALLER_RELEASE, full=True)
    run(INSTALLER_RELEASE, refreshed=True, full=True)
    if args.latest:
        return
    for refreshed in (False, True):
        run(PACKAGE_RELEASE, refreshed=refreshed, full=True)
    run(GUN_RELEASE, full=True)  # Original tag, before the in-place GunHighlight refresh.
    for source in (PACKAGE_RELEASE, *PREVIOUS_INSTALLERS):
        run(source, installer_only=True, full=True)
    if args.current:
        return
    for source in REFRESHES:
        if source not in (PACKAGE_RELEASE, INSTALLER_RELEASE):
            run(source, refreshed=True)
    for source in ("v0.2.0", "v1.0.0", "v1.0.1", "v1.0.2", BASELINE, *SAME_IDS, *WITH_TRANSFERS):
        for direct in (False, True):
            if (source in (PACKAGE_RELEASE, *PREVIOUS_INSTALLERS, INSTALLER_RELEASE, UPDATE_RELEASE) and not direct) or (args.catalog_only and direct):
                continue
            run(source, direct=direct, installer_only=source in PREVIOUS_INSTALLERS and source != GUN_RELEASE)
    if args.catalog_only:
        return
    for options in ({"custom": True}, {"mods_only": True}):
        run("v1.0.2", **options)


if __name__ == "__main__":
    main()
