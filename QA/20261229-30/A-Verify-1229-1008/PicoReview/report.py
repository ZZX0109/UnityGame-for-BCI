from pathlib import Path
from collections import defaultdict,Counter
import json, csv,re,subprocess,datetime
out=Path(__file__).resolve().parent
root=out.parents[1]
rows={}
for n in ('manifest.ndjson','extra.ndjson'):
 for line in (out/n).read_text(encoding='utf8').splitlines():
  item=json.loads(line)
  rows[item['path']]=item
assert all(r.get('name') and r.get('scenes') and 'error' not in r for r in rows.values())
files=defaultdict(list)
for apk in rows.values(): files[apk['sha256']].append(apk)
def save(path,header,body):
 with (out/path).open('w',encoding='utf-8-sig',newline='')as f:
  w=csv.writer(f);w.writerow(header.split(','))
  for r in body:
   assert len(r)==len(header.split(',')),r
   w.writerow(r)
save('APK文件核对.csv','文件,包名,名称,版本,版本码,场景资源路径,引擎,含ARM64引擎库,字节,文件SHA256,同摘要文件数',[
 (a['path'],a['name'],a['label'],a['versionName'],a['versionCode'],' | '.join(a['scenes']),a['engine'],'是' if a['arm64'] else '否',a['size'],a['sha256'],len(files[a['sha256']]))for a in sorted(rows.values(),key=lambda r:(r['name'],r['sha256'],r['path']))])
def rootpath(rel):return str((root/rel).as_posix())
def sha(s):
 return subprocess.run(['git','-C',str(root/'Opt'),'rev-parse','--verify',s+'^{commit}'],check=True,capture_output=True,text=True).stdout.strip()
adl=sha('4feab4fe')
adlu=sha('54918f9c')
dl=sha('3c4222ff')
arm=sha('6d37a9d2')
wrist=sha('4b69a062')
q='Neuralife_ManualQA/'
outs=q+'V2/outputs/'
old='未核实'
no='交付记录未安装'
notrun='未启动（交付记录）'
signed='已构建，历史验签通过'
found='已发现并读取包信息'
unverified='待核实'
kept='历史对照'
evidence='PicoReview/APK文件核对.csv'
patch='基线加本地差异'
known={}
def register(prefix,role,source,scope,proof,installed=old,launched=old,state=found):
 hits=[x for x in files if x.startswith(prefix)]
 assert len(hits)==1,prefix
 known[hits[0]]=(role,source,scope,proof,installed,launched,state)
register('7aa0d3a96c','PICO 五任务首测候选',adl,'整合报告归属，核对输出路径及版本，缺原始 APK 摘要','Opt/Docs/Integration/PRESERVATION.md · D:/NeuralifeQA/NextEvidence/pico.log 第 16688 行及 apk-check.txt',no,notrun,signed)
assert next(r for r in rows.values() if r['sha256'].startswith('7aa0d3a96c'))['size']==44089444
register('331c620fce',kept,adlu,'构建报告与完整文件摘要匹配','Opt/Docs/Integration/FINAL_REPORT.md',no,notrun)
for name,base in [('E50-V2','3d60510d'),('E50-Delivery','5303e49f')]:
 p=root/(name+'/PICO/NeuralifeWheelchair.apk')
 a=rows[p.as_posix()]
 assert a['versionName'].endswith(sha(base))
 register(a['sha256'],'独立车型首测候选' if name=='E50-V2' else kept,sha(base),'APK 版本内含完整提交号，独立分支',name+'/README.md · '+name+'/PICO/signature.txt',no,notrun,signed)
register('aa230ad82e','独立 Orbit 对照',sha('e8c5d7df'),'APK 版本内含完整提交号',outs+'Chair-Orbit-20261224/README.md')
for version,part,code in [('1.0.3','d4f8dd19fc','103'),('1.0.4','467b6d997c','104')]:
 log=q+'V2/Records/PICO-08/VR'+code+'-20261224/deploy.log'
 assert next(h for h in files if h.startswith(part)) in (root/log).read_text(encoding='utf-8-sig')
 register(part,'双臂首测候选' if code=='104' else '历史对照，前臂穿插待复核',arm,patch,outs+'VR08-v'+code+'-20261224/复测说明.md · '+log,'2026-12-24 已核实','2026-12-24 已启动')
