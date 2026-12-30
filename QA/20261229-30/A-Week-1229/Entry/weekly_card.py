"""Generate the local Windows weekly demo card. Example: python -B weekly_card.py weekWin."""
import argparse
import html
from pathlib import Path
import re
from urllib.parse import quote

here=Path(__file__).resolve().parent
root=here.parent
cli=argparse.ArgumentParser(description=__doc__)
cli.add_argument("build",help="Directory in A-Week-1229 containing base.txt and Windows/Neuralife.exe")
cli.add_argument("--preview",action="store_true",help="Read the historical win5 package and write a marked sample under Entry only")
args=cli.parse_args()
name=args.build.removeprefix("build=")
if not re.fullmatch("[a-zA-Z0-9][a-zA-Z0-9._-]{0,47}",name):
    cli.error("Use a single build directory name.")
if args.preview and name!="win5":
    cli.error("Only the historical win5 sample is available with --preview.")
folder=(root.parent/"A-Verify-1229-1008" if args.preview else root)/name
dest=here/"演示卡-预览.html" if args.preview else root/"演示卡.html"
sha=(folder/"base.txt").read_text(encoding="utf-8-sig").strip()
if not re.fullmatch("[a-fA-F0-9]{40}",sha): cli.error("Invalid base.txt")
if not (folder/"Windows/Neuralife.exe").is_file(): cli.error("Missing Windows/Neuralife.exe")
if (folder/"exit.txt").is_file() and (folder/"exit.txt").read_text(encoding="utf-8-sig").strip()!="0":
    cli.error("Build did not exit successfully")
shortcut="启动 Neuralife.lnk"
if not args.preview and not (root/shortcut).is_file():
    print("提醒：请在交付前将启动 Neuralife.lnk 指向本次构建并复核目标。")
