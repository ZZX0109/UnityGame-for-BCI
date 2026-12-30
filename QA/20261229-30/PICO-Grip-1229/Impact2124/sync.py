from pathlib import Path
import datetime,csv,io,hashlib,subprocess
o=Path(__file__).resolve().parent
qa=o.parent.parent/'A-Sim-1229'
m=qa.parent/'Neuralife_ManualQA'
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode().strip()
sha='605f1292a4de22b414d3dcd999e7b6899b9a79ea'
rev='291a4647fa3959f90a8f6fdb44169f3c7edaf6ec'
branch='qa/neuralife-a-isolated-1229'
assert git('rev-parse','HEAD')==sha and git('branch','--show-current')==branch and not git('status','--short','-uno')
assert not (qa/'Temp/UnityLockfile').exists() and (o/'落杯与复核.md').is_file()
f=m/'人工测试索引.md'
orig=f.read_bytes()
tag='### P0-GRIP-1229-V6　ADL 5 持杯练习对照 · PICO 未复测'.encode()
assert orig.count(tag)==1 and sha.encode() not in orig
note=f'- [离线复核](../PICO-Grip-1229/Impact2124/落杯与复核.md)　qa/neuralife-a-isolated-1229 @ {sha} 新增编辑器运动、触桌与蒙皮试验。未重新打包，候选仍用 fe3d8d85，PICO 实机及真人首因待测。'
head='## 12 月 30 日周演示 · A 统一桌面 WinA3 · 人工待测'.encode()
assert orig.count(head)==1
desk=f'- [桌面杯逐指回放](../A-Week-1229/Wrist2124/复核.md)　后继本地工程 {sha[:8]} 仍在试验。WinA3 沿用 106fce62，人工结果留空。'
writes={f:(orig,orig.replace(tag,tag+b'\r\n\r\n'+note.encode()).replace(head,head+b'\r\n\r\n'+desk.encode()))}
for folder,report,link in [(o.parent,'交付与验收.md','[杯底触桌、连续运动及蒙皮复核](Impact2124/落杯与复核.md)　PICO 未复测，未变更 1.0.6 或默认设置。'),(qa.parent/'A-Week-1229','演示与验收.md','[正式取杯与逐指限位复测](Wrist2124/复核.md)　本地隔离工程试验，原 WinA3 入口不变，真人仍待测。')]:
 f=folder/report
 orig=f.read_bytes()
 assert link.encode() not in orig
 writes[f]=(orig,orig+('\r\n## 12 月 29 日晚补测\r\n\r\n'+link+'\r\n').encode())
untracked=len(git('ls-files','-o','--exclude-standard').splitlines())
for name,row in [('工作树',[str(qa),branch,sha,f'已跟踪差异 0 项，未跟踪 {untracked} 项。增加 PICO 编辑器试验和桌面正式杯算法试验，无新包。']),('同步',[branch,rev,sha,'无同名分支','无同名分支',branch,sha,'本地 A 逐指限位及碰撞、运动与皮肤测量。Windows 仍取 106fce62，APK 仍取 fe3d8d85，未推送。'])]:
 f=m/(name+'.csv')
 orig=f.read_bytes()
 r=list(csv.reader(io.StringIO(orig.decode('utf-8-sig'))))
 assert len(row)==len(r[0]) and not any(sha in x for x in r)
 buf=io.StringIO(newline='')
 csv.writer(buf,lineterminator='\r\n').writerow(row)
 new=orig+(b'' if orig.endswith(b'\n')else b'\r\n')+buf.getvalue().encode()
 assert list(csv.reader(io.StringIO(new.decode('utf-8-sig'))))[-1]==row
 writes[f]=(orig,new)
backup=o.parent/'Before'/('ImpactQA-'+datetime.datetime.now().strftime('%H%M%S'))
backup.mkdir()
for f,(orig,new)in writes.items():(backup/f.name).write_bytes(orig)
for f,(orig,new)in writes.items():
 assert f.read_bytes()==orig
 f.write_bytes(new)
 assert f.read_bytes()==new
print('synced',backup,sha)
