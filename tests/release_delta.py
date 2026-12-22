"""Verify incremental release plans, including upgrades that skip a release."""
import copy
import hashlib
import sys
import tempfile
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import release
from stage import REPO, assign_package_tags, dump, new_ids, sha, validate_package_tags


def mod(key, version="1.0.0"):
    name = f"EnchantressII_{key}_{version}.wotmod"
    return dict(id="enchantressii." + key.lower(), key="EnchantressII_" + key, version=version,
                file=name, size=len(name), sha256=hashlib.sha256(name.encode()).hexdigest(),
                title=key, description="Fixture", group="Mods", bundled=False, camo=False)


def build(root, tag, rows, prior):
    rows = copy.deepcopy(rows)
    assign_package_tags(rows, tag, prior)
    catalog = dict(repo=REPO, tag=tag, items=rows, newIds=new_ids(tag, rows, prior))
    folder = root / "out" / tag
    folder.mkdir(parents=True, exist_ok=True)
    dump(folder / "catalog.json", catalog)
    dump(root / "mods.json", {x["key"]: [x[k] for k in ("version", "title", "description", "group")] for x in rows})
    dump(root / "camo.json", {})
    exe = "EnchantressII_" + tag + ".exe"
    for name in (exe, "EnchantressII.exe"):
        (folder / name).write_bytes(b"fixture")
    listed = [exe, "EnchantressII.exe", "catalog.json"]
    for row in rows:
        (folder / row["file"]).write_bytes(row["file"].encode())
        if row["packageTag"] == tag:
            listed.append(row["file"])
    (folder / "SHA256SUMS.txt").write_text("".join(sha(folder / p) + "  " + p + "\n" for p in listed))
    with patch.object(release, "ROOT", root), patch.object(release, "CAT", root):
        names = [p["name"] for p in release.prepare(catalog, folder)]
    assert sorted(names) == sorted(listed + ["SHA256SUMS.txt"])
    return catalog, {name for name in names if name.endswith(".wotmod")}


with tempfile.TemporaryDirectory(prefix="eii-delta-") as directory:
    root = Path(directory)
    unchanged = [mod(f"Stable{i}") for i in range(44)]
    old = dict(repo=REPO, tag="v1.1.0", items=[mod("A"), mod("B"), *unchanged])
    first, files = build(root, "v1.1.1", old["items"], old)
    assert not files and {row["packageTag"] for row in first["items"]} == {"v1.1.0"}
    direct, files = build(root / "direct", "v1.1.3", first["items"], first)
    assert not files and direct == dict(first, tag="v1.1.3")

    newer = mod("A", "1.0.1")
    second, files = build(root, "v1.1.2", [newer, mod("B"), *unchanged], first)
    assert files == {newer["file"]} and not second["newIds"]
    assert build(root, "v1.1.2", second["items"], second) == (second, files)
    other = mod("B", "1.0.1")
    third, files = build(root, "v1.1.3", [other, newer, *unchanged], second)
    assert files == {other["file"]} and not third["newIds"]
    fourth, files = build(root, "v1.1.4", third["items"], third)
    assert not files and not fourth["newIds"]

    # A client still on 1.1.1 knows only its installed versions and the latest catalog.
    installed = {row["id"]: row["version"] for row in first["items"]}
    sources = {row["file"]: "v1.1.0" for row in unchanged}
    sources.update({newer["file"]: "v1.1.2", other["file"]: "v1.1.3"})
    for latest in (third, fourth):
        assert {row["file"]: row["packageTag"] for row in latest["items"]} == sources
        updates = [(row["packageTag"], row["file"]) for row in latest["items"]
                   if installed[row["id"]] != row["version"]]
        assert sorted(updates) == [("v1.1.2", newer["file"]), ("v1.1.3", other["file"])]

    addition = mod("C")
    fifth, files = build(root, "v1.1.5", fourth["items"] + [addition], fourth)
    assert files == {addition["file"]} and fifth["newIds"] == [addition["id"]]
    assert {row["file"]: row["packageTag"] for row in fifth["items"]} == {**sources, addition["file"]: "v1.1.5"}
    for bad in ("v9.9.9", "v01.1.0", "v1.1.0/file", "../v1.1.0", "", None):
        third["items"][0]["packageTag"] = bad
        try:
            validate_package_tags(third)
        except ValueError:
            continue
        raise AssertionError("Invalid source accepted")
    print("OK  Skipped release: 2 updates, 44 unchanged; installer-only, rebuild and addition plans")
