"""Verify generated updates on loopback. --base is read only, including in verify mode."""
import argparse
import copy
import gzip
import hashlib
from pathlib import Path
import random
import shutil
import struct
import subprocess
import sys
import tempfile
from types import SimpleNamespace
from unittest.mock import patch
import zipfile

from mirror import ROOT, check_requests, mirror, transport
sys.path.insert(0, str(ROOT / 'tools'))
from stage import REPO, dump, read, sha, stage_archives
from delta import generate
import release
import stage


def run(exe, work, mode, old, latest, folder, requested, fault=None, base=None):
    (work / 'isolated-test').touch()
    dump(work / 'previous.json', old)
    if mode == 'verify':
        shutil.copyfile(folder / 'catalog.json', work / 'latest.json')
    with mirror(folder, latest, fault=fault) as (origin, hits):
        subprocess.run([str(exe), origin, mode, str(base)], cwd=work, check=True, timeout=300)
    check_requests(hits, latest, requested)
    if any(p.suffix != '.pkg' for p in (work / 'cache').glob('*') if p.is_file()):
        raise RuntimeError(f'Temporary files left in cache after {mode}')


def verify(args):
    old, latest = read(args.previous), read(args.catalog)
    items = {row['id']: row for row in old['items']}
    changed = [r for r in latest['items'] if r['id'] in items and r['version'] != items[r['id']]['version']]
    patches = [r['delta']['file'] for r in changed]
    if not patches:
        raise ValueError('Expected mod updates with deltas')
    if (old['tag'], latest['tag']) == ('v1.3.8', 'v1.3.9'):
        if (len(old['items']) != 48 or len(latest['items']) != 48 or latest['newIds'] or len(changed) != 24
                or {r['id'] for r in changed} != {i['id'] for i in old['items']
                                                  if i['camo'] or i['key'] == 'EnchantressII_Marks'}):
            raise ValueError('Expected updates for all 23 styles and Marks, no new IDs')
        for row in changed:
            source = items[row['id']]
            info = row['delta']
            if ((info['from'], info['fromSize'], info['fromSha256']) !=
                    (source['version'], source['size'], source['sha256']) or info['tag'] != latest['tag']):
                raise ValueError('Invalid patch origin for ' + row['file'])
    with tempfile.TemporaryDirectory(prefix='eii-check-delta-') as name:
        run(args.exe, Path(name), 'verify', old, latest, args.catalog.parent, patches, base=args.base.resolve(strict=True))
    print(f"OK  {old['tag']} -> {latest['tag']}, {len(patches)} delta-only transfers verified byte for byte,"
          " no full downloads or redundant installer update")
    print(f"    {sum(r['delta']['size'] for r in changed):,} bytes instead of "
          f"{sum(transport(r, latest)[0]['size'] for r in changed):,}")


def fixture(folder, version, large):
    row = dict(id='enchantressii.example', key='EnchantressII_Example',
               version=version, file=f'EnchantressII_Example_{version}.wotmod',
               title='Example', group='Mods', description='Fixture', camo=False, preview='',
               bundled=False, packageTag='v1.3.8')
    path = folder / row['file']
    with zipfile.ZipFile(path, 'w') as archive:
        archive.writestr('meta.xml', f"<root><id>{row['id']}</id><version>{version}</version></root>")
        stable = random.Random(12).randbytes(256 * 1024)
        if large:
            stable += bytes(20_000_000)
        entries = [('res/image.bin', stable), ('res/other.bin', stable[:128]),
                   ('res/settings.txt', version * 1024)]
        for name, body in entries if version == '1.0.0' else reversed(entries):
            archive.writestr(name, body)
    row.update(size=path.stat().st_size, sha256=sha(path))
    stage_archives(folder, [row], row['packageTag'], {})
    return dict(schema=1, repo=REPO, tag=row['packageTag'], game='1.0.0.0', items=[row])


def check_staging(root, old, base, new, info):
    """Same-tag staging, repeat staging and release checksums with fake installer files."""
    catalog = root / 'catalog'
    catalog.mkdir()
    dump(catalog / 'catalog.json', old)
    dump(catalog / 'camo.json', {})
    dump(catalog / 'mods.json', {'EnchantressII_Example': ['1.0.1', 'Example', 'Fixture', 'Mods']})
    folder = root / 'out' / old['tag']
    folder.mkdir(parents=True)
    installers = ['EnchantressII.exe', f"EnchantressII_{old['tag']}.exe"]
    for name in installers:
        (folder / name).write_bytes(b'local test placeholder')
    (folder / 'SHA256SUMS.txt').write_text(''.join(f'{sha(folder / p)}  {p}\n' for p in installers))
    args = SimpleNamespace(game=old['game'], tag=old['tag'], source=[new], delta_base=[base],
                           refresh=True, hardlink=False, camo_only=False)
    with (patch.object(stage, 'ROOT', root), patch.object(stage, 'CAT', catalog),
          patch.object(release, 'ROOT', root), patch.object(release, 'CAT', catalog),
          patch.object(stage, 'media_hashes', return_value={}),
          patch.object(release, 'media_hashes', return_value={})):
        stage.stage(args)
        first = read(catalog / 'catalog.json')
        assert first['items'][0]['delta'] == info
        args.refresh, args.delta_base = False, None
        stage.stage(args)
        assert read(catalog / 'catalog.json') == first
        plan = release.prepare(first, folder)
        assert any(p['name'] == info['file'] and p['digest'] == 'sha256:' + info['sha256'] for p in plan)
        print('OK  Same-tag patch staging, rebuild, checksums and release plan')


