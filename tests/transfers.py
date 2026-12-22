"""Reproduce interrupted transfers against a disposable loopback mirror, without WoT."""
from collections import Counter
import hashlib
import json
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

sys.dont_write_bytecode = True
from mirror import ROOT, check_requests, mirror


CASES = ("Before", "Cancel", "Disconnect", "Unavailable", "Empty", "Short", "Long",
         "Corrupt", "Concurrent", "Queued")


def fixture(folder, case):
    key = "EnchantressII_" + case
    uid = "enchantressii.fixture." + case.lower()
    path = folder / (key + "_1.0.0.wotmod")
    # Keep cancellation and concurrent requests active across several progress events.
    size = 3 * 1024 * 1024 if case in ("Cancel", "Concurrent") else 256 * 1024
    with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_STORED) as archive:
        archive.writestr("meta.xml", f"<root><id>{uid}</id><version>1.0.0</version></root>")
        archive.writestr("res/fixture.txt", b"0123456789abcdef" * (size // 16))
    return dict(key=key, id=uid, file=path.name, version="1.0.0", size=path.stat().st_size,
                sha256=hashlib.sha256(path.read_bytes()).hexdigest(), title=case, group="Test",
                camo=False, description="Loopback fixture", preview="")


def exercise(work):
    (work / "isolated-test").touch()
    folder = work / "fixtures"
    folder.mkdir()
    rows = {case: fixture(folder, case) for case in CASES}
    # Mix pinned earlier releases and old-schema rows with no packageTag.
    # Failures, retries, concurrent requests and cancellation cover both routes.
    for case in ("Cancel", "Disconnect", "Short", "Concurrent"):
        rows[case]["packageTag"] = "v0.2.0"
    rows["Corrupt"]["packageTag"] = "v0.1.2"
    rows["Long"]["packageTag"] = None
    catalog = dict(schema=1, repo="fixture/transfers", tag="v1.0.0", game="1.0.0.0",
                   items=list(rows.values()))
    (folder / "catalog.json").write_text(json.dumps(catalog), encoding="utf-8")
    faults = {rows[case]["file"]: case for case in
              ("Disconnect", "Unavailable", "Empty", "Short", "Long", "Corrupt")}
    injected = set()

    def fail_once(handler, name, path):
        case = faults.get(name)
        if case is None or case in injected:
            return False
        injected.add(case)
        if case == "Unavailable":
            handler.send_error(503, "Temporary outage")
            return True
        body = path.read_bytes()
        if case == "Empty":
            body = b""
        elif case == "Short":
            body = body[:-1]
        elif case == "Long":
            body += b"."
        elif case == "Corrupt":
            body = bytes([body[0] ^ 1]) + body[1:]
        handler.send_response(200)
        handler.send_header("Content-Length", str(len(body)))
        handler.send_header("Connection", "close")
        handler.end_headers()
        # A dropped connection advertises the complete body. A short HTTP response
        # above is well-formed, but disagrees with the package size in the catalog.
        handler.close_connection = True
        handler.wfile.write(body[:65536] if case == "Disconnect" else body)
        return True

    with mirror(folder, catalog, fault=fail_once) as (origin, hits):
        subprocess.run([str(ROOT / "out" / "Transfers.exe"), origin], cwd=work, check=True, timeout=60)

    if injected != set(faults.values()):
        raise RuntimeError(f"Not all faults exercised: {injected}")
    expected = Counter({"catalog.json": 1})
    for case, row in rows.items():
        # Before and Queued are cancelled before issuing HTTP. Concurrent performs
        # two real transfers. All other cases issue a failure and an explicit retry.
        expected[row["file"]] = 1 if case in ("Before", "Queued") else 2
    received = Counter(p.removeprefix("/assets/") for p in hits if p.startswith("/assets/"))
    if received != expected:
        raise RuntimeError(f"Unexpected transfer counts: {received}")
    check_requests(hits, catalog, {name: count for name, count in expected.items() if name != "catalog.json"})
    cache = work / "cache"
    if {p.name for p in cache.iterdir()} != {r["sha256"] + ".pkg" for r in rows.values()}:
        raise RuntimeError("Unexpected temporary files or missing packages")
    for row in rows.values():
        path = cache / (row["sha256"] + ".pkg")
        if path.read_bytes() != (folder / row["file"]).read_bytes():
            raise RuntimeError("Cache differs from original fixture: " + row["file"])
    print(f"OK  {len(rows)} loopback transfer cases, all cached bytes verified, no partial files")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-transfers-") as directory:
        exercise(Path(directory))
