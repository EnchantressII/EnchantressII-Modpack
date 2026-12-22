from pathlib import Path
from hashlib import sha256
import argparse
import json
from html import escape
import os
import re
import subprocess


def version_parts(value):
    if not isinstance(value, str) or not re.fullmatch(r'[0-9]{1,10}(?:\.[0-9]{1,10}){1,3}', value):
        raise ValueError('Ожидается номер версии из двух, трёх или четырёх чисел.')
    parts = tuple(map(int, value.split('.')))
    if max(parts) > 2147483647:
        raise ValueError('Слишком большое число в номере версии.')
    return parts


def inventory_map(pairs):
    # Keep the highest installed version, including repeated or mixed-case IDs.
    result = {}
    for package_id, value in pairs:
        key = package_id.casefold()
        parts = version_parts(value)
        if not key:
            raise ValueError('Пустой ID пакета.')
        if key not in result or parts > version_parts(result[key]):
            result[key] = value
    return result


parser = argparse.ArgumentParser(description='Локальный обзор модпака.')
parser.add_argument('--inventory', type=Path, metavar='FILE', help='JSON со списком установленных пакетов {id: "version"}')
args = parser.parse_args()
installed = None
if args.inventory is not None:
    try:
        installed = json.loads(args.inventory.read_bytes(), object_pairs_hook=inventory_map)
        if not isinstance(installed, dict):
            raise ValueError('Ожидается JSON-объект с ID и версиями пакетов.')
    except (OSError, ValueError) as error:
        parser.error(str(error))

os.chdir(Path(__file__).resolve().parents[1])
c=json.loads(Path("catalog/catalog.json").read_bytes())
baseline=subprocess.check_output(['git', 'show', 'v1.0.2:catalog/catalog.json'])
old={i['key']:i['version'] for i in json.loads(baseline)['items']}
updates = {}
if installed is not None:
    for row in c['items']:
        current = installed.get(row['id'].casefold())
        if current is not None and version_parts(current) < version_parts(row['version']):
            updates[row['id']] = current


def tile(i):
    key=i["key"]
    title,description,version=[escape(i[k]) for k in ("title","description","version")]
    cat="Камуфляжи" if i["camo"] else "3D-объекты" if i['group']=="3D-объекты" else "Моды"
    poster=Path('previews')/('' if i['camo'] else 'mods')/(key+'.png')
    artwork='<span>3D</span>'
    if poster.is_file() or i['camo']:
        revision=sha256(poster.read_bytes()).hexdigest()[:12]
        artwork=f'<img src="../{poster.as_posix()}?v={revision}" alt="" loading="lazy">'
    change=key not in old or version!=old[key]
    label='Новый' if key not in old else old[key]+' → '+version if version!=old[key] else version
    if key not in old: label+=' · '+version
    update=updates[i['id']]+' → '+version if i['id'] in updates else ''
    return f"""<button class="card" data-group="{cat}" data-gif="../previews/{key}.gif" data-change="{int(change)}" data-new="{int(i['id'] in c['newIds'])}" data-update="{update}">
    <div class="art">{artwork}<i aria-hidden="true"><svg width="12" height="14" viewBox="0 0 12 14"><path fill="currentColor" d="M0 0L12 7L0 14Z"/></svg></i></div><div class="copy"><small>{cat}　 <b>{label}</b></small><strong>{title}</strong><p>{description}</p></div></button>"""
