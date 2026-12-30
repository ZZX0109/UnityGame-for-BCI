"""Local handoff and first-use cards. Run only against a completed and smoke-checked build."""
from pathlib import Path
import csv,io,hashlib,sys,re,subprocess
ev=Path(__file__).resolve().parent
ws=ev.parent;qa=ws/'Neuralife_ManualQA';opt=ws/'Opt'
build=ev/sys.argv[1];app=build/'Windows'/'Neuralife.exe'
sha=(build/'base.txt').read_text(encoding='utf-8-sig').strip()
assert len(sha)==40 and app.exists() and (build/'smoke-exit.txt').read_text().strip()=='0'
smoke=(build/'smoke.log').read_text(encoding='utf-8-sig')
assert sha in smoke and '[Unified] smoke scenes=34 errors=0' in smoke
branch='optimization/hands-unified-1228'
def sub(p,start,end,mark,text):
 old=p.read_bytes();s=old.decode('utf-8-sig')
 newline='\r\n' if '\r\n' in s else '\n'
 body=(start+'\n'+text.strip()+'\n'+end).replace('\n',newline)
 if start in s:
  assert s.count(start)==s.count(end)==1
  before,after=s.split(start)
  s=before+body+after.split(end)[1]
 else:
  assert mark in s
  s=s.replace(mark,mark+newline+newline+body,1)
 if old!=p.read_bytes():raise RuntimeError('concurrent update')
 p.write_bytes(s.encode('utf-8-sig' if old.startswith(b'\xef\xbb\xbf') else 'utf-8'))
begin='<!-- Neuralife A Dec29 begin -->';end='<!-- Neuralife A Dec29 end -->'
sub(qa/'人工测试索引.md',begin,end,'# Neuralife 人工测试索引',f"""## 2026-12-29 A 统一候选 · 桌面手、EX01–07、E50 与鹅湾

点名统一版时，先核对 {branch} 和构建来源 {sha}。打开 [Windows 本机模拟]({app.relative_to(ws).as_posix().join(['../',''])}) 或用 Unity 2022.3.62f3c1 打开 [Opt](../Opt)，在 Neuralife → 00. Project Dashboard 选「桌面模拟」或「外骨骼与遥操作」。运行中的同一副本不得重复打开。先保存试次，Windows 按 F1 返回、F5 重开。**34 场景软件启动检查通过，人工待测。** 交接、落稳和网格验收以对应测试记录为准。

[正常与失焦两局](../{ev.name}/联调演示-station4.html) · [启动与验收](../{ev.name}/启动与验收.md) · [逐项操作卡](../{ev.name}/人工测试卡.csv) · [PICO 分包和阻塞](../{ev.name}/PicoReview/PICO首轮.md)。

A-U01 至 A-U09 属本机桌面，A-L01、A-L02 是 E50 驻车后按 K 的拨盒联动，B 是单杯，L 是双件，C 键为原取杯。独立早餐用鼠标，合成指针与手指接触单列。保留独立 B/C/D 和原有稳定版。只开点名入口，首次操作及体验结论留给用户，全程禁用实体运动控制。""")
p=qa/'功能入口.csv'
raw=p.read_bytes();txt=raw.decode('utf-8-sig');newline='\r\n' if '\r\n'in txt else '\n'
assert len(next(csv.reader(io.StringIO(txt))))==15
with (ev/'人工测试卡.csv').open(encoding='utf-8-sig',newline='') as f:cards=list(csv.DictReader(f))[:11]
rows=io.StringIO();w=csv.writer(rows,lineterminator=newline)
for card in cards:
 code='A-'+card['编号']
 w.writerow([code+'　'+card['入口'].split(' → ')[-1],'软件候选，待手测',branch,'08c3dcddae129c203ca0b66892df0ec7e1e1633a',branch,sha,opt.as_posix(),card['入口'],app.as_posix(),card['输入'],'Unity 2022.3.62f3c1，构建和完整回归结果见 '+ev.name+'/启动与验收.md','桌面仿真，'+card['重置'],'不含头显、实体及真人结论。反例为'+card['反例'],card['动作'],card['通过标准']])
prior=(ev/'win3/qa-before-rollforward.csv').read_text(encoding='utf-8-sig').splitlines()
changes=rows.getvalue().splitlines()
assert len(prior)==len(changes)==11
for row in changes:
 key=next(csv.reader([row]))[0].split("　")[0]+"　"
 found=[l for l in txt.splitlines() if next(csv.reader([l]),[""])[0].startswith(key)]
 assert len(found)==1 and (found[0] in prior or found[0]==row)
 txt=txt.replace(found[0],row,1)
assert p.read_bytes()==raw
p.write_bytes(txt.encode("utf-8-sig" if raw.startswith(bytes([239,187,191])) else "utf-8"))
sub(ws/'Neuralife-Handoff-1229/A-CURRENT.md',begin,end,'# A 共享整合交接 · 2026-12-29 10:10 本机时间',f"""## 当前可运行的桌面候选 · {build.name}

- 唯一推荐的包源为 {branch} @ {sha}。工程 {opt.as_posix()}。桌面启动 34 个场景无报错，含 EX01–07、E50 与 Orbit、经典和早餐重开、回手动抓握。完整开发树以 Git 当前 HEAD 及待提交清单为准，快照包保留独立状态。人工未测。[启动](../{ev.name}/启动与验收.md) · [联动实录](../{ev.name}/联调演示-station4.html) · [程序](../{app.relative_to(ws).as_posix()})。
- B 已接入 a1d56b28 的复算和故障副本及 60247428 的离线工具，EX01–07 已挂接，策略只进入本机仿真。C 选择接入至 21314bbd，E50 v2.1 未标定与 Orbit 保留。D 初始版本见 DReview，后按 02dc8841 接入 E50 的 B 单杯、K 拨盒和 L 双件，保留原联动会话与许可字段。合成输入与实际指腹抓取不能相互替代。
- A 在 Opt 独立 Library 串行做专项、全量及构建，以 Temp/UnityLockfile 和实际进程为准。其他对话使用各自工程，勿写 Opt。事件样本在 A-events.jsonl。原始记录保留在各模块，跨域映射与限制见验收说明。以下 10:10 内容是开始时快照。""")
print('baseline',sha,'cards',len(cards),'qa synced',len(rows.getvalue().splitlines()))