exe_rel=("../../A-Verify-1229-1008/" if args.preview else "")+name+"/Windows/Neuralife.exe"
lnk_rel=("../" if args.preview else "")+shortcut
values={
    "REV":sha, "BIN":name, "ID":sha[:8],
    "EXE":quote(exe_rel), "SHORTCUT":quote(lnk_rel),
    "FLAG":"历史版排版预览 · 不作本周验收" if args.preview else "Windows 桌面仿真　/　现场操作卡",
}
page="""<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="color-scheme" content="light">
<title>Neuralife · E50 驻车与早餐配单 · @ID@</title>
<style>
:root{--ink:#172e42;--muted:#405c70;--teal:#006d63;--deep:#103947;--soft:#edf6f4;--line:#cbdadf}
*{box-sizing:border-box}body{margin:0;background:#e6edf0;color:var(--ink);font:16px/1.5 "Microsoft YaHei UI","Microsoft YaHei","PingFang SC",sans-serif}
main{max-width:1250px;margin:24px auto;background:white;padding:26px 36px 22px;border-top:7px solid var(--teal);box-shadow:0 4px 24px #13374814}
header,.start,footer,.record{display:flex;align-items:center;justify-content:space-between;gap:1em}
h1,h2,p,ol,dl,dd{margin:0}h1{font-size:1.82em;line-height:1.25}h2{font-size:1.16em;color:var(--deep);line-height:1.4}
.eyebrow{font-size:.81em;font-weight:700;color:var(--teal);letter-spacing:.09em;margin-bottom:.35em}
.meta{color:var(--muted);font-size:.85em;text-align:right}
a{color:var(--teal);text-underline-offset:3px}a:hover{color:#073e62}code{font:1em Consolas,monospace;overflow-wrap:anywhere}
.start{padding:.72em .9em;margin:1em 0;background:var(--soft);border-left:4px solid var(--teal)}
.start a{font-weight:bold}.start aside{white-space:nowrap;font-size:.9em}
.layout{display:grid;grid-template-columns:1.5fr 1fr;gap:1.8em}
section+section{margin-top:.94em}
.num{font-size:.86em;color:var(--teal);margin-right:.6em;font-family:Consolas,monospace}
em{font-style:normal;color:var(--teal);font-weight:bold}
kbd{display:inline-block;min-width:1.55em;text-align:center;font:bold .9em/1.5 Consolas,"Microsoft YaHei",sans-serif;background:#fff;border:1px solid #95adb8;border-bottom-width:2px;border-radius:4px;padding:0 .32em;color:var(--deep);vertical-align:.03em}
ol{padding-left:1.55em}li{margin-top:.36em;padding-left:.13em}li::marker{font-weight:bold;color:var(--teal)}
table{width:100%;border-collapse:collapse;margin-top:.45em;font-size:.95em}
td,th{border-bottom:1px solid var(--line);padding:.36em .25em;vertical-align:top;text-align:left}
th{font-size:.89em;background:#edf2f5;color:var(--muted)}tr:first-child th:last-child{width:34%}
td:first-child{font-weight:bold;white-space:nowrap}tr.main td{background:#eef9f6}
p{margin-top:.38em}.retry{border-left:3px solid #af690d;padding-left:.72em}
dl{margin-top:.35em;display:grid;grid-template-columns:max-content 1fr;font-size:.93em}
dt,dd{border-bottom:1px solid var(--line);padding:.32em .2em}
dt{color:var(--teal);font:700 .96em/1.55 Consolas,monospace;padding-right:.8em}
.ex,.note{font-size:.88em;color:var(--muted)}
.record{margin-top:1em;padding:.63em 0;border-top:2px solid var(--deep);border-bottom:1px solid var(--line);font-size:.94em}
.record span{white-space:nowrap}.record i{display:inline-block;width:.82em;height:.82em;border:1.4px solid #597c86;margin-right:.4em;vertical-align:-.01em}
footer{margin-top:.65em;color:var(--muted);font-size:.8em}
@media screen and (max-width:910px){main{margin:0;padding:18px}header,.start,.record,footer{align-items:flex-start;flex-wrap:wrap;gap:.65em}.meta{text-align:left}.layout{grid-template-columns:1fr;gap:1em}body{font-size:15px}}
@media screen and (max-width:520px){h1{font-size:1.48em}td:first-child{white-space:normal}td,th{padding:.38em .18em}td:first-child{width:19%}}
@page{size:A4 landscape;margin:8mm}
@media print{
 *{-webkit-print-color-adjust:exact;print-color-adjust:exact}
 body{font-size:9.4pt;line-height:1.45;background:white}
 main{margin:0;padding:3mm 2mm 0;max-width:none;box-shadow:none;border-top-width:1.2mm}
 .start{margin:.7em 0;padding:.5em .72em}
 .layout{gap:6mm}section+section{margin-top:.65em}
 li{margin-top:.25em}td,th,dt,dd{padding-top:.28em;padding-bottom:.28em}
 .record{margin-top:.7em}footer{font-size:.8em}
 section,header,.record,footer{break-inside:avoid}
}
</style></head>
<body><main>
<header>
<div><div class="eyebrow">NEURALIFE　 /　 @FLAG@</div><h1>E50 驻车、早餐配单与倒车</h1></div>
<div class="meta"><strong>12 月 30 日　·　约 4 分钟</strong><br>虚拟车型未标定　·　鼠标练习　·　仅软件仿真</div>
</header>
<div class="start"><div><strong>启动</strong>　双击同目录的 <a href="@SHORTCUT@">启动 Neuralife.lnk</a>，在主页选 <b>E50 轮椅预览</b>，核对车型与版本 <code>@ID@</code>。</div><aside><kbd>F1</kbd> 回主页　<kbd>F5</kbd> 重开　先保存记录</aside></div>
<div class="layout">
<div>
<section>
<h2><span class="num">01</span>驶到桌前，先等驻车许可</h2>
<ol>
<li>起点按 <kbd>L</kbd>，应无法接单。未握杆时按 <kbd>V</kbd> 切换视角，循环回驾驶位。</li>
<li>左键按住右侧杆帽，握住后向上拖。车尾过门后右转，向桌前标记靠近。</li>
<li>松杆回中，按 <kbd>空格</kbd> 驻车。停稳约半秒，看到 <em>DOCKED</em> 再选订单。</li>
</ol>
</section>
<section>
<h2><span class="num">02</span>选一单，主讲双件 <kbd>L</kbd></h2>
<table><thead><tr><th>按键</th><th>操作与判断</th><th>反例</th></tr></thead>
<tbody>
<tr class="main"><td><kbd>L</kbd> 双件</td><td>咖啡放圆垫，等 <em>1/2</em>。吐司放方垫，落稳到 <em>2/2</em>。</td><td>先取吐司或重复交杯不计分。半程仍锁车。</td></tr>
<tr><td><kbd>B</kbd> 单杯</td><td>按住咖啡约 ¼ 秒，自动抬起后移到圆垫，松手等落稳。</td><td>短按即放、放错垫或还在移动均不计分。</td></tr>
<tr><td><kbd>K</kbd> 推盒</td><td>按住蓝盒向右推开，再把咖啡放到圆垫。</td><td>盒子仍挡住咖啡时不能取杯。</td></tr>
<tr><td><kbd>C</kbd> 取杯</td><td>进入原有取杯练习。随屏幕提示操作。</td><td>与三种早餐订单分开记录。</td></tr>
</tbody></table>
<p class="note">三种早餐均用鼠标按住抬起、移至垫心、松开等落稳。计分依据为鼠标练习输入。</p>
</section>
<section>
<h2><span class="num">03</span>结束后重新握杆，再倒车</h2>
<p>确认订单已结束、双手已空。回中后重新按住杆帽，向下拖动倒车。重新握杆前车辆应保持静止。</p>
</section>
</div>
<div>
<section class="retry">
<h2>中断演示　·　从 1/2 重试</h2>
<p>第一杯落稳后按 <kbd>Esc</kbd> 中止。松开鼠标，按 <kbd>空格</kbd> 重新驻车，等 <b>DOCKED</b> 后再按 <kbd>L</kbd>。从 <em>0/2</em> 开始，按顺序完成并倒车。</p>
</section>
<section>
<h2>外骨骼与遥操作　·　主页七个入口</h2>
<dl>
<dt>EX01</dt><dd>输入与标定，核对手侧并记录。</dd>
<dt>EX02</dt><dd>机构适配，查看食指连杆与手的间隙。</dd>
<dt>EX03</dt><dd>助力抓杯，结束记录并重算两种策略。</dd>
<dt>EX04</dt><dd>RH5 跟随，试离合和恢复接管。</dd>
<dt>EX05</dt><dd>七轴臂搬运，观察关节与抓取过程。</dd>
<dt>EX06</dt><dd>同输入对照，核对摘要后跳到首差。</dd>
<dt>EX07</dt><dd>两路持杯离桌后，在副本注入断流。</dd>
</dl>
<p class="ex">若没有 EX03 有效记录，展示 EX02 装配或标明来源的样例回放。原始记录保留在本机。</p>
</section>
<section>
<h2>独立技术展示　·　切片</h2>
<p>主页 → 桌面抓握 → 12 切土豆。左手稳土豆，右手持圆柄刀切三片。松手后侧看切片、砧板和刀柄，检查穿入、悬空和滚动。手动与预设分记。</p>
</section>
</div>
</div>
<div class="record"><strong>同一包人工全程　待测</strong><span><i></i>第 1 次</span><span><i></i>第 2 次</span><span><i></i>第 3 次</span><span><i></i>半程取消与重开</span><a href="演示回放.html">打开自动回放</a></div>
<footer><span>程序位置　<a href="@EXE@"><code>@BIN@/Windows/Neuralife.exe</code></a></span><span>构建提交　<code>@REV@</code></span></footer>
</main></body></html>
"""
for key,value in values.items():
    assert "@"+key+"@" in page
    page=page.replace("@"+key+"@",html.escape(value,quote=True))
dest.write_text(page,encoding="utf8",newline="\n")
print(dest,sha)
