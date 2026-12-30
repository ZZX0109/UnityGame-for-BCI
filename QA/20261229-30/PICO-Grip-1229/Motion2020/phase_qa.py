from pathlib import Path
import datetime,csv,io,hashlib,subprocess
o=Path(__file__).resolve().parent
qa=o.parent.parent/'A-Sim-1229'
m=qa.parent/'Neuralife_ManualQA'
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode().strip()
sha='291a4647fa3959f90a8f6fdb44169f3c7edaf6ec'
rev='fe3d8d85334738e89b44c2345884377db3736bbd'
branch='qa/neuralife-a-isolated-1229'
assert git('rev-parse','HEAD')==sha and git('branch','--show-current')==branch and not git('status','--short','-uno')
assert not (qa/'Temp/UnityLockfile').exists() and (o/'同相位复测.md').is_file()
f=m/'人工测试索引.md'
orig=f.read_bytes()
tag='### P0-GRIP-1229-V6　ADL 5 持杯练习对照 · PICO 未复测'.encode()
assert orig.count(tag)==1 and sha.encode() not in orig
note=f'- [同相位复测](../PICO-Grip-1229/Motion2020/同相位复测.md)　出包后的本地编辑器测试更新至 {sha}，仅增加配对时序核对。1.0.6 构建仍为 fe3d8d85，保留原驱动为默认，PICO 真人和实机结果待测。'
writes={f:(orig,orig.replace(tag,tag+b'\r\n\r\n'+note.encode()))}
report=o/'驱动与复测.md'
orig=report.read_bytes()
assert '同相位复测.md'.encode() not in orig
writes[report]=(orig,orig+'\n## 出包后补测\n\n[对齐完整物理步顺序的三次筛查与十次配对](同相位复测.md)使用同一产品代码，另加编辑器时序验证。与上文未对齐的试次分列。\n'.encode())
untracked=len(git('ls-files','-o','--exclude-standard').splitlines())
for name,row in [('工作树',[str(qa),branch,sha,f'已跟踪差异 0 项，未跟踪 {untracked} 项。仅在 fe3d8d85 后增加同相位编辑器测试，不改变已交付 APK。']),('同步',[branch,rev,sha,'无同名分支','无同名分支',branch,sha,'本机仅更新 PicoGripJourneyTests，版本仍取 fe3d8d85，未推送。'])]:
 f=m/(name+'.csv')
 orig=f.read_bytes()
 r=list(csv.reader(io.StringIO(orig.decode('utf-8-sig'))))
 assert len(row)==len(r[0]) and not any(sha in x for x in r)
 buf=io.StringIO(newline='')
 csv.writer(buf,lineterminator='\r\n').writerow(row)
 new=orig+(b'' if orig.endswith(b'\n')else b'\r\n')+buf.getvalue().encode()
 assert list(csv.reader(io.StringIO(new.decode('utf-8-sig'))))[-1]==row
 writes[f]=(orig,new)
backup=o.parent/'Before'/('PhaseQA-'+datetime.datetime.now().strftime('%H%M%S'))
backup.mkdir()
for f,(orig,new)in writes.items():(backup/f.name).write_bytes(orig)
for f,(orig,new)in writes.items():
 assert f.read_bytes()==orig
 f.write_bytes(new)
 assert f.read_bytes()==new
print('synced',backup,sha)
