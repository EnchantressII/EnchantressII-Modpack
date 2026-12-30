"""Build GitHub Release assets locally. Never writes to the input folders or the network."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
import shutil
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CAT = ROOT / "catalog"
GAME = "2.4.2.2"
REPO = "EnchantressII/EnchantressII-Modpack"
ARCHIVE_THRESHOLD = 20_000_000
ARCHIVE_FROM = (1, 2, 2)


class PackageExclusions:
    """Check package IDs, file names and paths inside archives without storing the names."""
    # Keep the extra ASCII equivalents accepted by Python's re.IGNORECASE.
    _case_map = str.maketrans('İıſK', 'iisk')
    _prefix = re.compile(r'^_EnchantressII_', re.I)

    def __init__(self, rules):
        self.rules = [(r['length'], r['gap'], r['first'], r['last'], bytes.fromhex(r['sha256']))
                      for r in rules]

    def search(self, text):
        if self._prefix.match(text):
            return True
        value = (text if text.isascii() else text.translate(self._case_map)).lower()
        for size, gap, first, last, digest in self.rules:
            # Only hash candidates with matching edges. An archive can have thousands of entries.
            start = value.find(first)
            while 0 <= start <= len(value) - size:
                end = start + size
                if value[end - 1] == last and hashlib.sha256(value[start:end].encode()).digest() == digest:
                    return True
                # A nonzero gap allows one extra character at the original separator position.
                if gap and end < len(value) and value[end] == last and value[start + gap] != '\n':
                    joined = value[start:start + gap] + value[start + gap + 1:end + 1]
                    if hashlib.sha256(joined.encode()).digest() == digest:
                        return True
                start = value.find(first, start + 1)
        return False


BAD = PackageExclusions(json.loads((ROOT / 'src' / 'exclusions.json').read_text(encoding='utf-8')))


def game_version(value):
    part = r'(?:0|[1-9][0-9]{0,9})'
    if (not isinstance(value, str) or not re.fullmatch(rf'{part}(?:\.{part}){{3}}', value)
            or any(int(v) > 2147483647 for v in value.split('.'))):
        raise argparse.ArgumentTypeError('Expected four canonical EU version numbers in 0..2147483647')
    return value


def tag_version(tag):
    part = r'(?:0|[1-9][0-9]{0,9})'
    if not isinstance(tag, str) or not re.fullmatch(rf'v{part}(?:\.{part}){{2}}', tag):
        raise ValueError(f"Invalid release tag {tag!r}")
    version = tuple(map(int, tag[1:].split('.')))
    if max(version) > 2147483647:
        raise ValueError(f"Invalid release tag {tag!r}")
    return version


def same_package(a, b):
    return all(a[field] == b[field] for field in ('id', 'version', 'file', 'size', 'sha256'))


def media_hashes(row):
    root = ROOT / 'previews'
    key = row['key']
    if not re.fullmatch(r'[A-Za-z0-9_][A-Za-z0-9_-]{0,99}', key):
        raise ValueError(f'Invalid preview key {key!r}')
    def checked(path, limit):
        if path.is_symlink() or not path.is_file() or not 0 < path.stat().st_size <= limit:
            raise ValueError(f'Missing or oversized preview {path}')
        return sha(path)
    hashes = {'gifSha256': checked(root / (key + '.gif'), 12 * 1024 * 1024)}
    if row['group'] != '3D-объекты':
        folder = root if row['camo'] else root / 'mods'
        hashes['pngSha256'] = checked(folder / (key + '.png'), 512 * 1024)
    return hashes


def needs_archive(row, tag):
    return row['size'] > ARCHIVE_THRESHOLD and tag_version(tag) >= ARCHIVE_FROM


def validate_delta(row, tag, current):
    info = row['delta']
    if (not isinstance(info, dict) or set(info) != {'file', 'tag', 'size', 'sha256', 'from', 'fromSize', 'fromSha256'}
            or info['file'] != row['file'] + '.delta'
            or type(info['size']) is not int or not 0 < info['size'] < download_size(row)
            or type(info['fromSize']) is not int or not 0 < info['fromSize'] < 2**31
            or any(not isinstance(info[k], str) or not re.fullmatch('[0-9a-f]{64}', info[k])
                   for k in ('sha256', 'fromSha256'))
            or not isinstance(info['from'], str) or not re.fullmatch(r'[0-9]+\.[0-9]+(?:\.[0-9]+)?', info['from'])
            or tuple(map(int, info['from'].split('.'))) >= tuple(map(int, row['version'].split('.')))
            or not tag_version(tag) <= tag_version(info['tag']) <= current):
        raise ValueError(f"Invalid delta metadata for {row['file']}")


def validate_package_tags(catalog, *, legacy=False, pending=False):
    if catalog.get('repo') != REPO:
        raise ValueError("Unexpected package repository")
    current = tag_version(catalog['tag'])
    ids, files = set(), set()
    for row in catalog['items']:
        uid, name = row['id'].casefold(), row['file'].casefold()
        if not uid or uid in ids or name in files:
            raise ValueError(f"Missing or duplicate package identity {name}")
        if not re.fullmatch(r'[A-Za-z0-9_][A-Za-z0-9_.-]*\.wotmod', row['file']):
            raise ValueError(f"Invalid package filename {name}")
        ids.add(uid)
        files.add(name)
        tag = row.get('packageTag', catalog['tag'] if legacy else None)
        if tag_version(tag) > current:
            raise ValueError(f"Future package tag {tag} for {name}")
        if type(row['size']) is not int or not 0 < row['size'] < 2**31:
            raise ValueError(f"Invalid size for {name}")
        if 'delta' in row:
            validate_delta(row, tag, current)
        if 'archive' not in row:
            if not pending and needs_archive(row, catalog['tag']):
                raise ValueError(f"Missing archive for {name}")
            continue
        arc = row['archive']
        if (not needs_archive(row, catalog['tag']) or not isinstance(arc, dict)
                or set(arc) != {'file', 'size', 'sha256', 'tag'}
                or arc['file'] != row['file'] + '.zip'
                or type(arc['size']) is not int or not 0 < arc['size'] < 2**31
                or arc['size'] > row['size'] + 2_000_000
                or not isinstance(arc['sha256'], str) or not re.fullmatch('[0-9a-f]{64}', arc['sha256'])
                or not max(ARCHIVE_FROM, tag_version(tag)) <= tag_version(arc['tag']) <= current):
            raise ValueError(f"Invalid archive metadata for {name}")


def assign_package_tags(rows, tag, previous):
    current = tag_version(tag)
    prior = {}
    if previous:
        validate_package_tags(previous, legacy=True)
        if tag_version(previous['tag']) > current:
            raise ValueError("Cannot stage a release older than the reviewed catalog")
        prior = {item['id']: item for item in previous['items']}
    for row in rows:
        # Never take an origin from an input row, filename alone or another package's hash.
        old = prior.get(row['id'])
        row.pop('archive', None)
        row.pop('delta', None)
        row['packageTag'] = tag
        if old is not None and same_package(old, row):
            row['packageTag'] = old.get('packageTag', previous['tag'])
            if 'archive' in old:
                row['archive'] = old['archive'].copy()
            if 'delta' in old:
                row['delta'] = old['delta'].copy()


def stream_sha(stream):
    digest = hashlib.sha256()
    for chunk in iter(lambda: stream.read(1024 * 1024), b''):
        digest.update(chunk)
    return digest.hexdigest()


def verify_delta(path, info):
    if (path.is_symlink() or not path.is_file() or path.stat().st_size != info['size']
            or sha(path) != info['sha256']):
        raise ValueError(f"Delta size or SHA-256 mismatch: {path}")


def stage_deltas(release, manifest, previous, bases):
    if bases:
        from delta import generate
        generate(previous, manifest, bases, release, release)
    selected = [r['delta'] for r in manifest['items'] if 'delta' in r]
    extra = {p.name for p in release.glob('*.delta')} - {d['file'] for d in selected}
    if extra:
        raise ValueError(f'Unexpected delta files {extra}')
    for info in selected:
        dest = release / info['file']
        if not dest.exists() and not dest.is_symlink():
            origin = release.parent / previous['tag'] / dest.name
            if not origin.is_file():
                origin = release.parent / info['tag'] / dest.name
            verify_delta(origin, info)
            shutil.copyfile(origin, dest)
        verify_delta(dest, info)


def sha(path):
    with path.open('rb') as f:
        return stream_sha(f)


def verify_archive(path, row):
    """Verify both layers without extracting any filesystem paths from the ZIP."""
    arc = row['archive']
    if (path.is_symlink() or not path.is_file() or path.stat().st_size != arc['size']
            or sha(path) != arc['sha256']):
        raise ValueError(f"Archive size or SHA-256 mismatch: {path}")
    with zipfile.ZipFile(path) as z:
        entry, = z.infolist()
        if (entry.orig_filename != row['file'] or entry.compress_type != zipfile.ZIP_DEFLATED
                or entry.flag_bits or entry.external_attr != 0x20 or entry.file_size != row['size']
                or entry.header_offset or entry.extra or entry.comment or z.comment):
            raise ValueError(f"Invalid archive entry: {path}")
        with z.open(entry) as stream:
            if stream_sha(stream) != row['sha256'] or stream.tell() != row['size']:
                raise ValueError(f"Unpacked size or SHA-256 mismatch: {path}")


def write_archive(source, path, level=6):
    # ZipFile.open with a name uses the ZIP epoch, independent of the source's mtime.
    with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED, compresslevel=level, allowZip64=False) as z:
        with source.open('rb') as src, z.open(source.name, 'w') as dst:
            shutil.copyfileobj(src, dst, 1024 * 1024)
        entry = z.getinfo(source.name)
        entry.create_system = 0
        entry.external_attr = 0x20


def stage_archives(release, rows, tag, previous, hardlink=False):
    """Keep immutable ZIP origins independent of the raw files used by older installers."""
    selected = [row for row in rows if needs_archive(row, tag)]
    extra = {p.name for p in release.glob('*.zip')} - {r['file'] + '.zip' for r in selected}
    if extra:
        raise ValueError(f"Unexpected archives, use a fresh tag {extra}")

    def prepare(row):
        dest = release / (row['file'] + '.zip')
        if dest.is_symlink():
            raise ValueError(f"Unexpected symbolic link {dest}")
        prior = row.get('archive')
        if prior and dest.exists():
            verify_archive(dest, row)
            return
        origin = None
        if prior:
            for source_tag in (previous['tag'], prior['tag']):
                candidate = release.parent / source_tag / dest.name
                if candidate.is_file() and candidate.resolve() == candidate.absolute():
                    origin = candidate
                    break
        if origin and hardlink:
            verify_archive(origin, row)
            dest.hardlink_to(origin)
            return
        with tempfile.NamedTemporaryFile(dir=release, suffix='.part', delete=False) as stream:
            tmp = Path(stream.name)
        try:
            if origin:
                shutil.copyfile(origin, tmp)
            else:
                # On a fresh checkout the exact previous ZIP can be rebuilt from the package.
                # Previously published archives must remain byte-identical.
                level = 9 if tag_version(prior['tag'] if prior else tag) >= (1, 3, 9) else 6
                write_archive(release / row['file'], tmp, level)
            arc = prior or dict(file=dest.name, tag=tag, size=tmp.stat().st_size, sha256=sha(tmp))
            verify_archive(tmp, dict(row, archive=arc))
            if dest.exists() and sha(dest) != arc['sha256']:
                raise ValueError(f"Conflicting staged archive: {dest}")
            tmp.replace(dest)
            row['archive'] = arc
        finally:
            tmp.unlink(missing_ok=True)

    with ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(prepare, sorted(selected, key=lambda row: -row['size'])))


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def dump(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def inspect(path, key, title, description, group, seen):
    camo = group == "Камуфляжи"
    with zipfile.ZipFile(path) as z:
        meta = ET.fromstring(z.read('meta.xml'))
        uid = meta.findtext('id', '').strip()
        version = meta.findtext('version', '').strip()
        prefix = "__EnchantressII_Camouflage_" + key if camo else key
        if not re.fullmatch(r'\d+\.\d+(?:\.\d+)?', version) or path.name != f"{prefix}_{version}.wotmod":
            raise ValueError(f"{path.name} vs meta.xml {version}")
        if (not uid or BAD.search(uid) or BAD.search(path.name)
                or uid.casefold() in {'enchantressii.maneuvers', 'enchantressii.local_camouflage', 'enchantressii.battlechatfocus'}
                or key.casefold() in {'enchantressii_maneuvers', '__enchantressii_localcamouflage', 'enchantressii_battlechatfocus'}):
            raise ValueError(path.name)
        for entry in z.infolist():
            name = entry.filename.replace("\\", "/").lower()
            if entry.is_dir() or name == 'meta.xml':
                continue
            if (not name.startswith(('res/', 'licenses/')) or '..' in name.split('/') or BAD.search(name)
                or name.endswith(('.exe', '.bat', '.cmd', '.ps1', '.dll', '.vbs'))):
                raise ValueError((path, name))
            if name in seen:
                raise ValueError(f"Duplicate {name} in {path.name} and {seen[name]}")
            seen[name] = path.name
        if z.testzip() is not None:
            raise ValueError(f"CRC {path}")
        preview = ''
        if camo:
            image, = [n for n in z.namelist() if re.fullmatch(r'res/gui/maps/icons/enchantressii/effects_[^/]+\.png', n)]
            preview = f"previews/{key}.png"
            # Keep reviewed flat covers. A newly discovered style starts with its panel art.
            if not (ROOT / preview).exists():
                (ROOT / preview).write_bytes(z.read(image))
    return dict(id=uid, key=key, title=title, description=description, group=group, camo=camo,
                file=path.name, version=version, size=path.stat().st_size, sha256=sha(path),
                preview=preview, bundled=False)


def download_size(row):
    return row.get('archive', row)['size']


def megabytes(size):
    return f'{size/1e6:.3f}' if size < 100000 else f'{size/1e6:.2f}'


def table(row, english=False):
    title = row["title"]
    gif = f'../previews/{row["key"]}.gif'
    preview = ''
    if row["camo"]:
        label = 'View GIF' if english else 'Смотреть GIF'
        preview = f'<img src="../{row["preview"]}" width="176" alt="{title}"><br>[{label}]({gif}) | '
    else:
        title = f'[{title}]({gif})'
    key = row["key"].lstrip('_').removeprefix("EnchantressII_").removeprefix("Enchantress_")
    key = f'<br>{key}' if title != key else ''
    size = megabytes(row["size"])
    download = megabytes(download_size(row))
    version = row['version'] + (' RC' if row['key'] == 'Mirium' and row['version'] in ('3.0.2', '3.0.3') else '')
    return f'| {preview}**{title}**{key} | {row["description"]} | {version} | {download} | {size} |'


def can_link(source, row, previous):
    tag = previous.get('tag', '')
    if not re.fullmatch(r'v[0-9]+\.[0-9]+\.[0-9]+', tag) or source.suffix != '.wotmod':
        return False
    expected = ROOT / 'out' / tag / source.name
    if source.absolute() != expected or source.resolve(strict=True) != expected or not source.is_file():
        return False
    return any(same_package(old, row) for old in previous['items'])


def package_table(rows, camo=False, english=False):
    preview = '| Preview ' if english else '| Превью '
    columns = ('| Name | Effect | Version | Download, MB | On disk, MB |' if english else
               '| Название | Действие | Версия | Загрузка, МБ | На диске, МБ |')
    lines = [(preview if camo else '') + columns,
             ('|---' if camo else '') + '|---|---|---|---:|---:|']
    return lines + [table(r, english) for r in sorted(rows, key=lambda r: r['title'])]


def new_ids(tag, rows, previous):
    """Keep additions across rebuilds of a tag, but not across releases."""
    if not previous:
        return []
    known = {item['id'].casefold() for item in previous['items']}
    if previous['tag'] == tag:
        known.difference_update(uid.casefold() for uid in previous.get('newIds', []))
    return [item['id'] for item in rows if item['id'].casefold() not in known]


def installer_checksums(release, tag):
    """Reuse only an intact, already checksummed installer pair for a catalog refresh."""
    names = (f'EnchantressII_{tag}.exe', 'EnchantressII.exe')
    if not any((release / name).exists() for name in names):
        return []
    previous = (release / 'SHA256SUMS.txt').read_text(encoding='ascii').splitlines()
    result = []
    for name in names:
        path = release / name
        if not path.is_file() or path.is_symlink() or not path.stat().st_size:
            raise ValueError(f'Invalid installer {name}')
        line = sha(path) + '  ' + name
        if previous.count(line) != 1 or (result and line[:64] != result[0][:64]):
            raise ValueError(f'Installer changed before catalog refresh: {name}')
        result.append(line)
    return result


def stage(args):
    tag_version(args.tag)
    game = game_version(args.game)
    release = ROOT / "out" / args.tag
    if release.resolve() != release:
        raise ValueError(f"Unexpected release path {release}")
    release.mkdir(exist_ok=True, parents=True)
    (ROOT / 'previews').mkdir(exist_ok=True)
    (ROOT / 'docs').mkdir(exist_ok=True)
    titles = read(CAT / "camo.json")
    rows, seen = [], {}
    sources = {}
    for key, (title, description) in titles.items():
        name = f"__EnchantressII_Camouflage_{key}_"
        paths = []
        for source in args.source:
            for path in source.glob(name + '*.wotmod'):
                ver = path.stem[len(name):]
                if re.fullmatch(r'\d+\.\d+\.\d+', ver):
                    paths.append((tuple(map(int, ver.split('.'))), path))
        if not paths:
            raise FileNotFoundError(name)
        file = max(paths, key=lambda x: x[0])[1]
        rows.append(inspect(file, key, title, description, "Камуфляжи", seen))
        sources[file.name] = file
    if not args.camo_only:
        for key, (version, title, description, group) in read(CAT / "mods.json").items():
            filename = f"{key}_{version}.wotmod"
            path = next((p / filename for p in args.source if (p / filename).is_file()), None)
            if path is None:
                raise FileNotFoundError(filename)
            rows.append(inspect(path, key, title, description, group, seen))
            sources[filename] = path
    lock = CAT / "catalog.json"
    previous = read(lock) if lock.exists() else {}
    assign_package_tags(rows, args.tag, previous)
    if tag_version(args.tag) >= (1, 2, 9):
        for row in rows:
            row.update(media_hashes(row))
    manifest = dict(schema=1, repo=REPO, tag=args.tag, game=game,
                    newIds=new_ids(args.tag, rows, previous), items=rows)
    if getattr(args, 'keep_news', False):
        def packages(items):
            return [{k: v for k, v in row.items() if k not in ('gifSha256', 'pngSha256')} for row in items]
        if not previous or packages(previous['items']) != packages(rows) or previous['game'] != game:
            raise ValueError('--keep-news requires an installer-only release')
        manifest['newIds'] = previous.get('newIds', [])
    validate_package_tags(manifest, pending=True)
    if previous:
        for old in previous['items']:
            for new in rows:
                if new['key'] == old['key']:
                    if old['id'] != new['id'] or tuple(map(int,new['version'].split('.'))) < tuple(map(int,old['version'].split('.'))):
                        raise ValueError(f"ID or downgrade {new['file']}")
                    if new['version'] == old['version'] and old['sha256'] != new['sha256']:
                        raise ValueError(f"Content changed without version bump {new['file']}")
    if not args.camo_only and not args.refresh and previous != manifest:
        raise ValueError("Catalog changed, review before --refresh")
    keep = installer_checksums(release, args.tag) if previous.get('tag') == args.tag and not args.camo_only else []
    extra = {p.name for p in release.glob('*.wotmod')} - sources.keys()
    if extra:
        raise ValueError(f"Unexpected assets, use a fresh tag {extra}")
    for row in rows:
        dst = release / row["file"]
        if dst.is_symlink():
            raise ValueError(f"Unexpected symbolic link {dst}")
        if not dst.exists():
            source = sources[row["file"]]
            if args.hardlink and can_link(source, row, previous):
                dst.hardlink_to(source)
            else:
                shutil.copyfile(source, dst)
        if sha(dst) != row['sha256']:
            raise ValueError(f"Invalid staged asset {dst}")
    stage_archives(release, rows, args.tag, previous, args.hardlink)
    stage_deltas(release, manifest, previous, getattr(args, 'delta_base', None))
    validate_package_tags(manifest)
    dump(release / "catalog.json", manifest)
    if not args.camo_only:
        dump(lock, manifest)
    checksums = [r['sha256'] + '  ' + r['file'] for r in rows if r['packageTag'] == args.tag]
    checksums.extend(r['archive']['sha256'] + '  ' + r['archive']['file']
                     for r in rows if r.get('archive', {}).get('tag') == args.tag)
    checksums.extend(r['delta']['sha256'] + '  ' + r['delta']['file']
                     for r in rows if r.get('delta', {}).get('tag') == args.tag)
    checksums.append(sha(release / 'catalog.json') + '  catalog.json')
    checksums.extend(keep)
    (release / 'SHA256SUMS.txt').write_text('\n'.join(checksums) + '\n', encoding='utf-8')
    write_docs(rows, game)
    print(f"{len(rows)} packages, {sum(r['size'] for r in rows):,} bytes. CRC, IDs, SHA-256, versions and {len(seen)} resource paths checked.")
    if any('archive' in r for r in rows):
        print(f"{sum('archive' in r for r in rows)} ZIP archives, "
              f"{sum(map(download_size, rows)):,} download bytes including small packages.")


def write_docs(rows, game):
    # Translate copies only. Never change the rows used to build the installer catalog.
    source = ROOT / 'docs' / 'packages.en.json'
    translations = read(source) if source.exists() else {}
    translated = []
    for row in rows:
        title, description = translations.get(row['key'], (row['title'], row['description']))
        translated.append(dict(row, title=title, description=description))
    write_package_pages(rows, game, english=False)
    write_package_pages(translated, game, english=True)


def write_package_pages(rows, game, english):
    for camo in (True, False):
        group = [r for r in rows if r['camo'] == camo]
        if not group:
            continue
        page = 'CAMO' if camo else 'MODS'
        download = megabytes(sum(map(download_size, group)))
        installed = megabytes(sum(r['size'] for r in group))
        if english:
            title = 'EnchantressII camouflages' if camo else 'EnchantressII mods'
            languages = f'[Русский]({page}.md) · **English**'
            summary = f'WoT EU {game} · {len(group)} files · Download {download} MB · On disk {installed} MB'
            help_text = ('Select **View GIF** to see the effect. You need the matching style in the game to use it.'
                         if camo else 'Select a name to preview how the mod or 3D attachment works.')
            sections = ('Mods', '3D attachments')
            footer = 'See the [manifest](../catalog/catalog.json) for file names and SHA-256 checksums.'
        else:
            title = 'Камуфляжи EnchantressII' if camo else 'Моды EnchantressII'
            languages = f'**Русский** · [English]({page}.en.md)'
            summary = f'WoT EU {game} · Файлов в каталоге {len(group)} · Загрузка {download} МБ · На диске {installed} МБ'
            help_text = ('Нажмите «Смотреть GIF», чтобы увидеть эффект. Для применения нужен соответствующий стиль в игре.'
                         if camo else 'Нажмите на название, чтобы открыть наглядный пример работы мода.')
            sections = ('Моды', '3D-объекты')
            footer = 'Имена файлов и SHA-256 приведены в [манифесте](../catalog/catalog.json).'
        lines = [f'# {title}', '', languages, '', summary, '', help_text, '']
        if camo:
            lines += package_table(group, camo=True, english=english) + ['']
        else:
            for objects, heading in zip((False, True), sections):
                section = [r for r in group if (r['group'] == '3D-объекты') == objects]
                lines += [f'## {heading} ({len(section)})', ''] + package_table(section, english=english) + ['']
        lines += [footer, '']
        filename = page + ('.en.md' if english else '.md')
        (ROOT / 'docs' / filename).write_text("\n".join(lines), encoding="utf-8")


if __name__ == "__main__":
    cli = argparse.ArgumentParser()
    defaults = read(CAT / "catalog.json") if (CAT / "catalog.json").exists() else {}
    cli.add_argument('--tag', default=defaults.get('tag', 'v0.1.1'))
    cli.add_argument('--game', default=defaults.get('game', GAME), type=game_version, help='Target EU client version')
    cli.add_argument('--source', type=Path, action='append', required=True)
    cli.add_argument('--delta-base', type=Path, action='append', help='Older public packages matching the reviewed catalog')
    cli.add_argument('--hardlink', action='store_true', help='Reuse unchanged .wotmod files from the previous local release')
    cli.add_argument('--camo-only', action='store_true')
    cli.add_argument('--keep-news', action='store_true', help='Carry the last announcements into an installer-only patch')
    cli.add_argument('--refresh', action='store_true', help="Update the reviewed catalog after adding a new release")
    stage(cli.parse_args())
