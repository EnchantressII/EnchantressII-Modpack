"""A temporary loopback mirror. Only the supplied release files can be served."""
import hashlib
import http.server
import json
import shutil
import threading
import urllib.parse
import urllib.request
from contextlib import contextmanager
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


@contextmanager
def mirror(directory, catalog, fault=None, nonce=''):
    names = {r['file']: directory / r['file'] for r in catalog['items']}
    names['catalog.json'] = directory / 'catalog.json'
    hits = []
    mount = '/' + nonce if nonce else ''
    prefix = mount + '/' + catalog['repo'] + '/releases/'
    asset_path = mount + '/assets/'
    versioned = prefix + 'download/' + catalog['tag'] + '/'

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, fmt, *args):
            pass

        def do_GET(self):
            hits.append(self.path)
            if self.path == prefix + "latest/download/catalog.json":
                self.send_response(302)
                self.send_header('Location', versioned + 'catalog.json')
                self.end_headers()
                return
            if self.path.startswith(versioned) and self.path[len(versioned):] in names:
                self.send_response(302)
                self.send_header('Location', asset_path + self.path[len(versioned):])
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
        for item in catalog['items']:
            digest = hashlib.sha256()
            count = 0
            with opener.open(url + 'download/' + catalog['tag'] + '/' + item['file'], timeout=15) as response:
                for block in iter(lambda: response.read(1024 * 1024), b''):
                    count += len(block)
                    digest.update(block)
            assert count == item['size'] and digest.hexdigest() == item['sha256']
        print('HTTP OK:', len(catalog['items']), 'files,', len(hits), 'requests including redirects')
