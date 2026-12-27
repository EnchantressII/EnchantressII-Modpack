"""Default: rehearse every asset upload on loopback. Never create or publish a release."""
import argparse
import hashlib
import http.client
import http.server
import json
import os
import re
import threading
from contextlib import contextmanager
from urllib.parse import parse_qs, urlencode, urlsplit

from stage import ROOT, CAT, REPO, read, dump, sha, tag_version, validate_package_tags, verify_archive, verify_delta, media_hashes


def require(condition, message):
    if not condition:
        raise ValueError(message)


def package_assets(row):
    """Direct downloads for old installers and ZIPs can originate in different releases."""
    yield row['packageTag'], row
    if 'archive' in row:
        yield row['archive']['tag'], row['archive']
    if 'delta' in row:
        yield row['delta']['tag'], row['delta']


def prepare(catalog, release):
    validate_package_tags(catalog)
    require(catalog == read(release / "catalog.json"), "Review the catalog")
    camo = read(CAT / "camo.json")
    mods = read(CAT / "mods.json")
    rows = sorted(catalog["items"], key=lambda r: not r['camo'])
    require(all(r["bundled"] is False for r in rows), "Every package must be downloaded separately")
    require(len(rows) == len(camo) + len(mods) and
            {r["key"] for r in rows if r["camo"]} == set(camo) and
            {r["key"] for r in rows if not r["camo"]} == set(mods),
            "The release must include every reviewed mod, camouflage and 3D object")
    for row in rows:
        key = row["key"]
        if tag_version(catalog['tag']) >= (1, 2, 9):
            for name, digest in media_hashes(row).items():
                require(row.get(name) == digest, "Preview changed since staging: " + key)
        details = [row["title"], row["description"]]
        require((camo[key] == details if row["camo"] else
                 mods[key] == [row["version"], *details, row["group"]]), "Catalog out of date: " + key)
    checks = {}
    for line in (release / 'SHA256SUMS.txt').read_text(encoding="ascii").splitlines():
        digest, name = line.split('  ', 1)
        require(name not in checks, name)
        checks[name] = digest
    labels = {}
    for row in rows:
        for tag, asset in package_assets(row):
            if tag == catalog["tag"]:
                suffix = ' · ZIP' if asset["file"].endswith('.zip') else ''
                if asset['file'].endswith('.delta'):
                    suffix = ' · Патч с ' + asset['from']
                labels[asset["file"]] = f'{row["title"]} · {row["version"]}{suffix}'
    exe = 'EnchantressII_' + catalog['tag'] + '.exe'
    labels.update({'catalog.json': 'Каталог версий', 'SHA256SUMS.txt': 'Контрольные суммы SHA-256',
                   exe: exe, 'EnchantressII.exe': 'Копия для обновления версии 1.0.2'})
    require(set(checks) == set(labels) - {'SHA256SUMS.txt'}, 'Checksum list differs from release')
    require(checks[exe] == checks['EnchantressII.exe'], 'Compatibility copy differs')
    # Keep a complete local mirror for recovery and tests, even when only the installer ships.
    local = set(labels) | {asset["file"] for row in rows for _, asset in package_assets(row)}
    require(local == {p.name for p in release.iterdir()}, 'Unexpected or missing files in release')
    verified = {}
    for row in rows:
        name = row["file"]
        path = release / name
        require(not path.is_symlink() and path.is_file() and 0 < row["size"] < 2**31
                and path.stat().st_size == row["size"], name)
        verified[name] = sha(path)
        require(verified[name] == row["sha256"], name)
        if 'archive' in row:
            archive = row['archive']
            verify_archive(release / archive['file'], row)
            verified[archive['file']] = archive['sha256']
        if 'delta' in row:
            delta = row['delta']
            verify_delta(release / delta['file'], delta)
            verified[delta['file']] = delta['sha256']
    plan = []
    for name, label in labels.items():
        path = release / name
        require(re.fullmatch(r'[A-Za-z0-9_][A-Za-z0-9_.-]*', name) and not path.is_symlink(), name)
        digest = verified[name] if name in verified else sha(path)
        require(0 < path.stat().st_size < 2**31 and checks.get(name, digest) == digest, name)
        plan.append(dict(name=name, label=label, size=path.stat().st_size, digest='sha256:' + digest,
                         url=f"https://github.com/{REPO}/releases/download/{catalog['tag']}/{name}"))
    dump(ROOT / "out" / 'upload-plan.json', plan)
    return plan


@contextmanager
def local_server(route):
    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, fmt, *args):
            pass

        def do_POST(self):
            path = urlsplit(self.path)
            params = parse_qs(path.query, strict_parsing=True)
            if path.path != route or self.headers.get('Content-Type') != 'application/octet-stream':
                self.send_error(400)
                return
            size = int(self.headers['Content-Length'])
            remaining = size
            digest = hashlib.sha256()
            while remaining:
                chunk = self.rfile.read(min(remaining, 1024 * 1024))
                if not chunk:
                    self.send_error(400)
                    return
                remaining -= len(chunk)
                digest.update(chunk)
            self.send_response(201)
            self.send_header('Content-Type', 'application/json')
            self.end_headers()
            self.wfile.write(json.dumps(dict(name=params['name'][0], label=params['label'][0], size=size,
                                            digest='sha256:' + digest.hexdigest(), state='uploaded')).encode())
    with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            yield server.server_port
        finally:
            server.shutdown()
            thread.join()


