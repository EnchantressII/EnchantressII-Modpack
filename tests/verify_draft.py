"""Verify an unpublished private draft by downloading every asset and testing the downloaded set.

Use the owner's read-only GH_TOKEN, never a secret embedded in the installer. No GitHub writes.
"""
import argparse
import hashlib
import http.client
import json
import os
import secrets
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from urllib.parse import urlsplit

sys.dont_write_bytecode = True
from mirror import ROOT, mirror
sys.path.insert(0, str(ROOT / 'tools'))
from release import REPO, prepare, read, require, sha, verify, published_sources

API = 'api.github.com'
CDN = {'release-assets.githubusercontent.com', 'objects.githubusercontent.com',
       'github-releases.githubusercontent.com'}
BASE = '/repos/' + REPO


def metadata(route, headers):
    conn = http.client.HTTPSConnection(API, timeout=45)
    try:
        conn.request('GET', BASE + route, headers=headers)
        response = conn.getresponse()
        require(response.status == 200, f'GitHub metadata HTTP {response.status}')
        return json.load(response)
    finally:
        conn.close()


def inventory(draft_id, catalog, expected, headers):
    info = metadata('/releases/' + str(draft_id), headers)
    require(info['draft'] is True and info['published_at'] is None and info['tag_name'] == catalog['tag']
            and info['id'] == draft_id, 'Expected an unpublished draft with the local tag')
    assets = {}
    for asset in info['assets']:
        name = asset['name']
        require(name in expected and name not in assets, 'Unexpected or duplicate asset')
        if asset['state'] == 'starter':
            continue
        verify(asset, expected[name])
        assets[name] = int(asset['id'])
    return assets


def fetch(asset_id, row, headers, path):
    # Never forward an Authorization header to a CDN or log temporary download URLs.
    host = API
    route = BASE + '/releases/assets/' + str(asset_id)
    for _ in range(5):
        conn = http.client.HTTPSConnection(host, timeout=90)
        try:
            request_headers = {**headers, 'Accept': 'application/octet-stream'} if host == API else {}
            conn.request('GET', route, headers=request_headers)
            response = conn.getresponse()
            if response.status in (301, 302, 303, 307, 308):
                uri = urlsplit(response.getheader('Location', ''))
                require(uri.scheme == 'https' and uri.netloc in CDN, 'Unexpected asset redirect')
                host = uri.netloc
                route = uri.path + ('?' + uri.query if uri.query else '')
                continue
            if response.status != 200:
                raise OSError(f'Download HTTP {response.status}')
            hasher = hashlib.sha256()
            with path.open('xb') as f:
                for block in iter(lambda: response.read(1024 * 1024), b''):
                    require(f.tell() + len(block) <= row['size'], 'Asset exceeds expected size')
                    f.write(block)
                    hasher.update(block)
            require(path.stat().st_size == row['size'] and 'sha256:' + hasher.hexdigest() == row['digest'],
                    'Remote content mismatch for ' + row['name'])
            return
        finally:
            conn.close()
    raise ValueError('Too many CDN redirects')


def download(row, asset_id, directory, headers):
    path = directory / row['name']
    if path.exists():
        require(path.is_file() and not path.is_symlink() and path.stat().st_size == row['size']
                and 'sha256:' + sha(path) == row['digest'], 'Cannot reuse partial download')
        return
    part = directory / (row['name'] + '.part')
    require(not part.exists() and not part.is_symlink(), 'Unexpected download staging file')
    for i in range(4):
        try:
            fetch(asset_id, row, headers, part)
            part.rename(path)
            return
        except (OSError, http.client.HTTPException) as ex:
            if i == 3:
                raise RuntimeError('Download failed for ' + row['name'] + ' (' + type(ex).__name__ + ')') from None
            time.sleep(2**i)
        finally:
            if part.exists():
                part.unlink()


def exercise(directory, catalog):
    require(read(directory / 'catalog.json') == catalog, 'Remote and local manifests differ')
    with tempfile.TemporaryDirectory(prefix='eii-client-') as name:
        work = Path(name)
        (work / 'isolated-test').touch()
        nonce = secrets.token_hex(24)
        env = {k: v for k, v in os.environ.items() if k.upper() in
               {'SYSTEMROOT', 'WINDIR', 'TEMP', 'TMP', 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA'}}
        with mirror(directory, catalog, nonce=nonce) as (origin, hits):
            subprocess.run([str(ROOT / 'out/PrivateSync.exe'), origin], cwd=work, env=env, check=True, timeout=900)
        prefix = '/' + nonce + '/assets/'
        actual = sorted(path.removeprefix(prefix) for path in hits if path.startswith(prefix))
        expected = ['catalog.json', *(item.get('archive', item)['file'] for item in catalog['items'])]
        require(actual == sorted(expected), 'Expected only one transfer per package, preferring ZIPs')
        require(not any(f.suffix.lower() in {'.zip', '.part'} for f in work.rglob('*')),
                'Temporary archive or partial download survived installation')
        target = work / 'Client' / 'mods' / catalog['game']
        require({f.name for f in target.iterdir()} == {r['file'] for r in catalog['items']}, 'Installed set mismatch')
        for item in catalog['items']:
            require(sha(target / item['file']) == item['sha256'], 'Installed hash mismatch')
        print(f"OK  All {len(catalog['items'])} installed hashes match the private draft", flush=True)


def run(draft_id, headers, directory, wait=0):
    require(draft_id > 0, 'Invalid draft ID')
    repo = metadata('', headers)
    require(repo['private'] is True and repo['full_name'] == REPO, 'Expected the private modpack repository')
    catalog = read(ROOT / 'catalog/catalog.json')
    plan = prepare(catalog, ROOT / 'out' / catalog['tag'])
    expected = {row['name']: row for row in plan}
    deadline = time.monotonic() + wait
    done = {}
    while True:
        assets = inventory(draft_id, catalog, expected, headers)
        for name, row in expected.items():
            if name in done or name not in assets:
                continue
            download(row, assets[name], directory, headers)
            done[name] = assets[name]
            print(f"GET {len(done):02}/{len(plan)}  {name}  SHA-256 OK", flush=True)
        if len(done) == len(expected):
            break
        require(time.monotonic() < deadline, 'Incomplete draft')
        time.sleep(8)
    require(inventory(draft_id, catalog, expected, headers) == done, 'Draft changed during verification')
    print(f"OK  {len(done)} private assets, {sum(r['size'] for r in plan):,} bytes", flush=True)
    inherited = published_sources(catalog, headers)
    # GitHub metadata also verifies inherited direct downloads for old installers.
    # The current installer only needs one file per package on the mirror.
    for item in catalog['items']:
        row = item.get('archive', item)
        if row['file'] in inherited:
            download(dict(name=row['file'], size=row['size'], digest='sha256:' + row['sha256']),
                     inherited[row['file']], directory, headers)
    exercise(directory, catalog)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('draft_id', type=int)
    args = parser.parse_args()
    auth = {'User-Agent': 'EnchantressII-private-test', 'Accept': 'application/vnd.github+json',
            'Authorization': 'Bearer ' + os.environ['GH_TOKEN']}
    with tempfile.TemporaryDirectory(prefix='eii-assets-') as tmp:
        run(args.draft_id, auth, Path(tmp))
