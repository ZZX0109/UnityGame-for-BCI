"""Regenerate the local, read-only C/D evidence viewer. No Unity or network access."""
import csv
import json
import sys
from html import escape
from html.parser import HTMLParser
from pathlib import Path
from xml.etree import ElementTree

sys.dont_write_bytecode = True
from check_episode import check, read, require

ROOT = Path(__file__).resolve().parent
assert len(sys.argv)==2 and sys.argv[1].isalnum()
BATCH=ROOT/sys.argv[1]
BASE = (BATCH / 'base.txt').read_text(encoding='utf-8-sig').strip()
TESTS = ElementTree.parse(BATCH / 'tests.xml').getroot()
require((BATCH / 'exit.txt').read_text().strip() == '0', 'Unity exit code')
require(TESTS.get('result') == 'Passed', 'Unexpected batch result')
LABELS = dict(start='开始订单', touch_box='触及蓝盒', push='拨盒', cleared='杯前通道已清空',
              contact='接触杯子', stable='接触稳定', lift='提杯', enter='进入目标区',
              release='松开', settling='等待落稳', rest='静置', confirm='确认归位',
              complete='订单完成', cancel='持有取消', recover='杯子复位', aborted='订单中止')


def path(p):
    return escape(p.relative_to(ROOT).as_posix(), quote=True)


def link(p, label):
    return f'<a href="{path(p)}" target="_blank" rel="noopener">{escape(label)}</a>'


def csv_rows(p):
    with p.open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def episode(fault):
    folder = BATCH / 'episodes' / ('aborted' if fault else 'completed')
    shot = BATCH / 'chair' / ('linked-interrupt.png' if fault else 'linked-normal.png')
    order = next(folder.glob('order-*.jsonl'))
    c, d, result = read(folder)
    checked = check(c, d, result)
    run, session, epoch = checked[:3]
    require(run == session and result['input'] == 'Synthetic' and
            result['mode'] == 'linked' and result['status'] == ('aborted' if fault else 'ended'),
            'run or input mismatch')
    require(all(e['assistance'] == 'mouse_lift' and e['source'] == 'Synthetic' and
                e['layout'] == 'Blocked' and e['seed'] == 74 for e in d), 'fixture changed')
    require(all(s['build'] == BASE and s['clock'] == 'physics' and s['unit'] == 'us'
                and s['input'] == 'Desktop' for s in c), 'station provenance')
    name = 'LinkedBreakfastFocusLoss' if fault else 'LinkedBreakfastNormal'
    case = TESTS.find(f".//test-case[@name='{name}']")
    require(case is not None and case.get('result') == 'Passed' and
            run in case.findtext('output') and order.name in case.findtext('output'), 'XML mismatch')

    drive = csv_rows(folder / 'drive.csv')
    events = csv_rows(folder / 'events.csv')
    require(all(e['trial_id'] == run for e in drive + events), 'foreign driving data')
    dock = int(next(e['t_us'] for e in events if e['event_type'] == 'docked'))
    require(dock <= c[0]['sourceTime'], 'entered before docking')
    locked = [e for e in drive if c[0]['sourceTime'] <= int(e['t_us']) < c[-2]['sourceTime']]
    require(locked and all(e['authorized'] == 'False' and float(e['actual_v']) == 0 and
                           float(e['actual_yaw_rate']) == 0 for e in locked), 'premature motion')
    move = next(e for e in drive if int(e['t_us']) == c[-1]['sourceTime'])
    require(move['authorized'] == 'True' and float(move['actual_v']) < 0, 'no reverse')
    if fault:
        require(any(e['event_type'] == 'input_lost' and int(e['t_us']) == c[-3]['sourceTime']
                    for e in events), 'no input loss')
    end = d[-1]['ms']
    title, subtitle, tag = ('故障局', '持杯时失焦', 'fault') if fault else ('正常局', '放杯后确认', 'normal')
    outcome = '取消持有，订单中止' if fault else '杯子归位，订单完成'
    hint = '触发失焦前' if fault else '移至托盘前'
    terminal = '输入丢失，退出订单' if fault else '订单完成，退出桌面'
    refs = [
        (folder / 'station-index.ndjson', '驻车索引'), (folder / 'drive.csv', '驾驶逐步记录'),
        (folder / 'events.csv', '车辆事件'), (folder / 'session.json', '会话'),
        (order, '订单逐事件记录'), (order.with_suffix('.result.json'), '结算')]
    head = f"""
        <article class="{tag}">
          <div class="label"><b>{title}</b> {subtitle}<span>{end:,} ms</span></div>
          <h2>{outcome}</h2>
          <p>确认 <strong>{checked[9]}</strong> 次　取消 <strong>{checked[10]}</strong> 次　锁定 <strong>{checked[7]}</strong> 步</p>
          <a href="{path(shot)}" target="_blank" rel="noopener"><img src="{path(shot)}" alt="{title}提杯截图，蓝盒已拨开，杯子在桌面上方，虚拟右手仍在摇杆处"></a>
          <small>提杯截图 · {hint}　点击查看原图 ↗</small>
        </article>"""
    station = f"""
        <article class="{tag}">
          <div class="label"><b>{title}</b> E50 <span>锁定期间无漂移</span></div>
          <ol>
            <li><time>{dock/1e6:.3f} s</time>确认停稳</li>
            <li><time>{c[0]['sourceTime']/1e6:.3f} s</time>进入桌面并锁定驾驶 · 第 {c[0]['physicsStep']} 步</li>
            <li><time>{c[-3]['sourceTime']/1e6:.3f} s</time>{terminal} · 第 {c[-3]['physicsStep']} 步</li>
            <li><time>{c[-2]['sourceTime']/1e6:.3f} s</time>重新握杆获准驾驶 · 第 {c[-2]['physicsStep']} 步</li>
            <li><time>{c[-1]['sourceTime']/1e6:.3f} s</time>开始倒车 · 第 {c[-1]['physicsStep']} 步 · {float(move['actual_v']):.2f} m/s</li>
          </ol>
          <details><summary>核对运行编号与原始记录</summary>
            <p>runId 与 session<br><code>{escape(run)}</code><br>epoch {epoch} · objectId {result['objectId']} · holdId {result['holdId']} · hand {d[-1]['hand']}</p>
            <p><code>{escape(case.get('fullname'))}</code><br>NUnit 种子 {case.get('seed')} · {case.get('result')}</p>
            <nav>{''.join(link(p, label) for p, label in refs)}</nav>
          </details>
        </article>"""
    return head, station, d


