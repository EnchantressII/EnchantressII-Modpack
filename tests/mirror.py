"""A temporary loopback mirror. Only the supplied release files can be served."""
from collections import Counter
import hashlib
import http.server
import json
import shutil
import threading
import urllib.error
import urllib.request
from contextlib import contextmanager
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def transport(row, catalog):
    if row.get("archive"):
        return row["archive"], row["archive"]["tag"]
    return row, row.get("packageTag") or catalog["tag"]


def check_requests(hits, catalog, packages, catalog_requests=1):
    """Check all redirect hops, including failed attempts at undeclared tags."""
    prefix = f"/{catalog['repo']}/releases/"
    expected = Counter()
    if catalog_requests:
        for path in ("latest/download/catalog.json", f"download/{catalog['tag']}/catalog.json"):
            expected[prefix + path] = catalog_requests
        expected["/assets/catalog.json"] = catalog_requests
    sources = {asset["file"]: tag for asset, tag in (transport(i, catalog) for i in catalog["items"])}
    sources.update({i['delta']['file']: i['delta']['tag'] for i in catalog['items'] if 'delta' in i})
    for name, count in Counter(packages).items():
        tag = sources.get(name, catalog["tag"])
        expected[f"{prefix}download/{tag}/{name}"] = count
        expected["/assets/" + name] = count
    actual = Counter(hits)
    if actual != expected:
        raise RuntimeError(f"Incorrect mirror routes: missing {expected - actual}, unexpected {actual - expected}")


@contextmanager
def mirror(directory, catalog, fault=None, nonce=''):
    names = {}
    names['catalog.json'] = directory / 'catalog.json'
    hits = []
    mount = '/' + nonce if nonce else ''
    prefix = mount + '/' + catalog['repo'] + '/releases/'
    asset_path = mount + '/assets/'
    manifest = prefix + 'download/' + catalog['tag'] + '/catalog.json'
    routes = {manifest: 'catalog.json'}
    # Local staging is complete, while a GitHub release can contain only the
    # changed files. Never accept a second tag for the same package.
    for row in catalog['items']:
        asset, tag = transport(row, catalog)
        name = asset['file']
        names[name] = directory / name
        routes[prefix + 'download/' + tag + '/' + name] = name
        if 'delta' in row:
            info = row['delta']
            names[info['file']] = directory / info['file']
            routes[prefix + 'download/' + info['tag'] + '/' + info['file']] = info['file']

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, fmt, *args):
            pass

        def do_GET(self):
            hits.append(self.path)
            if self.path == prefix + "latest/download/catalog.json":
                self.send_response(302)
                self.send_header('Location', manifest)
                self.end_headers()
                return
            if self.path in routes:
                self.send_response(302)
                self.send_header('Location', asset_path + routes[self.path])
                self.end_headers()
                return
            name = self.path.removeprefix(asset_path)
            if name not in names or self.path != asset_path + name:
                self.send_error(404)
                return
            path = names[name]
            if fault and fault(self, name, path):
                return
            self.send_response(200)
            self.send_header('Content-Length', str(path.stat().st_size))
            self.end_headers()
            try:
                with path.open('rb') as f:
                    shutil.copyfileobj(f, self.wfile, 256 * 1024)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                return

    with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            yield 'http://127.0.0.1:%d%s/' % (server.server_port, mount), hits
        finally:
            server.shutdown()
            thread.join()


if __name__ == '__main__':
    import sys
    release = ROOT / 'out' / (sys.argv[1] if len(sys.argv) > 1 else json.loads((ROOT / 'catalog/catalog.json').read_text(encoding="utf-8"))['tag'])
    catalog = json.loads((release / 'catalog.json').read_text(encoding="utf-8"))
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with mirror(release, catalog) as (origin, hits):
        url = origin + catalog['repo'] + '/releases/'
        with opener.open(url + 'latest/download/catalog.json', timeout=10) as response:
            assert json.load(response) == catalog
        for row in catalog['items']:
            digest = hashlib.sha256()
            count = 0
            item, tag = transport(row, catalog)
            with opener.open(url + 'download/' + tag + '/' + item['file'], timeout=15) as response:
                for block in iter(lambda: response.read(1024 * 1024), b''):
                    count += len(block)
                    digest.update(block)
            assert count == item['size'] and digest.hexdigest() == item['sha256']
        check_requests(hits, catalog, (transport(row, catalog)[0]['file'] for row in catalog['items']))
        # A complete local directory must not hide a missing asset on Latest.
        for item in catalog['items']:
            if item.get('packageTag') and item['packageTag'] != catalog['tag']:
                wrong = url + 'download/' + catalog['tag'] + '/' + item['file']
                try:
                    with opener.open(wrong, timeout=10):
                        raise AssertionError('The mirror served a package from the wrong tag')
                except urllib.error.HTTPError as error:
                    error.close()
                    if error.code != 404:
                        raise
                break
        print('HTTP OK:', len(catalog['items']), 'files,', len(hits), 'requests including redirects')
