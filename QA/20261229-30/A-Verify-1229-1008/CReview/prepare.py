"""One-time source assembly. No live source reads."""
from capture import here, digest, norm, write, csv, wheel
if not __debug__:raise RuntimeError('No -O')
guard=wheel+'Runtime/ChairCollisionGuard.cs'
with (here/'sources.csv').open(encoding='utf8',newline='') as f:source=list(csv.DictReader(f))
manifest=[]
for row in source:
 path=row['path']
 data=(here/'source'/path).read_bytes()
 assert digest(data)==row['sha256']
 before=None
 if row['before']:
  before=(here/'before'/path).read_bytes()
  assert digest(before)==row['before']
  if path!=guard:assert norm(path,before)==(here/'base'/path).read_bytes(),path
 result=norm(path,data)
 if path==guard:
  a=norm(path,before).decode()
  c=result.decode()
  # Start from C for diagnostics, LastContact and E50 stationary tests.
  # A's substep validation, from-origin arc, and exact legacy pivot are unchanged.
  begin=c.index('            int n = Mathf.Max(1, Mathf.CeilToInt(')
  body=a[a.index('            float steps = '):]
  orig='                if (!Clear(pos, rot, travel) || !Clear(end, next, Vector3.zero)) break;'
  assert body.count(orig)==1 and 'LastContact=null;' in c[:begin]
  body=body.replace(orig,'''                if (E50Sweep ? BlockedStep(pos,rot,travel,yaw/n,i,n,distance,yaw) :
                    !Clear(pos, rot, travel) || !Clear(end, next, Vector3.zero)) break;''')
  result=(c[:begin]+body).encode()
  assert result.count(b'BlockedStep(')==2 and b'Invalid sweep' in result and b'float chord' in result
 write(here/'candidate'/path,result)
 manifest.append((path,row['origin'],row['sha256'],row['before'],digest(result)))
with (here/'manifest.csv').open('x',encoding='utf8',newline='') as f:
 w=csv.writer(f);w.writerow(['path','origin','source','optBefore','candidate']);w.writerows(manifest)
write(here/'paths.txt',('\n'.join(r[0]for r in manifest)+'\n').encode())
print('manifest',digest((here/'manifest.csv').read_bytes()))