def cell(records, stamp):
    rows = [r for r in records if r['ms'] == stamp]
    if not rows:
        return '<span class="quiet">已中止</span>' if stamp > records[-1]['ms'] else '<span class="quiet">无新记录</span>'
    lines = []
    for e in rows:
        action = e['action']
        suffix = f" {e['boxMm']} mm" if action in ('push', 'cleared') else ''
        lines.append(f'<div>{LABELS[action]}{suffix} <code>#{e["seq"]} {escape(action)}</code></div>')
    return ''.join(lines)


normal, interrupted = episode(False), episode(True)
a, b = normal[2], interrupted[2]
common = lambda e: tuple(e[k] for k in ('action','ms','x','y','z','boxMm','objectId','ticket'))
delta = next(i for i, (x, y) in enumerate(zip(a, b)) if common(x) != common(y))
require((a[delta]['action'], b[delta]['action']) == ('enter', 'cancel'), 'unexpected divergence')
stamps = sorted({r['ms'] for r in a + b})
points = {e['action']: e['ms'] for e in a + b}
jumps = ['start', 'cleared', 'contact', 'lift', 'cancel', 'release', 'confirm']
keys = set(points[k] for k in jumps + ['touch_box', 'stable', 'enter', 'rest'])
keys.add(max(e['ms'] for e in a if e['action'] == 'push'))
rows = []
for stamp in stamps:
    attrs = ' class="extra"' if stamp not in keys else ''
    rows.append(f'<tr{attrs} data-ms="{stamp}"><th scope="row">{stamp:,}</th>'
                f'<td>{cell(a, stamp)}</td><td>{cell(b, stamp)}</td></tr>')