for prefix,base in [('91346b48a7',dl),('47b7266c7e',arm)]:
 register(prefix,kept,base,patch,outs+'VR16-20261224/复测说明.md · index.json','交付时未自动安装','交付时未自动启动',signed)
for prefix in ['13ea60e0','14f1e5c3']:
 proof=outs+'PICO-ADL5-'+prefix+'/index.json'
 assert json.loads((root/proof).read_text(encoding='utf-8-sig'))['sha256'] in files
 register(prefix,kept,dl,patch,proof,'2026-12-24 记录已安装' if prefix=='13ea60e0' else '当次设备未连接')
register('2e7ef71a0d','暂停使用，待溯源',unverified,'索引候选，同包名版本有不同摘要',q+'人工测试索引.md #32')
register('809b82781d','暂停使用，待溯源',unverified,'安装表有此摘要，源码与设备现状未核实','Neuralife_Candidate/Evidence/VR-AA-1217/installed-final.csv')
register('f168cea154','独立腕部对照',wrist,'历史交付基线，工作树含本地改动','Neuralife_R3_B_20261221/BUILD_INDEX.md · '+q+'人工测试索引.md #31')
suffix={'barehandfreedomlab':'裸手 #32','barehandfreedomlab.dualarms':'双臂 #08','barehandfreedomlab.training.w02':'腕部 W02 #31','dailyhands.adl5':'五项生活任务 ADL5','dailyhands':'旧 Daily Hands','wheelchair.vr':'独立虚拟轮椅'}
result=[]
for h,group in files.items():
 a=group[0]
 if a['name'].removeprefix('com.neuralife.') not in suffix:continue
 module=suffix[a['name'].removeprefix('com.neuralife.')]
 role,source,scope,proof,installed,launched,state=known.get(h,('仅存档',unverified,'缺少精确对应的构建来源',evidence,old,old,found))
 embedded=re.fullmatch(r'1\.0\+([0-9a-f]{40})',a['versionName'])
 if embedded and source==unverified:
  source=embedded[1]
  scope='仅 APK 版本声明，工作树差异未核实'
 verify=out/('verify-'+h[:12]+'.txt')
 if verify.is_file():
  assert 'Verified using v2 scheme (APK Signature Scheme v2): true' in verify.read_text(encoding='utf-8-sig')
  state='已读取包信息，本轮 v2 验签通过'
  proof+=' · PicoReview/'+verify.name
 result.append((module,'PICO',role,a['path'],a['name'],a['versionName'],a['versionCode'],source,scope,' | '.join(a['scenes']),state,installed,launched,'待测',h,proof))
result.sort(key=lambda r:(0 if '首测' in r[2] else 1 if '暂停' in r[2] else 2,r[0],r[5],r[3]))
assert not any(('goose' in a['name'].lower() or 'goose' in ''.join(a['scenes']).lower()) for a in rows.values())
result.insert(3,('鹅湾','PICO','BLOCKED 缺独立包','未发现','未核实','未核实','未核实','未核实','现有源码不能证明已打包','未核实，仅源码有 GooseTable','未发现对应 APK','未核实','未核实','BLOCKED','','GooseD/Tools/GooseCove/README.md · PicoReview/APK文件核对.csv'))
save('构建清单.csv','模块,平台,用途,文件,包名,版本,版本码,来源SHA,源码状态,场景,构建,安装,启动,人工通过,文件SHA256,证据',result)
print(len(rows),len(files),len(result),Counter(r[0]for r in result))
print([(p,(root/p).is_file()) for p in ['E50-Delivery/PICO/signature.txt','E50-V2/PICO/signature.txt',outs+'Chair-Orbit-20261224/README.md']])

