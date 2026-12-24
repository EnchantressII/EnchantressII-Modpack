"""Verify the production media paths and response handling against a local mirror."""
from collections import Counter
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import subprocess
import threading


ROOT = Path(__file__).resolve().parents[1]


def main():
    catalog = json.loads((ROOT / "catalog/catalog.json").read_bytes())
    prefix = f"/{catalog['repo']}/main/previews/"
    expected = Counter()
    paths = {}
    for row in catalog['items']:
        key = row['key']
        names = [key + ".gif"]
        if row['group'] != "3D-объекты":
            names.append(("" if row['camo'] else "mods/") + key + ".png")
        for name in names:
            path = ROOT / 'previews' / name
            assert path.is_file() and not path.is_symlink(), path
            url = prefix + name + "?sha256=" + row[path.suffix[1:] + "Sha256"]
            paths[url] = path
            expected[url] = 1 + (row["id"] in catalog["newIds"]) + (key == "Enchantress_Settings")
    for url, path in list(paths.items()):
        if path.stem == 'EnchantressII_Marks':
            changed = url.replace('EnchantressII_Marks.', 'Enchantress_Settings.')
            paths[changed] = path
            expected[changed] = 2 if path.suffix == '.gif' else 1
    wrong = prefix + 'Enchantress_Settings.gif?sha256=' + '0' * 64
    paths[wrong] = ROOT / 'previews/Enchantress_Settings.gif'
    expected[wrong] = 1
    valid = next(iter(paths.values())).read_bytes()
    errors = {prefix + k + ".gif" for k in ("Corrupt", "Truncated", "Redirect", "Oversized", "Unavailable")}
    hits = Counter()

    class Mirror(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass

        def do_GET(self):
            hits[self.path] += 1
            if hits[self.path] > expected[self.path] and self.path in paths:
                self.send_error(503)
                return
            if self.path in paths:
                body = paths[self.path].read_bytes()
            elif self.path == prefix + "Corrupt.gif":
                body = b"invalid GIF" * 10
            elif self.path == prefix + "Truncated.gif":
                body = valid[:-1]
            elif self.path == prefix + "Redirect.gif":
                self.send_response(302)
                self.send_header("Location", next(iter(paths)))
                self.end_headers()
                return
            elif self.path == prefix + "Oversized.gif":
                self.send_response(200)
                self.send_header("Content-Length", str(12 * 1024 * 1024 + 1))
                self.end_headers()
                return
            else:
                self.send_error(503)
                return
            self.send_response(200)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

    with ThreadingHTTPServer(("127.0.0.1", 0), Mirror) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            subprocess.run([ROOT / 'out/PublicSync.exe', '--local-media', str(server.server_port)],
                           cwd=ROOT, timeout=100, check=True)
        finally:
            server.shutdown()
            thread.join()
    expected.update(errors)
    if hits != expected:
        raise AssertionError((expected - hits, hits - expected))
    print(f"OK  {len(hits)} loopback requests, unsafe path rejected, no packages or redirects followed")


if __name__ == '__main__':
    main()
