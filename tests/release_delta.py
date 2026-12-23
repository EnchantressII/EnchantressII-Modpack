"""Verify incremental release plans, including upgrades that skip a release."""
import copy
import hashlib
import io
import json
import sys
import tempfile
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import release
from stage import (ARCHIVE_THRESHOLD, REPO, assign_package_tags, dump, installer_checksums, new_ids, sha,
                   stage_archives, validate_package_tags)


def mod(key, version="1.0.0", size=0):
    name = f"EnchantressII_{key}_{version}.wotmod"
    data = name.encode().ljust(size, b'\0')
    return dict(id="enchantressii." + key.lower(), key="EnchantressII_" + key, version=version,
                file=name, size=len(data), sha256=hashlib.sha256(data).hexdigest(),
                title=key, description="Fixture", group="Mods", bundled=False, camo=False)


def build(root, tag, rows, prior):
    rows = copy.deepcopy(rows)
    assign_package_tags(rows, tag, prior)
    catalog = dict(repo=REPO, tag=tag, items=rows, newIds=new_ids(tag, rows, prior))
    folder = root / "out" / tag
    folder.mkdir(parents=True, exist_ok=True)
    dump(root / "mods.json", {x["key"]: [x[k] for k in ("version", "title", "description", "group")] for x in rows})
    dump(root / "camo.json", {})
    exe = "EnchantressII_" + tag + ".exe"
    for name in (exe, "EnchantressII.exe"):
        (folder / name).write_bytes(b"fixture")
    listed = [exe, "EnchantressII.exe", "catalog.json"]
    for row in rows:
        raw = folder / row["file"]
        if not raw.exists():
            raw.write_bytes(row["file"].encode().ljust(row['size'], b'\0'))
        if row["packageTag"] == tag:
            listed.append(row["file"])
    stage_archives(folder, rows, tag, prior, hardlink=False)
    dump(folder / "catalog.json", catalog)
    listed.extend(row['archive']['file'] for row in rows if row.get('archive', {}).get('tag') == tag)
    (folder / "SHA256SUMS.txt").write_text("".join(sha(folder / p) + "  " + p + "\n" for p in listed))
    with patch.object(release, "ROOT", root), patch.object(release, "CAT", root):
        names = [p["name"] for p in release.prepare(catalog, folder)]
    assert sorted(names) == sorted(listed + ["SHA256SUMS.txt"])
    return catalog, {name for name in names if name.endswith((".wotmod", ".zip"))}


def verify_inherited(catalog, assets, missing=False):
    """Verify source tags and hashes against a simulated GitHub API, with no network access."""
    responses = []
    for tag, asset in assets.items():
        name = asset['file']
        url = f'https://github.com/{REPO}/releases/download/{tag}/{name}'
        entry = dict(name=name, state='uploaded', id=len(responses) + 1, size=asset['size'],
                     digest='sha256:' + asset['sha256'], browser_download_url=url)
        info = dict(tag_name=tag, draft=False, published_at=True,
                    assets=[] if missing and name.endswith('.zip') else [entry])
        response = io.BytesIO(json.dumps(info).encode())
        response.status = 200
        responses.append(response)
    with patch('release.http.client.HTTPSConnection') as conn:
        conn.return_value.getresponse.side_effect = responses
        try:
            found = release.published_sources(catalog, {})
        except ValueError as ex:
            if missing and 'Missing or changed package' in str(ex) and '.zip' in str(ex):
                return
            raise
        assert not missing and set(found) == {item['file'] for item in assets.values()}
        assert [c.args for c in conn.return_value.request.call_args_list] == [
            ('GET', f'/repos/{REPO}/releases/tags/{tag}') for tag in assets]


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
    folder = root / "out" / fifth["tag"]
    original = installer_checksums(folder, fifth["tag"])
    sixth, files = build(root, fifth["tag"], fifth["items"] + [mod("D")], fifth)
    assert sixth["newIds"] == [addition["id"], mod("D")["id"]] and files == {addition["file"], mod("D")["file"]}
    assert len(original) == 2 and installer_checksums(folder, sixth["tag"]) == original
    (folder / "EnchantressII.exe").write_bytes(b"changed")
    try:
        installer_checksums(folder, sixth["tag"])
    except ValueError:
        pass
    else:
        raise AssertionError("Replaced installer accepted during same-tag addition")
    print("OK  Same-tag addition keeps prior news and checksums of both installer files")
    for bad in ("v9.9.9", "v01.1.0", "v1.1.0/file", "../v1.1.0", "", None):
        third["items"][0]["packageTag"] = bad
        try:
            validate_package_tags(third)
        except ValueError:
            continue
        raise AssertionError("Invalid source accepted")
    print("OK  Skipped release: 2 updates, 44 unchanged; installer-only, rebuild and addition plans")

    heavy = mod('Large', size=ARCHIVE_THRESHOLD + 1)
    old = dict(repo=REPO, tag='v1.2.1', items=[dict(heavy, packageTag='v1.1.0')])
    zipped, files = build(root, 'v1.2.2', [heavy], old)
    archive = zipped['items'][0]['archive']
    assert files == {heavy['file'] + '.zip'} and not zipped['newIds'] and archive['tag'] == 'v1.2.2'
    assert zipped['items'][0]['packageTag'] == 'v1.1.0'
    assert build(root, 'v1.2.2', [heavy], zipped) == (zipped, files)
    reused, files = build(root, 'v1.2.3', [heavy], zipped)
    assert not files and reused == dict(zipped, tag='v1.2.3')
    for missing in (False, True):
        verify_inherited(reused, {'v1.1.0': heavy, 'v1.2.2': archive}, missing)
    updated = mod('Large', '1.0.1', ARCHIVE_THRESHOLD + 1)
    changed, files = build(root, 'v1.2.4', [updated], reused)
    assert files == {updated['file'], updated['file'] + '.zip'}
    row, = changed['items']
    assert row['packageTag'] == row['archive']['tag'] == 'v1.2.4'
    print("OK  ZIP migration, rebuild, inherited and missing ZIP sources, new version with legacy download")
