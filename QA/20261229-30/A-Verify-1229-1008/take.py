from audit import *
def content(ref,p):return cmd('cat-file','blob',ref+':'+p)
def select(k):
 if k=='D':
  return [p for p in ts[k] if p.startswith(('Assets/GooseCove/','Tools/GooseCove/')) or p=='Assets/GooseCove.meta']
 keys={'R':('Tools/R6/',),'B':('Assets/VirtualHand/Experiments/R6/','Tools/DualTrack/','Tools/InspireG2/arm-targets.csv'),
       'C':('Assets/Neuralife/Wheelchair/','Assets/VirtualHand/Experiments/R5Rehab12/','Tools/R5Rehab12/','Design/Wheelchair/E50/','Docs/Wheelchair/E50/'),
       'G':('Assets/VirtualHand/Experiments/InspireG2/',)}[k]
 side='C' if k=='C' else 'B'
 return [s.split('\t')[1]for s in (here/f'A{side}-{side}.txt').read_text(encoding='utf8').splitlines() if s.split('\t')[1].startswith(keys)]
def prepare(k):
 side=k if k in 'CD' else 'B'
 base=git('merge-base',refs['A'],refs[side])
 tmp=here/('review'+k)
 tmp.mkdir(exist_ok=True)
 out=[]
 for p in select(k):
  assert '..' not in p and not re.search(r'Game0[123]',p,re.I)
  a,b=ts['A'].get(p),ts[side][p]
  if a==b:continue
  data=cmd('cat-file','blob',b)
  if a and k!='G':
   before=cmd('cat-file','blob',a)
   try:common=content(base,p)
   except subprocess.CalledProcessError:raise ValueError(p)
   if before!=common:
    for name,c in zip(['before','base','incoming'],[before,common,data]):(tmp/name).write_bytes(c)
    result=subprocess.run(['git','merge-file','-p','before','base','incoming'],cwd=tmp,stdout=subprocess.PIPE)
    if result.returncode: print('CONFLICT',p)
    data=result.stdout
  dest=tmp/p
  dest.parent.mkdir(parents=True,exist_ok=True)
  dest.write_bytes(data)
  out.append(p)
 (here/f'paths{k}.txt').write_text('\n'.join(out)+'\n',encoding='utf8')
 print(k,len(out))
def apply(k):
 assert git('branch','--show-current')=='optimization/hands-unified-1228'
 assert not (root/'Temp/UnityLockfile').exists()
 tmp=here/('review'+k)
 files=(here/f'paths{k}.txt').read_text(encoding='utf8').splitlines()
 for p in files:
  assert p in select(k),p
  dest=root/p
  if p in ts['A']:
   assert git('hash-object','--',p)==ts['A'][p],p
  else: assert not dest.exists(),p
  assert b'<<<<<<<' not in (tmp/p).read_bytes(),p
 for p in files:
  dest=root/p
  dest.parent.mkdir(parents=True,exist_ok=True)
  dest.write_bytes((tmp/p).read_bytes())
 print('Applied',k,len(files))
if __name__=='__main__':
 for k in sys.argv[2:]:(prepare if sys.argv[1]=='prepare' else apply)(k)
