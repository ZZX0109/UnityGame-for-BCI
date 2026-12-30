"""Local-only provenance snapshot. Run from any directory with Python 3.10+."""
import csv, datetime, hashlib, json, struct, subprocess, xml.etree.ElementTree as ET
from pathlib import Path

out = Path(__file__).resolve().parent
top = out.parents[1]
download = Path.home() / "Downloads"
proj = top / "E50"
wheel = Path("Assets/Neuralife/Wheelchair")
design = Path("Design/Wheelchair")
glbs, cases, inventory = [], [], []
def git(*args):
    return subprocess.check_output(['git', *args],cwd=proj)

def summarize(path):
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda:stream.read(1048576), b''):
            digest.update(chunk)
    return digest.hexdigest()

def origin(name):
    item = name.lower()
    if item.startswith('downloads/'):
        return "本机用户提供，未核定再分发许可", "文档或本机参考，场景未引用"
    if item.startswith('e50-c-1229/baseline/'):
        return ("V2 基线，留本机", "旧版遮蔽数据备份" if item.endswith(".bytes") else "V2 加探针的复验证据，详见 TestRuns.csv")
    if item.startswith('e50/'):
        if 'elena' in item:
            return 'Elena FF，改作遵循 CC BY-SA 4.0，见 Design/Wheelchair/Elena.md', '手部或署名，按 Resources/ElenaDriveHands 加载'
        if item.endswith(".meta"):
            return "项目原有或 Unity 生成", "资源导入参数与 GUID"
        if '/orbit/' in item or '/orbit.prefab' in item:
            return "项目既有资源，外部分发权未核", "对照车，经 Resources/Orbit 加载"
        if '/motion/' in item:
            return "项目既有资源，外部分发权未核", "乘员或附件，由 SeatedRider 加载"
        if item.endswith('/rehabchair.fbx'):
            return "项目既有资源，外部分发权未核", "既有资源，未用于 E50 车身生成"
        if item.endswith('.unity'):
            return "项目场景", "挂载 WheelchairIndoor，运行时选车"
        if '/tests/' in item:
            return "项目测试代码", "离线测试或 PlayMode"
        if '/geometry/' in item:
            return "项目共享代码", "Neuralife.Mobility，供 R5 和轮椅引用"
        if '/editor/' in item:
            return "项目编辑器代码", "仅编辑器入口、预览或 GLB 导出"
        if '/runtime/' in item:
            return "项目仿真代码", "运行时生成模型、驾驶或记录"
        if '/resources/e50' in item:
            return "项目生成资源", "Resources.Load，局部遮蔽或着色器"
        if '/design/' in item:
            return "项目工具或关联清单", "仅离线生成与检查"
        return "项目资源，外部分发权未核", "项目依赖"
    label = 'V2' if item.startswith("e50-v2/") else '初版'
    if '/diagnostics/' in item:
        label += '过程件'
    if item.endswith('.glb'):
        use = '离线展示，不在场景实例化'
    elif item.endswith(('.png','.jpg','.html','.jpeg','.webp')):
        use = '本地渲染或对照图'
    elif item.endswith('.xml'):
        use = '验证记录或配置，详见 TestRuns.csv'
    elif item.endswith(('.exe','.apk','.zip')):
        use = '本机构建或交付档案，未运行'
    else:
        use = '本机交付记录或依赖，未执行'
    return label+'项目交付，第三方权利按原许可，留本机', use

