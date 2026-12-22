"""Build GitHub Release assets locally. Never writes to the input folders or the network."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CAT = ROOT / "catalog"
GAME = "2.4.2.2"
REPO = "EnchantressII/EnchantressII-Modpack"
BAD = re.compile(r"inform(er|ator)|anti.?sfac|arti.?camera|enemy.?tracker|onslaught.?assist|spot.?chance|clean.?tanks|^_EnchantressII_", re.I)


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


def validate_package_tags(catalog, *, legacy=False):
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
        row['packageTag'] = (old.get('packageTag', previous['tag'])
                             if old is not None and same_package(old, row) else tag)


def sha(path):
    digest = hashlib.sha256()
    with path.open('rb') as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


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


def table(row):
    title = row["title"]
    preview = f'<img src="../{row["preview"]}" width="176" alt="{title}"> | ' if row["camo"] else ''
    if row["camo"]:
        preview = preview.removesuffix(' | ') + f'<br>[Смотреть GIF](../previews/{row["key"]}.gif) | '
    else:
        title = f'[{title}](../previews/{row["key"]}.gif)'
    key = row["key"].lstrip('_').removeprefix("EnchantressII_").removeprefix("Enchantress_")
    key = f'<br>{key}' if title != key else ''
    size = f'{row["size"]/1e6:.3f}' if row["size"] < 100000 else f'{row["size"]/1e6:.2f}'
    version = row['version'] + (' RC' if row['key'] == 'Mirium' and row['version'] in ('3.0.2', '3.0.3') else '')
    return f'| {preview}**{title}**{key} | {row["description"]} | {version} | {size} |'


def can_link(source, row, previous):
    tag = previous.get('tag', '')
    if not re.fullmatch(r'v[0-9]+\.[0-9]+\.[0-9]+', tag) or source.suffix != '.wotmod':
        return False
    expected = ROOT / 'out' / tag / source.name
    if source.absolute() != expected or source.resolve(strict=True) != expected or not source.is_file():
        return False
    return any(same_package(old, row) for old in previous['items'])


def package_table(rows, camo=False):
    heading = '| Превью ' if camo else ''
    lines = [heading + '| Название | Действие | Версия | МБ |', ('|---' if camo else '') + '|---|---|---|---:|']
    return lines + [table(r) for r in sorted(rows, key=lambda r: r['title'])]


def new_ids(tag, rows, previous):
    """Keep additions across rebuilds of a tag, but not across releases."""
    if not previous:
        return []
    known = {item['id'].casefold() for item in previous['items']}
    if previous['tag'] == tag:
        known.difference_update(uid.casefold() for uid in previous.get('newIds', []))
    return [item['id'] for item in rows if item['id'].casefold() not in known]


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
    manifest = dict(schema=1, repo=REPO, tag=args.tag, game=game,
                    newIds=new_ids(args.tag, rows, previous), items=rows)
    validate_package_tags(manifest)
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
    dump(release / "catalog.json", manifest)
    if not args.camo_only:
        dump(lock, manifest)
    checksums = [r['sha256'] + '  ' + r['file'] for r in rows if r['packageTag'] == args.tag]
    checksums.append(sha(release / 'catalog.json') + '  catalog.json')
    (release / 'SHA256SUMS.txt').write_text('\n'.join(checksums) + '\n', encoding='utf-8')
    for camo in (True, False):
        group = [r for r in rows if r['camo'] == camo]
        if not group:
            continue
        name = 'Камуфляжи' if camo else 'Моды'
        lines = [f'# {name} EnchantressII', '',
                 f'WoT EU {game} · Файлов в каталоге {len(group)} · {sum(r["size"] for r in group)/1e6:.2f} МБ', '']
        if camo:
            lines += ['Нажмите «Смотреть GIF», чтобы увидеть эффект. Для применения нужен соответствующий стиль в игре.', '']
            lines += package_table(group, camo=True) + ['']
        else:
            lines += ['Нажмите на название, чтобы открыть наглядный пример работы мода.', '']
            for title in ('Моды', '3D-объекты'):
                section = [r for r in group if (r['group'] == '3D-объекты') == (title == '3D-объекты')]
                lines += [f'## {title} ({len(section)})', ''] + package_table(section) + ['']
        lines += ['Имена файлов и SHA-256 приведены в [манифесте](../catalog/catalog.json).', '']
        (ROOT / 'docs' / ('CAMO.md' if camo else 'MODS.md')).write_text("\n".join(lines), encoding="utf-8")
    print(f"{len(rows)} packages, {sum(r['size'] for r in rows):,} bytes. CRC, IDs, SHA-256, versions and {len(seen)} resource paths checked.")


if __name__ == "__main__":
    cli = argparse.ArgumentParser()
    defaults = read(CAT / "catalog.json") if (CAT / "catalog.json").exists() else {}
    cli.add_argument('--tag', default=defaults.get('tag', 'v0.1.1'))
    cli.add_argument('--game', default=defaults.get('game', GAME), type=game_version, help='Target EU client version')
    cli.add_argument('--source', type=Path, action='append', required=True)
    cli.add_argument('--hardlink', action='store_true', help='Reuse unchanged .wotmod files from the previous local release')
    cli.add_argument('--camo-only', action='store_true')
    cli.add_argument('--refresh', action='store_true', help="Update the reviewed catalog after adding a new release")
    stage(cli.parse_args())