buttons = ''.join(f'<button type="button" data-jump="{points[k]}">{LABELS[k]}</button>' for k in jumps)
css = """
*{box-sizing:border-box}
body{margin:0;background:#f3f5f6;color:#142e40;font:16px/1.6 "Segoe UI","Microsoft Yahei",sans-serif;font-variant-numeric:tabular-nums}
main{max-width:1140px;margin:auto;padding:30px 4% 48px}
header{border-top:4px solid #1a4454;padding:16px 0}
h1,h2,p{margin:6px 0}h1{font-size:clamp(25px,4vw,36px);letter-spacing:.015em}
h2{font-size:clamp(19px,2.3vw,25px)}
.kicker{font:bold 13px/1.7 Consolas,monospace;letter-spacing:.1em;color:#24666c}
.pair{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:18px}
article,section{background:white;border:1px solid #d6e0e2;padding:20px;border-radius:14px;min-width:0}
article{border-top:4px solid var(--ink)}.normal{--ink:#026d62}.fault{--ink:#984819}
.label{display:flex;align-items:center;gap:10px;font-size:14px;color:var(--ink);flex-wrap:wrap}
.label b{border-radius:6px;background:var(--ink);color:white;padding:2px 9px}
.label span{margin-left:auto;font-weight:650}strong{color:var(--ink)}
img{display:block;width:100%;height:auto;border-radius:7px;margin:12px 0 6px}
small,.quiet,footer,header p{font-size:14px;color:#516570}
.note{margin:12px 0 20px;color:#455b66;font-size:15px}
section{margin-bottom:20px}nav{display:flex;gap:8px;flex-wrap:wrap;margin:12px 0}
table{border-collapse:collapse;width:100%;table-layout:fixed;font-size:15px}
th,td{padding:8px 10px;vertical-align:top;text-align:left;border-bottom:1px solid #dce4e6}
th:first-child{width:90px;text-align:right}thead{background:#16374b;color:white}
td:nth-child(2){color:#045c51}td:nth-child(3){color:#833b14}
code{overflow-wrap:anywhere;font:13px/1.65 Consolas,monospace}td code{margin-left:4px;color:#52626a}
tr.focus{background:#fff3cd;outline:2px solid #ca9f43;outline-offset:-2px}
button,nav a{border:1px solid #b8cacf;background:#f7fafb;color:#16485a;padding:6px 12px;border-radius:6px;cursor:pointer;font:inherit;font-size:14px}
button:hover,button[aria-pressed=true],nav a:hover{background:#16485a;color:white}
label,summary{cursor:pointer;color:#1b5365;font-size:15px}input{accent-color:#006d68}
output{font-weight:bold}a{color:#005d7a;text-underline-offset:3px}
ol{padding:0;list-style:none;font-size:15px}li{padding:5px 0;border-bottom:1px solid #edf1f2}
time{display:inline-block;width:85px;font:bold 14px Consolas;color:var(--ink)}
footer{margin-top:22px}details p{font-size:14px}
@media(max-width:760px){.pair{grid-template-columns:1fr}article,section{padding:12px}
th,td{padding:7px 4px}th:first-child{width:55px}table{font-size:14px}td code{display:block;margin:0}}
@media print{main{padding:0}nav,button,label{display:none}article,section{break-inside:avoid}img{max-height:210px;object-fit:contain}}
"""
script = """
const rows = [...document.querySelectorAll("tr[data-ms]")];
const buttons = [...document.querySelectorAll("button[data-jump]")];
const full = document.querySelector("#full");
function select(ms, move){
  const row = rows.find(r => r.dataset.ms === ms);
  rows.forEach(r=>r.classList.toggle("focus",r===row));
  buttons.forEach(b=>b.setAttribute("aria-pressed",b.dataset.jump===ms));
  document.querySelector("output").textContent = ms+" ms";
  if(move) row.scrollIntoView({block:"nearest"});
}
function toggle(){rows.forEach(r=>r.hidden=!full.checked && r.classList.contains("extra"))}
full.addEventListener("change",toggle);
buttons.forEach(b=>b.addEventListener("click",()=>select(b.dataset.jump,true)));
toggle();
select(document.querySelector("output").dataset.start,false);
"""
html = f"""<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Neuralife · E50 × 鹅湾早餐联调</title><style>{css}</style></head>
<body><main>
<header><div class="kicker">NEURALIFE　/　C × D　/　LINKED4</div>
<h1>E50 桌边取杯 · 正常归位与失焦中止</h1>
<p>E50 驻车与鹅湾早餐订单 · Unity PlayMode 软件联调 · 合成鼠标输入 · 真人操作和设备体验待测</p>
</header>
<div class="pair">{normal[0]}{interrupted[0]}</div>
<p class="note">两张图都截于提杯后。合成指针通过 mouse_lift 抬杯，画面中右手仍在摇杆处，虚拟手抓握和穿模情况需另验。两局均使用 C.station 驻车许可，布局 Blocked，订单种子 74。</p>
<section>
<div class="kicker">D　/　订单事件</div>
<h2>两局从第 {delta+1} 条事件开始出现差异</h2>
<p>两局都将蓝盒拨开 {max(e['boxMm'] for e in a)} mm，并在 {points['lift']} ms 提杯。故障局在 {points['cancel']} ms 触发失焦保护。正常局在 {points['release']} ms 松开，静置后于 {points['confirm']:,} ms 确认一次。</p>
<nav aria-label="定位订单事件">{buttons}</nav>
<p><label><input type="checkbox" id="full"> 展开全部拨盒记录</label>　定位到 <output aria-live="polite" data-start="{points['cancel']}"></output></p>
<table><thead><tr><th>毫秒</th><th>正常局</th><th>故障局</th></tr></thead><tbody>{''.join(rows)}</tbody></table>
<small>按订单起点对齐。# 为各自序号，同一毫秒内按序号排列。空档只表示该时刻没有新事件。</small>
</section>
<div class="kicker">C　/　驻车与驾驶</div>
<h2>两局都在重新握杆后才倒车</h2>
<p class="note">下表采用车辆物理时钟，独立于上方订单毫秒数。驾驶锁定步数取自 locked 记录。核对车轴位置、车身朝向与速度，直到重新授权均未见车体移动。</p>
<div class="pair">{normal[1]}{interrupted[1]}</div>
<footer>
<b>采集版本</b>　WindowsEditor · Unity 2022.3.62f3c1 · {escape(TESTS.get('start-time'))} · 定向 PlayMode {TESTS.get('passed')}/{TESTS.get('total')}，本页展示其中两例。<br>
Opt · optimization/hands-unified-1228 · <code>{escape(BASE)}</code> 。D 事件中的 build 为全零，版本依据为 C 索引、批次记录与用例输出。本页仅关联 {escape(BATCH.name)} 批次。
<nav>{''.join(link(BATCH / p, label) for p, label in [('episodes/对照.csv','两局对照 CSV'),('tests.xml','Unity XML'),('args.txt','运行参数'),('base.txt','基线'),('status.txt','工作区清单'),('tracked.patch','已跟踪差异')])}</nav>
</footer></main><script>{script}</script></body></html>"""


class LinkCheck(HTMLParser):
    count = 0

    def handle_starttag(self, tag, attrs):
        for attr, val in attrs:
            if attr in ('src', 'href'):
                dest = (ROOT / val).resolve()
                require(dest.is_relative_to(BATCH) and dest.is_file(), f'bad local link {val}')
                self.count += 1


validator = LinkCheck()
validator.feed(html)
validator.close()
target = ROOT / ('联调演示-'+BATCH.name+'.html')
target.write_text(html, encoding='utf8')
print(f'{target.name} · {validator.count} local references verified · {len(a)} + {len(b)} raw events')
