from pathlib import Path
from itertools import combinations
import subprocess,sys,csv,re,json
here=Path(__file__).resolve().parent
root=here.parent/'Opt'
def cmd(*args,**kw):return subprocess.check_output(['git','-c','core.quotepath=false',*args],cwd=root,**kw)
def git(*args):return cmd(*args,encoding='utf8').strip()
def tree(ref):
 return {p.split('\t',1)[1]:p.split('\t',1)[0].split()[2] for p in git('ls-tree','-r',ref).splitlines()}
refs={k:git('rev-parse',v) for k,v in dict(A='9d514379',B='2bba391b',C='3d60510d',D='71da17f2').items()}
ts={k:tree(v)for k,v in refs.items()}
def report():
 (here/'revs.json').write_text(json.dumps(refs,indent=2))
 for l,r in combinations(refs,2):
  base=git('merge-base',refs[l],refs[r])
  a,b=ts[l],ts[r]
  changes=[]
  for x in l,r:
   diff=git('diff','--name-status','--no-renames',base,refs[x])
   (here/f'{l}{r}-{x}.txt').write_text(diff+'\n',encoding='utf8')
   changes.append({p.split('\t',1)[1]:p[0] for p in diff.splitlines()})
  overlap=changes[0].keys()&changes[1].keys()
  with (here/f'{l}{r}-overlap.csv').open('w',encoding='utf-8-sig',newline='') as stream:
   out=csv.writer(stream);out.writerow(['base','path',l+'Blob',r+'Blob','equal','domain','guidMatches'])
   for p in sorted(overlap):
    guids=[]
    for t in a,b:
     m=p if p.endswith('.meta') else p+'.meta'
     match=re.search(rb'^guid: ([0-9a-f]+)',cmd('cat-file','blob',t[m]),re.M) if m in t else None
     guids.append(match[1] if match else None)
    out.writerow([base,p,a.get(p),b.get(p),a.get(p)==b.get(p),Path(p).suffix,guids[0]==guids[1] if any(guids) else ''])
  print(l,r,base,*map(len,changes),len(overlap),sum(a.get(p)!=b.get(p)for p in overlap))
if __name__=='__main__':report()