def add(path, name, committed='', state=''):
    size=path.stat().st_size
    timestamp=datetime.datetime.fromtimestamp(path.stat().st_mtime).astimezone().isoformat(timespec='seconds')
    digest=summarize(path)
    rights, use=origin(name)
    if path.suffix.lower()=='.glb':
        with path.open('rb') as stream:
            magic, version, length, n, tag=struct.unpack('<4sIIII', stream.read(20))
            assert magic==b'glTF' and version==2 and length==size and tag==0x4e4f534a
            data=json.loads(stream.read(n))
        pos={p['attributes']['POSITION'] for m in data['meshes'] for p in m['primitives']}
        idx=[p['indices'] for m in data['meshes'] for p in m['primitives']]
        vertices=sum(data['accessors'][i]['count'] for i in pos)
        faces=sum(data['accessors'][i]['count'] for i in idx)//3
        glbs.append([name,timestamp,size,digest,len(data['meshes']),vertices,faces,len(data['materials']),data['asset'].get('generator','')])
    if path.suffix.lower()=='.xml' and path.name!='config.xml':
        r=ET.parse(path).getroot()
        if r.tag=='test-run':
            fields=['start-time','end-time','total','passed','failed','skipped','inconclusive']
            status=[r.get(k,'') for k in fields]
            raw=r.findall('.//test-case')
            assert int(r.get('total'))==len(raw)
            for kind in ('passed','failed','skipped','inconclusive'):
                assert int(r.get(kind,'0'))==sum(1 for c in raw if c.get('result','').lower()==kind)
            cases.append([name,digest,*status])
    inventory.append([name,timestamp,size,digest,committed,state,rights,use])

def write(name, headers, rows):
    with (out/name).open('w',encoding='utf-8-sig', newline='') as f:
        w=csv.writer(f)
        w.writerow(headers.split())
        w.writerows(rows)

base='3d60510de42f127a434c796092aea009914dd78c'
tracked=git('ls-tree','-r','--name-only',base,'--',wheel.as_posix(),design.as_posix()).decode().splitlines()
baseline={}
for part in tracked:
    baseline[part]=hashlib.sha256(git('show',base+':'+part)).hexdigest()
edited=set(git('diff','--name-only',base,'--',wheel.as_posix(),design.as_posix()).decode().splitlines())
for target in (proj/wheel,proj/design,top/'E50-V2',top/'E50-Delivery'):
    for p in sorted(target.rglob('*')):
        if not p.is_file() or '__pycache__' in p.parts: continue
        path=p.relative_to(top).as_posix()
        if p.is_relative_to(proj):
            short=p.relative_to(proj).as_posix()
            state='相对 V2 修改' if short in edited else ('V2 已跟踪' if short in baseline else '本机新增')
            add(p,path,baseline.get(short,''),state)
        else: add(p,path)
for p in sorted(download.glob('*E50*')):
    for member in ([p] if p.is_file() else sorted(p.rglob('*'))):
        if member.is_file(): add(member,'Downloads/'+member.relative_to(download).as_posix())
for p in [out.parent/'Baseline'/'Original.xml',out.parent/'Baseline'/'E50Cavity-V2.bytes']:
    add(p,p.relative_to(top).as_posix())
write('Assets.csv','path local_mtime bytes sha256 git_3d60510d_source_sha256 state source_or_rights usage',inventory)
write('Geometry.csv','path local_mtime bytes sha256 meshes vertices triangles materials generator',glbs)
write('TestRuns.csv','path sha256 start_utc end_utc total passed failed skipped inconclusive',cases)
lookup={a[0]:a[3] for a in inventory}
verified=[]
for delivery in ('E50-V2','E50-Delivery'):
    hashes=(top/delivery/'SHA256SUMS.txt').read_text(encoding='utf-8-sig').splitlines()
    for line in hashes:
        target,rel=line.split('  ',1)
        name=delivery+'/'+rel.replace('\\','/')
        status='OK' if lookup.get(name,'')==target.lower() else ('missing' if name not in lookup else 'mismatch')
        verified.append([name,target,lookup.get(name,''),status])
write('Verification.csv','path declared_sha256 observed_sha256 check',verified)
print('Assets',len(inventory),'GLB',len(glbs),'XML',len(cases),'verified',len(verified),'mismatches',sum(v[-1]!='OK' for v in verified))
print('Generated',datetime.datetime.now().astimezone().isoformat(timespec='seconds'))
for row in glbs: print(*row)
for row in cases:
    if '/Diagnostics/' not in row[0]: print(*row)
