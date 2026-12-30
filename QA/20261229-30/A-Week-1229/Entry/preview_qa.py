"""Build an evidence-backed QA preview. Publishing is explicit and guarded by exact digests."""
import argparse, csv, hashlib, io, json, os, re, subprocess, sys
from datetime import datetime
from pathlib import Path
from xml.etree import ElementTree
from urllib.parse import quote
from check_entry import verify

ENTRY=Path(__file__).resolve().parent
EV=ENTRY.parent
WS=EV.parent
QA=WS/'Neuralife_ManualQA'
PROJECT=WS/'A-Sim-1229'
TARGETS=('人工测试索引.md','功能入口.csv','工作树.csv','核验.csv','Windows.csv','Unity.csv','同步.csv')
def check(ok,why):
    if not ok: raise ValueError(why)
def read(p): return p.read_text(encoding='utf-8-sig').strip() if p.is_file() else ''
def js(p): return json.loads(read(p))
def dig(b): return hashlib.sha256(b).hexdigest()
def digest(p):
    h=hashlib.sha256()
    with p.open('rb') as f:
        for block in iter(lambda:f.read(1024*1024),b''): h.update(block)
    return h.hexdigest()
def git(*args):
    return subprocess.check_output(['git','--no-optional-locks','-C',str(PROJECT),*args],encoding='utf8').strip()
def rel(p):return p.relative_to(WS).as_posix()
def link(label,p):return '['+label+'](../'+quote(rel(p),safe='/')+')'
def words(s):return re.sub(r'\s+',' ',s.strip())
def lines(b):return list(csv.reader(io.StringIO(b.decode('utf-8-sig'),newline='')))
def encode(rows):
    s=io.StringIO(newline='')
    csv.writer(s,lineterminator='\r\n').writerows(rows)
    return s.getvalue().encode('utf8')
def movie(d,sha):
    log=read(d/'player.log')
    route=re.search(r'\[E50Demo\] (?:FAIL |PASS )?route=(\w+)',log)
    route=route[1] if route else 'cut' if 'input=ADL preset' in log else 'unknown'
    error=re.search(r'^\[E50Demo\] FAIL route=\w+ frame=(\d+) last=(\S+) reason=(.*?) trial=',log,re.M)
    fail=re.search(r'^\[A-Record\] FAIL frames=(\d+) errors=\d+ reason=(.*)$',log,re.M)
    code=read(d/'exit.txt')
    if error:return route,False,'失败，第 '+error[1]+' 帧 '+error[2]+'，'+error[3]
    if fail:return route,False,'失败，已录 '+fail[1]+' 帧，'+words(fail[2])
    if not code:return route,False,'尚无进程退出记录'
    if code!='0':return route,False,'失败，进程退出 '+code
    if not (d/'film.json').is_file():return route,False,'未完成录像核验'
    try:
        m=js(d/'film.json')
        check(m['sha']==sha and m['build']==d.parent.name and '[A-Record] '+sha+' input=' in log,'录像版本不符')
        route=m['route']
        check(m['source']==('ADL preset' if route=='cut' else 'SyntheticMouse'),'输入来源不符')
        check(digest(d/'player.log')==m['log_sha256'] and digest(d/'frames/frames.tsv')==m['tsv_sha256'] and
              digest(d/(d.name+'.mp4'))==m['mp4_sha256'],'录像或记录摘要不符')
        n=int(m['stream']['nb_read_frames'])
        check('[A-Record] PASS frames='+str(n)+' errors=0 reason=done' in log,'无同帧数通过凭据')
        if route=='cut':
            check('cut complete=True' in log,'预设未完成')
            return route,True,'切片预设完成，录像已核对，穿入和滚动另测'
        check('[E50Demo] PASS route='+route+' ' in log,'无驾驶通过记录')
        if not (d/'e50-check.json').exists():return route,False,'缺少订单核对'
        checkdata=js(d/'e50-check.json')
        check(checkdata['passed'] is True and checkdata['source']=='SyntheticMouse' and checkdata['route']==route and
              checkdata['build_sha']==sha and checkdata['frames']==n,'驾驶与录像批次不一致')
        checks=[(o['level'],o['confirmed'],o['goal'],o['status']) for o in checkdata['orders']]
        want={'B':[(5,1,1,'ended')],'K':[(2,1,1,'ended')],'L':[(3,2,2,'ended')],
              'retry':[(3,1,2,'aborted'),(3,2,2,'ended')]}
        check(checks==want[route] and checkdata['regrip_step']<checkdata['reverse_step'] and checkdata['reverse_m']>0,'终态或重握顺序不符')
        return route,True,('1/2 中止，再开 2/2' if route=='retry' else ('2/2' if route=='L' else '1/1'))+f"，重握后倒车 {checkdata['reverse_m']:.3f} m"
    except (OSError,KeyError,ValueError,TypeError) as e:
        return route,False,'证据待核，'+words(str(e))[:110]

