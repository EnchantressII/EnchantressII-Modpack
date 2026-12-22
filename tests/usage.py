"""Opt-in live performance measurement of a local-only installer against the published catalog."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]


def measure(work, exe):
    cat = json.loads((ROOT / "catalog/catalog.json").read_bytes())
    client = work / "Client"
    target = client / "mods" / cat["game"]
    target.mkdir(parents=True)
    (client / "version.xml").write_text(
        f"<version.xml><version>v.{cat['game']} #1018</version><meta><realm>EU</realm></meta></version.xml>")
    for item in cat["items"]:
        shutil.copyfile(ROOT / "out" / cat["tag"] / item["file"], target / item["file"])
    (work / "isolated-test").touch()
    user = work / "User"
    local = user / "AppData/Local"
    roaming = user / "AppData/Roaming"
    roaming.mkdir(parents=True)
    home = local / "EnchantressII/Modpack"
    home.mkdir(parents=True)
    (home / "client.txt").write_text(str(client), encoding="utf-8")
    (home / "watch-client.txt").write_text(str(client), encoding="utf-8")
    tmp = work / "Temp"
    tmp.mkdir()
    env = dict(os.environ, USERPROFILE=str(user), LOCALAPPDATA=str(local), APPDATA=str(roaming),
               HOME=str(user), TEMP=str(tmp), TMP=str(tmp))
    shutil.copyfile(exe, work / "Installer.exe")
    print("Release", cat["tag"], len(cat["items"]), "packages installed, cache empty", flush=True)
    subprocess.run([str(ROOT / "out/DesktopUsage.exe")], env=env, cwd=work, check=True, timeout=360)


if __name__ == "__main__":
    if len(sys.argv) != 2 or not Path(sys.argv[1]).is_file():
        raise SystemExit("Pass the local installer path. Uses GitHub HTTPS and a disposable copy of all staged packages.")
    with tempfile.TemporaryDirectory(prefix="eii-usage-") as tmp:
        measure(Path(tmp), Path(sys.argv[1]))