keys=['EnchantressII_Statistics','Enchantress_Settings','__EnchantressII_Update_Camera']
items=sorted(c['items'],key=lambda x: (x['camo'], keys.index(x['key']) if x['key'] in keys else 9, x['title'].casefold().replace('ё','е')))
cards='\n'.join(map(tile,items))
html="""<!doctype html><html lang="ru"><head><meta charset="UTF-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Wot Modpack by EnchantressII_v1.1.0 · На согласование</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#0d0e17;color:#f3f2fb;font:16px/1.53 "Segoe UI",sans-serif}main{max-width:1180px;margin:auto;padding:35px 22px 65px}
header{display:flex;align-items:center;gap:12px;padding-bottom:24px;color:#ccc6ff}header img{width:42px}
header a{display:flex;align-items:center;gap:12px;text-decoration:none;color:#f3f2fb}header a span{color:#ac96ff}header a:is(:hover,:focus-visible) span{color:#5ac8ff}header a:is(:hover,:focus-visible) img{filter:hue-rotate(-48deg)}
mark{margin-left:auto;background:#39271c;color:#ffbc74;padding:5px 13px;border-radius:20px;font-weight:600;font-size:14px}
h1,h2,p{margin:0}h1{font-size:clamp(31px,4vw,47px);letter-spacing:-.03em;line-height:1.13}em{color:#ac96ff;font-style:normal}a{color:#75e3d3;text-underline-offset:4px}a:hover{color:#85caff}
.hero{background:linear-gradient(112deg,#28204c,#152435 65%,#10292e);border:1px solid #423e69;border-radius:20px;padding:26px 30px}.hero p{margin:9px 0;color:#cccfec}
ul{padding-left:20px;margin:18px 0}li{margin:5px 0}li::marker{color:#54e4b6}.warn{color:#ffc286}
details{margin-top:16px;border-top:1px solid #ffffff24;padding-top:13px;font-size:15px}summary{cursor:pointer;font-weight:600}
nav{display:flex;align-items:center;flex-wrap:wrap;gap:7px;margin:16px 0}h2{font-size:26px;margin-top:27px}
button,input{color:inherit;background:#1a1b29;border:1px solid #343648;border-radius:10px;font:inherit;cursor:pointer;padding:9px 14px}
input{cursor:text;margin-left:auto;max-width:100%;width:195px}button:hover,button:focus-visible,input:focus-visible{border-color:#a795f4;outline:1px solid #a795f4}
button[aria-pressed=true]{color:white;background:#493688;border-color:#9784fd}
button[data-tab="Новинки"]{color:#ffbf84;background:linear-gradient(112deg,#39271c,#2e204a)}button[data-tab="Новинки"][aria-pressed=true]{border-color:#ffac70}
#cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(445px,100%),1fr));gap:12px}
.card{display:flex;align-items:center;text-align:left;gap:16px;padding:12px;min-height:130px}button[hidden]{display:none}
.card:not([data-group="Камуфляжи"])+.card[data-group="Камуфляжи"]{grid-column-start:1}
.art{flex:0 0 34%;border-radius:8px;overflow:hidden;aspect-ratio:1.6;position:relative;background:linear-gradient(135deg,#3b3264,#1e3944);display:grid;place-items:center}
.art img{width:100%;height:100%;object-fit:cover;position:absolute}.card[data-group="Камуфляжи"] .art img{object-position:left center}.art span{position:absolute;top:6px;left:8px;font-size:13px;font-weight:700;color:#c5c6e8aa}
.art i{position:absolute;inset:0;margin:auto;line-height:1;font-style:normal;z-index:1;color:white;background:#131329d9;border:1px solid #bbb3ef;display:grid;place-items:center;width:36px;height:36px;border-radius:22px;padding-left:3px}.card:hover i{background:#6549cc}
small,.copy p,.muted{color:#b6b9d1;font-size:14px}small{font-size:12px}.card[data-change="1"] b,#cards.updates b{color:#67e5c4}
strong{display:block;font-size:18px;line-height:1.28;margin:3px 0 6px}
dialog{background:#11121c;color:white;width:min(1050px,96vw);max-height:96vh;border:1px solid #56516e;border-radius:18px;padding:18px}dialog::backdrop{background:#030410e8}
dialog section{display:flex;justify-content:space-between;align-items:center;gap:12px;margin-bottom:12px}dialog h2{margin:0;font-size:21px}dialog img{width:100%;height:auto;max-height:67vh;object-fit:contain;display:block;background:#090913;border-radius:7px}dialog p{margin-top:8px}
@media(max-width:620px){main{padding:18px 13px}.hero{padding:20px}input{width:100%}.card{padding:10px;gap:10px}nav button{font-size:14px;padding:8px}header{font-size:13px}}
</style></head>
<body><main><header><a href="https://eu.wargaming.net/clans/wot/500185545/" target="_blank" rel="noopener noreferrer" title="GF1R3"><img src="../src/assets/brand.png?v=__ICON__" alt=""><b>Wot Modpack by <span>EnchantressII</span></b></a><mark>На согласование</mark></header>
<div class="hero"><h1>EnchantressII<em>_v1.1.0</em></h1>
<p>WoT EU 2.4.2.2 · Изменения по сравнению с версией 1.0.2</p>
<ul>
<li>В Alt+K откройте «Статистика игроков». Настройка «Прогноз» скрывает и возвращает шанс победы в центре экрана. «Шрифт прогноза» меняет его размер на 75%, 100% или 125%. Текст в списках команд остаётся прежним.</li>
<li>В ангаре фильтр «Свечение» показывает только имеющиеся на аккаунте камуфляжи и стили. В установщике доступны все 23. «Примерка стилей» и «Манёвры» оставлены для локальных тестов.</li>
<li>У всех камуфляжей плоские обложки с рисунком стиля. Кнопка ▶ показывает эффект на танке.</li>
<li>Для обычных модов при выборе загружается обложка. Пакеты скачиваются после подтверждения установки.</li>
<li>«Настройки» выбраны по умолчанию. Исправление фокуса чата перенесено в настройки и статистику. Отдельный мод для чата исключён.</li>
<li>В «Новинках» на сутки появится вещательная камера «Апдейт». Затем она останется в «3D-объектах». Значок с шестерёнкой и ник открывают страницу GF1R3.</li>
</ul>
<a href="../docs/news.png">Новинки</a>　<a href="../docs/mods-full.png">Все моды</a>　<a href="../docs/styles-full.png">Камуфляжи</a>　<a href="../docs/objects.png">3D-объекты</a>　<a href="../docs/updates.png">Обновления</a>
<details><summary>Что проверено и что осталось</summary>
<p>Проверены 46 пакетов и 46 анимаций. В реплее переключались все три размера прогноза и его видимость. В ангаре список из 15 стилей совпал с инвентарём EBR 75. Проверены эффекты «Апдейта» и «Предвестника».</p>
<p>Редактор открывали тестовым событием Alt+K. Физическое сочетание и фокус чата в реплее подтвердить не удалось. При 125% в редакторе надписи пересекаются. <a href="../docs/TESTS.md">Подробнее о проверках</a></p></details></div>
<h2>Предпросмотр <em id="count">__COUNT__</em></h2>
<p class="muted">Откройте карточку, чтобы запустить GIF с диска. Для модов показаны рисованные примеры. Esc закрывает просмотр.</p>
<nav><button data-tab="Новинки">Новинки версии · __NEW__</button><button aria-pressed="true" data-tab="Все">Все</button><button data-tab="Обновления">Обновления__UPDATES__</button><button data-tab="Изменения">Изменения · __CHANGES__</button><button data-tab="Моды">Моды</button><button data-tab="Камуфляжи">Камуфляжи</button><button data-tab="3D-объекты">3D-объекты</button><input id="query" type="search" placeholder="Поиск" aria-label="Поиск"></nav>
<p id="scope" class="muted" hidden></p>
<section id="cards">""" +cards+ """</section><p id="empty" hidden>По вашему запросу ничего не найдено.</p>
<dialog aria-labelledby="heading"><section><h2 id="heading"></h2><button id="close" autofocus>Закрыть</button></section><img id="film" alt=""><p id="caption"></p></dialog></main>
<script>
const $=s=>document.querySelector(s), tabs=[...document.querySelectorAll('nav button')], cards=[...document.querySelectorAll('.card')], dialog=$('dialog');
const updateCount=__UPDATE_COUNT__;
for(const card of cards)card.dataset.label=card.querySelector('b').textContent;
let group='Все';
function filter(){let n=0; const q=$('#query').value.toLowerCase().trim();
const updating=group==='Обновления';
$('#cards').classList.toggle('updates',updating);
$('#scope').textContent=updating&&updateCount>0?'Ваша версия → доступная версия':group==='Изменения'?'Сравнение модпака 1.0.2 и 1.1.0':'';
$('#scope').hidden=!$('#scope').textContent;
for(const card of cards){
    const data=card.dataset;
    card.querySelector('b').textContent=updating&&data.update?data.update:data.label;
    const matches=group==='Все'||(group==='Новинки'&&data.new==='1')||(group==='Изменения'&&data.change==='1')||(updating&&data.update)||data.group===group;
    card.hidden=!matches||!card.textContent.toLowerCase().includes(q);
    if(!card.hidden)n++;
}
$('#count').textContent=updating&&updateCount===null?'':n;
$('#empty').textContent=updating&&updateCount===null?'Список установленных пакетов не передан.':updating&&updateCount===0?'Для установленных пакетов нет обновлений.':'По вашему запросу ничего не найдено.';
$('#empty').hidden=n>0}
for(const t of tabs)t.onclick=()=>{group=t.dataset.tab;for(const b of tabs)b.setAttribute('aria-pressed',String(t===b)); filter()};
$('#query').oninput=filter;
for(const c of cards)c.onclick=()=>{$('#heading').textContent=c.querySelector('strong').textContent;$('#caption').textContent=c.querySelector('p').textContent;$('#film').src=c.dataset.gif;dialog.showModal()};
$('#close').onclick=()=>dialog.close();dialog.onclose=()=>$('#film').removeAttribute('src');
</script></body></html>"""
html=html.replace('__COUNT__',str(len(items))).replace('__CHANGES__',str(cards.count('data-change="1"')))
html=html.replace('__UPDATES__','' if installed is None else ' · '+str(len(updates)))
html=html.replace('__UPDATE_COUNT__','null' if installed is None else str(len(updates)))
html=html.replace('__NEW__',str(cards.count('data-new="1"'))).replace('__ICON__',sha256(Path('src/assets/brand.png').read_bytes()).hexdigest()[:12])
Path("out").mkdir(exist_ok=True)
Path('out/Review-1.1.0.html').write_text(html,encoding='utf-8')
print('Review gallery:',len(items),'packages,', cards.count('data-change="1"'), 'changed')