def exercise(exe):
    for large in (False, True):
        with tempfile.TemporaryDirectory(prefix='eii-delta-') as name:
            root = Path(name)
            base, new = root / 'old', root / 'new'
            base.mkdir()
            new.mkdir()
            old = fixture(base, '1.0.0', large)
            latest = fixture(new, '1.0.1', large)
            generate(old, latest, [base], new, new)
            prior, current = old['items'][0], latest['items'][0]
            full = transport(current, latest)[0]['file']
            patch = current['delta']['file']
            if not large:
                check_staging(root, old, base, new, current['delta'])
            data = (new / patch).read_bytes()
            decoded = gzip.decompress(data)
            assert decoded.startswith(b'EIIdiff1') and len(data) < 2048

            def scenario(case, mode, expected, *, payload=data, rehash=False):
                work = root / case
                client = work / 'Client'
                mods = client / 'mods' / latest['game']
                mods.mkdir(parents=True)
                (client / 'version.xml').write_text(
                    '<version.xml><version>1.0.0.0</version><meta><realm>EU</realm></meta></version.xml>')
                old_mod = mods / prior['file']
                if case != 'fresh':
                    shutil.copyfile(base / prior['file'], old_mod)
                if case == 'custom':
                    with old_mod.open('r+b') as file:
                        file.seek(400)
                        file.write(b'customized')
                if case == 'duplicate':
                    shutil.copyfile(old_mod, mods / 'duplicate.wotmod')
                before = {p.name: sha(p) for p in mods.iterdir()}
                remote = copy.deepcopy(latest)
                descriptor = remote['items'][0]['delta']
                if rehash:
                    descriptor.update(size=len(payload), sha256=hashlib.sha256(payload).hexdigest())
                if case == 'unsafe':
                    descriptor['file'] = '../other.delta'
                if case == 'wrong-version':
                    descriptor['from'] = '0.9.9'
                if case == 'no-delta':
                    remote['items'][0].pop('delta')
                if mode == 'migrate':
                    remote['game'] = '1.0.0.1'
                    (work / 'next-version.xml').write_text(
                        '<version.xml><version>1.0.0.1</version><meta><realm>EU</realm></meta></version.xml>')
                dump(new / 'catalog.json', remote)

                def serve(handler, name, path):
                    if name == patch and payload is None:
                        handler.send_error(404)
                        return True
                    if name == patch:
                        body = payload
                    elif name == full and mode == 'broken':
                        body = b'broken full download'
                    else:
                        return False
                    handler.send_response(200)
                    handler.send_header('Content-Length', str(len(body)))
                    handler.end_headers()
                    handler.wfile.write(body)
                    return True

                run(exe, work, mode, old, remote, new, expected, serve)
                files = {p.name: sha(p) for p in mods.iterdir()}
                if mode in ('cancel', 'broken'):
                    assert files == before and not list((work / 'cache').glob('*.pkg')), case
                elif mode == 'migrate':
                    assert files == before and sha(mods.parent / remote['game'] / current['file']) == current['sha256']
                else:
                    assert files == {current['file']: current['sha256']}, case
                    backups = {p.name: sha(p) for p in (client / 'EnchantressII_Backups').rglob('*.wotmod')}
                    assert backups == before, case
                print('OK ', case, 'ZIP' if large else 'raw')

            scenario('valid', 'manual', [patch])
            scenario('background', 'auto', [patch])
            scenario('corrupt', 'fallback', [patch, full], payload=data[:-1] + bytes([data[-1] ^ 1]))
            if large:
                continue
            scenario('new game version', 'migrate', [patch])
            scenario('missing', 'fallback', [patch, full], payload=None)
            scenario('cancel', 'cancel', [patch])
            scenario('broken', 'broken', [patch, full], payload=b'invalid')
            scenario('custom', 'fallback', [full])
            for case in ('no-delta', 'fresh', 'duplicate', 'unsafe', 'wrong-version'):
                scenario(case, 'full', [full])
            for case, body in (
                    ('bad-offset', b'EIIdiff1' + struct.pack('<iIi', 100, 0xffffffff, 0)),
                    ('overflow', b'EIIdiff1' + struct.pack('<i', -2**31)),
                    ('truncated', decoded[:-1]),
                    ('wrong-output', decoded[:12] + bytes([decoded[12] ^ 1]) + decoded[13:]),
                    ('extra', decoded + b'extra')):
                scenario(case, 'fallback', [patch, full], payload=gzip.compress(body), rehash=True)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--exe', type=Path, default=ROOT / 'out/DeltaTransfers.exe')
    cli.add_argument('--previous', type=Path)
    cli.add_argument('--catalog', type=Path)
    cli.add_argument('--base', type=Path)
    args = cli.parse_args()
    args.exe = args.exe.resolve(strict=True)
    if any((args.previous, args.catalog, args.base)):
        if not all((args.previous, args.catalog, args.base)):
            cli.error('Specify --previous, --catalog and --base together')
        verify(args)
    else:
        exercise(args.exe)


if __name__ == '__main__':
    main()
