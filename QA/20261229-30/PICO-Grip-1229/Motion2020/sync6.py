from pathlib import Path
p=Path('PICO-Grip-1229')
qa=Path('A-Sim-1229')
import csv,hashlib,json,io,datetime,subprocess
root=Path.cwd()
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode('utf8').strip()
expected='fe3d8d85334738e89b44c2345884377db3736bbd'
branch='qa/neuralife-a-isolated-1229'
remote='5e68521ac3fb7b958b3538f706191bc7d68f5cdf'
before='314a5228f5d49800c4d45804742926dae41627b5'
deliver=p/'Pack'/'Candidate6'
doc=deliver/'manifest.json'
def digest(f):
 h=hashlib.sha256()
 with f.open('rb') as s:
  for b in iter(lambda:s.read(1024*1024),b''):h.update(b)
 return h.hexdigest()
info=json.loads(doc.read_text(encoding='utf-8-sig'))
apk=deliver/'Neuralife-ADL5.apk'
assert expected==info['source_revision']==git('rev-parse','HEAD')
assert branch==git('branch','--show-current')==info['build_branch']
assert git('rev-parse','origin/optimization/hands-unified-1228')==remote
assert info['sha256']==digest(apk) and info['version']=='1.0.6' and info['versionCode']==7
assert info['source_inventory_sha256']==digest(deliver/'source.json')
assert info['package']=='com.neuralife.dailyhands.adl5'
assert info['log_sha256']==digest(deliver/'unity.log')
assert not (qa/'Temp/UnityLockfile').exists()
assert info['same_signer_as_original']
assert info['certificate_sha256']==json.loads((p/'Pack/Candidate5/manifest.json').read_text())['certificate_sha256']
assert git('status','--short','-uno')==''
assert (p/'Motion2020/驱动与复测.md').is_file()
folder=Path('Neuralife_ManualQA')
entries={
 'APK':[str(apk.resolve()),info['package'],info['version'],str(info['versionCode']),str(apk.stat().st_size),info['sha256']],
 '核验':[str(doc.resolve()),'True',digest(doc)],
 '同步':[branch,before,expected,'无同名分支','无同名分支',branch,expected,'本地 PICO ADL 5 独立候选，远端 optimization/hands-unified-1228 仍为 5e68521a，未推送'],
 '工作树':[str(qa.resolve()),branch,expected,'交付时已跟踪差异 '+str(len(git('diff','--name-only','HEAD').splitlines()))+' 项，未跟踪 '+str(len(git('ls-files','-o','--exclude-standard').splitlines()))+' 项。构建前清单 PICO-Grip-1229/Pack/Candidate6/source.json'],
 '功能入口':['P0-GRIP-1229-V6　ADL 5 持杯练习对照','独立练习候选，PICO 未复测','optimization/hands-unified-1228',remote,branch,expected,str(qa.resolve()),'Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity',str(apk.resolve()),'dailyTask=2 dailyMetrics=true dailyGripTrace=true dailyGripGuard=true dailyPracticeMs=0 dailyFirmVessels=false','同包名须核实签名、版本和 SHA-256，设备当前未连接','PICO 裸手，倒牛奶，左手杯 1，右手牛奶瓶 2','不选 Training、PCVR 或 Windows，禁用 dailyReplay','实机分项三次，复现后同条件 10 对，先抬再静持、平移、转腕、张手、遮挡和失焦','区分接触与物权，预期主动张开及时放手、独立物体无连带解绑。缺小指当前仍会中止，记录原始首因和误吸回']
}
writes={}
for name,row in entries.items():
 f=folder/(name+'.csv')
 original=f.read_bytes()
 content=original.decode('utf-8-sig')
 allrows=list(csv.reader(io.StringIO(content)))
 assert len(row)==len(allrows[0]),name
 if row in allrows:continue
 assert not any(r and row[0]==r[0] and name in ('APK','功能入口') for r in allrows),name
 data=io.StringIO(newline='')
 csv.writer(data,lineterminator='\r\n').writerow(row)
 updated=original+(b'' if original.endswith(b'\n') else b'\r\n')+data.getvalue().encode('utf8')
 assert list(csv.reader(io.StringIO(updated.decode('utf-8-sig'))))[-1]==row
 writes[f]=(original,updated)
f=folder/'人工测试索引.md'
orig=f.read_bytes()
needle='### P0-GRIP-1229-V5　ADL 5 裸手抓取 · PICO 未复测'.encode('utf8')
assert orig.count(needle)==1
card=f'''### P0-GRIP-1229-V6　ADL 5 持杯练习对照 · PICO 未复测

[独立 APK](../PICO-Grip-1229/Pack/Candidate6/Neuralife-ADL5.apk) · [构建清单](../PICO-Grip-1229/Pack/Candidate6/manifest.json) · [实机待测表](../PICO-Grip-1229/Pack/Device/实机待测说明.md) · [练习驱动对照](../PICO-Grip-1229/Motion2020/练习实机待测.csv) · [完整交付](../PICO-Grip-1229/Motion2020/驱动与复测.md)

- 版本　Neuralife ADL 5，com.neuralife.dailyhands.adl5，1.0.6 (7)，DailyTaskLab。SHA-256 为 {info["sha256"]}。本地 {branch} @ {expected}，GitHub 优化分支仍为 {remote}。原版与 WinA3 保留。
- 入口　核对设备前台应用后，裸手打开“倒牛奶”，先用左手握杯 1，右手持牛奶瓶 2。界面应显示“实时”。常规评测使用 0 ms，新驱动默认关闭。单独比较练习时，两组均用 50 ms、dailyGripGuard=true，仅切换布尔 dailyFirmVessels，按日志分组。Training 的“诊断”按钮属于另一应用。
- 待测　按表分开测抬起、静持、平移、转腕、主动松手、失追和失焦。加测换指后落杯、桌面张手和主动转腕落杯。知道主动松手时刻时才计时。核查物品不粘手、另一手不丢物、无误计分。部分关节缺失仍触发本手中止。实机原因未知。原始日志与录像仅在授权目录留存。

'''
if b'### P0-GRIP-1229-V6' not in orig:writes[f]=(orig,orig.replace(needle,card.replace('\n','\r\n').encode('utf8')+needle))
if writes:
 backup=p/'Before'/('ManualQA-'+datetime.datetime.now().strftime('%H%M%S'));backup.mkdir()
 for f,(orig,updated) in writes.items():(backup/f.name).write_bytes(orig)
 for f,(orig,updated) in writes.items():
  assert f.read_bytes()==orig
  f.write_bytes(updated)
  assert f.read_bytes()==updated
print([f.name for f in writes])