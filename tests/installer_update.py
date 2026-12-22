"""Verify installer downloads on loopback. The release executable is test data only."""
from collections import Counter
import json
from pathlib import Path
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
from mirror import ROOT, mirror


SUMS = "SHA256SUMS.txt"


def exercise(work):
    (work / "isolated-test").touch()
    catalog = json.loads((ROOT / "catalog" / "catalog.json").read_text(encoding="utf-8"))
    tag = catalog["tag"]
    EXE = f"EnchantressII_{tag}.exe"
    release = ROOT / "out" / tag
    names = [{"file": name} for name in (EXE, SUMS)]
    assets = dict(repo=catalog["repo"], tag=tag, items=names)
    prefix, patch = tag.rsplit(".", 1)
    wrong = f"{prefix}.{int(patch) + 10}"
    wrong_exe = f"EnchantressII_{wrong}.exe"
    mismatch = dict(assets, tag=wrong, items=[{"file": wrong_exe}, {"file": SUMS}])
    different = work / 'wrong'
    different.mkdir()
    (different / wrong_exe).write_bytes((release / EXE).read_bytes())
    (different / SUMS).write_bytes((release / SUMS).read_bytes().replace(EXE.encode(), wrong_exe.encode()))
    line, = [row for row in (release / SUMS).read_bytes().splitlines() if row.endswith(b"  " + EXE.encode())]
    invalid = (b"0" if line[:1] != b"0" else b"1") + line[1:]
    bad_sums = {
        "Missing": line[:64] + b"  catalog.json\n",
        "Duplicate": line + b"\r\n" + line + b"\n",
        "Malformed": b"!" + line[1:],
        "LargeSums": line.ljust(512 * 1024 + 1, b"\n"),
        "Corrupt": invalid,
    }
    calls = Counter()

    def fault(handler, name, path):
        case = (work / "scenario").read_text(encoding="ascii")
        calls[case, name] += 1
        if name == SUMS and case in bad_sums:
            block, count, tail = bad_sums[case], 1, b""
        elif name == EXE and case == "LargeExe":
            block, count, tail = bytes(1024 * 1024), 64, b"."
        elif name == EXE and case == "FailedRepair":
            block, count, tail = b"incomplete", 1, b""
        else:
            return False
        handler.send_response(200)
        handler.send_header("Content-Length", str(len(block) * count + len(tail)))
        handler.end_headers()
        try:
            for _ in range(count):
                handler.wfile.write(block)
            handler.wfile.write(tail)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass
        return True

    with mirror(release, assets, fault=fault) as (origin, hits), \
            mirror(different, mismatch) as (other, wrong_hits):
        subprocess.run([str(ROOT / "out" / "InstallerUpdate.exe"), origin, other],
                       cwd=work, check=True, timeout=90)

    expected = Counter()
    for case in ("Missing", "Duplicate", "Malformed", "LargeSums", "LargeExe", "Corrupt",
                 "Download", "Reuse", "FailedRepair", "Repair"):
        expected[case, SUMS] = 1
        if case in ("LargeExe", "Corrupt", "Download", "FailedRepair", "Repair"):
            expected[case, EXE] = 1
    if calls != expected or len(hits) != 2 * sum(expected.values()):
        raise RuntimeError(f"Unexpected installer requests: {calls}, {hits}")
    if [p for p in wrong_hits if p.startswith("/assets/")] != ["/assets/" + SUMS, "/assets/" + wrong_exe]:
        raise RuntimeError(f"Product version check was not exercised: {wrong_hits}")
    result = work / "updates" / tag / EXE
    if result.read_bytes() != (release / EXE).read_bytes():
        raise RuntimeError("Downloaded bytes differ from staged installer")
    print(f"OK  {tag} verified on loopback, one download on cache miss, no launch")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-installer-") as directory:
        exercise(Path(directory))
