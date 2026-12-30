"""Independent inventory, never an R6 sign-off. Nothing written to the repository.
Run: python -B A-Verify-1229-1008/R6Review/audit.py
Return 2 when original restrictions or unresolved items are present, 3 on source drift.
"""
import collections,csv,datetime,hashlib,io,json,os,re,subprocess,sys
from pathlib import Path
here=Path(__file__).resolve().parent
root=here.parents[1]/'Opt'
base='3fae62b12af3772727d4177a7f3d315ff0f29958'
branch='optimization/hands-unified-1228'
history=['124675aca33d347b528a9bea15e7c6fc8dc71f4b','dd37fb1dfa4c0840642c12521e3835feb44036b8','b7ca171d8aab6c891db053ed36ee9f601c17c6dd']
rules={'Tools/R6/check.py':'5fa9f313d111526e3e0f9cd01c693fd55344dacd',
       'Tools/R6/trial.py':'55f6caf49687cf30b4dec007096053de353a06f1',
       'Tools/R6/wheelchair.blobs':'26324a95b2b603f88453243464ee169831124c61'}
asset='Assets/VirtualHand/Experiments/R6'
white=('Assets/','Docs/Integration/','Docs/BCIMotorLab/','Docs/R4Interaction/','Tools/','Tests/','Packages/')
route=re.compile(r'evidence/Wheelchair/(?:Docking|Indoor3)/[0-9a-f]{32}/(?:drive\.csv|events\.csv|session\.json)')
guid=re.compile(rb'^guid: ([0-9a-f]{32})$',re.M)
private=re.compile(rb'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{32,}|sk-[A-Za-z0-9_-]{38,}')
command=['git','--no-optional-locks','-C',str(root)]
def run(*args,check=True):
 return subprocess.run([*command,*args],check=check,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
def g(*args):return run(*args).stdout
def text(*args):return g(*args).decode('utf8').strip()
def paths(*args):return set(g(*args).decode('utf8').strip('\0').split('\0'))-{''}
def write(name,labels,rows):
 with (dest/name).open('w',encoding='utf-8-sig',newline='') as f:
  w=csv.writer(f);w.writerow(labels.split());w.writerows(rows)
def aggregate(values):return dict(sorted(collections.Counter(values).items()))
def scope(p):
 if p.startswith(('Tools/R6/','Docs/R6/',asset)):
  return 'R6',[] if p==asset+'.meta' or p.startswith(('Tools/R6/','Docs/R6/',asset+'/')) else ['R6_path']
 if route.fullmatch(p):return 'route',[]
 issues=[]
 if p!='ProjectSettings/EditorBuildSettings.asset' and not p.startswith(white):issues.append('outside_whitelist')
 if re.search(r'Game0[123]',p,re.I):issues.append('Game01-03')
 return 'unified',issues
def suffix(p,mode,n):
 issues=[]
 if mode=='R6':
  if n>=2000000:issues.append('size_2M')
  if Path(p).suffix in ('.zip','.dat','.hea','.amc','.asf','.pkl','.dll'):issues.append('R6_extension')
 else:
  if n>=100*1024*1024:issues.append('size_100MiB')
  if Path(p).suffix.lower() in {'.edf','.gdf','.apk','.exe','.key','.keystore','.pem','.dll','.dat','.pkl'}:issues.append('extension')
 return issues
def content(data):
 flags=[]
 if data.startswith(b'version https://git-lfs'):flags.append('LFS')
 if private.search(data):flags.append('restricted_content')
 return flags
def read_blob(stream,oid):
 stream.stdin.write(oid.encode()+b'\n');stream.stdin.flush()
 actual,typ,length=stream.stdout.readline().decode().split()
 if actual!=oid or typ!='blob':raise ValueError(oid)
 n=int(length)
 data=stream.stdout.read(n)
 if len(data)!=n or stream.stdout.read(1)!=b'\n':raise IOError(oid)
 return data
def ids(data):return [x.decode() for x in guid.findall(data.replace(b'\r\n',b'\n').replace(b'\r',b'\n'))]
def check_ids(prefix,seen,tree):
 by_id=collections.defaultdict(list)
 for p,entries in seen.items():
  for item in entries:by_id[item].append(p)
 missing=[];r6files=0;meta=0
 all_paths=set(tree)
 for p in list(all_paths):
  if p.startswith(asset+'/'):
   while '/' in p:
    p=p.rsplit('/',1)[0]
    all_paths.add(p)
 for p in sorted(all_paths):
  if p!=asset and not p.startswith(asset+'/') and p!=asset+'.meta':continue
  if p.endswith('.meta'):
   meta+=1
   if p[:-5] not in all_paths:missing.append((p,'orphan_meta'))
  else:
   r6files+=1
   matches=seen.get(p+'.meta',[])
   if len(matches)!=1:missing.append((p,'guid_count_'+str(len(matches))))
   elif len(by_id[matches[0]])!=1:missing.append((p,'guid_conflict'))
 if asset not in all_paths:missing.append((asset,'root_missing'))
 write(prefix+'-guid.csv','path guidCount GUID globalUses',[(p,len(v),'|'.join(v),'|'.join(str(len(by_id[t])) for t in v))for p,v in sorted(seen.items())])
 write(prefix+'-guid-conflicts.csv','GUID path',[(t,p) for t,v in sorted(by_id.items()) if len(v)>1 for p in v])
 write(prefix+'-R6-meta.csv','path reason',missing)
 return {'metaFiles':len(seen),'uniqueGUIDs':len(by_id),'globalDuplicateGUIDs':sum(len(v)>1 for v in by_id.values()),
         'globalMetaInvalidGuidCount':sum(len(v)!=1 for v in seen.values()),'R6AssetsAndFolders':r6files,'R6Meta':meta,'R6Issues':len(missing)}
def inventory(data):
 expected={f'{m}{i:02d}'for m in 'PABCDEFXQ'for i in range(int(m!='P'),6 if m in 'PX' else 7 if m=='Q' else 9)}
 listed=[row['ID']for row in csv.DictReader(io.StringIO(data.decode('utf8')))]
 return dict(count=len(listed),missing=sorted(expected-set(listed)),unexpected=sorted(set(listed)-expected),exact=len(listed)==65 and set(listed)==expected)
def classify(row):
 return 'evidence' if row.startswith(('evidence/','Replays/')) else 'editor' if row.startswith(('Assets/XR/','Assets/InitTestScene','ProjectSettings/')) else 'source-or-asset'
def changes():
 cached=paths('diff','--cached','--name-only','-z',head)
 unstaged=paths('diff','--name-only','-z')
 others=paths('ls-files','--others','--exclude-standard','-z')
 live=paths('diff','--name-only','-z',base)|others
 return cached,unstaged,others,live
def check_diff():
 status={}
 for label,spec in [('workspace',[]),('index',['--cached']),('commit',[base,head]),('baseToLive',[base])]:
  r=run('diff','--check',*spec,'--',asset+'*','Tools/R6','Docs/R6',check=False)
  # Summarise file/line only. No raw inserted diff content or possible secret.
  lines=[line.split(b': ',1)[0].decode('utf8',errors='replace')for line in r.stdout.splitlines() if not line.startswith(b'+')]
  status[label]={'exit':r.returncode,'locations':lines,'stderrBytes':len(r.stderr)}
 return status
def main():
 current=text('branch','--show-current')
 roots={h:run('merge-base','--is-ancestor',h,head,check=False).returncode for h in history}
 tree={}
 for row in g('ls-tree','-r','-z',head).decode().strip('\0').split('\0'):
  info,p=row.split('\t',1);mode,typ,oid=info.split()
  tree[p]=(typ,oid)
 drift=[p for p,v in rules.items() if tree.get(p,('',None))[1]!=v]
 if drift:raise RuntimeError('Rules drift; review before updating pinned rules: '+str(drift))
 expected=dict(row.split() for row in text('show',head+':Tools/R6/wheelchair.blobs').splitlines())
 commit=paths('diff','--name-only','-z',base,head)
 meta={p for p in tree if p.startswith('Assets/') and p.endswith('.meta')}
 seen={};rows=[];violations={};hidden=set()
 cached,unstaged,others,live=changes()
 dirty=cached|unstaged|others
 whitespace=check_diff()
 with subprocess.Popen([*command,'cat-file','--batch'],stdin=subprocess.PIPE,stdout=subprocess.PIPE) as stream:
  for p in sorted(commit|meta):
   category,issues=scope(p)
   typ,oid=tree.get(p,('removed',''))
   if category=='route' and oid!=expected.get(p):issues.append('wheelchair_blob')
   n='';binary=''
   if typ=='blob':
    data=read_blob(stream,oid);n=len(data)
    if p in meta:seen[p]=ids(data)
    if p in commit:
     issues.extend(suffix(p,category,n));issues.extend(content(data))
     binary='yes' if b'\x00' in data[:8000] else 'no'
   elif typ!='removed':issues.append('review_'+typ)
   if p not in commit:continue
   if issues:violations[p]=issues
   rows.append((p,category,typ,oid,n,binary,'|'.join(issues)))
  stream.stdin.close()
  if stream.wait()!=0:raise IOError('git cat-file failed')
 labels='path scope kind gitObject bytes binaryByNul issues'
 write('commit.csv',labels,rows)
 write('commit-blockers.csv',labels,(r for r in rows if r[-1]))
 write('commit-binary.csv',labels,(r for r in rows if r[-2]=='yes'))
 metrics=check_ids('commit',seen,tree)
 status='Docs/R6/STATUS.csv'
 inv=inventory(g('show',head+':'+status))
 pending=[]
 # Overlay only dirty files. Never ingest the content of local trajectories
 # already barred by path policy. Record every such skip explicitly.
 for p in sorted(dirty):
  f=root/p
  category,issues=scope(p)
  tag='+'.join(tag for bag,tag in [(cached,'index'),(unstaged,'worktree'),(others,'untracked')]if p in bag)
  n='';read='removed';binary=''
  try:
   if not f.resolve().is_relative_to(root) or f.is_symlink():
    issues.append('outside_root_or_symlink');read='not_read'
   elif f.is_file():
    before=f.stat()
    n=before.st_size
    issues.extend(suffix(p,category,n))
    if category=='route' and text('hash-object','--',p)!=expected.get(p):issues.append('wheelchair_blob')
    if issues:read='rejected_before_content'
    else:
     data=f.read_bytes()
     binary='yes'if b'\x00'in data[:8000] else 'no'
     issues.extend(content(data));read='scanned'
     if before.st_mtime_ns!=f.stat().st_mtime_ns:issues.append('unstable')
   elif category=='route':issues.append('wheelchair_blob')
  except OSError:issues.append('pending_unavailable');read='unavailable'
  pending.append((p,tag,p in live,classify(p),category,n,binary,read,'|'.join(issues)))
 cols='path state inBaseToLive category scope bytes binaryByNul content issues'
 write('pending.csv',cols,pending)
 write('pending-blockers.csv',cols,(r for r in pending if r[-1] and r[2]))
 live_meta={};live_assets=[];unavailable=[]
 for f in (root/'Assets').rglob('*'):
  p=f.relative_to(root).as_posix()
  live_assets.append(p)
  if not p.endswith('.meta'):continue
  try:live_meta[p]=ids(f.read_bytes())
  except OSError:unavailable.append(p)
 lm=check_ids('workspace',live_meta,live_assets)
 try:liveinv=inventory((root/status).read_bytes())
 except (OSError,ValueError,KeyError):liveinv={'exact':False,'reason':'unavailable'}
 ending=text('rev-parse','HEAD')
 changed=(ending!=head or current!=text('branch','--show-current') or changes()!=(cached,unstaged,others,live))
 write('live-paths.csv','path changedFromHEAD',[(p,p in dirty)for p in sorted(live)])
 summary=dict(label='INDEPENDENT DIAGNOSTIC ONLY. Original preflight not executed or certified.',date=stamp,
   source=str(root),base=base,commit=head,branch=current,expectedBranch=branch,branchExact=current==branch,
   ancestorExit=roots,policyBlobPins=rules,policyFilesDirty=sorted(set(rules)&dirty),whitespace=whitespace,
   committed=dict(scoped=len(commit),classes=aggregate(r[1]for r in rows),binaryByNul=sum(r[-2]=='yes' for r in rows),
    pathsWithIssues=len(violations),issues=aggregate(i for v in violations.values()for i in v),guid=metrics,inventory=inv),
   live=dict(baseToLive=len(live),pending=len(pending),inOriginalScope=sum(r[2] for r in pending),pendingClasses=aggregate(r[3]for r in pending),
    pendingPathsWithIssues=sum(bool(r[-1]) and r[2]for r in pending),pendingIssues=aggregate(i for r in pending if r[2] for i in r[-1].split('|') if i),
    retainedCommitIssues=len(set(violations)&(live-dirty)),contentReads=aggregate(r[-2] for r in pending),guid=lm,metaUnavailable=unavailable,inventory=liveinv),
   endCommit=ending,headOrPendingPathsChanged=changed)
 code=3 if changed else 2 if (current!=branch or any(roots.values()) or violations or any(r[-1] and r[2]for r in pending) or
   any(r['exit'] for r in whitespace.values()) or metrics['R6Issues'] or lm['R6Issues'] or unavailable or
   not inv['exact'] or not liveinv['exact'] or summary['policyFilesDirty'] or
   any(v['globalDuplicateGUIDs'] or v['globalMetaInvalidGuidCount'] for v in (lm,metrics))) else 0
 summary['diagnosticExit']=code
 (dest/'summary.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2)+'\n',encoding='utf8')
 print(dest)
 print('Diagnostic only. Committed',summary['committed'])
 print('Live',summary['live'])
 return code
if __name__=='__main__':
 head=text('rev-parse','HEAD')
 stamp=datetime.datetime.now().astimezone().isoformat(timespec='seconds')
 dest=here/(datetime.datetime.now().strftime('%Y%m%d-%H%M%S-%f')+'-'+head[:10])
 dest.mkdir()
 raise SystemExit(main())

