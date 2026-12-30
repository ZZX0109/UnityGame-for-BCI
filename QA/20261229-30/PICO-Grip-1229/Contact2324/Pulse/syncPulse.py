from pathlib import Path
import datetime,csv,io,hashlib,subprocess
o=Path(__file__).resolve().parent.parent
qa=o.parent.parent/'A-Sim-1229'
m=qa.parent/'Neuralife_ManualQA'
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode().strip()
sha='e002819692f97eac6052d37a0038b751c423715a'
rev='df67beeeb68dedf63f0adcae677686088d35defc'
branch='qa/neuralife-a-isolated-1229'
assert git('rev-parse','HEAD')==sha and git('branch','--show-current')==branch and not git('status','--short','-uno')
assert not (qa/'Temp/UnityLockfile').exists() and (o/'Pulse/单次冲量.md').is_file()
f=m/'人工测试索引.md'
orig=f.read_bytes()
tag='### P0-GRIP-1229-V8　ADL 5 杯瓶指尖贴合与松手 · PICO 未复测'.encode()
assert orig.count(tag)==1 and sha.encode() not in orig
note=f'- [落杯单次阻力试验](../PICO-Grip-1229/Contact2324/Pulse/单次冲量.md)　当前本地隔离工程 {sha} 仅新增编辑器用例，不影响现有 APK，实机首因与真人体验待测。'
writes={f:(orig,orig.replace(tag,tag+b'\r\n\r\n'+note.encode()))}
f=o.parent/'交付与验收.md'
orig=f.read_bytes()
assert b'Contact2324/Pulse/' not in orig
writes[f]=(orig,orig+'\r\n[12 月 30 日单次阻力对照](Contact2324/Pulse/单次冲量.md)　另列编辑器复核。1.0.8 (9) 包保持不变。PICO 未复测。\r\n'.encode())
untracked=len(git('ls-files','-o','--exclude-standard').splitlines())
for name,row in [('工作树',[str(qa),branch,sha,f'已跟踪差异 0 项，未跟踪 {untracked} 项。增加 PICO 编辑器单次转动阻力试验，无新包。']),('同步',[branch,rev,sha,'无同名分支','无同名分支',branch,sha,'只更新本地 A 编辑器落杯试验。Windows 仍取 106fce62，APK 仍取 df67beee，未推送。'])]:
 f=m/(name+'.csv')
 orig=f.read_bytes()
 r=list(csv.reader(io.StringIO(orig.decode('utf-8-sig'))))
 assert len(row)==len(r[0]) and not any(sha in x for x in r)
 buf=io.StringIO(newline='')
 csv.writer(buf,lineterminator='\r\n').writerow(row)
 new=orig+(b'' if orig.endswith(b'\n')else b'\r\n')+buf.getvalue().encode()
 assert list(csv.reader(io.StringIO(new.decode('utf-8-sig'))))[-1]==row
 writes[f]=(orig,new)
backup=o.parent/'Before'/('PulseQA-'+datetime.datetime.now().strftime('%H%M%S'))
backup.mkdir()
for f,(orig,new)in writes.items():(backup/f.name).write_bytes(orig)
for f,(orig,new)in writes.items():
 assert f.read_bytes()==orig
 f.write_bytes(new)
 assert f.read_bytes()==new
print('synced',backup,sha)
