"""Check HTTP catalog revalidation across processes on a disposable loopback mirror."""
import json
import shutil
import socketserver
import subprocess
import sys
import tempfile
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def check(ok, message):
    if not ok:
        raise RuntimeError(message)


class Mirror(socketserver.StreamRequestHandler):
    def handle(self):
        # Count actual HTTP octets, including start lines, headers, CRLFs and body.
        # No proxy, TLS or transport framing is included in these loopback figures.
        lines = []
        while True:
            line = self.rfile.readline(16384)
            if not line:
                return
            lines.append(line)
            if line == b"\r\n":
                break
        method, path, _ = lines[0].decode("ascii").split()
        headers = {k.lower(): v.strip() for k, v in
                   (line.decode("latin1").split(":", 1) for line in lines[1:-1])}
        check(method == "GET" and int(headers.get("content-length", "0")) == 0, "Expected GET")
        status, extra, body = self.server.reply(path)
        if status == "disconnect":
            self.server.hits.append((path, headers.get("if-none-match"), sum(map(len, lines)), 0, 0))
            return
        fields = {"Connection": "close", **extra}
        if not status.startswith("304"):
            fields["Content-Length"] = str(len(body))
        head = (f"HTTP/1.1 {status}\r\n" + "".join(f"{k}: {v}\r\n" for k, v in fields.items())
                + "\r\n").encode("ascii")
        self.server.hits.append((path, headers.get("if-none-match"), sum(map(len, lines)), len(head), len(body)))
        self.wfile.write(head + body)


def exercise(work, server, binary):
    exe = work / "CatalogCache.exe"
    shutil.copyfile(binary, exe)
    (work / "isolated-test").touch()
    cache = work / "cache"
    original = (ROOT / "catalog/catalog.json").read_bytes()
    catalog = json.loads(original)
    tag = catalog["tag"]
    prefix, number = tag.rsplit(".", 1)
    next_tag = f"{prefix}.{int(number) + 1}"
    changed = json.dumps(dict(catalog, tag=next_tag), ensure_ascii=False, indent=2).encode()
    base = f"http://127.0.0.1:{server.server_address[1]}/"
    old, new = '"original"', 'W/"updated"'

    def poll(label, expected, sent, status=200, etag=None, body=b"", hop=2, mirror="main"):
        paths = [f"/{mirror}/{catalog['repo']}/releases/latest/download/catalog.json",
                 f"/{mirror}/releases/download/{next_tag}/catalog.json",
                 f"/{mirror}/assets/catalog.json?ephemeral=stand-in"]

        def reply(path):
            step = paths.index(path)
            if step < hop:
                return "302 Found", {"Location": paths[step + 1]}, b""
            if status == "disconnect":
                return status, {}, b""
            if status == "conflict":
                if len(server.hits) == hop:
                    return "304 Not Modified", {"ETag": '"conflicting"'}, b""
                return "200 OK", {"ETag": etag}, body
            response = {200: "200 OK", 304: "304 Not Modified", 503: "503 Unavailable"}[status]
            return response, ({"ETag": etag} if etag else {}), body

        server.reply = reply
        server.hits = []
        subprocess.run([str(exe), base + mirror + "/", expected], cwd=work, timeout=20, check=True)
        hits = server.hits
        requests = [(p, sent) for p in paths[:hop + 1]]
        if status == "conflict":
            requests += [(p, None) for p in paths[:hop + 1]]
        if status == "disconnect":
            # HttpWebRequest may retry a GET if a connection closes before any response.
            check(hop == 0 and 1 <= len(hits) <= 2, "Unexpected disconnect retry count")
            requests *= len(hits)
        check([(p, h) for p, h, *_ in hits] == requests,
              f"Wrong conditional headers, redirects or repeated requests: {label} {hits}")
        uploaded, headers, payload = (sum(r[i] for r in hits) for i in (2, 3, 4))
        check(payload == len(body), f"Wrong body length: {label}")
        print(f"{label:19} HTTP {status}   out {uploaded:4} B   in {headers + payload:5} B "
              f"(headers {headers}, body {payload})   total {uploaded + headers + payload} B")
        return uploaded + headers + payload

    poll("no validator", tag, None, body=original)
    check(not cache.exists() or not any(cache.iterdir()), "Unconditional mirror created a package cache")
    cold = poll("cold", tag, None, etag=old, body=original)
    entry, = cache.rglob("*.dat")
    first = entry.read_bytes()
    warm = poll("revalidated", tag, old, 304, old)
    check(warm < cold and entry.read_bytes() == first, "304 wasted bytes or rewrote the cached copy")
    check(poll("changed", next_tag, old, etag=new, body=changed) > warm, "Missing changed body")
    refreshed = entry.read_bytes()
    poll("server unavailable", "offline", new, 503)
    poll("connection dropped", "offline", new, "disconnect", hop=0)
    check(refreshed != first and entry.read_bytes() == refreshed, "Failed poll replaced the cache")
    poll("redirect 304", next_tag, new, 304, '"updated"', hop=1)
    poll("first hop 304", next_tag, new, 304, hop=0)
    poll("bad catalog", "invalid", new, etag='"invalid"', body=b"{}")
    check(entry.read_bytes() == refreshed, "Malformed response became the cached catalog")
    poll("conflicting 304", next_tag, new, "conflict", new, changed)
    poll("other mirror", tag, None, etag=old, body=original, mirror="other")
    second, = (p for p in cache.rglob("*.dat") if p != entry)
    entry.write_bytes(second.read_bytes())
    poll("substituted cache", next_tag, None, etag=new, body=changed)
    broken = bytearray(entry.read_bytes())
    broken[len(broken) // 2] ^= 1
    entry.write_bytes(broken)
    poll("damaged cache", next_tag, None, etag=new, body=changed)
    poll("no ETag now", next_tag, new, body=changed)
    poll("uncached again", next_tag, None, body=changed)
    poll("unexpected 304", "invalid", None, 304, hop=0)
    check(not entry.exists() and not list(cache.rglob("*.part")) and not list(cache.rglob("*.pkg")),
          "Stale cache or package left behind")
    settings = next(i for i in catalog["items"] if i["key"] == "Enchantress_Settings")
    settings.update(description="Offline Shift", gifSha256="b" * 64)
    poll("same-tag display", tag, None, etag=new, body=json.dumps(catalog).encode())
    server.hits = []
    subprocess.run([str(exe), base + "main/", "presentation"], cwd=work, timeout=20, check=True)
    check(not server.hits, "Offline display requested a download")
    print(f"OK  Conditional GET saved {cold - warm} HTTP bytes including redirects")


if __name__ == "__main__":
    binary = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / "out" / "CatalogCache.exe"
    with tempfile.TemporaryDirectory(prefix="eii-catalog-") as directory, \
            socketserver.TCPServer(("127.0.0.1", 0), Mirror) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            exercise(Path(directory), server, binary)
        finally:
            server.shutdown()
            thread.join()
