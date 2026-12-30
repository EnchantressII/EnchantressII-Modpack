"""Exercise the actual staging pipeline in a temporary project, with no network or client."""
import os
from pathlib import Path
import shutil
import sys
import tempfile
from types import SimpleNamespace
from unittest.mock import patch
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import stage


def fixture(source, key, size):
    """Make a stored .wotmod exactly the requested number of bytes long."""
    path = source / f'{key}_1.0.0.wotmod'
    meta = f'<root><id>enchantressii.{key}</id><version>1.0.0</version></root>'

    def write(length):
        with zipfile.ZipFile(path, 'w') as package:
            package.writestr('meta.xml', meta)
            package.writestr(f'res/{key}.bin', b'x' * length)

    write(0)
    write(size - path.stat().st_size)
    assert path.stat().st_size == size


def rejected(operation, *args):
    try:
        operation(*args)
    except ValueError:
        return
    raise AssertionError(f'Unexpected success: {operation.__name__}')


def check(root):
    rules = stage.PackageExclusions([{
        'length': 13, 'gap': 7, 'first': 'c', 'last': 'e',
        'sha256': 'f69726dcfedf4e0c5c5f70c4e166ede5500db0ec13a68ee4ea4682ee7352efcb',
    }])
    for text in ('prefixcatalogsamplev2', 'Catalog_Sample', 'res/gui/CATALOG-SAMPLE.bin',
                 'catalog.sample', '_EnchantressII_Example'):
        assert rules.search(text), text
    for text in ('catalogsimple', 'catalog__sample', 'catalog\nsample', '__EnchantressII_Example'):
        assert not rules.search(text), text

    source = root / 'source'
    source.mkdir()
    stage.CAT.mkdir()
    keys = ('Below', 'Exact', 'Above')
    for key, size in zip(keys, (19_999_999, 20_000_000, 20_000_001)):
        fixture(source, key, size)
    stage.dump(stage.CAT / 'camo.json', {})
    stage.dump(stage.CAT / 'mods.json', {k: ['1.0.0', k, 'Fixture', 'Mods'] for k in keys})

    def build(tag, src, refresh=True):
        stage.stage(SimpleNamespace(tag=tag, game=stage.GAME, source=[src], refresh=refresh,
                                    hardlink=True, camo_only=False))
        folder = root / 'out' / tag
        manifest = stage.read(folder / 'catalog.json')
        assert manifest == stage.read(stage.CAT / 'catalog.json')
        checksums = (folder / 'SHA256SUMS.txt').read_text('ascii').splitlines()
        return folder, manifest, {line.split('  ')[1] for line in checksums}

    before, legacy, _ = build('v1.2.1', source)
    assert not any(before.glob('*.zip')) and all('archive' not in row for row in legacy['items'])
    assert build('v1.2.1', source, False)[1] == legacy
    after, current, files = build('v1.2.2', before)
    small, exact, large = current['items']
    assert 'archive' not in small and 'archive' not in exact
    arc = large['archive']
    assert arc['file'] == large['file'] + '.zip' and arc['tag'] == 'v1.2.2'
    assert large['packageTag'] == legacy['tag'] and files == {'catalog.json', arc['file']}
    archive = after / arc['file']
    assert 0 < arc['size'] < large['size']
    with zipfile.ZipFile(archive) as z:
        entry, = z.infolist()
        assert entry.date_time == (1980, 1, 1, 0, 0, 0)
        assert entry.filename == large['file'] and entry.compress_type == zipfile.ZIP_DEFLATED
        assert entry.flag_bits == 0 and entry.create_system == 0 and entry.external_attr == 0x20
    print('OK  Raw legacy release, exact 20 MB boundary, single-entry ZIP and incremental checksums')

    with patch.object(stage, 'write_archive', side_effect=AssertionError('unnecessary recompression')):
        assert build('v1.2.2', before, False)[1] == current
        newer, copied, files = build('v1.2.3', after)
        assert copied == dict(current, tag='v1.2.3') and files == {'catalog.json'}
        assert (newer / arc['file']).samefile(archive)
    # A clean checkout with no previous ZIP must be able to reproduce the pinned bytes.
    clean = root / 'fresh' / 'v1.2.4'
    clean.mkdir(parents=True)
    raw = clean / large['file']
    shutil.copyfile(after / large['file'], raw)
    os.utime(raw, (1_000_000_000, 1_000_000_000))
    stage.stage_archives(clean, [large], clean.name, copied)
    assert (clean / arc['file']).read_bytes() == archive.read_bytes()
    print('OK  Pinned bytes on rebuild, cross-release hard link, reproducible clean build')

    for bad in (None, {}, dict(arc, tag='v1.2.1'), dict(arc, tag='v1.2.3'), dict(arc, size=True),
                dict(arc, size=0), dict(arc, size=22_000_002), dict(arc, file='../' + arc['file']),
                dict(arc, sha256='g' * 64), dict(arc, url='invalid')):
        rejected(stage.validate_package_tags, dict(current, items=[dict(large, archive=bad)]))
    rejected(stage.validate_package_tags, dict(current, items=legacy['items']))
    rejected(stage.validate_package_tags, dict(current, items=[dict(large, size=20_000_000)]))
    rejected(stage.verify_archive, archive, dict(large, sha256='0' * 64))
    rejected(stage.verify_archive, archive, dict(large, archive=dict(arc, sha256='0' * 64)))
    broken = clean / arc['file']
    with zipfile.ZipFile(broken, 'a') as z:
        z.writestr('../extra', 'extra')
    altered = dict(arc, sha256=stage.sha(broken), size=broken.stat().st_size)
    rejected(stage.verify_archive, broken, dict(large, archive=altered))
    broken.unlink()
    rejected(stage.stage_archives, clean, [dict(large, sha256='0' * 64)], clean.name, copied)
    assert not broken.exists() and not list(clean.glob('*.part'))
    assert stage.sha(archive) == arc['sha256']
    print('OK  Invalid metadata, inner and outer hashes, extra member, failure cleanup')


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='eii-stage-') as name:
        root = Path(name).resolve()
        with patch.object(stage, 'ROOT', root), patch.object(stage, 'CAT', root / 'catalog'):
            check(root)
