"""Check upgrades to 1.0.2 with a saved selection, history and cache. No live client."""
import hashlib
import json
import shutil
import subprocess
import tempfile
from pathlib import Path

from mirror import ROOT, mirror


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def exercise(work, tag):
    prior = json.loads(subprocess.check_output(
        ["git", "show", tag + ":catalog/catalog.json"], cwd=ROOT))
    current = json.loads((ROOT / "catalog/catalog.json").read_bytes())
    check(prior["tag"] == tag and current["tag"] == "v1.0.2", "Unexpected release tag")
    prior["items"] = [row for row in prior["items"] if row["id"] not in
                      ("enchantressii.maneuvers", "enchantressii.local_camouflage")]
    check(dict(prior, tag=current["tag"]) == current, "Unexpected change to the original packages")
    selected = [i for i in prior["items"] if i["key"] in
                ("TankMan", "EnchantressII_InstantCameraSwitch", "__EnchantressII_DOOM_Collection")]
    check(len(selected) == 3, "Missing sample package")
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
    for row in selected:
        shutil.copyfile(release / row["file"], target / row["file"])
        shutil.copyfile(target / row["file"], cache / (row["sha256"] + ".pkg"))

    def set_client(game):
        (client / "version.xml").write_text(
            f"<version.xml><version>v.{game}</version><meta><realm>EU</realm></meta></version.xml>",
            encoding="utf-8")

    def run(catalog, count, expect_request=True):
        def serve(handler, name, path):
            check(name == "catalog.json", "Tried to download an unchanged package")
            data = json.dumps(catalog).encode()
            handler.send_response(200)
            handler.send_header("Content-Length", str(len(data)))
            handler.end_headers()
            handler.wfile.write(data)
            return True

        with mirror(release, catalog, fault=serve) as (origin, hits):
            subprocess.run([str(exe), origin, str(count)], cwd=work, check=True, timeout=60)
        check(len(hits) == (3 if expect_request else 0), "Expected only the catalog and its two redirects")

    set_client(prior["game"])
    versions = {i["id"]: i["version"] for i in selected}
    profile = home / "auto.json"
    profile.write_text(json.dumps(dict(root=str(client), game=prior["game"], revision="1" * 32,
                                      versions=versions, hashes={i["id"]: i["sha256"] for i in selected})),
                       encoding="utf-8")
    saved = profile.read_bytes()
    history = home / "discovery.json"
    seen = {i["id"]: None for i in prior["items"]}
    seen[selected[0]["id"]] = "2026-12-21T18:00:00.0000000Z"
    history.write_text(json.dumps(seen), encoding="utf-8")
    timestamps = {p.name: p.stat().st_mtime_ns for p in target.iterdir()}
    run(current, 0)
    check(profile.read_bytes() == saved and json.loads(history.read_bytes()) == seen, "Lost user state")
    check({p.name: p.stat().st_mtime_ns for p in target.iterdir()} == timestamps, "Unnecessary reinstall")
    print(f"OK  {tag} profile, discovery times and installed packages retained without re-download")

    updated = dict(current, game="2.4.2.3", tag="v1.0.3")
    set_client(updated["game"])
    run(updated, 3)
    new = target.parent / updated["game"]
    check({f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in new.iterdir()}
          == {i["file"]: i["sha256"] for i in selected}, "Cache migration failed")
    check(json.loads(profile.read_bytes())["versions"] == versions, "Selection changed after migration")
    print(f"OK  Verified {tag} cache reused for a simulated game patch")

    # An existing folder emptied by the user is different from a missing version directory.
    for row in selected:
        (new / row["file"]).unlink()
    updated = dict(current, game="2.4.2.4", tag="v1.0.4")
    set_client(updated["game"])
    run(updated, 0, expect_request=False)
    check(not json.loads(profile.read_bytes())["versions"] and not (target.parent / updated["game"]).exists(),
          "Manually removed selection was restored")
    print("OK  Removing every package before a patch is respected")


if __name__ == "__main__":
    for source in ("v0.2.0", "v1.0.0", "v1.0.1"):
        with tempfile.TemporaryDirectory(prefix="eii-upgrade-") as directory:
            exercise(Path(directory), source)
