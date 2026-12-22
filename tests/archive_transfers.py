"""Exercise the ZIP transport against a loopback server and a disposable cache."""
from collections import Counter
import hashlib
import http.server
import io
import json
from pathlib import Path
import random
import struct
import subprocess
import tempfile
import threading
import zipfile

ROOT = Path(__file__).resolve().parents[1]
NAME = "EnchantressII_Example_1.0.0.wotmod"
UID = "enchantressii.fixture.example"


def package():
    # Mix incompressible bytes and zeros to allow mid-transfer cancellation
    # while keeping the fixture well above the 20 MB package threshold.
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as mod:
        mod.writestr("meta.xml", f"<root><id>{UID}</id><version>1.0.0</version></root>")
        mod.writestr("res/fixture.bin", random.Random(42).randbytes(2 * 1024**2) + bytes(18_000_000))
    return buffer.getvalue()


def wrap(data, name=NAME, extra=False):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr(name, data)
        if extra:
            archive.writestr("unexpected.txt", b"unwanted")
    return buffer.getvalue()


def exercise(work):
    (work / "isolated-test").touch()
    (work / NAME).write_bytes(b"untouched")
    (work / "rejected").mkdir()
    (work / "faults").mkdir()
    raw = package()
    packed = wrap(raw)
    row = dict(id=UID, key="EnchantressII_Example", file=NAME, version="1.0.0", size=len(raw),
               sha256=hashlib.sha256(raw).hexdigest(), title="Example", group="Mods", camo=False,
               description="Loopback fixture", preview="", packageTag="v1.1.0")
    catalog = dict(schema=1, repo="fixture/zip", tag="v1.2.3", game="1.0.0.0")

    def descriptor(payload):
        return dict(file=NAME + ".zip", tag="v1.2.2", size=len(payload),
                    sha256=hashlib.sha256(payload).hexdigest())

    def write(path, archive=None, size=len(raw)):
        item = dict(row, size=size)
        if archive is not None:
            item["archive"] = archive
        data = dict(catalog, tag="v1.2.1" if archive is None else catalog["tag"], items=[item])
        (work / (path + ".json")).write_text(json.dumps(data), encoding="utf-8")

    info = descriptor(packed)
    write("legacy")
    write("valid", info)
    for key, values in {
        "tag": ["v1.2.4", "v1.0.0", "v01.2.2", "../v1.2.2", None],
        "file": ["../" + NAME + ".zip", "other.wotmod.zip", NAME, None],
        "size": [0, -1, 2**31, len(raw) + 2_000_001],
        "sha256": ["x" * 64, "a" * 63, None],
    }.items():
        for i, value in enumerate(values):
            write(f"rejected/{key}-{i}", dict(info, **{key: value}))
    write("rejected/threshold", info, size=20_000_000)

    routes = {}

    def route(case, payload, expected=None):
        path = f"/{case}/fixture/zip/releases/download/{info['tag']}/{info['file']}"
        routes[path] = payload
        if case != "Valid":
            write("faults/" + case, descriptor(expected if expected is not None else payload))

    route("Valid", packed)
    route("Unavailable", None, expected=packed)
    route("CancelTransfer", packed)
    route("CancelExtraction", packed)
    route("Truncated", packed[:-1], expected=packed)
    route("Oversize", packed + b"!", expected=packed)
    # The ZIP still extracts correctly with a modified timestamp. Only the
    # outer SHA-256 can detect the transport corruption.
    route("CorruptZip", packed[:10] + bytes([packed[10] ^ 1]) + packed[11:], expected=packed)
    # These responses have correct outer hashes, so extraction must reject them.
    route("InvalidZip", b"This is not a ZIP file.")
    route("UnexpectedName", wrap(raw, "other.wotmod"))
    route("Traversal", wrap(raw, "../" + NAME))
    route("Backslash", wrap(raw, "..\\" + NAME))
    route("ExtraEntry", wrap(raw, extra=True))
    route("ShortMember", wrap(raw[:-1]))
    larger = wrap(raw + b"!")
    route("LargeMember", larger)
    # A forged central directory may claim the expected size while the stream
    # expands past that limit. The bounded output writer must still reject it.
    forged = bytearray(larger)
    directory = struct.unpack_from("<I", forged, len(forged) - 6)[0]
    struct.pack_into("<I", forged, directory + 24, len(raw))
    route("ForgedLength", forged)
    route("CorruptMember", wrap(raw[:-1] + bytes([raw[-1] ^ 1])))
    hits = Counter()

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, fmt, *args):
            pass

        def do_GET(self):
            hits[self.path] += 1
            if self.path not in routes:
                self.send_error(404)
                return
            data = routes[self.path]
            if data is None:
                self.send_error(503)
                return
            self.send_response(200)
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            try:
                self.wfile.write(data)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

    before = {p.relative_to(work) for p in work.rglob("*")}
    with http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            endpoint = f"http://127.0.0.1:{server.server_port}/"
            subprocess.run([str(ROOT / "out" / "ArchiveTransfers.exe"), endpoint],
                           cwd=work, check=True, timeout=60)
        finally:
            server.shutdown()
            thread.join()
    expected = Counter({p: 2 if p.startswith("/Valid/") else 1 for p in routes})
    if hits != expected:
        raise RuntimeError(f"Incorrect ZIP requests: missing {expected - hits}, extra {hits - expected}")
    cached = Path("cache") / (row["sha256"] + ".pkg")
    after = {p.relative_to(work) for p in work.rglob("*")}
    if after != before | {Path("cache"), cached} or (work / NAME).read_bytes() != b"untouched":
        raise RuntimeError("Unexpected temporary files or writes outside cache")
    if (work / cached).read_bytes() != raw:
        raise RuntimeError("Cached package was not restored byte for byte")
    print("OK  Only ZIP requests at v1.2.2, no raw fallback, no residue or path traversal")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="eii-zip-") as directory:
        exercise(Path(directory))
