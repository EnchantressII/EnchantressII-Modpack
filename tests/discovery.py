"""Exercise two future releases in one isolated copy of the old WPF installer."""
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
    # A future installer's bundled resources are absent from this executable.
    return dict(id=uid, key=key, title=title, description=description, group=group, camo=camo,
                file=name, version=version, size=len(content), sha256=hashlib.sha256(content).hexdigest(),
                preview=f"previews/{key}.png" if camo else "", bundled=not camo)


def release(work, original, tag, camo_version):
    folder = work / tag
    folder.mkdir()
    added = [
        package(folder, "EnchantressII_TestAddon", "enchantressii.testaddon", "1.0.0",
                "Тестовый компас", "Показывает направление движения.", "Интерфейс"),
        package(folder, "TestCamo", "enchantressii.camouflage.testcamo", camo_version,
                "Тестовый иней", "На броне появляются ледяные узоры.", "Камуфляжи"),
        package(folder, "EnchantressII_TestObject", "enchantressii.testobject", "1.0.0",
                "Тестовый фонарь", "На башне загорается фонарь.", "3D-объекты"),
    ]
    catalog = dict(original, tag=tag, items=original["items"] + added)
    (folder / "catalog.json").write_text(json.dumps(catalog, ensure_ascii=False), encoding="utf-8")
    return folder, added


def exercise(work):
    original = json.loads((ROOT / "catalog/catalog.json").read_text(encoding="utf-8"))
    tag = next_tag(original["tag"])
    game = original["game"]
    if not re.fullmatch(r"\d+(?:\.\d+){3}", game):
        raise ValueError("Invalid fixture client version")
    exe = work / "Discovery.exe"
    shutil.copyfile(ROOT / "out" / exe.name, exe)
    (work / "isolated-test").touch()
    client = work / "sandbox" / "Client"
    target = client / "mods" / game
    target.mkdir(parents=True)
    (client / "version.xml").write_text(
        f"<version.xml><version>v.{game} #1018</version><meta><realm>EU</realm></meta></version.xml>",
        encoding="utf-8")
    first, previous = release(work, original, tag, "1.0.0")
    second, current = release(work, original, next_tag(tag), "1.0.1")
    (second / 'previews').mkdir()
    shutil.copyfile(ROOT / 'previews/TankMan.png', second / 'previews/TestCamo.png')
    latest = work / original["tag"]
    latest.mkdir()
    # Preview reads the catalog at the original tag, then assets at the resolved tag.
    shutil.copyfile(first / "catalog.json", latest / "catalog.json")
    shutil.copyfile(second / "catalog.json", work / "next.json")
    subprocess.run([str(exe)], cwd=work, check=True, timeout=60)

    installed = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in target.iterdir()}
    if installed != {r["file"]: r["sha256"] for r in current}:
        raise RuntimeError("Unexpected installed files or hashes")
    old = next(i for i in previous if i["camo"])
    backup, = (client / "EnchantressII_Backups").rglob("*.wotmod")
    if backup.name != old["file"] or hashlib.sha256(backup.read_bytes()).hexdigest() != old["sha256"]:
        raise RuntimeError("Wrong backup for the newly discovered camouflage")
    print(f"OK  {original['tag']} discovered {tag}, then upgraded the new camouflage from {second.name}")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-discovery-") as directory:
        exercise(Path(directory))
