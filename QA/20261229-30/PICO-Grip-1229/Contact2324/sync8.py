from pathlib import Path
p=Path('PICO-Grip-1229')
qa=Path('A-Sim-1229')
import csv,hashlib,json,io,datetime,subprocess
root=Path.cwd()
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode('utf8').strip()
expected='df67beeeb68dedf63f0adcae677686088d35defc'
branch='qa/neuralife-a-isolated-1229'
remote='5e68521ac3fb7b958b3538f706191bc7d68f5cdf'
before='73044048e3976b84aa1a705de87b3e332cec9cb8'
deliver=p/'Pack'/'Candidate8'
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
assert info['sha256']==digest(apk) and info['version']=='1.0.8' and info['versionCode']==9
assert info['source_inventory_sha256']==digest(deliver/'source.json')
assert info['package']=='com.neuralife.dailyhands.adl5'
assert info['log_sha256']==digest(deliver/'unity.log')
assert not (qa/'Temp/UnityLockfile').exists()
assert info['same_signer_as_original']
assert info['certificate_sha256']==json.loads((p/'Pack/Candidate7/manifest.json').read_text())['certificate_sha256']
assert git('status','--short','-uno')==''
assert (p/'Contact2324/交付与复核.md').is_file()
folder=Path('Neuralife_ManualQA')
entries={
 'APK':[str(apk.resolve()),info['package'],info['version'],str(info['versionCode']),str(apk.stat().st_size),info['sha256']],
 '核验':[str(doc.resolve()),'True',digest(doc)],
 '同步':[branch,before,expected,'无同名分支','无同名分支',branch,expected,'本地 PICO ADL 5 独立候选，本地缓存 origin/optimization/hands-unified-1228 为 5e68521a，未推送'],
 '工作树':[str(qa.resolve()),branch,expected,'交付时已跟踪差异 '+str(len(git('diff','--name-only','HEAD').splitlines()))+' 项，未跟踪 '+str(len(git('ls-files','-o','--exclude-standard').splitlines()))+' 项。构建前清单 PICO-Grip-1229/Pack/Candidate8/source.json'],
 '功能入口':['P0-GRIP-1229-V8　ADL 5 杯瓶指尖贴合与松手','独立练习候选，PICO 未复测','optimization/hands-unified-1228',remote,branch,expected,str(qa.resolve()),'Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity',str(apk.resolve()),'dailyTask=2 dailyMetrics=true dailyGripTrace=true dailyGripGuard=true dailyPracticeMs=0 dailyFirmVessels=false dailyPreserveReleasePose=false dailyProtectVesselPalm=false','同包名须核实签名、版本和 SHA-256，PICO 未复测','PICO 裸手，倒牛奶，左手杯 1，右手牛奶瓶 2','不选 Training、PCVR 或 Windows，禁用 dailyReplay','实机分项三次，复现后同条件 10 对，先抬再静持、平移、转腕、张手、遮挡和失焦','区分接触与物权，预期主动张开及时放手、独立物体无连带解绑。缺小指当前仍会中止，记录原始首因和误吸回']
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
needle='### P0-GRIP-1229-V7　ADL 5 杯瓶松手与掌面分项 · PICO 未复测'.encode('utf8')
assert orig.count(needle)==1
card=f'''### P0-GRIP-1229-V8　ADL 5 杯瓶指尖贴合与松手 · PICO 未复测

[独立 APK](../PICO-Grip-1229/Pack/Candidate8/Neuralife-ADL5.apk) · [构建清单](../PICO-Grip-1229/Pack/Candidate8/manifest.json) · [松手待测](../PICO-Grip-1229/Contact2324/松手实机待测.csv) · [掌面待测](../PICO-Grip-1229/Contact2324/掌面实机待测.csv) · [证据与限制](../PICO-Grip-1229/Contact2324/交付与复核.md)

- 版本　Neuralife ADL 5，com.neuralife.dailyhands.adl5，1.0.8 (9)，DailyTaskLab。SHA-256 为 {info["sha256"]}。本地 {branch} @ {expected}。本地缓存 origin/optimization/hands-unified-1228 为 {remote}。WinA3 不变。
- 单项　先核对前台应用、版本、包摘要和模式。ADL 5 选“倒牛奶”，确认显示“实时”，左手杯 1，右手奶瓶 2。若为 Training 则转原应用诊断卡。正式评测 0 ms，练习开关默认关。
- 练习　同包同手同条件，打开保护与诊断，50 ms、dailyFirmVessels=false。按表各自独立比较 dailyPreserveReleasePose 或 dailyProtectVesselPalm，另一项保持关闭。按真实日志分组。张手和转腕分开测，补做转腕中张手。核查主动松手、释放前后偏移、物件弹跳、手掌与杯壁、独立持物、失追与失焦。检查食指、小指间隙和无名指穿壁，特别关注遮挡下的转腕与主动张手。缺小指仍中止本手。不得用软件回放认定用户掉落首因。设备和真人操作均待测。

'''
if b'### P0-GRIP-1229-V8' not in orig:writes[f]=(orig,orig.replace(needle,card.replace('\n','\r\n').encode('utf8')+needle))
if f in writes:
 updated=writes[f][1]
 old='桌面取杯试验 605f1292 尚未通过，PICO 分项后继为 73044048。'.encode()
 new='桌面取杯试验 605f1292 尚未通过，[离线腕姿复核](../A-Week-1229/Wrist2224/复核.md) 另列。PICO 分项后继为 df67beee。'.encode()
 assert updated.count(old)==1
 writes[f]=(orig,updated.replace(old,new))
if writes:
 backup=p/'Before'/('ManualQA-'+datetime.datetime.now().strftime('%H%M%S'));backup.mkdir()
 for f,(orig,updated) in writes.items():(backup/f.name).write_bytes(orig)
 for f,(orig,updated) in writes.items():
  assert f.read_bytes()==orig
  f.write_bytes(updated)
  assert f.read_bytes()==updated
print([f.name for f in writes])