def check_draft(route, headers, catalog, plan):
    api = http.client.HTTPSConnection('api.github.com', timeout=30)
    try:
        api.request('GET', route, headers=headers)
        response = api.getresponse()
        require(response.status == 200, f"Draft access failed, HTTP {response.status}")
        info = json.load(response)
    finally:
        api.close()
    require(info['draft'] is True and info['tag_name'] == catalog['tag'], 'Expected an existing draft with this tag')
    require(info['upload_url'].split('{')[0] == 'https://uploads.github.com' + route + '/assets', 'Unexpected upload URL')
    known = {row['name']: row for row in plan}
    done = set()
    for asset in info['assets']:
        require(asset['name'] in known, 'Unexpected asset in draft')
        verify(asset, known[asset['name']])
        done.add(asset['name'])
    return done


def verify(result, row):
    require(result['state'] == 'uploaded' and all(result.get(key) == row[key] for key in ('name','label','size','digest')),
            'Check uploaded name, label, size and digest for ' + row['name'])


def published_sources(catalog, headers):
    """Check all reused assets on the original release before uploading a new one."""
    validate_package_tags(catalog)
    inherited = {}
    for row in catalog['items']:
        for tag, asset in package_assets(row):
            if tag != catalog['tag']:
                inherited.setdefault(tag, []).append(asset)
    result = {}
    for tag, rows in inherited.items():
        conn = http.client.HTTPSConnection('api.github.com', timeout=45)
        try:
            conn.request('GET', f'/repos/{REPO}/releases/tags/{tag}', headers=headers)
            response = conn.getresponse()
            require(response.status == 200, f'Cannot verify release {tag}, HTTP {response.status}')
            info = json.load(response)
        finally:
            conn.close()
        require(info['tag_name'] == tag and not info['draft'] and info['published_at'],
                f'Unpublished source {tag}')
        assets = {asset['name']: asset for asset in info['assets']}
        for row in rows:
            name = row['file']
            asset = assets.get(name, {})
            require(asset.get('state') == 'uploaded' and asset['size'] == row['size']
                    and asset['digest'] == 'sha256:' + row['sha256']
                    and asset['browser_download_url'] == f'https://github.com/{REPO}/releases/download/{tag}/{name}',
                    f'Missing or changed package {tag}/{name}')
            result[name] = asset['id']
    return result


def send(plan, folder, route, headers, port=None):
    for row in plan:
        if port is not None:
            conn = http.client.HTTPConnection('127.0.0.1', port, timeout=60, blocksize=262144)
        else:
            conn = http.client.HTTPSConnection('uploads.github.com', timeout=300, blocksize=262144)
        try:
            query = urlencode({k: row[k] for k in ('name', 'label')})
            request_headers = {**headers, 'Content-Type': 'application/octet-stream', 'Content-Length': str(row['size'])}
            with (folder / row['name']).open('rb') as stream:
                conn.request('POST', route + '?' + query, body=stream, headers=request_headers)
            response = conn.getresponse()
            require(response.status == 201, f"{row['name']} HTTP {response.status}")
            verify(json.load(response), row)
        finally:
            conn.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check-sources', action='store_true', help='Verify earlier release assets on GitHub (read only)')
    parser.add_argument('--upload-to-draft', type=int, metavar='ID', help='Explicitly upload to an EXISTING GitHub draft only')
    args = parser.parse_args()
    catalog = read(CAT / "catalog.json")
    tag_version(catalog['tag'])
    folder = ROOT / 'out' / catalog['tag']
    plan = prepare(catalog, folder)
    headers = {'User-Agent': 'EnchantressII-release', 'Accept': 'application/vnd.github+json'}
    route = f"/repos/{REPO}/releases/"
    if args.check_sources and args.upload_to_draft is None:
        print(f"Verified {len(published_sources(catalog, headers))} assets in earlier GitHub releases.")
        return
    if args.upload_to_draft is None:
        route += '1/assets'
        with local_server(route) as port:
            send(plan, folder, route, headers, port=port)
        print(f"LOCAL ONLY - {len(plan)} assets, {sum(r['size'] for r in plan):,} bytes. Names, labels and SHA-256 OK.")
        return
    require(args.upload_to_draft > 0, 'Invalid release ID')
    headers['Authorization'] = 'Bearer ' + os.environ['GH_TOKEN']
    published_sources(catalog, headers)
    route += str(args.upload_to_draft)
    existing = check_draft(route, headers, catalog, plan)
    send([row for row in plan if row['name'] not in existing], folder, route + '/assets', headers)
    require(len(check_draft(route, headers, catalog, plan)) == len(plan), 'Incomplete draft')
    print("Draft verified. Nothing published.")


if __name__ == '__main__':
    main()
