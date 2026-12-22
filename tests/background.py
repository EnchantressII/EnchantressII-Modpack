"""Run notification, auto-update and WPF integration checks without touching Windows user settings."""
import json
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path
from mirror import ROOT, mirror, check_requests


def exercise(work):
    home = work / 'sandbox'
    client = home / 'Client'
    exe = work / 'Background.exe'
    shutil.copyfile(ROOT / 'out' / exe.name, exe)
    (work / 'isolated-test').touch()
    local = ROOT / 'catalog/catalog.json'
    cat = json.loads(local.read_bytes())
    original = work / cat['tag']
    original.mkdir()
    shutil.copyfile(local, original / 'catalog.json')
    target = client / 'mods' / cat['game']
    target.mkdir(parents=True)
    (client / 'version.xml').write_text(
        f"<version.xml><version>v.{cat['game']} #1018</version><meta><realm>EU</realm></meta></version.xml>")
    row = next(i for i in cat['items'] if i['key'] == 'Enchantress_Settings')
    with zipfile.ZipFile(target / 'Enchantress_Settings_2.0.1.wotmod', 'x') as old:
        old.writestr('meta.xml', f"<root><id>{row['id']}</id><version>2.0.1</version></root>")
        old.writestr('res/fixture.txt', 'older')
    shutil.copyfile(ROOT / 'out' / cat['tag'] / row['file'], work / row['file'])
    extra = dict(row, key='EnchantressII_Example', id='enchantressii.example', title='Тест',
                 file='EnchantressII_Example_2.0.2.wotmod', packageTag='v1.2.3')
    remote = dict(cat, tag='v1.2.3', items=cat['items'] + [extra])
    (work / 'catalog.json').write_text(json.dumps(remote), encoding='utf-8')

    def fault(handler, name, path):
        if name == 'catalog.json' and (work / 'outage').is_file():
            handler.send_error(503)
            return True
        return False

    with mirror(work, remote, fault=fault) as (origin, hits):
        subprocess.run([str(exe), origin], cwd=work, timeout=60, check=True)
    check_requests(hits, remote, [row['file']], catalog_requests=9)
    assert [f.name for f in target.iterdir()] == [row['file']]
    print("OK  Nine catalog checks, one selected package, no previews or unrelated downloads")
    for size in (960, 1136):
        shutil.copyfile(work / f'updates-{size}.png', ROOT / 'out' / f'updates-local-{size}.png')


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='eii-background-') as name:
        exercise(Path(name))