def collect(name):
    check(re.fullmatch('[A-Za-z0-9-]+',name),'构建参数只允许单一目录名')
    b=EV/name
    check(b.is_dir() and b.resolve().parent==EV,'非本次构建目录')
    sha=read(b/'base.txt')
    check(re.fullmatch('[a-f0-9]{40}',sha) and read(b/'exit.txt')=='0','未完成构建')
    if name=='WinA2':check(sha=='7b428ace9e7711ea7d64a636477fc218017dcccf','WinA2 实际版本异常')
    head=git('rev-parse','HEAD')
    branch=git('branch','--show-current')
    check(branch=='qa/neuralife-a-isolated-1229' and read(b/'status.txt').splitlines()[0]=='## '+branch,'工作树或构建分支已变化')
    check(git('remote','get-url','origin')=='git@github.com:ZZX0109/UnityGame-for-BCI.git','仓库不符')
    git('merge-base','--is-ancestor',sha,head)
    base='4a1978179b7b567825265894774f795ec1b04c03'
    git('merge-base','--is-ancestor',base,sha)
    version=read(PROJECT/'ProjectSettings/ProjectVersion.txt').splitlines()[0]
    check(version=='m_EditorVersion: 2022.3.62f3c1','Unity 版本待核')
    check(git('show',sha+':ProjectSettings/ProjectVersion.txt').splitlines()[0]==version,'Unity 与构建版本不同')
    check(bool(json.loads(read(PROJECT/'Packages/manifest.json')).get('dependencies')),'包清单缺失')
    for scene in ['Assets/Neuralife/Wheelchair/WheelchairIndoor.unity',
                  'Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity',
                  'Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity',
                  'Assets/VirtualHand/Experiments/R6/Resources/DualExamples.json']:
        git('cat-file','-e',sha+':'+scene)
    status=git('-c','core.quotepath=false','status','--short','--untracked-files=normal')
    statuses=sorted(status.splitlines())
    modified=sum(not s.startswith('??') for s in statuses)
    dirty=f"当前 {modified} 处已跟踪差异，{len(statuses)-modified} 项未跟踪。构建时记录见 {name}/status.txt，产品差异 {(b/'tracked.patch').stat().st_size} 字节"
    program=b/'Windows/Neuralife.exe'
    manager=b/'Windows/Neuralife_Data/globalgamemanagers'
    assembly=any(path.is_file() for path in [b/'Windows/GameAssembly.dll',b/'Windows/Neuralife_Data/Managed/Assembly-CSharp.dll'])
    check((b/'Windows/Neuralife_Data/Managed/Neuralife.R6.dll').is_file(),'缺少 R6 程序集')
    manifest=b/'Windows文件.csv'
    files=list(csv.DictReader(io.StringIO(read(manifest))))
    expected={}
    for row in files:
        path=(b/row['相对路径']).resolve()
        check(path.is_relative_to((b/'Windows').resolve()) and path not in expected,'包清单路径重复或越界')
        check(path.is_file() and path.stat().st_size==int(row['字节数']) and digest(path)==row['SHA256'].lower(),'构建文件变动 '+str(path))
        expected[path]=row['SHA256'].lower()
    check(set(expected)==set(p.resolve() for p in (b/'Windows').rglob('*') if p.is_file()),'构建目录与清单不一致')
    verify_files=[program,manager,b/'Windows/UnityPlayer.dll',b/'Windows/Neuralife_Data/Managed/Neuralife.R6.dll']
    checks=[[str(p),True,expected[p.resolve()]] for p in verify_files]
    launcher=EV/'启动 Neuralife.lnk'
    shortcut=b/'shortcut.json'
    link_ok=False
    if shortcut.is_file() and launcher.is_file():
        sc=js(shortcut)
        link_ok=(sc['Build']==name and sc['SHA']==sha and Path(sc['Target'])==program and
                 Path(sc['Shortcut'])==launcher and Path(sc['Folder'])==program.parent and
                 sc['Manifest'].lower()==digest(manifest) and launcher.stat().st_mtime<=shortcut.stat().st_mtime+1)
        if link_ok:checks.append([str(manifest),True,sc['Manifest'].lower()])
    smoke='启动检查未完成'
    verified=False
    if (b/'smoke-exit.txt').exists():
        try:
            snapshot=verify(b,False)
            check(snapshot['build']==sha,'启动版本不同')
            if (b/'entry.json').exists():
                check(js(b/'entry.json')==snapshot,'入口检查与已有报告不同')
            verified=True
            smoke='34 场景启动零错误，七个 EX 入口已查，EX05 为七轴模式，另六项有独立导出'
        except (OSError,ValueError,KeyError) as exc:smoke='启动检查待核，'+words(str(exc))[:120]
    takes=[]
    for p in sorted(b.glob('*/player.log')):
        d=p.parent
        if not re.fullmatch('[A-Za-z0-9_-]+',d.name): continue
        route,passed,why=movie(d,sha)
        takes.append((d,route,passed,why))
    native=[]
    for p in sorted(EV.glob('*/tests.xml')):
        batch=p.parent
        if read(batch/'base.txt')!=sha or not (batch/'exit.txt').exists():continue
        if (batch/'tracked.patch').stat().st_size:continue
        root=ElementTree.parse(p).getroot()
        if int(root.get('total','0'))>0:
            native.append(link(batch.name,p)+f" 通过 {root.get('passed')}、失败 {root.get('failed')}、跳过 {root.get('skipped')}，退出 {read(batch/'exit.txt')}")
    prev=EV/'WinA2'
    failures=[]
    for label in ['L03','Cut']:
        d=prev/label
        if (d/'player.log').exists():
            k,ok,reason=movie(d,read(prev/'base.txt'))
            check(not ok and reason.startswith('失败'),'WinA2 已归档失败记录发生变化，请复核 '+label)
            failures.append(link('WinA2/'+label,d/'player.log')+' '+reason)
    check(len(failures)==2,'缺少 WinA2 L03 或 Cut 失败原件')
    ref=read(EV/'Baseline/versions.txt')
    baseline=re.search(r'^Optimization ([a-f0-9]{40})$',ref,re.M)[1]
    grouped={}
    for d,k,ok,why in takes:
        grouped.setdefault(k,[]).append(d.name+' '+why)
    def status_for(k):
        if k=='ex':return smoke
        return '。'.join(grouped.get(k,['该包尚无对应的完整复验']))
    tags=[('B','单杯','E50 → DOCKED → B','短按松手、错垫、未稳','按住咖啡，抬起后放在圆垫，松开等落稳','仅正确落稳后确认 1/1，须重新握杆后才能倒车','B'),
          ('K','推盒取杯','E50 → DOCKED → K','推开不足不能隔盒取杯','向右推开蓝盒，再取咖啡放圆垫','遮挡解除且杯子落稳后确认，重握才可倒车','K'),
          ('L','双件早餐','E50 → DOCKED → L','先拿吐司和重复交杯均不计分','先咖啡放圆垫，等 1/2 后吐司放方垫。回中重握，向下拖动倒车','半程仍锁车，2/2 后才允许重握。保留 WinA2/L03 倒车失败','L'),
          ('ESC','半程中止重开','E50 → DOCKED → L','旧局松手和迟到事件不得补分','咖啡落稳 1/2 后按 Esc，回中空格再驻车，等 DOCKED 再按 L','新局 0/2，完成后需重握方可倒车','retry'),
          ('CUT','切土豆','桌面抓握 → 12 切土豆','方柄练习与自动预设均另记','左手稳住土豆左端，右手持圆柄刀，切三片。逐手张开，侧视观察','手指不穿模，三片落稳，不穿板或无故弹跳。保留 WinA2/Cut 启动失败','cut')]
    for i,(title,action,expected_result) in enumerate([
        ('输入与标定','确认手侧后采集并结束','封存成功，缺测不应补帧'),
        ('机构适配','从专项观察指背连杆','试调偏移并观察间隙，记录碰撞'),
        ('伸手抓杯','结束有效记录后重算','支撑与实际持有分别可见'),
        ('RH5 跟随','试离合并重新接管','离合时不续发旧指令'),
        ('七轴臂搬运','检查仿真臂、RH5 与圆柱','七轴模式工作。代理外观、许可细网格分记'),
        ('同输入对照','核对原始输入摘要并跳首差','两个策略分别显示，源不一致时拒绝'),
        ('故障与复盘','两路持杯离桌后在副本注入断流','副本锁止，原始记录不变')],1):
        n=f'EX{i:02d}'
        tags.append((n,title,'外骨骼与遥操作 → '+n,'不接实体，样例回放与手动分记',action,expected_result,'ex'))
    prefix='A-'+name+'-'
    features=[]
    for k,title,target,negative,action,expect,category in tags:
        features.append([prefix+k+'　'+title,'软件候选，人工待测','optimization/hands-unified-1228',baseline,branch,sha,
                         PROJECT.as_posix(),target,program.as_posix(),'-screen-fullscreen 0 -screen-width 1440 -screen-height 900',
                         'Unity 2022.3.62f3c1。'+status_for(category),
                         'Windows 仿真，F1 返回，F5 重开，先保存试次',negative,action,expect])
    marker='<!-- AWeek '+name+' '+sha+' -->'
    title='## 12 月 30 日周演示 · A 统一桌面 '+name+' · 人工待测'
    start=link('启动 Neuralife.lnk',launcher)+' 已核对快捷方式记录' if link_ok else link('Windows 程序',program)+'。统一快捷方式仍待核对'
    more=link('演示卡',EV/'演示卡.html') if (EV/'演示卡.html').exists() and sha in read(EV/'演示卡.html') else ''
    block=[marker,title,'',f"{start}。主页选 E50 轮椅预览，核对未标定车型。切换前保存试次，F1 回主页，F5 重开。{more}",
           '',f"包源 [{sha[:8]}]({quote('../'+rel(b/'base.txt'))}) · {branch} · Unity 2022.3.62f3c1。{link('完整提交与构建源',b/'base.txt')} · {link('本机工程',PROJECT)} · {link('包清单',manifest)}。已对照 {len(files)} 个文件。{smoke}。",'',
           '- **B、K、L**　起点按 L 应拒绝。过门右转至桌前，回中空格驻车，见 DOCKED 后 B 单杯、K 推盒、L 咖啡再吐司。C 仍为原取杯。鼠标按住抬升，短按和错垫不计分。完成后回中再握杆倒车。',
           '- **中断**　L 到 1/2 按 Esc，回中空格重新驻车，再按 L 从 0/2 开始。旧输入不能计分或开车。',
           '- **EX01–07**　输入标定、机构适配、抓杯、RH5 跟随、七轴搬运、同输入对照、故障副本。仅本机仿真。样例与真人操作分记。',
           '- **切片**　桌面抓握 → 12 切土豆。左稳土豆，右持圆柄刀。松手后侧看三片、砧板及手指，方柄练习与预设分记。','',
           '**自动化记录**　以下为合成鼠标或切片预设。人工三次全程与半程重试均待测。']
    if sha.startswith('106fce62') and head.startswith('3be97272'):
        block += ['',link('统一录像页',EV/'演示回放.html')+' · '+link('验收与已知失败',EV/'演示与验收.md')+'。本机源代码后继为 3be97272，仅新增外部通道超时重抓保护和测试。'+link('编辑器专项',EV/'clearEdit/tests.xml')+' · '+link('场景专项',EV/'clearPlay/tests.xml')+'。WinA3 不含此后继补丁，禁止使用外部手接入演示。','']
    block+=['- '+link(d.name,d/'player.log')+'　'+k+'　'+why+(' · '+link('录像',d/(d.name+'.mp4')) if ok else '') for d,k,ok,why in takes]
    if not takes:block.append('- 该构建暂无完成的路线证据。')
    block+=['','**保留失败**　'+'。'.join(failures)+'。后续批次独立记录，不回填旧结果。','',
            '同提交 Unity 结果　'+('。'.join(native) if native else '暂未发现同一提交、无产品差异且已有退出码和 XML 的完整批次。')+'',
            '',f"使用 {prefix} 开头的功能入口。历史回退保留 "+link('win5',WS/'A-Verify-1229-1008/win5/Windows/Neuralife.exe')+'。禁止实体控制，手测反馈另记。','<!-- /AWeek -->','']
    tables={'功能入口.csv':features,'工作树.csv':[[str(PROJECT),branch,head,dirty]],
            '核验.csv':checks,'Windows.csv':[[str(program),True,True,expected[manager.resolve()],assembly]],
            'Unity.csv':[[str(PROJECT),version,True]],
            '同步.csv':[[branch,base,head,'未核对同名远端','未核对同名远端',branch,sha,
                           'A 周演示本机构建 '+name+'。仅核对 Baseline/versions.txt 中优化分支 '+baseline[:8]+'，未推送本地 QA 分支']]}
    return sha,head,status,marker,'\n'.join(block),tables,link_ok,verified

