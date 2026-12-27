"""Generate optional public .wotmod deltas. Only read the two named catalog snapshots."""
import argparse
import gzip
import hashlib
import mmap
from pathlib import Path
import struct
import tempfile
import xml.etree.ElementTree as ET
import zipfile


def members(path, row, data):
    if len(data) != row['size'] or hashlib.sha256(data).hexdigest() != row['sha256']:
        raise ValueError(f'Package does not match the catalog: {path}')
    with zipfile.ZipFile(path) as archive:
        meta = ET.fromstring(archive.read("meta.xml"))
        if (meta.findtext("id", "").strip(), meta.findtext("version", "").strip()) != (row['id'], row['version']):
            raise ValueError(f'Wrong package identity: {path}')
        result = {}
        for entry in sorted(archive.infolist(), key=lambda e: e.header_offset):
            header = entry.header_offset
            name, extra = struct.unpack_from('<HH', data, header + 26)
            start = header + 30 + name + extra
            if entry.filename in result or start + entry.compress_size > archive.start_dir:
                raise ValueError(f'Ambiguous ZIP member: {path}')
            result[entry.filename] = (header, start, entry.compress_size, entry.CRC)
        return result


def spans(original, previous, target, current):
    """Find unchanged raw ZIP members even if the package order or timestamps changed."""
    run = None
    for name, (header, start, size, crc) in current.items():
        old = previous.get(name)
        if not old or old[2:] != (size, crc):
            continue
        old_header, offset = old[:2]
        if original[old_header:offset] == target[header:start]:
            size += start - header
            offset, start = old_header, header
        if size < 32:
            continue
        # A CRC match only identifies a candidate. Verify every copied byte, including
        # compressed members that have the same CRC but different encodings.
        if any(original[offset+i:offset+min(size, i+2**20)] != target[start+i:start+min(size, i+2**20)]
               for i in range(0, size, 2**20)):
            continue
        if run and run[0] + run[2] == start and run[1] + run[2] == offset:
            run = run[0], run[1], run[2] + size
        else:
            if run:
                yield run
            run = start, offset, size
    if run:
        yield run


def encode(output, original, previous, target, current):
    # Gzip stream: 8-byte magic, then signed LE32 lengths. Negative = literal,
    # positive = copy from following LE32 source offset. End with a zero length.
    cursor = copied = commands = 0
    with gzip.GzipFile(filename='', fileobj=output, mode='wb', compresslevel=9, mtime=0) as data:
        data.write(b'EIIdiff1')

        def literal(end):
            if end > cursor:
                data.write(struct.pack('<i', cursor - end))
                for pos in range(cursor, end, 2**20):
                    data.write(target[pos:min(end, pos + 2**20)])
                return 1
            return 0

        for start, offset, size in spans(original, previous, target, current):
            commands += literal(start) + 1
            data.write(struct.pack('<iI', size, offset))
            cursor = start + size
            copied += size
        commands += literal(len(target))
        data.write(struct.pack('<i', 0))
    return copied > 0 and commands <= 131072


def create(base, old, packages, row, output, tag):
    """Write only a smaller patch. The full transport remains available to every installer."""
    source, target = base / old['file'], packages / row['file']
    if source.is_symlink() or target.is_symlink():
        raise ValueError('Unexpected symbolic link')
    dest = output / (row['file'] + '.delta')
    with tempfile.NamedTemporaryFile(dir=output, suffix='.part', delete=False) as stream:
        temporary = Path(stream.name)
    try:
        with (source.open('rb') as a, target.open('rb') as b,
              mmap.mmap(a.fileno(), 0, access=mmap.ACCESS_READ) as original,
              mmap.mmap(b.fileno(), 0, access=mmap.ACCESS_READ) as current,
              temporary.open('wb') as stream):
            useful = encode(stream, original, members(source, old, original), current, members(target, row, current))
        size = temporary.stat().st_size
        if not useful or size >= row.get('archive', row)['size']:
            return
        from stage import sha
        digest = sha(temporary)
        if dest.exists() or dest.is_symlink():
            if dest.is_symlink() or sha(dest) != digest:
                raise ValueError(f'Conflicting delta: {dest}')
        else:
            temporary.rename(dest)
        row['delta'] = {'from': old['version'], 'fromSize': old['size'], 'fromSha256': old['sha256'],
                        'file': dest.name, 'tag': tag, 'size': size, 'sha256': digest}
    finally:
        temporary.unlink(missing_ok=True)


def generate(previous, catalog, bases, packages, output):
    from stage import BAD, tag_version, validate_package_tags
    validate_package_tags(previous, legacy=True)
    validate_package_tags(catalog)
    if tag_version(previous['tag']) > tag_version(catalog['tag']):
        raise ValueError('Unexpected release order')
    prior = {row['id']: row for row in previous['items']}
    for row in catalog['items']:
        old = prior.get(row['id'])
        if not old or old['version'] == row['version']:
            continue
        if (tuple(map(int, row['version'].split('.'))) <= tuple(map(int, old['version'].split('.')))
                or old['key'] != row['key'] or any(BAD.search(r['file']) or BAD.search(r['id'])
                or r.get('restricted') or r.get('bundled') for r in (old, row))):
            raise ValueError(f"Expected a newer public package: {row['file']}")
        base = next((p for p in bases if (p / old['file']).is_file()), None)
        if not base:
            raise FileNotFoundError(old['file'])
        row.pop('delta', None)
        create(base, old, packages, row, output, catalog['tag'])
    validate_package_tags(catalog)


def main():
    from stage import dump, read, sha
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--previous', required=True, type=Path)
    cli.add_argument('--catalog', required=True, type=Path)
    cli.add_argument('--base', required=True, action='append', type=Path)
    cli.add_argument('--packages', required=True, type=Path)
    cli.add_argument('--output', required=True, type=Path)
    args = cli.parse_args()
    args.output.mkdir(exist_ok=True, parents=True)
    if any(args.output.iterdir()):
        raise ValueError('Use an empty output directory')
    catalog = read(args.catalog)
    generate(read(args.previous), catalog, args.base, args.packages, args.output)
    manifest = args.output / 'catalog.json'
    dump(manifest, catalog)
    patches = sorted(args.output.glob('*.wotmod.delta'))
    (args.output / 'DELTA-SHA256SUMS.txt').write_text(
        ''.join(f'{sha(p)}  {p.name}\n' for p in [manifest, *patches]), encoding='ascii')
    print(f'{len(patches)} patches, {sum(p.stat().st_size for p in patches):,} bytes')


if __name__ == '__main__':
    main()
