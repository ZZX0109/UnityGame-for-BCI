"""Produce a local, printable A4 desktop checklist from the handoff rows."""
import csv,html,re,sys
from pathlib import Path
from io import StringIO
root=Path(__file__).resolve().parent
build=root/sys.argv[1]
sha=(build/'base.txt').read_text(encoding="utf-8-sig").strip()
assert re.fullmatch(r'[a-f0-9]{40}',sha)
esc=html.escape
with (root/'人工测试卡.csv').open(encoding='utf-8-sig',newline='') as f:
 rows=[x for x in csv.DictReader(f) if x['平台']=='Unity / Windows']
assert len(rows)==11 and all(x['状态']=='待测' for x in rows)
page="""<!doctype html><html lang=zh-CN><meta charset=utf-8><title>Neuralife · 桌面首轮操作卡</title>
<style>
@page{size:A4 landscape;margin:8mm}*{box-sizing:border-box}body{margin:2.8vw;color:#173346;background:#f4f7fa;font:15px/1.48 'Microsoft YaHei',sans-serif}
main{max-width:1500px;padding:25px 32px;margin:auto;background:white;border-top:6px solid #106d71}
h1{font-size:1.7em;margin:0}b,a{color:#08666a}small{color:#495f70}p{margin:.55em 0 1em}a{text-underline-offset:3px}
table{border-collapse:collapse;width:100%;table-layout:fixed}td,th{vertical-align:top;text-align:left;padding:.5em .65em;border-bottom:1px solid #bccfd8;overflow-wrap:anywhere}
th{background:#173346;color:white}tr:nth-child(2n){background:#f2f6f8}td:first-child{color:#08666a;font-weight:bold}
@media print{body{margin:0;background:white;font-size:8.25pt;line-height:1.23}main{padding:0;border:none}td,th{padding:.3em .47em}th{background:white;color:#163a46;border-top:1px solid}p{margin:.32em 0}a{text-decoration:none}tr{break-inside:avoid}}
</style><main><h1>Neuralife　桌面首轮操作卡　<small>15 分钟 + 专项　·　全部待手测</small></h1>"""
page+=f"""<p>Windows 离线仿真　<b>{esc(build.name)}</b>　{esc(sha)}　<a href="联调演示-station4.html">先看正常与失焦两局</a>　<a href="人工测试卡.csv">全部操作卡</a>　<a href="PicoReview/PICO首轮.md">PICO 分包</a><br>从桌面模拟或外骨骼与遥操作进入。F1 返回，F5 重开，切换前先导出。实机和真人验证独立记录。禁止连接实体运动控制。</p>"""
page+='''<table><colgroup><col style="width:8%"><col style="width:19%"><col style="width:27%"><col style="width:16%"><col style="width:14%"><col style="width:16%"></colgroup><thead><tr><th>单项</th><th>入口与输入</th><th>动作</th><th>通过标准</th><th>反例</th><th>重置与日志</th></tr></thead><tbody>'''
for x in rows:
 page+='<tr>'
 for names in [('编号','时长'),('入口','输入'),('动作',),('通过标准',),('反例',),('重置','日志位置')]:
  page+='<td>'+('<br>'.join(esc(x[k]) if i==0 else '<small>'+esc(x[k])+'</small>' for i,k in enumerate(names)))+'</td>'
 page+='</tr>'
page+='</tbody></table><p>物理接触、合成输入、预设和手动各记一条。反馈附单项、手侧、首个异常时刻与原日志。未完成与保护生效分别记录。</p></main></html>'
(root/'桌面首轮操作卡.html').write_text(page,encoding='utf8')