def prepare(name):
    sha,head,status,marker,block,tables,link_ok,verified=collect(name)
    original={k:(QA/k).read_bytes() for k in TARGETS}
    if marker.encode() in original[TARGETS[0]]:
        raise ValueError('索引已包含本构建，拒绝重复添加。')
    md=original[TARGETS[0]]
    end=md.find(b'\n')
    check(end>0 and md[:end].decode('utf-8-sig').strip()=='# Neuralife 人工测试索引','索引首页变化，请核对')
    nl='\r\n' if md[:end].endswith(b'\r') else '\n'
    addition=(nl+block.replace('\n',nl)).encode('utf8')
    rendered={TARGETS[0]:md[:end+1]+addition+md[end+1:]}
    changes={TARGETS[0]:addition}
    for k,rows in tables.items():
        old=original[k]
        names=lines(old)
        check(len(names)>1 and all(len(row)==len(names[0]) for row in names+rows),'表头或列数改变 '+k)
        check(old.endswith(b'\n'),'缺少末行换行 '+k)
        seen={tuple(row) for row in names[1:]}
        add=[]
        for row in rows:
            converted=tuple(str(x) for x in row)
            if converted in seen:continue
            if k=='功能入口.csv':
                check(not any(r[0]==converted[0] for r in seen),'功能编号已存在，拒绝重复写入')
            if k=='Windows.csv':check(not any(r[0]==converted[0] for r in seen),'同路径已有不同的 Windows 记录')
            seen.add(converted)
            add.append(row)
        changes[k]=encode(add)
        rendered[k]=old+changes[k]
        check(len(lines(rendered[k]))==len(names)+len(add),'追加后行数不符 '+k)
    meta={'build':name,'sha':sha,'head':head,'status':status,'shortcut':link_ok,'native_entry':verified,
          'tables':{k:{'before':dig(original[k]),'after':dig(rendered[k]),'bytes_added':len(changes[k])} for k in TARGETS}}
    return meta,original,changes,rendered

