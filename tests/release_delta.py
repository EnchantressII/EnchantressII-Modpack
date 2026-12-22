"""Verify an installer-only release followed by one package update and one addition."""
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
        names = {p["name"] for p in release.prepare(catalog, folder)}
    assert names == set(listed) | {"SHA256SUMS.txt"}
    return catalog, {name for name in names if name.endswith(".wotmod")}


with tempfile.TemporaryDirectory(prefix="eii-delta-") as directory:
    root = Path(directory)
    old = dict(repo=REPO, tag="v1.1.0", items=[mod("A"), mod("B")])
    first, files = build(root, "v1.1.1", old["items"], old)
    assert not files and {row["packageTag"] for row in first["items"]} == {"v1.1.0"}
    newer = mod("A", "1.0.1")
    second, files = build(root, "v1.1.2", [newer, mod("B")], first)
    assert files == {newer["file"]} and not second["newIds"]
    assert build(root, "v1.1.2", second["items"], second) == (second, files)
    addition = mod("C")
    third, files = build(root, "v1.1.3", second["items"] + [addition], second)
    assert files == {addition["file"]} and third["newIds"] == [addition["id"]]
    assert [row["packageTag"] for row in third["items"]] == ["v1.1.2", "v1.1.0", "v1.1.3"]
    for bad in ("v9.9.9", "v01.1.0", "v1.1.0/file", "../v1.1.0", "", None):
        third["items"][0]["packageTag"] = bad
        try:
            validate_package_tags(third)
        except ValueError:
            continue
        raise AssertionError("Invalid source accepted")
    print("OK  No package, one changed package, rebuild, one new package, multiple original tags")
