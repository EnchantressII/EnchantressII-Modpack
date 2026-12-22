"""Exercise discovery and the 24-hour news list across two isolated WPF sessions."""
import hashlib
import json
import re
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]


def next_tag(tag):
    major, minor, patch = re.fullmatch(r"v(\d+)\.(\d+)\.(\d+)", tag).groups()
    return f"v{major}.{minor}.{int(patch) + 1}"


def package(folder, key, uid, version, title, description, group):
    camo = group == "Камуфляжи"
    prefix = "__EnchantressII_Camouflage_" if camo else ""
    name = f"{prefix}{key}_{version}.wotmod"
    path = folder / name
    with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_STORED) as archive:
        # Fixed ZIP timestamps keep the unchanged IDs byte-for-byte identical.
        archive.writestr(zipfile.ZipInfo("meta.xml"), f"<root><id>{uid}</id><version>{version}</version></root>")
        archive.writestr(zipfile.ZipInfo(f"res/discovery/{key}.txt"), version)
    content = path.read_bytes()
    # Even a legacy catalog claiming embedded resources must use the download path.
    return dict(id=uid, key=key, title=title, description=description, group=group, camo=camo,
                file=name, version=version, size=len(content), sha256=hashlib.sha256(content).hexdigest(),
                preview=f"previews/{key}.png" if camo else "", bundled=not camo)


def release(work, original, tag, camo_version):
    folder = work / tag
    folder.mkdir()
    added = [
        package(folder, "EnchantressII_TestAddon", "enchantressii.testaddon", "1.0.0",
                "Компас", "Показывает, куда движется танк.", "Интерфейс"),
        package(folder, "TestCamo", "enchantressii.camouflage.testcamo", camo_version,
                "Снежные вершины", "На броне мерцают заснеженные горы.", "Камуфляжи"),
        package(folder, "EnchantressII_TestObject", "enchantressii.testobject", "1.0.0",
                "Сигнальный фонарь", "На башне загорается фонарь.", "3D-объекты"),
    ]
    catalog = dict(original, tag=tag, items=original["items"] + added)
    (folder / "catalog.json").write_text(json.dumps(catalog, ensure_ascii=False), encoding="utf-8")
    return folder, added


def exercise(work):
    original = json.loads((ROOT / "catalog/catalog.json").read_text(encoding="utf-8"))
    game = original["game"]
    if not re.fullmatch(r"\d+(?:\.\d+){3}", game):
        raise ValueError("Invalid fixture client version")
    exe = work / "Discovery.exe"
    shutil.copyfile(ROOT / "out" / exe.name, exe)
    (work / "isolated-test").touch()
    installed = subprocess.check_output([str(exe), "--installer-tag"], cwd=work, text=True, timeout=10).strip()
    tag = next_tag(installed)
    client = work / "sandbox" / "Client"
    target = client / "mods" / game
    target.mkdir(parents=True)
    (client / "version.xml").write_text(
        f"<version.xml><version>v.{game} #1018</version><meta><realm>EU</realm></meta></version.xml>",
        encoding="utf-8")
    first, previous = release(work, original, tag, "1.0.0")
    # First discover without artwork, then supply the preview before any installation.
    illustrated, _ = release(work, original, next_tag(tag), "1.0.0")
    updated, current = release(work, original, next_tag(illustrated.name), "1.0.1")
    for folder in (illustrated, updated):
        (folder / "previews").mkdir()
        shutil.copyfile(ROOT / "previews/GlacierPulse.png", folder / "previews/TestCamo.png")
    latest = work / original["tag"]
    latest.mkdir()
    # Preview reads the catalog at the original tag, then assets at the resolved tag.
    shutil.copyfile(first / "catalog.json", latest / "catalog.json")
    shutil.copyfile(illustrated / "catalog.json", work / "illustrated.json")
    shutil.copyfile(updated / "catalog.json", work / "next.json")
    subprocess.run([str(exe)], cwd=work, check=True, timeout=60)
    subprocess.run([str(exe), "--restart"], cwd=work, check=True, timeout=60)

    installed = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in target.iterdir()}
    if installed != {r["file"]: r["sha256"] for r in current}:
        raise RuntimeError("Unexpected installed files or hashes")
    old = next(i for i in previous if i["camo"])
    backup, = (client / "EnchantressII_Backups").rglob("*.wotmod")
    if backup.name != old["file"] or hashlib.sha256(backup.read_bytes()).hexdigest() != old["sha256"]:
        raise RuntimeError("Wrong backup for the newly discovered camouflage")
    screens = ROOT / "out" / "screens"
    screens.mkdir(exist_ok=True)
    for name in ("news-first.png", "news-demo.png", "news-empty.png", "installer-update.png"):
        shutil.copyfile(work / name, screens / name)
    print(f"OK  {original['tag']} discovered {tag}, then upgraded the new camouflage from {updated.name}")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-discovery-") as directory:
        exercise(Path(directory))