def preview(name):
    meta,original,changes,rendered=prepare(name)
    out=ENTRY/('QA-'+name+'-'+datetime.now().strftime('%m%d-%H%M%S-%f'))
    out.mkdir()
    for folder in ['原件副本','增量','合成预览']:
        (out/folder).mkdir()
    for k in TARGETS:
        (out/'原件副本'/k).write_bytes(original[k])
        (out/'合成预览'/k).write_bytes(rendered[k])
        if k.endswith('.md'):
            (out/'增量'/k).write_bytes(changes[k])
        else:
            (out/'增量'/k).write_bytes(b'\xef\xbb\xbf'+encode(lines(original[k])[:1])+changes[k])
        print(k,len(changes[k]),'bytes added')
    (out/'审阅清单.json').write_text(json.dumps(meta,ensure_ascii=False,indent=2),encoding='utf8')
    print('preview',out.name,'smoke',meta['native_entry'],'shortcut',meta['shortcut'])

def publish(review):
    check(re.fullmatch(r'QA-[a-zA-Z0-9-]+',review),'只接受 Entry 内预览名')
    base=ENTRY/review
    check(base.resolve().parent==ENTRY,'无效预览目录')
    planned=js(base/'审阅清单.json')
    meta,original,changes,rendered=prepare(planned['build'])
    check(meta==planned,'工程、证据或 QA 文件已变化，请重新预览')
    check(meta['shortcut'] and meta['native_entry'],'发布前需完成启动检查与统一快捷方式核对')
    for k in TARGETS:
        check((base/'合成预览'/k).read_bytes()==rendered[k] and (base/'原件副本'/k).read_bytes()==original[k],'预览内容改变')
        check((QA/k).resolve().parent==QA,'QA 文件路径异常')
    print('按已审阅预览追加，原件副本保留在',base)
    for k in (*TARGETS[1:],TARGETS[0]):
        if not changes[k]: continue
        path=QA/k
        check(path.read_bytes()==original[k],'检测到并行写入，已停止 '+k)
        temp=base/('待写_'+k)
        with temp.open('xb') as f:
            f.write(rendered[k]);f.flush();os.fsync(f.fileno())
        check(path.read_bytes()==original[k],'检测到并行写入，已停止 '+k)
        os.replace(temp,path)
        check(digest(path)==meta['tables'][k]['after'],'结果不同 '+k)
        print('已核对',k)

if __name__=='__main__':
    cli=argparse.ArgumentParser(description=__doc__)
    group=cli.add_mutually_exclusive_group()
    group.add_argument('--build',default='WinA2',help='只在 Entry 生成审阅副本，默认 WinA2')
    group.add_argument('--apply',metavar='QA-...',help='仅供主任务审阅后明确发布，必须为完整预览目录名')
    opt=cli.parse_args()
    if opt.apply: publish(opt.apply)
    else: preview(opt.build)
